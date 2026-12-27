import { execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'

const tag = process.env.RELEASE_TAG ?? ''
const token = process.env.CNB_RELEASE_TOKEN
const checkOnly = process.argv.includes('--check')
const github = 'https://api.github.com/repos/xeKapw/AzurPromilia-AutoPilot/releases'
const repo = 'APAPteam/AzurPromilia-AutoPilot'
const api = `https://api.cnb.cool/${repo}/-/releases`
const publicUrl = `https://cnb.cool/${repo}/-/releases`

async function githubRelease() {
  const url = new URL(`${github}/tags/${tag}`)
  const headers = { Accept: 'application/vnd.github+json' }
  if (process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`
  const response = await fetch(url, { headers, redirect: 'error', signal: AbortSignal.timeout(60000) })
  if (response.ok) return response.json()
  const limited = response.headers.get('x-ratelimit-remaining') === '0'
  if (limited && checkOnly && !headers.Authorization) {
    try {
      return JSON.parse(execFileSync('gh', ['api', '--hostname', 'github.com', url.pathname], {
        encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], timeout: 60000,
      }))
    } catch { /* Report the original limit without CLI output. */ }
  }
  throw new Error(`GitHub release metadata: HTTP ${response.status}${limited ? ' (rate limit)' : ''}`)
}

async function request(url, options = {}) {
  const response = await fetch(url, { signal: AbortSignal.timeout(600000), ...options })
  if (!response.ok) throw new Error(`${options.method ?? 'GET'} ${new URL(url).host}: HTTP ${response.status}`)
  return response
}

// Report only the two required permissions and whether the mirror is in scope.
async function reportAccess() {
  const response = await fetch('https://api.cnb.cool/user/whoami', {
    headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.cnb.api+json' },
    redirect: 'error', signal: AbortSignal.timeout(10000),
  })
  if (!response.ok) return console.error(`CNB permissions: HTTP ${response.status}`)
  const { scopes, resource } = await response.json()
  if (!Array.isArray(scopes)) return
  const path = resource?.path?.toLowerCase()
  let target = 'unknown'
  if (resource?.range === 'all') target = 'all'
  if (resource?.range === 'none') target = 'public-only'
  if (resource?.range === 'select' && path) {
    const selected = resource.type === 'group' ? repo.toLowerCase().startsWith(path + '/') : repo.toLowerCase() === path
    target = selected ? 'included' : 'excluded'
  }
  console.error(`CNB permissions: repo-release:r=${scopes.includes('repo-release:r')} repo-release:rw=${scopes.includes('repo-release:rw')} target=${target}`)
}

// Never send the release credential to the signed storage URL or a redirect.
async function cnb(action, path, method = 'GET', body) {
  const url = new URL(path, api)
  if (!url.href.startsWith(`${api}/`) && url.href !== api) throw new Error('Unexpected CNB API URL')
  const response = await fetch(url, {
    method, redirect: 'manual', signal: AbortSignal.timeout(60000),
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json', Accept: 'application/vnd.cnb.api+json' },
    body: JSON.stringify(body),
  })
  if (response.status === 404 && method === 'GET' && path === `${api}/tags/${tag}`) return null
  if (response.status === 302 && path.startsWith(`${api}/download/`)) return response.headers.get('location')
  if (!response.ok) {
    const { errcode, errmsg } = await response.json().catch(() => ({})) ?? {}
    const code = Number.isSafeInteger(errcode) ? ` errcode=${errcode}` : ''
    const trace = response.headers.get('x-trace-id')
    const id = /^[a-f0-9]{16,32}$/i.test(trace) ? ` trace=${trace}` : ''
    const reason = /protected.*tag|保护标签/i.test(errmsg) ? ' (protected tag)'
      : /scope|权限范围/i.test(errmsg) ? ' (scope)'
      : /permission|forbidden|denied|权限/i.test(errmsg) ? ' (permission)' : ''
    if (response.status === 403) await reportAccess().catch(() => console.error('CNB permissions unavailable'))
    throw new Error(`CNB ${action}: HTTP ${response.status}${code}${reason}${id}`)
  }
  const data = await response.text()
  return data ? JSON.parse(data) : null
}

async function verified(url, asset) {
  if (!url?.startsWith('https://')) throw new Error('Expected HTTPS download')
  const response = await request(url)
  const bytes = Buffer.from(await response.arrayBuffer())
  const digest = createHash('sha256').update(bytes).digest('hex')
  if (bytes.length !== asset.size || `sha256:${digest}` !== asset.digest) {
    throw new Error(`Size or SHA256 mismatch: ${asset.name}`)
  }
  return bytes
}

async function mirror() {
  const version = /^(?:(?:alpha|beta|rc)-)?v(\d+\.\d+\.\d+)$/.exec(tag)?.[1]
  if (!version) return console.log('Skip non-NEXT tag')
  const release = await githubRelease()
  if (release.draft || release.tag_name !== tag) throw new Error('Expected a published GitHub release')
  const base = `APAP-NEXT-${version}-win-x64`
  const files = [`${base}.zip`, `${base}-Setup.exe`]
  if (!release.assets.some(a => a.name.startsWith('APAP-NEXT-'))) return console.log('Skip classic APAP')
  const assets = files.flatMap(name => [name, `${name}.sha256`]).map(name => {
    const asset = release.assets.find(a => a.name === name)
    if (!asset?.digest || asset.state !== 'uploaded' || !asset.size) throw new Error(`Missing GitHub asset or digest: ${name}`)
    return asset
  })
  for (const name of files) {
    const sum = assets.find(a => a.name === `${name}.sha256`)
    const hash = (await verified(sum.browser_download_url, sum)).toString().trim().split(/\s+/)[0]
    if (`sha256:${hash.toLowerCase()}` !== assets.find(a => a.name === name).digest) throw new Error(`Invalid checksum: ${name}`)
  }
  if (!checkOnly && !token) throw new Error('Configure CNB_RELEASE_TOKEN in GitHub Actions secrets')
  const metadata = { name: release.name || tag, body: release.body ?? '', prerelease: release.prerelease }
  let target
  if (!checkOnly) {
    target = await cnb('find release', `${api}/tags/${tag}`) ?? await cnb('create draft', api, 'POST', {
      ...metadata, tag_name: tag, target_commitish: 'main', draft: true, make_latest: 'false',
    })
    if (!target?.id || target.tag_name !== tag) throw new Error('Unexpected CNB release')
  }
  for (const asset of assets) {
    const { name, size } = asset
    if (!checkOnly && !target.assets?.some(a => a.name === name)) {
      const bytes = await verified(asset.browser_download_url, asset)
      const upload = await cnb(`request upload for ${name}`, `${api}/${target.id}/asset-upload-url`, 'POST', {
        asset_name: name, size, overwrite: false, ttl: 0,
      })
      if (!upload.upload_url.startsWith('https://')) throw new Error('Expected HTTPS upload')
      await request(upload.upload_url, { method: 'PUT', body: bytes, redirect: 'error' })
      await cnb(`confirm ${name}`, upload.verify_url, 'POST')
    }
    const path = `/download/${tag}/${name}`
    await verified(checkOnly ? publicUrl + path : await cnb(`download ${name}`, api + path), asset)
    console.log(`Verified ${name} (${size} bytes)`)
  }
  if (!checkOnly && target.draft) await cnb('publish release', `${api}/${target.id}`, 'PATCH', { ...metadata, draft: false })
  console.log(`${publicUrl}/tag/${tag}`)
}

mirror().catch(error => {
  // Parser and transport exceptions can contain fragments of signed URLs.
  console.error(error.constructor === Error ? error.message : `Mirror failed (${error.name})`)
  process.exitCode = 1
})
