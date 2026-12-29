import { useEffect, useMemo, useRef, useState } from 'react'
import {
  ChevronRight, CircleHelp, ListOrdered, Play, Square,
  RefreshCw, X,
} from 'lucide-react'
import { desktop, request, useRunningPlugin, useRunningRoute, useSnapshot } from '../bridge'
import type { Atlas, PatrolDuration, Summary } from '../model'
import { Frame, Progress, StateTag } from '../Jobs'
import { elapsed, mapName, t } from '../text'
import { Field, IconButton, Numeric, Switch, report, validNumber } from '../ui'
import { emergencyStop, useWorkspace } from '../workspace'
import { PlanInfo } from './EditorPanel'
import type { Preview } from './usePlan'
import { useRoutePanel, patrolRoundLimits as limits, type RouteControls } from './useRoutePanel'
import { PatrolReport, RemainingPatrol } from './PatrolReport'
import { patrolTotal } from './patrolTime'
import './patrol.css'

const shortId = (id: string) => id.length > 14 ? id.slice(0, 5) + '…' + id.slice(-5) : id
export function LiveProgress() {
  const data = useSnapshot()
  const { go } = useWorkspace()
  if (!data) return null
  const review = data.state === 'paused' && data.status !== 'task.paused'
  const manual = data.status.startsWith('nav.returnManual')
  return <div className="patrol-live">
    <div className="caption"><StateTag snapshot={data} />
      <span className="line fill">{!manual && !review && data.status !== 'task.' + data.state && t(data.status)}</span>
      <button className="link" onClick={() => go('diagnostics')}>{t('nav.logs')}<ChevronRight size={14}/></button>
    </div>
    {review && !manual && <div role="status">{t(data.status)}</div>}
    <Progress data={data} view={data.plugin === 'patrol' || data.plugin === 'daily-chests' ? 'patrol' : 'full'} />
    <RemainingPatrol data={data} />
    <details><summary>{t('task.currentFrame')}</summary><Frame snapshot={data} /></details>
  </div>
}
type Hover = (value: string | ((previous: string) => string)) => void
function Card({ row, controls, showing, live, hover }: {
  hover: Hover; row: Summary; controls: RouteControls; showing: boolean; live: boolean
}) {
  const { patrol, today, page, focusRoute } = useWorkspace()
  const { checked, toggle } = patrol
  const { name, index, grip, actions } = controls
  const order = checked.findIndex(r => r.id === row.id)
  const selected = order >= 0
  const state = today.results.get(row.id) || 'pending'
  const title = name && row.name.endsWith(' · ' + name) ? row.name.slice(0, -name.length - 3) : row.name
  const button = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    if (!showing || page !== 'map') return
    const card = button.current?.closest('.route-card')
    const list = card?.closest('.route-list')
    if (!card || !list) return
    let viewport = ''
    const ensureVisible = () => {
      const row = card.getBoundingClientRect(), box = list.getBoundingClientRect()
      // 勾选整组可能增减底部提示。用户已经滚到别处时，面板变高不应拉回当前预览。
      if (!box.height) return
      const windowSize = window.innerWidth + 'x' + window.innerHeight
      const intersects = row.top < box.bottom && row.bottom > box.top
      if ((viewport !== windowSize || intersects) && (row.top < box.top || row.bottom > box.bottom))
        card.scrollIntoView({ block: 'center' })
      viewport = windowSize
    }
    const size = new ResizeObserver(ensureVisible)
    size.observe(list)
    return () => size.disconnect()
  }, [showing, page])
  useEffect(() => () => hover(id => id === row.id ? '' : id), [hover, row.id])
  return <div data-sort-row={index}
    className={'route-card' + (selected ? ' checked' : '') + (showing ? ' current' : '')}>
    <div className="route-check">
      <input type="checkbox" aria-label={row.name} checked={selected}
        disabled={live || row.previewOnly} onChange={e => {
          const enabled = e.currentTarget.checked
          toggle([row.id], enabled)
        }} />
      {selected && <i role="img" title={t('patrol.' + state)} aria-label={t('patrol.' + state)} className={'route-state ' + state} />}
    </div>
    <div className="route-brief">
      <div className="route-title">
        <button ref={button} type="button" data-route-id={row.id} title={row.name} className="line fill"
          aria-current={showing ? 'true' : undefined} disabled={live}
          onClick={() => void focusRoute(row).catch(report)}>{title}</button>
        {(row.previewOnly || row.manualStart) && <small className="warn-ink" title={row.previewOnly ? t(row.previewReason ?? 'route.previewOnly') : undefined}>
          {t(row.previewOnly ? 'patrol.preview' : 'patrol.manual')}
        </small>}
        {actions}
      </div>
      <div className="route-description">
        <code className="line" title={row.id}>{shortId(row.id)}</code>
        <span>· {t('patrol.points', { n: row.pointCount })}</span>
        {selected && <b title={t('patrol.orderHelp')}>#{order + 1}</b>}
      </div>
    </div>
    {grip}
  </div>
}

function PatrolTime({ current, pending }: { current?: Summary; pending: Summary[] }) {
  const { home, patrol, today } = useWorkspace()
  const { checked, resume, rounds } = patrol
  const ids = useMemo(() => {
    const selected = new Set(checked.map(row => row.id))
    if (current) selected.add(current.id)
    return [...selected]
  }, [checked, current])
  const [estimates, setEstimates] = useState<Record<string, PatrolDuration>>()
  useEffect(() => {
    setEstimates(undefined)
    if (!desktop || !ids.length || checked.length > 256) return
    let live = true
    const timer = setTimeout(() => {
      void request('patrolEstimates', { ids }).then(result => {
        if (live) setEstimates(result)
      }, error => {
        if (live) report(error)
      })
    }, 120)
    return () => { live = false; clearTimeout(timer) }
  }, [ids, checked.length, home?.settings])
  if (!estimates) return null
  const line = current && estimates[current.id]
  const lines = resume ? pending : checked
  const total = checked.length && (!resume || today.ready) ? patrolTotal(lines, rounds, estimates) : undefined
  if (!line && !total) return null
  return <div className="patrol-time">
    {line && <span title={line.samples ? t('patrol.samples', { n: line.samples }) : t('patrol.roughHelp')}>
      {t(line.samples ? 'patrol.estimatedLine' : 'patrol.roughLine')} {elapsed(line.durationMs)}
    </span>}
    {total && (lines.length ? <strong title={t('patrol.timeHelp', { n: lines.length, rounds, rough: total.rough })}>
      {t(total.rough ? 'patrol.roughTotal' : 'patrol.estimatedTotal')} {elapsed(total.durationMs)}
    </strong> : <strong>{t('patrol.allDone')}</strong>)}
  </div>
}

export function PatrolPanel({ atlas, preview, routeId, hover }: { hover: Hover; atlas?: Atlas; preview: Preview; routeId: string }) {
  const { home, patrol, start, starting, today, selectMap, switchingMap, go, enqueue } = useWorkspace()
  const { checked, toggle, rounds, setRounds, resume, setResume } = patrol
  const liveRoute = useRunningRoute()
  const runningPatrol = useRunningPlugin() === 'patrol'
  const map = atlas?.id
  const panel = useRoutePanel(map, hover, runningPatrol ? liveRoute : '')
  const { here, runnable, locked, active, mapLocked, busy, run } = panel
  const current = here.find(row => row.id === routeId)
  const pending = checked.filter(row => today.results.get(row.id) !== 'success')
  const disabled = !home || active || starting || switchingMap || busy || !checked.length ||
    checked.length > 256 || !validNumber(rounds, limits)
  const remote = checked.filter(row => row.mapId !== map).map(row => row.id)
  const outside = checked.filter(row => row.mapId === map && !runnable.includes(row.id)).map(row => row.id)
  return <aside className="inspector patrol-panel">
    <div className="patrol-top">
      <div className="caption farm-heading"><h2>{t('task.route')}</h2>
        <div className="actions">
          {panel.tools}
        </div>
      </div>
      <div className="segments patrol-maps" aria-label={t('atlas.title')}>
        {(home?.atlases || (atlas ? [atlas] : [])).map(a =>
          <button key={a.id} aria-pressed={a.id === map} disabled={mapLocked || busy || starting || switchingMap}
            onClick={() => run(() => selectMap(a.id))}>
            {mapName(a.id)}<b>{checked.filter(row => row.mapId === a.id).length}</b>
          </button>)}
      </div>
      {!active && <PatrolReport/>}
      {active ? <LiveProgress/> : panel.filters}
      <div className="patrol-selection">
        {panel.selection}
        <span className="fill" />
        <span className="state-info" tabIndex={0} title={t('patrol.legend')} aria-label={t('patrol.legend')}>
          <CircleHelp size={14}/>{t('patrol.today')}
        </span>
        <IconButton icon={RefreshCw} label={t('common.refresh')} onClick={today.refresh} />
      </div>
    </div>
    {panel.renderList((row, controls) => <Card hover={hover} row={row} controls={controls}
      showing={routeId === row.id} live={locked} />)}
    {panel.dialogs}
    <div className="patrol-footer">
      {current && <div className="route-preview">
        <div className="line" title={current.name}>{current.name}</div><PlanInfo preview={preview} units={atlas?.unitsPerMeter} />
      </div>}
      {!active && current?.previewOnly && <small className="warn-ink">{t(current.previewReason ?? 'route.previewOnly')}</small>}
      {!active && (current?.manualStart || checked.some(row => row.manualStart)) &&
        <small className="warn-ink">{t('task.manualStart')}</small>}
      <div className="job-options">
        <Field label={t('task.rounds')}><Numeric value={rounds} {...limits} onChange={setRounds}/></Field>
        <Switch label={t('task.resume')} checked={resume} disabled={!checked.length} onChange={setResume} />
      </div>
      {resume && <small>{t('patrol.resumeHint')}</small>}
      {!active && <PatrolTime current={current?.previewOnly ? undefined : current} pending={pending} />}
      <div className="selection-info">
        <span title={t('patrol.orderHelp')}>{t('patrol.checked', { n: checked.length })}</span>
        {!!remote.length && <button type="button" className="patrol-other" disabled={locked} title={t('patrol.otherMap')}
          onClick={() => toggle(remote, false)}>{t('patrol.remote', { n: remote.length })}<X size={12}/></button>}
        {!!outside.length && <button type="button" className="patrol-other" disabled={locked} title={t('patrol.deselectOther')}
          onClick={() => toggle(outside, false)}>{t('patrol.other', { n: outside.length })}<X size={12}/></button>}
        <button type="button" disabled={!patrol.canClear || locked} onClick={() => { hover(''); patrol.clear() }}>{t('patrol.clear')}</button>
        <button className="link" onClick={() => go('workflow')}><ListOrdered size={14}/>{t('nav.workflow')}</button>
      </div>
      <div className="job-buttons h-stack">
        {runningPatrol
          ? <button className="button stop fill" onClick={emergencyStop}><Square size={13} fill="currentColor"/>{t('task.stop')}</button>
          : <button className="button primary fill" disabled={disabled || (resume && today.ready && !pending.length)} onClick={() => run(() => start(patrol.jobs()))}>
            <Play size={14} fill="currentColor" />{t('patrol.start')}
          </button>}
        <button className="button" title={t('patrol.retryInfo')} disabled={disabled || !today.ready || !pending.length}
          onClick={() => run(() => start(patrol.jobs(pending)))}>{t('common.retry')} {pending.length}</button>
        <button className="button" disabled={!checked.length || starting || !validNumber(rounds, limits)}
          onClick={() => { if (enqueue(patrol.jobs())) go('workflow') }}>{t('wf.append')}</button>
      </div>
    </div>
  </aside>
}
