import { ArrowUpRight, Copy, GitBranch, MessageCircle, MessagesSquare, Scale } from 'lucide-react'
import { currentIcon, iconUrl, type Appearance } from './appearance'
import { request } from './bridge'
import { ThirdParty } from './Diagnostics'
import type { Commands } from './model'
import { t } from './text'
import { notify, report, useAction } from './ui'
import { useWorkspace } from './workspace'

async function copyGroup() {
  try {
    await navigator.clipboard.writeText(t('about.number'))
    notify(t('about.copied'))
  } catch {
    report(new Error('about.copyFailed'))
  }
}

export default function AboutPanel({ appearance }: { appearance: Appearance }) {
  const { home } = useWorkspace()
  const version = home?.releaseTag ?? home?.version
  const child = home?.sessionChild
  const { run, busy } = useAction()
  const open = (target: Commands['openAboutLink'][0]['target']) => run(() => request('openAboutLink', { target }))
  return <div className="page-scroll fill stack about-panel">
    <section className="panel">
      <div className="panel-section about-row">
        <div className="about-brand">
          <img alt="" width="76" height="76" src={iconUrl(currentIcon(appearance))} />
          <div>
            <h1>{t('about.name')}{version && <span className="copy">{version}</span>}</h1>
            <p>{t('about.description')}</p>
          </div>
        </div>
        {child ? <small>{t('about.child')}</small> : <div className="about-links">
          <button className="button" disabled={busy} onClick={() => open('project')}>
            <GitBranch size={16} />{t('about.project')}
          </button>
          <button className="button" disabled={busy} onClick={() => open('issues')}>
            <MessageCircle size={16} />{t('about.issues')}
          </button>
        </div>}
      </div>
      <div className="panel-section about-row about-community">
        <h2><MessagesSquare size={18} />{t('about.group')}<strong className="copy">{t('about.number')}</strong></h2>
        <div className="about-links">
          <button className="button" onClick={copyGroup}><Copy size={16} />{t('about.copy')}</button>
          {!child && <button className="button primary" disabled={busy} onClick={() => open('group')}>
            {t('about.join')}<ArrowUpRight size={16} />
          </button>}
        </div>
      </div>
    </section>
    <section className="panel">
      <div className="panel-section about-text">
        <h2>{t('about.notice')}</h2>
        <p>{t('about.scope')}</p>
        <p>{t('about.method')}</p>
        <p>{t('about.risk')}</p>
        <p>{t('about.privacy')}</p>
      </div>
      <div className="panel-section about-text">
        <h2>{t('about.credits')}</h2>
        <p>{t('about.copyright')}</p>
        <p>{t('about.source')}</p>
        <p className="about-sources">
          <span>{t('about.data')}</span>
          {(['bwiki', 'promilia'] as const).map(target => child
            ? <span key={target}>{t('about.' + target)}</span>
            : <button key={target} className="link" disabled={busy} onClick={() => open(target)}>
                {t('about.' + target)}<ArrowUpRight size={14} />
              </button>)}
        </p>
        <p>{t('about.thanks')}</p>
        <div className="about-links">
          {child ? <small>{t('about.license')}</small> : <button className="link" disabled={busy} onClick={() => open('license')}>
            <Scale size={15} />{t('about.license')}
          </button>}
          <ThirdParty />
        </div>
      </div>
    </section>
  </div>
}
