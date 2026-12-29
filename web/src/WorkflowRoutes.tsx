import { Fragment, useState, type ReactNode } from 'react'
import { Search, X } from 'lucide-react'
import { RouteGroupHeader } from './map/RouteGroupHeader'
import { selectRoutes, workflowSections } from './map/routeOrder'
import { mapName, t } from './text'
import { useWorkspace } from './workspace'
import { farmJobLoop, fixedRoutes, workflowSelection, type FarmLoop, type Row } from './workflowPlan'

type Props = { r: Row; patch: (edit: Partial<Row>) => void }

// Filters never change which routes the step owns. Only a linked step uses a map as a run filter.
export function WorkflowRoutes({ r, patch }: Props) {
  const { patrol, farmShiny, home } = useWorkspace()
  const shiny = r.kind === 'farm_shiny'
  const { catalog, checked, groups, removed } = shiny ? farmShiny : patrol
  const ids = fixedRoutes(r)
  const [manual, setManual] = useState(ids)
  const [patrolOptions, rememberPatrol] = useState({
    linked: ids ? 0 : r.rounds, own: ids && r.rounds ? r.rounds : patrol.rounds,
    resume: ids ? r.resume : patrol.resume,
  })
  const [map, setMap] = useState('')
  const [linkedMap, setLinkedMap] = useState(r.map ?? '')
  const [query, setQuery] = useState('')
  const [onlyChecked, setOnlyChecked] = useState(false)
  const [folded, setFolded] = useState<string[]>([])
  const selected = new Set(ids)
  const archived = new Set(removed.map(s => s.id))
  const usable = catalog.filter(s => !s.previewOnly && (!archived.has(s.id) || selected.has(s.id)))
  const available = new Set(usable.map(s => s.id))
  const missing = ids?.filter(id => !available.has(id)) ?? []
  const linked = checked.filter(s => !linkedMap || s.mapId === linkedMap)
  const text = query.trim().toLowerCase()
  const shown = usable.filter(s => (!map || s.mapId === map) && (!onlyChecked || selected.has(s.id))
    && (!text || s.name.toLowerCase().includes(text) || s.id.toLowerCase().includes(text)))
  const sections = ids ? workflowSections(shown, groups) : []
  function choose(routeIds?: string[]) {
    const changes: Partial<Row> = { routeIds, map: routeIds ? undefined : linkedMap, route: '', lines: undefined }
    if (!shiny && !!ids !== !!routeIds) {
      rememberPatrol(ids ? { ...patrolOptions, own: r.rounds, resume: r.resume } : { ...patrolOptions, linked: r.rounds })
      changes.rounds = routeIds ? patrolOptions.own : patrolOptions.linked
      changes.resume = routeIds ? patrolOptions.resume : false
    }
    patch(changes)
    if (routeIds) setManual(routeIds)
  }
  function toggle(targets: string[], add: boolean) {
    choose(selectRoutes(usable, ids ?? [], targets, add))
  }
  return <section className="wf-routes">
    <div className="wf-route-bar">
      <div className="wf-source">
        <button aria-pressed={!!ids} onClick={() => !ids && choose(manual ?? linked.map(s => s.id))}>{t('wf.pickOwn')}</button>
        <button aria-pressed={!ids} onClick={() => ids && choose()}>{t(shiny ? 'wf.followFarm' : 'wf.followPatrol')}</button>
      </div>
      <span className="fill" />
      <strong>{t('wf.routeCount', { n: ids?.length ?? linked.length })}</strong>
    </div>
    <div className="wf-route-bar">
      <select aria-label={t('wf.map')} value={ids ? map : linkedMap} onChange={e => {
        if (ids) setMap(e.target.value)
        else { setLinkedMap(e.target.value); patch({ map: e.target.value }) }
      }}>
        <option value="">{t('wf.anyFarmShinyMap')}</option>
        {home?.atlases.map(a => <option key={a.id} value={a.id}>{mapName(a.id)}</option>)}
      </select>
      {ids ? <>
        <label className="wf-route-query"><Search size={15} /><input type="search" placeholder={t('wf.searchRoutes')}
          aria-label={t('wf.searchRoutes')} value={query} onChange={e => { setQuery(e.target.value); setFolded([]) }} /></label>
        <label><input type="checkbox" checked={onlyChecked} onChange={e => { setOnlyChecked(e.target.checked); setFolded([]) }} />{t('wf.onlySelected')}</label>
      </> : <small>{t('wf.linkHint')}</small>}
    </div>
    {missing.map(id => <button key={id} className="wf-route-lost" onClick={() => toggle([id], false)}>
      {t('wf.unavailableRoute')} · {catalog.find(s => s.id === id)?.name ?? id}<X size={14} /></button>)}
    {ids ? <>
      <div className="wf-route-list">
        {sections.map(({ mapId, name, rows }) => {
          const key = mapId + ':' + name
          const collapsed = folded.includes(key)
          const title = mapName(mapId) + ' · ' + (name || t('farmGroup.other'))
          return <Fragment key={key}>
            <RouteGroupHeader name={title} rows={rows} selected={selected} toggle={toggle}
              disabled={false} folded={collapsed}
              onFold={() => setFolded(collapsed ? folded.filter(id => id !== key) : [...folded, key])} />
            {!collapsed && rows.map(s => <label key={s.id} title={s.name}>
              <input type="checkbox" checked={selected.has(s.id)} onChange={e => toggle([s.id], e.target.checked)} />
              <span>{s.name}{archived.has(s.id) && ' · ' + t('routeList.archived')}</span>
            </label>)}
          </Fragment>
        })}
        {!shown.length && <small>{t(usable.length ? 'wf.noResults' : 'wf.noUsable')}</small>}
      </div>
      <div className="wf-route-bar wf-route-tools">
        <button disabled={!shown.some(s => !selected.has(s.id))} onClick={() => toggle(shown.map(s => s.id), true)}>{t('wf.selectShown')}</button>
        <button disabled={!shown.some(s => selected.has(s.id))} onClick={() => toggle(shown.map(s => s.id), false)}>{t('wf.clearShown')}</button>
        <span className="fill" />
        <button disabled={!checked.length} onClick={() => choose(checked.map(s => s.id))}>{t(shiny ? 'wf.copyFarm' : 'wf.copyPatrol')}</button>
      </div>
    </> : <small className="wf-linked-lines">{linked.map(s => s.name).join('、') || t('wf.none')}</small>}
  </section>
}

export function farmLoopSummary(r: Row, page: FarmLoop) {
  if (!r.lines && r.loopSource === 'workflow') return t('wf.loopWorkflowShort')
  const own = r.lines || r.loopSource === 'custom'
  const { rounds, intervalSec } = own ? r : farmJobLoop(page, 'task')
  return [!own && t('wf.loopOwnShort'), rounds ? t('task.roundCount', { n: rounds }) : t('farm.infinite'),
    intervalSec && t('wf.loopDelay', { n: intervalSec })].filter(Boolean).join(' · ')
}

export function WorkflowLoop({ r, patch, number }: Props & {
  number: (field: 'rounds' | 'intervalSec', min: number, max: number, label: string) => ReactNode
}) {
  const { farmShiny, patrol } = useWorkspace()
  const page = farmJobLoop(farmShiny.loop, 'task')
  const source = r.loopSource ?? 'task'
  const fixed = !!fixedRoutes(r)
  const [custom, remember] = useState(source === 'custom' ? { rounds: r.rounds, intervalSec: r.intervalSec }
    : { rounds: page.rounds || 1, intervalSec: page.intervalSec })
  if (r.kind === 'patrol') return <>
    {number('rounds', fixed ? 1 : 0, 999, fixed ? 'task.rounds' : 'wf.rounds')}
    {fixed && <label><input type="checkbox" checked={r.resume} onChange={() => patch({ resume: !r.resume })} />{t('task.resume')}</label>}
    <label><input type="checkbox" checked={r.confirm} onChange={() => patch({ confirm: !r.confirm })} />{t('wf.confirmPatrol')}</label>
    <small className="wf-hint">{!fixed && t('wf.patrolHint')} {fixed && r.resume && t('patrol.resumeHint')} {t(r.skip ? 'wf.skipRange' : 'wf.stopRange',
      { n: workflowSelection(r, patrol.catalog, patrol.checked).length })}</small>
  </>
  return <>
    <label>{t('wf.loopMode')}<select value={source} onChange={e => {
      const mode = e.target.value as Row['loopSource']
      if (source === 'custom') remember({ rounds: r.rounds, intervalSec: r.intervalSec })
      patch({ loopSource: mode, ...(mode === 'custom' ? custom : { rounds: 0, intervalSec: undefined }) })
    }}>
      <option value="custom">{t('wf.customLoop')}</option>
      <option value="workflow">{t('wf.loopWorkflow')}</option>
      <option value="task">{t('wf.loopOwn')}</option>
    </select></label>
    {source === 'custom' && <>{number('rounds', 1, 999, 'task.rounds')}{number('intervalSec', 0, 86400, 'wf.loopGap')}</>}
    {source === 'task' && <small>{farmLoopSummary(r, farmShiny.loop)}</small>}
    <small className="wf-hint">{t(source === 'custom' ? 'farmShiny.cooldownHint' :
      source === 'task' ? 'wf.loopOwnHint' : 'wf.loopWorkflowHint')}</small>
  </>
}
