import { useEffect, useState } from 'react'
import { CheckCheck, Clock3, Egg, MapPin, Plus, RefreshCw, Sparkles } from 'lucide-react'
import { request, useActive } from './bridge'
import { scanStart } from './map/patrolTime'
import type { ArchiveFilter, ExplorationReport } from './model'
import { elapsed, mapName, message, metric, pointLabel, t, time } from './text'
import { Dialog, IconButton, Loading, Segments, useAction } from './ui'
import { useWorkspace } from './workspace'
import { FarmArchive } from './FarmArchive'
import './explorationArchive.css'

const modes = ['patrol', 'explore', 'farm', 'farm_shiny']
const tabs = ['overview', 'routes', 'details', 'farm'] as const
type Tab = typeof tabs[number]
type Find = ExplorationReport['finds']['items'][number]
function dates(days: number) {
  const start = scanStart() + 8 * 3600000
  return { from: days ? new Date(start - (days - 1) * 86400000).toISOString().slice(0, 10) : null, to: null }
}
function duration(ms: number | null | undefined) {
  if (ms == null) return t('common.empty')
  if (ms < 3600000) return elapsed(ms)
  return t('archive.hours', { h: Math.floor(ms / 3600000), m: Math.floor(ms / 60000) % 60 })
}
function rate(n: number, total: number) {
  return total ? Math.round(n * 1000 / total) / 10 + '% · ' + n + '/' + total : t('common.empty')
}
function RouteTable({ routes }: { routes: ExplorationReport['routes'] }) {
  return <section className="archive-panel">
    <h2>{t('archive.routes')}</h2>
    <p>{t('archive.method')}</p>
    <div className="archive-table"><table>
      <thead><tr>{['line', 'attempts', 'efficiency', 'first', 'final', 'median', 'p90', 'exceptions'].map(k =>
        <th key={k}>{t('archive.' + k)}</th>)}</tr></thead>
      <tbody>{routes.map((r, i) => <tr key={i}>
        <td><strong>{r.label || r.route || t('task.' + r.plugin)}</strong>
          <small>{mapName(r.map)} · {t('task.' + r.plugin)} · {r.version.split(':').at(-1)?.slice(0, 7) || t('archive.unknownVersion')}</small></td>
        <td>{r.attempts}{r.legacy && <small>{t('archive.legacy')}</small>}</td>
        <td>{r.scansPerHour == null ? t('common.empty') : r.scansPerHour.toFixed(1)}
          {r.scansPerHour != null && <small>{t('archive.scanCount', { n: r.scans })}</small>}</td>
        <td>{r.legacy ? t('common.empty') : rate(r.firstDone, r.settled)}</td><td>{rate(r.done, r.settled)}</td>
        <td>{duration(r.median)}<small>{t('archive.timed', { n: r.timed })}</small></td><td>{duration(r.p90)}</td>
        <td><details><summary>{t('archive.failed', { n: r.failed + r.partial })}</summary>
          <small>{t('archive.outcomes', { partial: r.partial, stopped: r.stopped, running: r.running,
            unavailable: r.unavailable, interrupted: r.interrupted, time: duration(r.failureMs) })}</small>
        </details></td>
      </tr>)}</tbody>
    </table></div>
    {!routes.length && <p>{t('archive.noRoutes')}</p>}
  </section>
}

function ScanPanel({ scans }: { scans: ExplorationReport['scans'] }) {
  if (!scans.since) return <small>{t('archive.noScans')}</small>
  return <section className="archive-panel">
    <div className="archive-controls"><h2>{t('archive.measured')}</h2>
      <small>{t('archive.scope', { day: scans.since, frames: scans.frames, skipped: scans.skipped })}</small>
    </div>
    <div className="archive-scans">
      <span>{t('archive.movement')}<b>{scans.activeMs > 0 ? duration(scans.activeMs) : t('archive.unmeasured')}</b></span>
      <span>{t('archive.flight')}<b>{scans.activeMs > 0 ? metric(scans.flightMeters) : t('archive.unmeasured')}</b></span>
      <span>{t('archive.hits')}<b>{rate(scans.hits, scans.specialSites)}</b></span>
      <span>{t('archive.eggSites')}<b>{scans.frames ? scans.eggSites : t('common.empty')}</b></span>
      <span>{t(scans.hits ? 'archive.open' : 'archive.noHit')}<b>{scans.specialSites ? scans.openSearch : t('common.empty')}</b></span>
    </div>
    <small>{t('archive.scansHint', { n: scans.unmatched })}</small>
  </section>
}

function Overview({ data, select }: { data: ExplorationReport; select: (filter: Partial<ArchiveFilter>) => void }) {
  const peak = Math.max(1, ...data.days.map(row => row.totals.specials + row.totals.eggs))
  const { total } = data
  return <div className="archive-grid">
    <section className="archive-panel">
      <h2>{t('archive.byDay')}</h2>
      <div className="archive-key"><span>{t('discovery.special')}</span><span>{t('discovery.egg')}</span></div>
      <div className="archive-days">{data.days.map(({ day, totals }) =>
        <button key={day} onClick={() => select({ from: day, to: day })}>
          <span>{day}</span><span className="archive-bar">
            <i style={{ width: 100 * totals.specials / peak + '%' }} />
            <i style={{ width: 100 * totals.eggs / peak + '%' }} />
          </span><b>{totals.specials} / {totals.eggs}</b><small>{duration(totals.duration)}</small>
        </button>)}</div>
    </section>
    <section className="archive-panel">
      <h2>{t('archive.capture')}</h2>
      {(['caught', 'missed', 'pending', 'manual'] as const).map(state =>
        <button className="archive-row" key={state} onClick={() => select({ state })}>
          <span>{t('archive.' + state)}</span><b>{total[state]}</b>
        </button>)}
      <h2>{t('archive.byMap')}</h2>
      {data.maps.map(({ map, totals }) => <button className="archive-row" key={map} disabled={!map}
        onClick={() => select({ map })}><span>{mapName(map)}</span>
        <span><Sparkles size={14}/>{totals.specials}<Egg size={14}/>{totals.eggs}</span></button>)}
    </section>
  </div>
}

export default function ExplorationArchive() {
  const { home, showDiscoveries, japanese } = useWorkspace()
  const active = useActive()
  const { busy, run } = useAction()
  const [filter, setFilter] = useState<ArchiveFilter>(() => ({ ...dates(30), plugin: '', map: '', unassigned: false,
    state: '', kind: '', page: 1, farmPage: 1, farmGroup: '' }))
  const [period, setPeriod] = useState(30)
  const [tab, setTab] = useState<Tab>('overview')
  const [data, setData] = useState<ExplorationReport>()
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(true)
  const [newName, setNewName] = useState<string>()
  const [assign, setAssign] = useState<Find>()
  function update(patch: Partial<ArchiveFilter>) {
    setFilter(current => ({ ...current, page: 1, farmPage: 1,
      farmGroup: 'map' in patch || 'plugin' in patch || 'unassigned' in patch ? '' : current.farmGroup, ...patch }))
  }
  function details(patch: Partial<ArchiveFilter>) {
    if (patch.from) setPeriod(-1)
    update({ state: '', kind: '', ...patch })
    setTab('details')
  }
  function refresh() { update(period < 0 ? {} : dates(period)) }
  useEffect(() => {
    let current = true
    setLoading(true)
    setError('')
    request('explorationArchive', filter).then(result => {
      if (!current) return
      if (filter.page > 1 && !result.finds.items.length) update({ page: 1 })
      else if (filter.farmPage > 1 && !result.farm.timeline.items.length) update({ farmPage: 1 })
      else if (filter.farmGroup && ![...result.farm.lines, ...result.farm.stations].some(row => row.key === filter.farmGroup))
        update({ farmGroup: '' })
      else setData(result)
    }).catch(e => { if (current) setError(message(e)) }).finally(() => { if (current) setLoading(false) })
    return () => { current = false }
  }, [filter, japanese, active])
  function switchName(name: string) {
    void run(async () => {
      await request('selectArchive', { name })
      setNewName(undefined)
      setData(undefined)
      setTab('overview')
      update({ unassigned: false, state: '', kind: '' })
    })
  }
  function annotate(row: Find, claim: boolean) {
    void run(async () => {
      const { id, source } = row.discovery
      await request('archiveAnnotation', { id, source, timestamp: row.timestamp, assign: claim,
        missed: !claim && row.state !== 'missed' })
      setAssign(undefined)
      update({ page: filter.page })
    })
  }
  const total = data?.total
  const archiveName = data?.name || t('archive.default')
  return <div className="exploration page-scroll"><div className="archive-inner">
    <div className="archive-controls">
      <select aria-label={t('archive.profile')} value={data?.name ?? ''} disabled={active || busy || loading}
        onChange={e => switchName(e.target.value)}>
        {(data?.names ?? ['']).map(name => <option key={name} value={name}>{name || t('archive.default')}</option>)}
      </select>
      <IconButton icon={Plus} label={t('archive.create')} disabled={active || busy || loading} onClick={() => setNewName('')}/>
      <button className="link" onClick={() => { setTab(filter.unassigned ? 'overview' : 'details')
        update({ unassigned: !filter.unassigned, state: '', kind: '', plugin: '', map: '' }) }}>
        {t(filter.unassigned ? 'archive.return' : 'archive.loose')}</button>
      <span className="fill"/>
      {data && <small>{t('archive.updated', { time: time(data.updated) })}</small>}
      <IconButton icon={RefreshCw} label={t('common.refresh')} disabled={loading} onClick={refresh}/>
    </div>
    <div className="archive-controls">
      <select aria-label={t('archive.period')} value={period} onChange={e => {
        const value = Number(e.target.value)
        setPeriod(value)
        if (value >= 0) update(dates(value))
      }}>
        {[1, 7, 30, 0, -1].map(n => <option key={n} value={n}>{t('archive.period' + n)}</option>)}
      </select>
      {period < 0 && <>
        <input type="date" aria-label={t('archive.from')} value={filter.from ?? ''} min="1970-01-01"
          onChange={e => update({ from: e.target.value || null })}/>
        <input type="date" aria-label={t('archive.to')} value={filter.to ?? ''} min={filter.from ?? '1970-01-01'}
          onChange={e => update({ to: e.target.value || null })}/>
      </>}
      <select aria-label={t('archive.maps')} value={filter.map} onChange={e => update({ map: e.target.value })}>
        <option value="">{t('archive.maps')}</option>
        {home?.atlases.map(a => <option key={a.id} value={a.id}>{mapName(a.id)}</option>)}
      </select>
      {!filter.unassigned && <select aria-label={t('archive.modes')} value={filter.plugin} onChange={e => update({ plugin: e.target.value })}>
        <option value="">{t('archive.modes')}</option>
        {modes.map(k => <option key={k} value={k}>{t('task.' + k)}</option>)}
      </select>}
      <small>{filter.unassigned ? t('archive.looseHint') : t('archive.dayHint')}</small>
    </div>
    {error ? <p role="alert">{error} <button className="link" onClick={refresh}>{t('common.retry')}</button></p> :
      loading || !data || !total ? <Loading/> : <>
      {!filter.unassigned && <>
        {tab !== 'farm' && <div className="archive-metrics">
          <button onClick={() => setTab('routes')}><Clock3/>{t('archive.duration')}<strong>{duration(total.duration)}</strong>
            <small>{t('archive.runs', { n: total.attempts })}</small></button>
          <button onClick={() => details({ kind: 'discovery.special' })}><Sparkles/>{t('discovery.special')}<strong>{total.specials}</strong></button>
          <button onClick={() => details({ kind: 'discovery.egg' })}><Egg/>{t('discovery.egg')}<strong>{total.eggs}</strong></button>
          <button onClick={() => details({ state: 'caught' })}><CheckCheck/>{t('find.caught')}<strong>{total.caught}</strong>
            <small>{t('archive.waiting', { n: total.pending })}</small></button>
        </div>}
        <div className="archive-controls">
          <Segments<Tab> label={t('nav.archive')} value={tab} items={tabs.map(key => ({ key, title: t('archive.' + key) }))} onChange={setTab}/>
          <span className="fill"/>
          {tab !== 'farm' && data.earliest && <small>{t('archive.since', { day: data.earliest, n: data.retained })}</small>}
        </div>
        {tab !== 'farm' && total.missingDuration > 0 && <small>{t('archive.missing', { n: total.missingDuration })}</small>}
      </>}
      {tab === 'overview' && <>
        {!filter.plugin.startsWith('farm') && <ScanPanel scans={data.scans}/>}
        {data.days.length ? <Overview data={data} select={details}/> : <p>{t('archive.none')}</p>}
      </>}
      {tab === 'routes' && <RouteTable routes={data.routes}/>}
      {tab === 'farm' && <FarmArchive data={data.farm} filter={filter} update={update} duration={duration}/>}
      {filter.unassigned && data.farm.earlierClears > 0 && <small>{t('farmLog.earlier', { n: data.farm.earlierClears })}</small>}
      {tab === 'details' && <section className="archive-panel">
        <div className="archive-controls">
          <h2>{t(filter.unassigned ? 'archive.loose' : 'archive.details')} · {data.finds.total}</h2>
          <span className="fill"/>
          <select value={filter.kind} aria-label={t('archive.kinds')} onChange={e => update({ kind: e.target.value })}>
            <option value="">{t('archive.kinds')}</option>
            {['special', 'egg', 'manual'].map(k => <option key={k} value={'discovery.' + k}>{t(k === 'manual' ? 'archive.manual' : 'discovery.' + k)}</option>)}
          </select>
          <select value={filter.state} aria-label={t('archive.states')} onChange={e => update({ state: e.target.value })}>
            <option value="">{t('archive.states')}</option>
            {['pending', 'caught', 'missed', 'manual'].map(k => <option value={k} key={k}>{t('archive.' + k)}</option>)}
          </select>
        </div>
        {data.finds.items.map(row => {
          const d = row.discovery
          return <div className="archive-find" key={d.id}>
            <span>{time(d.time, true)}<small>{mapName(d.mapId)}</small></span>
            <span>{d.kind === 'discovery.manual' ? d.detail || t('archive.manual') : t(d.kind)}
              <small>{d.habitat?.label || (!d.unlocated && pointLabel(d.position))}</small>
              {row.searches != null && <small>{t('archive.searches', { n: row.searches })}</small>}</span>
            <span>{t('archive.' + row.state)}</span>
            <div className="archive-controls">
              {filter.unassigned ? <button className="button" disabled={busy} onClick={() => setAssign(row)}>{t('archive.assign')}</button> :
                (row.state === 'pending' || row.state === 'missed') && <button className="link" disabled={busy}
                  onClick={() => annotate(row, false)}>{t(row.state === 'missed' ? 'archive.undo' : 'archive.markMissed')}</button>}
              {d.id < 0 ? <small>{t('archive.retained')}</small> : <IconButton icon={MapPin} label={t('nav.discover')}
                onClick={() => showDiscoveries(d.mapId, d, true)}/>}
            </div>
          </div>
        })}
        {!data.finds.total && <p>{t('archive.none')}</p>}
        {data.finds.total > 25 && <div className="archive-controls">
          <button className="button" disabled={filter.page === 1} onClick={() => update({ page: filter.page - 1 })}>{t('archive.prev')}</button>
          {filter.page} / {Math.ceil(data.finds.total / 25)}
          <button className="button" disabled={filter.page * 25 >= data.finds.total} onClick={() => update({ page: filter.page + 1 })}>{t('wf.nextPage')}</button>
        </div>}
      </section>}
    </>}
    {newName != null && <Dialog title={t('archive.create')} close={() => setNewName(undefined)} busy={busy}
      footer={<button className="button primary" disabled={busy || !newName.trim() || data?.names.includes(newName.trim())}
        onClick={() => switchName(newName.trim())}>{t('archive.enable')}</button>}>
      <p>{t('archive.nameHint')}</p>
      <input maxLength={32} value={newName} aria-label={t('archive.profile')} onChange={e => setNewName(e.target.value)}/>
    </Dialog>}
    {assign && <Dialog title={t('archive.assign')} close={() => setAssign(undefined)} busy={busy}
      footer={<button className="button primary" disabled={busy} onClick={() => annotate(assign, true)}>{t('archive.assign')}</button>}>
      <p>{t('archive.assignHint', { name: archiveName })}</p>
    </Dialog>}
  </div></div>
}
