import { useEffect, useRef, useState, type ButtonHTMLAttributes, type ReactNode } from 'react'
import { ArrowLeft, CheckCheck, ChevronLeft, ChevronRight, Clock3, Egg, MapPin, Plus, RefreshCw, Sparkles } from 'lucide-react'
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
type Route = ExplorationReport['routes'][number]
type DateRange = Pick<ArchiveFilter, 'from' | 'to'> & { period: number; kind?: string }
const routeChartMetrics = {
  final: 'archive.final', first: 'archive.first', median: 'archive.chartMedian', p90: 'archive.chartP90',
  efficiency: 'archive.chartEfficiency',
}
type RouteMetric = keyof typeof routeChartMetrics
const findKinds = [
  { key: 'specials', label: 'discovery.special', filter: 'discovery.special' },
  { key: 'eggs', label: 'discovery.egg', filter: 'discovery.egg' },
  { key: 'manual', label: 'archive.manual', filter: 'discovery.manual' },
] as const
const findViews = ['stacked', 'calendar', 'bubbles'] as const
type FindView = typeof findViews[number]
type FindChartView = { view: FindView; month?: string }
type RouteChartView = { view: FindView | 'ranking'; month?: string; calendarRoute?: string }
type FindKind = typeof findKinds[number]
type FindDay = ExplorationReport['findDays'][number] & { total: number }
type FindMark = (row: FindDay, kind?: FindKind) => ButtonHTMLAttributes<HTMLButtonElement>
type ChartDay = { day: string; total: number }
type ChartColumn = {
  key: string; total: number; parts: { key: string; count: number }[]; caption: ReactNode
  mark?: ButtonHTMLAttributes<HTMLButtonElement>; label?: string
}
const chartViews = findViews.map(key => ({ key, title: t('archive.findChart.' + key) }))
const routeOutcomes = [
  { key: 'done', label: 'archive.routeDone' }, { key: 'partial', label: 'archive.routePartial' },
  { key: 'failed', label: 'archive.routeFailed' }, { key: 'other', label: 'archive.routeOther' },
] as const
function dates(days: number) {
  const start = scanStart() + 8 * 3600000
  return { from: days ? new Date(start - (days - 1) * 86400000).toISOString().slice(0, 10) : null, to: null }
}
function duration(ms: number | null | undefined) {
  if (ms == null) return t('common.empty')
  if (ms < 3600000) return elapsed(ms)
  return t('archive.hours', { h: Math.floor(ms / 3600000), m: Math.floor(ms / 60000) % 60 })
}
function percent(value: number) {
  return Math.round(value * 10) / 10 + '%'
}
function rate(n: number, total: number) {
  return total ? percent(n * 100 / total) + ' · ' + n + '/' + total : t('common.empty')
}
function chartStep(peak: number) {
  const target = Math.max(peak / 4, 1)
  const order = 10 ** Math.floor(Math.log10(target))
  return ([1, 2, 5].find(step => step * order >= target) ?? 10) * order
}
function timeChartStep(peakMs: number) {
  const target = peakMs / 4000
  const seconds = [1, 2, 5, 10, 15, 30, 60, 120, 180, 300, 600, 900, 1800, 3600].find(step => step >= target)
  return (seconds ?? Math.ceil(target / 3600) * 3600) * 1000
}
function timeTick(ms: number) {
  if (ms && ms % 3600000 === 0) return t('archive.chartHours', { n: ms / 3600000 })
  if (ms && ms % 60000 === 0) return t('archive.chartMinutes', { n: ms / 60000 })
  return ms ? duration(ms) : t('unit.sec', { n: 0 })
}
function routeKey(route: Route) {
  return JSON.stringify([route.map, route.plugin, route.route, route.version, route.legacy, route.route ? '' : route.label])
}
function routeName(route: Route) {
  return route.label || route.route || t('task.' + route.plugin)
}
function routeContext(route: Route) {
  const version = route.version.split(':').at(-1)?.slice(0, 7) || t('archive.unknownVersion')
  return [mapName(route.map), t('task.' + route.plugin), version, ...(route.legacy ? [t('archive.legacy')] : [])].join(' · ')
}
function RouteLabel({ route }: { route: Route }) {
  return <><strong>{routeName(route)}</strong><small>{routeContext(route)}</small></>
}
function RouteChart({ routes, choice, select }: {
  routes: Route[]; choice: RouteMetric; select: (choice: RouteMetric) => void
}) {
  const plot = useRef<HTMLUListElement>(null)
  const percentage = choice === 'first' || choice === 'final'
  const timing = choice === 'median' || choice === 'p90'
  const rows = routes.flatMap(route => {
    if (percentage) {
      if (!route.settled || (choice === 'first' && route.legacy)) return []
      const done = choice === 'first' ? route.firstDone : route.done
      const value = done * 100 / route.settled
      return [{ route, value, label: percent(value), detail: done + ' / ' + route.settled }]
    }
    const value = timing ? route[choice] : route.scansPerHour
    return value == null ? [] : [{ route, value, label: timing ? duration(value) : value.toFixed(1),
      detail: timing ? t('archive.timed', { n: route.timed }) : t('archive.scanCount', { n: route.scans }) }]
  }).sort((a, b) => timing ? a.value - b.value : b.value - a.value)
  const peak = rows.reduce((max, row) => Math.max(max, row.value), 0)
  const step = percentage ? 25 : timing ? timeChartStep(peak) : chartStep(peak)
  const items = Object.keys(routeChartMetrics) as RouteMetric[]
  return <>
    <header className="archive-visual-head">
      <Segments label={t('archive.chartMetric')} items={items.map(key => ({ key, title: t(routeChartMetrics[key]) }))}
        value={choice} onChange={metric => {
          if (metric === choice) return
          plot.current?.scrollTo({ top: 0 })
          select(metric)
        }}/>
      {rows.length > 0 && <small>{t('archive.chartRouteCount', { n: rows.length })}</small>}
    </header>
    {rows.length ? <ul ref={plot} className="archive-route-plot" tabIndex={0} aria-label={t(routeChartMetrics[choice])}>
      <li className="archive-route-axis" aria-hidden="true">
        <div>{[0, 1, 2, 3, 4].map(i => {
          const tick = i * step
          return <span key={i} style={{ left: i * 25 + '%' }}>
            {percentage ? percent(tick) : timing ? timeTick(tick) : tick}
          </span>
        })}</div>
      </li>
      {rows.map(({ route, value, label, detail }) => <li key={routeKey(route)} className="archive-route-chart-row">
        <span className="archive-chart-route"><RouteLabel route={route}/></span>
        <span className="archive-route-track" aria-hidden="true"><i style={{ width: 25 * value / step + '%' }}/></span>
        <span className="archive-route-value"><b>{label}</b><small>{detail}</small></span>
      </li>)}
    </ul> : <small>{t('archive.chartUnavailable')}</small>}
  </>
}
function RouteTable({ routes, today, filter, chart, changeChart, choice, select, selectDay }: {
  routes: Route[]; today: string; filter: ArchiveFilter; chart: RouteChartView
  changeChart: (chart: RouteChartView) => void; choice: RouteMetric; select: (choice: RouteMetric) => void
  selectDay: (day: string) => void
}) {
  return <section className="archive-panel">
    <h2>{t('archive.routes')}</h2>
    <div className="archive-visual archive-route-chart">
      <Segments<RouteChartView['view']> label={t('archive.findChartType')}
        items={[...chartViews, { key: 'ranking', title: t('archive.chartRanking') }]}
        value={chart.view} onChange={view => changeChart({ ...chart, view })}/>
      {routes.length > 0 && (chart.view === 'ranking' ? <RouteChart routes={routes} choice={choice} select={select}/>
        : <RouteVisual routes={routes} today={today} filter={filter} chart={chart}
            changeChart={changeChart} selectDay={selectDay}/>)}
    </div>
    <p>{t('archive.method')}</p>
    <div className="archive-table"><table>
      <thead><tr>{['line', 'attempts', 'efficiency', 'first', 'final', 'median', 'p90', 'exceptions'].map(k =>
        <th key={k}>{t('archive.' + k)}</th>)}</tr></thead>
      <tbody>{routes.map(r => <tr key={routeKey(r)}>
        <td><RouteLabel route={r}/></td>
        <td>{r.attempts}</td>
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

function FindChart({ days, today, filter, chart, changeChart, select }: {
  days: ExplorationReport['findDays']; today: string; filter: ArchiveFilter; chart: FindChartView
  changeChart: (chart: FindChartView) => void; select: (day: string, kind?: string) => void
}) {
  const [hovered, setHovered] = useState<string>()
  const [focused, setFocused] = useState<string>()
  const { view, month } = chart
  const rows = [...days].reverse().map(row => ({ ...row, total: row.specials + row.eggs + row.manual }))
  const selectedDay = filter.from === filter.to ? filter.from : null
  const preview = rows.find(row => row.day === (hovered ?? focused ?? selectedDay))
  const lastDay = rows.at(-1)?.day ?? today
  const start = filter.from ?? rows[0]?.day ?? today
  const end = filter.to ?? (lastDay > today ? lastDay : today)
  function mark(row: FindDay, kind?: FindKind) {
    const selected = row.day === selectedDay && (!kind || kind.filter === filter.kind)
    const label = kind ? t('archive.showFindKindDay', { day: row.day, kind: t(kind.label), n: row[kind.key] })
      : t('archive.showFindDay', row)
    return {
      type: 'button' as const, disabled: selected, 'aria-current': selected ? 'date' as const : undefined,
      'data-preview': preview?.day === row.day, 'aria-label': label, title: label,
      onClick: () => select(row.day, kind?.filter), onPointerEnter: () => setHovered(row.day),
      onPointerLeave: () => setHovered(undefined),
      onFocus: () => { setHovered(undefined); setFocused(row.day) }, onBlur: () => setFocused(undefined),
    }
  }
  return <div className="archive-visual archive-find-chart">
    <header className="archive-visual-head">
      <div><h3>{t('archive.dailyFinds')}</h3>
        {rows.length > 0 && <small>{selectedDay ? t('archive.findChartSelected', { day: selectedDay })
          : t(view === 'bubbles' ? 'archive.findBubblesHint' : 'archive.dailyFindsHint')}</small>}
      </div>
      <Segments label={t('archive.findChartType')} items={chartViews}
        value={view} onChange={choice => { setHovered(undefined); setFocused(undefined); changeChart({ ...chart, view: choice }) }}/>
    </header>
    {rows.length ? <>
      <div className="archive-find-legend">
        <small>{preview ? preview.day : t('archive.findChartRange')}</small>
        {findKinds.map(({ key, label }) => {
          const count = preview?.[key] ?? rows.reduce((total, row) => total + row[key], 0)
          return <span key={key} className={'archive-' + key} data-empty={count === 0}>
            <i aria-hidden="true"/>{t(label)}<b>{count}</b>
          </span>
        })}
      </div>
      <div className="archive-find-view">
        {view === 'stacked' ? <FindStack rows={rows} mark={mark}/> : view === 'calendar'
          ? <ArchiveCalendar rows={rows} start={start} end={end} mark={mark} scale="archive.findHeatScale"
              chosenMonth={month} setMonth={choice => changeChart({ ...chart, month: choice })}/>
          : <FindBubbles rows={rows} mark={mark}/>}
      </div>
    </> : <small>{t('archive.findChartEmpty')}</small>}
  </div>
}

function FindDate({ day, showYear }: { day: string; showYear: boolean }) {
  return <time dateTime={day}>{day.slice(5).replace('-', '/')}{showYear && <small>{day.slice(0, 4)}</small>}</time>
}

function FindStack({ rows, mark }: { rows: FindDay[]; mark: FindMark }) {
  const showYear = rows[0].day.slice(0, 4) !== rows.at(-1)?.day.slice(0, 4)
  return <ArchiveStack columns={rows.map(row => ({ key: row.day, total: row.total,
    parts: findKinds.map(({ key }) => ({ key, count: row[key] })), mark: mark(row),
    caption: <FindDate day={row.day} showYear={showYear}/>,
  }))}/>
}

function ArchiveStack({ columns }: { columns: ChartColumn[] }) {
  const step = chartStep(columns.reduce((peak, column) => Math.max(peak, column.total), 0))
  return <div className="archive-find-plot">
    <div className="archive-find-axis" aria-hidden="true">
      {[4, 3, 2, 1, 0].map(i => <span key={i}>{i * step}</span>)}
    </div>
    <div className="archive-find-scroll">
      <div className="archive-find-columns" style={{ minWidth: 'calc(' + columns.length + ' * var(--day-width))' }}
        role="group" aria-label={t('archive.findChart.stacked')}>
        {columns.map(({ key, total, parts, caption, mark, label }) => {
          const contents = <>
            <span className="archive-find-slot" aria-hidden="true">
              <span className="archive-find-column" style={{ height: 25 * total / step + '%' }}>
                <b>{total}</b>
                <span className="archive-find-stack">
                  {parts.filter(part => part.count > 0).map(part =>
                    <i key={part.key} className={'archive-' + part.key} style={{ flexGrow: part.count }}/>)}</span>
              </span>
            </span>{caption}</>
          return mark ? <button key={key} className="archive-stack-entry" {...mark}>{contents}</button>
            : <div key={key} className="archive-stack-entry" role="img" aria-label={label} title={label}>{contents}</div>
        })}
      </div>
    </div>
  </div>
}

function chartMonth(start: string, end: string, latest: string, chosenMonth?: string) {
  const first = start.slice(0, 7), last = end.slice(0, 7)
  const month = chosenMonth && chosenMonth >= first && chosenMonth <= last ? chosenMonth : latest.slice(0, 7)
  return { first, last, month }
}

function MonthControls({ range: { first, last, month }, setMonth }: {
  range: ReturnType<typeof chartMonth>; setMonth: (month: string) => void
}) {
  const [year, number] = month.split('-').map(Number)
  function moveMonth(offset: number) {
    setMonth(new Date(Date.UTC(year, number - 1 + offset, 1)).toISOString().slice(0, 7))
  }
  return <div className="archive-calendar-month">
    <IconButton icon={ChevronLeft} label={t('archive.findPreviousMonth')} disabled={month <= first} onClick={() => moveMonth(-1)}/>
    <strong aria-live="polite">{t('archive.findMonth', { year, month: number })}</strong>
    <IconButton icon={ChevronRight} label={t('archive.findNextMonth')} disabled={month >= last} onClick={() => moveMonth(1)}/>
  </div>
}

function ArchiveCalendar<Row extends ChartDay>({ rows, start, end, chosenMonth, setMonth, mark, scale }: {
  rows: Row[]; start: string; end: string; chosenMonth?: string; setMonth: (month: string) => void
  mark: (row: Row) => ButtonHTMLAttributes<HTMLButtonElement>; scale: string
}) {
  const range = chartMonth(start, end, rows.at(-1)!.day, chosenMonth)
  const { month } = range
  const [year, number] = month.split('-').map(Number)
  const firstDay = new Date(Date.UTC(year, number - 1, 1))
  const before = (firstDay.getUTCDay() + 6) % 7
  const days = new Date(Date.UTC(year, number, 0)).getUTCDate()
  const peak = rows.reduce((max, row) => Math.max(max, row.total), 0)
  const byDay = new Map(rows.map(row => [row.day, row]))
  return <div className="archive-calendar">
    <div className="archive-calendar-head">
      <MonthControls range={range} setMonth={setMonth}/>
      <div className="archive-calendar-scale" role="img" aria-label={t(scale, { n: peak })}>
        <small>0</small>{[0, 1, 2, 3, 4].map(level => <i key={level} data-heat={level} aria-hidden="true"/>)}<small>{peak}</small>
      </div>
    </div>
    <div className="archive-calendar-grid" role="group" aria-label={t('archive.findChart.calendar')}>
      {['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'].map(day => <small key={day}>{t('archive.weekday.' + day)}</small>)}
      {Array.from({ length: before }, (_, index) => <span key={'blank-' + index} aria-hidden="true"/>)}
      {Array.from({ length: days }, (_, index) => {
        const date = index + 1
        const day = month + '-' + String(date).padStart(2, '0')
        const row = byDay.get(day)
        return row ? <button key={day} className="archive-calendar-day" data-heat={Math.ceil(4 * row.total / peak)} {...mark(row)}>
          <time dateTime={day}>{date}</time><b aria-hidden="true">{row.total}</b>
        </button> : <time key={day} className="archive-calendar-day" dateTime={day}
          data-heat={day >= start && day <= end ? 0 : undefined}>{date}</time>
      })}
    </div>
  </div>
}

function FindBubbles({ rows, mark }: { rows: FindDay[]; mark: FindMark }) {
  const peak = rows.reduce((max, row) => Math.max(max, row.specials, row.eggs, row.manual), 0)
  const showYear = rows[0].day.slice(0, 4) !== rows.at(-1)?.day.slice(0, 4)
  return <div className="archive-bubbles" role="group" aria-label={t('archive.findChart.bubbles')}>
    <div className="archive-bubble-labels" aria-hidden="true">
      {findKinds.map(kind => <span key={kind.key} className={'archive-' + kind.key}><i/>{t(kind.label)}</span>)}
    </div>
    <div className="archive-bubble-scroll">
      <div className="archive-bubble-columns" style={{ minWidth: 'calc(' + rows.length + ' * var(--day-width))' }}>
        {rows.map(row => <div className="archive-bubble-column" key={row.day}>
          {findKinds.map(kind => {
            const count = row[kind.key]
            return count ? <button key={kind.key} className={'archive-' + kind.key} {...mark(row, kind)}>
              <Bubble count={count} peak={peak}/>
            </button> : <span key={kind.key} aria-hidden="true"/>
          })}
          <FindDate day={row.day} showYear={showYear}/>
        </div>)}
      </div>
    </div>
  </div>
}

function Bubble({ count, peak }: { count: number; peak: number }) {
  const diameter = Math.max(8, 38 * Math.sqrt(count / peak))
  return <i className="archive-bubble" style={{ width: diameter, height: diameter }} aria-hidden="true"/>
}

function RouteStack({ routes }: { routes: Route[] }) {
  const columns = routes.map(route => {
    const total = route.days.reduce((sum, day) => sum + day.runs, 0)
    const counts = { done: route.done, partial: route.partial, failed: route.failed, other: total - route.settled }
    return { key: routeKey(route), total, counts,
      caption: <span className="archive-route-caption"><RouteLabel route={route}/></span>,
      parts: routeOutcomes.map(({ key }) => ({ key, count: counts[key] })),
      label: t('archive.routeResultCount', { route: routeName(route) + ' · ' + routeContext(route), ...counts }) }
  }).sort((a, b) => b.total - a.total)
  return <div className="archive-route-stack">
    <div className="archive-find-legend">
      {routeOutcomes.map(({ key, label }) => <span key={key} className={'archive-' + key}>
        <i aria-hidden="true"/>{t(label)}<b>{columns.reduce((sum, column) => sum + column.counts[key], 0)}</b>
      </span>)}
    </div>
    <ArchiveStack columns={columns}/>
  </div>
}

function RouteBubbles({ routes, month, mark }: {
  routes: Route[]; month: string; mark: (row: ChartDay, route?: Route) => ButtonHTMLAttributes<HTMLButtonElement>
}) {
  const days = new Set<string>()
  let peak = 0
  const rows = routes.flatMap(route => {
    const counts = new Map<string, number>()
    for (const { day, runs } of route.days) {
      if (!day.startsWith(month)) continue
      counts.set(day, runs)
      days.add(day)
      peak = Math.max(peak, runs)
    }
    return counts.size ? [{ route, counts }] : []
  })
  if (!rows.length) return <small>{t('archive.routeMonthEmpty')}</small>
  const columns = [...days].sort()
  return <div className="archive-route-bubbles" tabIndex={0} aria-label={t('archive.findChart.bubbles')}>
    <table>
      <thead><tr><th scope="col">{t('archive.line')}</th>{columns.map(day => <th key={day} scope="col">
        <FindDate day={day} showYear={false}/>
      </th>)}</tr></thead>
      <tbody>{rows.map(({ route, counts }) => <tr key={routeKey(route)}>
        <th scope="row"><RouteLabel route={route}/></th>
        {columns.map(day => {
          const total = counts.get(day)
          return <td key={day}>{total && <button {...mark({ day, total }, route)}>
            <Bubble count={total} peak={peak}/>
          </button>}</td>
        })}
      </tr>)}</tbody>
    </table>
  </div>
}

function RouteVisual({ routes, today, filter, chart, changeChart, selectDay }: {
  routes: Route[]; today: string; filter: ArchiveFilter; chart: RouteChartView
  changeChart: (chart: RouteChartView) => void; selectDay: (day: string) => void
}) {
  if (chart.view === 'stacked') return <>
    <small>{t('archive.routeStackHint')} {t('archive.routeChartUnit')}</small>
    <RouteStack routes={routes}/>
  </>
  const calendar = chart.view === 'calendar'
  const selected = calendar ? routes.find(route => routeKey(route) === chart.calendarRoute) : undefined
  const counts = new Map<string, number>()
  for (const route of selected ? [selected] : routes) {
    for (const { day, runs } of route.days) counts.set(day, (counts.get(day) ?? 0) + runs)
  }
  const days = [...counts.keys()].sort()
  const rows = days.map(day => ({ day, total: counts.get(day)! }))
  const latest = days.at(-1) ?? today
  const start = filter.from ?? days[0] ?? today
  const end = filter.to ?? (latest > today ? latest : today)
  const range = chartMonth(start, end, latest, chart.month)
  function setMonth(month: string) { changeChart({ ...chart, month }) }
  function mark({ day, total }: ChartDay, route?: Route): ButtonHTMLAttributes<HTMLButtonElement> {
    const current = filter.from === day && filter.to === day
    const count = t('archive.routeDayCount', { day, n: total })
    const label = route ? routeName(route) + ' · ' + count : count
    return { type: 'button', disabled: current, 'aria-current': current ? 'date' : undefined,
      title: label, 'aria-label': label, onClick: () => selectDay(day) }
  }
  return <>
    <div className="archive-visual-head archive-route-days-head">
      <small>{t(calendar ? 'archive.routeCalendarHint' : 'archive.routeBubblesHint')} {t('archive.routeChartUnit')}</small>
      {calendar && <select aria-label={t('archive.routeChartScope')} value={selected ? routeKey(selected) : ''}
        onChange={e => changeChart({ ...chart, calendarRoute: e.target.value, month: undefined })}>
        <option value="">{t('archive.routeChartAll')}</option>
        {routes.map(route => <option key={routeKey(route)} value={routeKey(route)}>
          {routeName(route)} · {routeContext(route)}
        </option>)}
      </select>}
    </div>
    {calendar ? <ArchiveCalendar rows={rows} start={start} end={end} chosenMonth={chart.month}
      setMonth={setMonth} mark={mark} scale="archive.routeHeatScale"/> : <>
      <MonthControls range={range} setMonth={setMonth}/>
      <RouteBubbles routes={routes} month={range.month} mark={mark}/>
    </>}
  </>
}

function ScanPanel({ scans }: { scans: ExplorationReport['scans'] }) {
  if (!scans.since) return <small>{t('archive.noScans')}</small>
  return <section className="archive-panel">
    <div className="archive-controls"><h2>{t('archive.measured')}</h2>
      <small>{t('archive.scope', { day: scans.since })}</small>
      {scans.skipped > 0 && <small>{t('archive.scanSkipped', { n: scans.skipped })}</small>}
    </div>
    <div className="archive-scans">
      <span>{t('archive.movement')}<b>{scans.activeMs > 0 ? duration(scans.activeMs) : t('archive.unmeasured')}</b></span>
      <span>{t('archive.flight')}<b>{scans.activeMs > 0 ? metric(scans.flightMeters) : t('archive.unmeasured')}</b></span>
      <span>{t('archive.hits')}<b>{rate(scans.hits, scans.specialSites)}</b></span>
      <span>{t('archive.eggSites')}<b>{scans.frames ? t('archive.scanTimes', { n: scans.eggSites }) : t('common.empty')}</b></span>
    </div>
    <small>{t('archive.scansHint')}</small>
    {scans.unmatched > 0 && <small>{t('archive.scanUnmatched', { n: scans.unmatched })}</small>}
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
  const [previousRange, setPreviousRange] = useState<DateRange>()
  const [tab, setTab] = useState<Tab>('overview')
  const [routeMetric, setRouteMetric] = useState<RouteMetric>('final')
  const [routeChart, setRouteChart] = useState<RouteChartView>({ view: 'stacked' })
  const [findChart, setFindChart] = useState<FindChartView>({ view: 'stacked' })
  const [data, setData] = useState<ExplorationReport>()
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(true)
  const [newName, setNewName] = useState<string>()
  const [assign, setAssign] = useState<Find>()
  function update(patch: Partial<ArchiveFilter>) {
    setFilter(current => ({ ...current, page: 1, farmPage: 1,
      farmGroup: 'map' in patch || 'plugin' in patch || 'unassigned' in patch ? '' : current.farmGroup, ...patch }))
  }
  function updateFindKind(patch: Partial<ArchiveFilter> & Pick<ArchiveFilter, 'kind'>) {
    setPreviousRange(current => current?.kind === undefined ? current : {
      period: current.period, from: current.from, to: current.to,
    })
    update(patch)
  }
  function details(patch: Partial<ArchiveFilter>) {
    if (patch.from) {
      setPreviousRange(undefined)
      setPeriod(-1)
    }
    updateFindKind({ state: '', kind: '', ...patch })
    setTab('details')
  }
  function changeRange({ period: nextPeriod, ...range }: DateRange, previous?: DateRange) {
    setPreviousRange(previous)
    setPeriod(nextPeriod)
    update(range)
  }
  function openChartDay(day: string, kind = filter.kind) {
    const previous = previousRange ?? { period, from: filter.from, to: filter.to }
    changeRange({ period: -1, from: day, to: day, kind },
      kind === filter.kind ? previous : { kind: filter.kind, ...previous })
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
      updateFindKind({ unassigned: false, state: '', kind: '' })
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
        updateFindKind({ unassigned: !filter.unassigned, state: '', kind: '', plugin: '', map: '' }) }}>
        {t(filter.unassigned ? 'archive.return' : 'archive.loose')}</button>
      <span className="fill"/>
      {data && <small>{t('archive.updated', { time: time(data.updated) })}</small>}
      <IconButton icon={RefreshCw} label={t('common.refresh')} disabled={loading} onClick={refresh}/>
    </div>
    <div className="archive-controls">
      <select aria-label={t('archive.period')} value={period} onChange={e => {
        const value = Number(e.target.value)
        if (value >= 0) changeRange({ period: value, ...dates(value) })
        else setPeriod(value)
      }}>
        {[1, 7, 30, 0, -1].map(n => <option key={n} value={n}>{t('archive.period' + n)}</option>)}
      </select>
      {period < 0 && <>
        <input type="date" aria-label={t('archive.from')} value={filter.from ?? ''} min="1970-01-01"
          onChange={e => changeRange({ period, from: e.target.value || null, to: filter.to })}/>
        <input type="date" aria-label={t('archive.to')} value={filter.to ?? ''} min={filter.from ?? '1970-01-01'}
          onChange={e => changeRange({ period, from: filter.from, to: e.target.value || null })}/>
      </>}
      {previousRange && <button type="button" className="button compact archive-range-back"
        onClick={() => changeRange(previousRange)}>
        <ArrowLeft size={14}/>{previousRange.period < 0 ? t('archive.restoreRange')
          : t('archive.restorePeriod', { range: t('archive.period' + previousRange.period) })}
      </button>}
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
      {tab === 'routes' && <RouteTable routes={data.routes} today={data.today} filter={filter}
        chart={routeChart} changeChart={setRouteChart} choice={routeMetric} select={setRouteMetric} selectDay={openChartDay}/>}
      {tab === 'farm' && <FarmArchive data={data.farm} filter={filter} update={update} duration={duration}/>}
      {filter.unassigned && data.farm.earlierClears > 0 && <small>{t('farmLog.earlier', { n: data.farm.earlierClears })}</small>}
      {tab === 'details' && <section className="archive-panel">
        <div className="archive-controls">
          <h2>{t(filter.unassigned ? 'archive.loose' : 'archive.details')} · {data.finds.total}</h2>
          <span className="fill"/>
          <select value={filter.kind} aria-label={t('archive.kinds')} onChange={e => updateFindKind({ kind: e.target.value })}>
            <option value="">{t('archive.kinds')}</option>
            {['special', 'egg', 'manual'].map(k => <option key={k} value={'discovery.' + k}>{t(k === 'manual' ? 'archive.manual' : 'discovery.' + k)}</option>)}
          </select>
          <select value={filter.state} aria-label={t('archive.states')} onChange={e => update({ state: e.target.value })}>
            <option value="">{t('archive.states')}</option>
            {['pending', 'caught', 'missed', 'manual'].map(k => <option value={k} key={k}>{t('archive.' + k)}</option>)}
          </select>
        </div>
        <FindChart days={data.findDays} today={data.today} filter={filter} chart={findChart}
          changeChart={setFindChart} select={openChartDay}/>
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
