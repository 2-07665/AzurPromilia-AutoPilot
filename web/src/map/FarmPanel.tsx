import { useEffect, useId, useMemo, useState } from 'react'
import { ChevronDown, Eye, EyeOff, FileInput, FolderInput, FolderPlus, History, PencilLine, Play, Plus, RotateCcw, Search, Settings2, Square, Swords, Trash2, Waypoints, X } from 'lucide-react'
import { desktop, request, useActive, useSnapshot, useTaskActive } from '../bridge'
import { DragHandle } from '../DragHandle'
import type { FoundEvents } from '../FarmShinyRecords'
import { Progress, StateTag } from '../Jobs'
import type { Atlas, Job, Route, Point } from '../model'
import { farmStops, routesFor } from '../routes'
import { mapName, t } from '../text'
import { Blank, Dialog, IconButton, notify, useAction } from '../ui'
import { groundDraft } from '../workflowPlan'
import { emergencyStop, useWorkspace } from '../workspace'
import { FarmGroupDialog } from './FarmGroupDialog'
import { RouteGroupHeader } from './RouteGroupHeader'
import { FarmDetails, FarmStations } from './FarmShinyPanel'
import { FarmRecordPanel } from './FarmRecordPanel'
import { FarmSettings, groundKey, readGround } from './FarmSettings'
import { routeSections, sortedRoutes } from './routeOrder'
import './patrol.css'
import './farmPanel.css'

type Popup = 'axis' | 'general' | 'details' | 'logs'
export function FarmPanel({ atlas, route: loaded, records, locate, hover }: { hover: (id: string) => void; locate: (point: Point) => void; atlas?: Atlas; route?: Route; records: FoundEvents }) {
  const { home, page, go, farmShiny, selected, setSelected, requestRouteFocus, edit, start, enqueue, starting,
    switchingMap, selectMap, refreshRoutes, showDiscoveries } = useWorkspace()
  const { loop, checked, order, hidden, toggle: check } = farmShiny
  const active = useTaskActive()
  const mapLocked = useActive()
  const live = useSnapshot()
  const { busy, run } = useAction()
  const [ground, save] = useState(readGround)
  const [query, search] = useState('')
  const [filter, setFilter] = useState('')
  const [groupDraft, setGroupDraft] = useState<string>()
  const [folded, fold] = useState<string[]>([])
  const [only, showOnly] = useState(false)
  const [popup, open] = useState<Popup>()
  const [expanded, expand] = useState(false)
  const stationPanel = useId()
  const [deleting, askDelete] = useState<Route>()
  const batch = page === 'farm_shiny'
  const map = atlas?.id
  const locked = busy || active || starting || switchingMap
  const current = live?.plugin === page && live.state !== 'idle' ? live : undefined
  const running = !!current && active
  const lines = batch ? farmShiny.routes : routesFor(home?.routes, 'farm')
  const here = useMemo(() => lines.filter(row => row.mapId === map), [lines, map])
  const groups = useMemo(() => batch ? farmShiny.groups.filter(group => group.mapId === map) : [],
    [batch, farmShiny.groups, map])
  const sections = useMemo(() => routeSections(here, groups), [here, groups])
  const custom = useMemo(() => batch && sections.some(({ rows }) =>
    sortedRoutes(rows).some((row, i) => row.id !== rows[i].id)), [batch, sections])
  const protect = loop.settings?.findAction !== 'off'
  const held = new Set(records.events.filter(event => !event.state).map(event => event.line))
  const rank = new Map(order.map((id, i) => [id, i + 1]))
  const showing = running ? current.activeLine || current.routeId || selected :
    batch && (hidden.includes(selected) || !here.some(row => row.id === selected)) ? checked.find(row => row.mapId === map && !hidden.includes(row.id))?.id ?? selected : selected
  useEffect(() => { expand(false) }, [showing, page, map])
  const summary = here.find(row => row.id === showing)
  const route = summary && loaded?.id === showing ? loaded : undefined
  const match = query.trim().toLowerCase()
  const visible = sections.filter(section => !filter.startsWith('group:') || filter === 'group:' + section.name)
    .map(section => ({ ...section, rows: section.rows.filter(row =>
      (!filter || filter.startsWith('group:') || row.source === filter) &&
      (!only || rank.has(row.id)) && (row.name + row.id).toLowerCase().includes(match)) }))
    .filter(section => section.rows.length || section.name && !match && !only && (!filter || filter.startsWith('group:')))
  // A filtered or empty destination remains reachable without clearing the current view.
  const extraTargets = groups.length ? [...groups.map(group => group.name), '']
    .filter(name => !visible.some(section => section.name === name)) : []
  const runnable = visible.flatMap(section => section.rows.filter(row => !row.previewOnly).map(row => row.id))
  const remote = checked.filter(row => row.mapId !== map).map(row => row.id)
  const all = !!runnable.length && runnable.every(id => rank.has(id))
  const over = batch && order.length > 256 && farmShiny.jobs().some(job => job.lines!.length > 256)
  const draft = groundDraft(ground, route?.farmOptions)
  const disabled = locked || over || (batch ? !order.length : !route || summary?.previewOnly !== false)
  const stops = useMemo(() => route && batch ? farmStops(route) : [], [route, batch])
  const info = !route ? '' : !batch ? t('farm.summary', { n: route.points.length, count: route.points.filter(p => p.station).length })
    : route.purpose !== 'farm_shiny' ? t('mixed.info', { points: route.points.length,
      normal: stops.filter(p => p.station?.combat !== 's').length, shiny: stops.filter(p => p.station?.combat === 's').length })
    : t('farmShiny.lineInfo', { stops: stops.length, passes: route.points.slice(1).filter(point => point.kind === 'pass').length })
  function clearSearch() { search(''); setFilter(''); showOnly(false) }
  useEffect(() => { clearSearch(); fold([]); setGroupDraft(undefined) }, [map, page, active])
  useEffect(() => {
    if (!running || !showing) return
    document.querySelector('.farm-panel [aria-current="true"]')?.scrollIntoView({ block: 'nearest' })
  }, [running, showing])
  useEffect(() => { open(undefined); askDelete(undefined) }, [page, map, active])
  function close() { open(undefined) }
  function deleteLine() {
    if (!deleting || locked || mapLocked) return
    void run(async () => {
      await request('deleteRoute', { id: deleting.id, baseHash: deleting.baseHash })
      askDelete(undefined)
      hover('')
      farmShiny.forget(deleting.id)
      await refreshRoutes()
      notify(t('editor.deleted'))
    })
  }
  async function importLine() {
    const next = await request('importRoute', batch ? { purpose: 'farm_shiny' } : {})
    if (!next) return
    await refreshRoutes(next.id)
    if (next.mapId !== map) await selectMap(next.mapId)
    setSelected(next.id)
    clearSearch()
    notify(t('editor.imported'))
  }
  function jobs(): Job[] {
    return batch ? farmShiny.jobs() : [{ plugin: 'farm', category: 'daily', routeId: selected, rounds: draft.rounds || 1,
      resume: false, deathRetryCount: draft.deathRetryCount, smart: draft.smart, axis: draft.axis, delay: draft.delay,
      cooldown: draft.cooldown, dwell: draft.dwell, soft: draft.soft, collect: draft.collect ?? true,
      fightSeconds: draft.seconds, farmSettings: loop.settings }]
  }
  const importButton = <IconButton icon={FileInput} label={t('editor.import')} disabled={!desktop || locked} onClick={() => run(importLine)} />
  return <aside className="inspector patrol-panel farm-panel">
    <div className="patrol-top">
      <div className="caption farm-heading"><h2>{t('farm.runTitle')}</h2>
        {batch && <FarmRecordPanel mapId={map} locked={locked || !home}/>}
        <div className="actions">
          {batch && <button className="button compact farm-group-add" disabled={locked || !map}
            onClick={() => setGroupDraft('')}><FolderPlus size={15}/>{t('farmGroup.add')}</button>}
          {custom && <IconButton icon={RotateCcw} label={t('patrol.restoreOrder')} disabled={locked}
            onClick={() => map && farmShiny.resetOrder(map)}/>}
          {importButton}
          <IconButton icon={Plus} label={t('editor.create')} disabled={locked || !home} onClick={() => edit('')}/>
          {!batch && <IconButton icon={PencilLine} label={t('editor.open')} disabled={locked || !summary} onClick={() => edit(showing)}/>}
        </div>
      </div>
      {!!home?.atlases.length && <div className="segments patrol-maps" role="group" aria-label={t('atlas.title')}>
        {home.atlases.map(a => <button key={a.id} aria-pressed={a.id === map} disabled={mapLocked || busy || starting || switchingMap}
          onClick={() => run(() => selectMap(a.id))}>{mapName(a.id)}
          <b>{(batch ? checked : lines).filter(row => row.mapId === a.id).length}</b>
        </button>)}
      </div>}
      {running ? <div className="patrol-live">
        <div className="caption"><StateTag snapshot={current}/><span className="line fill">{!current.status.startsWith('nav.returnManual') && t(current.status)}</span>
          <button className="link" onClick={() => open('logs')}>{t('task.events')}</button></div>
        <Progress data={current}/>
      </div> : <div className="patrol-filter">
        <label><Search size={14}/><input value={query} aria-label={t('patrol.search')} placeholder={t('patrol.search')}
          onChange={e => { search(e.target.value); fold([]) }}/>
          {query && <IconButton icon={X} label={t('common.clear')} onClick={() => search('')}/>}</label>
        <select value={filter} aria-label={t('patrol.group')} onChange={e => { setFilter(e.target.value); fold([]) }}>
          <option value="">{t('patrol.all')}</option>
          {!!groups.length && sections.map(({ name }) => <option value={'group:' + name} key={'group:' + name}>
            {name || t('farmGroup.other')}
          </option>)}
          {[...new Set(here.map(row => row.source))].map(key => <option value={key} key={key}>{t('task.' + key)}</option>)}
        </select>
      </div>}
      <div className="patrol-selection">
        {batch ? <>
          <label className="check"><input type="checkbox" disabled={locked || !runnable.length} checked={all}
            ref={el => { if (el) el.indeterminate = !all && runnable.some(id => rank.has(id)) }}
            onChange={e => check(runnable, e.currentTarget.checked)}/>{t('common.selectAll')} · {runnable.length}</label>
          <button className="link" aria-pressed={only} onClick={() => showOnly(!only)}>{t(only ? 'patrol.showAll' : 'patrol.onlyChecked')}</button>
          <span className="fill"/>
          <button className="link" onClick={() => showDiscoveries(map, undefined, true)}><History size={14}/>{t('farmShiny.records')}{held.size > 0 && <b>{held.size}</b>}</button>
        </> : <small>{t('farm.groundHint')}</small>}
      </div>
    </div>
    <div className="route-list panel-scroll" data-sort-groups={groups.length || undefined} aria-label={t('task.route')}>
      {visible.map(({ name, rows }) => {
        const collapsed = folded.includes(name) && !(running && rows.some(row => row.id === showing))
        const title = name || t('farmGroup.other')
        return <div key={name} data-sort-list data-sort-group={name} data-sort-label={title} className="farm-section">
          {!!groups.length && <div className="farm-section-head">
            <RouteGroupHeader name={title} rows={rows} selected={rank} toggle={check}
              folded={collapsed} disabled={locked} onFold={() => fold(current => current.includes(name)
                ? current.filter(value => value !== name) : current.concat(name))}/>
            {name && <IconButton icon={Settings2} disabled={locked} label={t('farmGroup.manage', { name })}
              onClick={() => setGroupDraft(name)}/>}
          </div>}
          {!collapsed && !rows.length && <button className="link farm-section-empty" disabled={locked}
            onClick={() => setGroupDraft(name)}>{t('farmGroup.pick')}</button>}
          {!collapsed && rows.map((line, index) => {
            const chosen = batch ? rank.has(line.id) : line === summary
            const invisible = hidden.includes(line.id)
            const details = batch && line === summary && route && stops.length ? route : undefined
            function focus() {
              setSelected(line.id)
              if (batch && invisible) farmShiny.visibility(line.id)
            }
            return <div key={line.id} data-sort-id={line.id} className="route-wrap"
              onPointerEnter={e => { if (!e.buttons && e.pointerType !== 'touch') hover(line.id) }}
              onPointerLeave={() => hover('')} onPointerCancel={() => hover('')}>
              <div data-sort-row={batch ? index : undefined}
                className={'route-card' + (chosen ? ' checked' : '') + (line === summary ? ' current' : '') +
                  (details ? ' with-stations' : '')}>
                <div className="route-check">
                  <input type={batch ? 'checkbox' : 'radio'} aria-label={line.name} checked={chosen}
                    disabled={locked || batch && line.previewOnly} onChange={e => {
                      if (batch) check([line.id], e.target.checked)
                      else if (e.target.checked) focus()
                    }}/>
                </div>
                <div className="route-brief">
                  <div className="route-title">
                    <button className="line fill" title={line.name} disabled={locked} aria-current={line === summary || undefined}
                      onClick={() => { focus(); requestRouteFocus({ id: line.id }) }}>{line.name}</button>
                    {line.previewOnly && <small className="warn-ink" title={t(line.previewReason ?? 'route.previewOnly')}>{t('patrol.preview')}</small>}
                    {batch && held.has(line.id) && <button className="link farm-held" onClick={() => showDiscoveries(line.mapId)}>{t(protect ? 'farmShiny.held' : 'farmShiny.unprotected')}</button>}
                    {batch && <div className="route-tools">
                      <IconButton icon={invisible ? Eye : EyeOff} label={t(invisible ? 'patrol.show' : 'patrol.hide')}
                        onClick={() => farmShiny.visibility(line.id)} disabled={locked}/>
                      <IconButton icon={PencilLine} label={t('nav.editor')} disabled={locked} onClick={() => edit(line.id)}/>
                      {desktop && line.source === 'local' && <IconButton icon={Trash2} className="farm-route-delete"
                        label={t('editor.delete')} disabled={locked || mapLocked}
                        onClick={() => run(async () => askDelete(await request('route', { id: line.id })))}/>}
                    </div>}
                  </div>
                  <div className="route-description">
                    <span>{t('patrol.points', { n: line.pointCount })}</span><span>· {t('task.' + line.source)}</span>
                    {details && <button type="button" className="farm-station-toggle" aria-expanded={expanded}
                      aria-controls={expanded ? stationPanel : undefined} onClick={() => expand(!expanded)}>
                      {t('farm.details')}<span>{stops.length}</span><ChevronDown size={12}/>
                    </button>}
                    {batch && chosen && <b title={t('patrol.orderHelp')}>#{rank.get(line.id)}</b>}
                  </div>
                </div>
                {batch && <DragHandle index={index} count={rows.length} label={line.name}
                  disabled={locked} onMove={(from, to) => farmShiny.move(rows, from, to)}
                  onTransfer={!groups.length ? undefined : (target, anchor, after) => {
                    hover('')
                    farmShiny.transfer(line, target, anchor, after)
                    fold(current => current.filter(group => group !== target))
                    if (filter.startsWith('group:')) setFilter('group:' + target)
                    requestAnimationFrame(() => {
                      const moved = document.querySelector<HTMLElement>(`.farm-panel [data-sort-id="${CSS.escape(line.id)}"]`)
                      moved?.querySelector<HTMLElement>('[data-sort-grip]')?.focus({ preventScroll: true })
                      moved?.scrollIntoView({ block: 'nearest' })
                    })
                  }}/>}
                {details && expanded && <FarmStations id={stationPanel} route={details} stops={stops} summary={info}
                  locate={point => { focus(); locate(point) }} showDetails={() => open('details')}/>}
              </div>
            </div>
          })}
        </div>
      })}
      {extraTargets.map(name => <div key={name} className="farm-group-target"
        data-sort-group={name} data-sort-label={name || t('farmGroup.other')}>
        <FolderInput size={15}/><span className="line">{name || t('farmGroup.other')}</span>
      </div>)}
      {!visible.length && <Blank icon={Waypoints} title={t(here.length ? 'patrol.none' : 'task.empty')}
        text={!here.length ? t(batch ? 'farmShiny.noLines' : 'task.emptyHelp') : undefined}
        action={here.length ? <button className="link" onClick={clearSearch}>{t('common.reset')}</button>
          : home && <button className="link" disabled={locked} onClick={() => edit('')}>{t('editor.create')}</button>}/>}
    </div>
    <div className="patrol-footer">
      {!batch && route && <div className="farm-preview">
        <div className="line" title={route.name}>{route.name}</div>
        <button className="link" onClick={() => open('details')}>{info}</button>
      </div>}
      {summary?.previewOnly && <small className="warn-ink">{t(summary.previewReason ?? 'route.previewOnly')}</small>}
      {!batch && route && !route.points[0]?.teleport && <small className="warn-ink">{t('convert.startHere')}</small>}
      {over && <small className="danger">{t('farm.batchLimit')}</small>}
      <div className="selection-info">
        {batch && <><span>{t('patrol.checked', { n: order.length })}</span>
          {!!remote.length && <button className="patrol-other" disabled={locked} title={t('patrol.otherMap')}
            onClick={() => check(remote, false)}>{t('patrol.remote', { n: remote.length })}<X size={12}/></button>}
          <button disabled={!order.length || locked} onClick={() => check(order, false)}>{t('patrol.clear')}</button></>}
        {current && !running && <button onClick={() => open('logs')}>{t('farm.lastBatch')}</button>}
        <button className="link" disabled={disabled} onClick={() => { if (enqueue(jobs())) go('workflow') }}>
          <FolderInput size={14}/>{t('farm.queue')}</button>
      </div>
      <div className="farm-summary">
        {t('farm.axisStatus', { mode: t(loop.settings?.smart !== false ? 'farm.smart' : 'farm.manual') })}
        {' · '}{batch && !loop.rounds ? t('farm.infinite') : t('task.roundCount', { n: batch ? loop.rounds : draft.rounds })}
        {batch && loop.multi && ' · ' + t('farm.cooling', { n: loop.cooldownMin })}
      </div>
      <div className="job-buttons h-stack">
        {running ? <button className="button stop fill" onClick={emergencyStop}><Square size={13} fill="currentColor"/>{t('task.stop')}</button>
          : <button className="button primary fill" disabled={disabled || batch && protect && !order.some(id => !held.has(id))}
            onClick={() => run(() => start(jobs()))}><Play size={14} fill="currentColor"/>{t('farm.run')}</button>}
        <button className="button" disabled={locked} onClick={() => open('axis')}><Swords size={14}/>{t('farm.sharedAxis')}</button>
        <button className="button" disabled={locked} onClick={() => open('general')}><Settings2 size={14}/>{t('farm.general')}</button>
      </div>
    </div>
    {(popup === 'axis' || popup === 'general') && <FarmSettings axis={popup === 'axis'} close={close} locked={locked}
      ground={ground} saveGround={value => {
        save(value)
        try { localStorage.setItem(groundKey, JSON.stringify(value)) } catch { notify(t('farm.saveFailed')) }
      }}/>}
    {popup === 'details' && <FarmDetails locate={locate} route={route} close={close}/>}
    {batch && map && groupDraft !== undefined && <FarmGroupDialog previous={groupDraft} rows={here} groups={groups}
      selected={rank} locked={locked} close={() => setGroupDraft(undefined)} save={(name, ids = []) => {
        farmShiny.saveGroup(map, groupDraft, name ? { mapId: map, name, ids } : undefined)
        setGroupDraft(undefined)
        clearSearch()
        fold([])
      }}/>}
    {deleting && <Dialog title={t('editor.delete')} busy={busy} focusBody close={() => askDelete(undefined)} footer={<>
      <button className="button" disabled={busy} onClick={() => askDelete(undefined)}>{t('common.cancel')}</button>
      <button className="button danger" disabled={locked || mapLocked} onClick={deleteLine}>{t('common.delete')}</button>
    </>}>
      <p>{t('editor.deleteHelp', { name: deleting.name })}</p>
    </Dialog>}
    {popup === 'logs' && current && <Dialog title={t('task.events')} close={close}
      footer={<button className="link" onClick={() => go('diagnostics')}>{t('nav.logs')}</button>}>
      <Progress data={current}/>
      <ol className="log-list copy">{current.logs.slice(-30).reverse().map((line, index) =>
        <li key={line.time + index}><div>{t(line.key)}{line.detail && <small>{line.detail}</small>}</div></li>)}</ol>
    </Dialog>}
  </aside>
}
