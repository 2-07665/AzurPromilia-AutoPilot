import { useLayoutEffect, useState } from 'react'
import { ChevronRight, MapPin } from 'lucide-react'
import type { Route, Point, Waypoint } from '../model'
import { hasCircuit, ordinaryCircuitTiming, searchLabel } from '../routes'
import { t } from '../text'
import { Dialog } from '../ui'
import './farmShinyPanel.css'

export function FarmStations({ id, route, stops, summary, locate, showDetails }: {
  id: string; route: Route; stops: Waypoint[]; summary: string; locate: (point: Point) => void; showDetails: () => void
}) {
  const [current, select] = useState<number>()
  useLayoutEffect(() => {
    const card = document.getElementById(id)?.closest<HTMLElement>('.route-card')
    const list = card?.closest<HTMLElement>('.route-list')
    if (!card || !list) return
    const reveal = () => card.scrollIntoView({ block: card.offsetHeight > list.clientHeight ? 'start' : 'nearest' })
    const observer = new ResizeObserver(reveal)
    observer.observe(card)
    observer.observe(list)
    return () => observer.disconnect()
  }, [id])
  const points = new Set(stops)
  return <section className="farm-stations" id={id} aria-label={t('farm.stationList', { name: route.name })}>
    <div className="farm-stations-summary">
      <span>{summary}</span>
      {stops.some(p => p.station) && <button type="button" className="link" onClick={showDetails}>
        {t('farm.stationParams')}<ChevronRight size={12}/>
      </button>}
    </div>
    <div className="farm-station-grid">
      {route.points.map((point, i) => {
        if (!points.has(point)) return null
        const label = point.station ? t('farm.mode.' + (point.station.mode ?? 'auto')) : t('kind.stop')
        const hint = t('farm.stationLocate', { n: i + 1, kind: label, x: point.x.toFixed(1), y: point.y.toFixed(1) })
        return <button type="button" key={i} title={hint} aria-label={hint} aria-current={current === i || undefined}
          onClick={() => { select(i); locate(point) }}>
          <b>#{i + 1}</b><span className="line">{label}</span><MapPin size={13}/>
        </button>
      })}
    </div>
  </section>
}

export function FarmDetails({ route, close, locate }: { locate: (point: Point) => void; route?: Route; close: () => void }) {
  const bases = route?.points.flatMap((p,i)=>p.station ? [{...p.station,i}] : []) ?? []
  return <Dialog title={t('farm.details')} close={close}
    footer={<button className="button" onClick={close}>{t('common.close')}</button>}>
      {route && <section className="base-list">
        <strong>{route.name}</strong>
        <b>{t('farm.summary',{ n:route.points.length, count:bases.length })}</b>
        {bases.map(b => {
          const timing = ordinaryCircuitTiming(route, b)
          const soft = b.inner?.length ? t('farm.poly') : b.soft
          const seconds = b.seconds || (route.farmVersion === 1 ? 45 : 0)
          return <p key={b.i}>
          <button className="link" onClick={() => { close(); locate(route.points[b.i]) }}>#{b.i+1}</button> · {t('farm.mode.'+(b.mode ?? 'auto'))}
          {hasCircuit(b) ? ' · ' + t('farm.circuit', { n: b.laps ?? 1 }) : b.mode !== 'boss' && ' · ' + t(searchLabel(b))}
          {' · '}{timing === 'visit' ? t('farm.visitInfo', { sec: Math.max(45, seconds), soft })
            : timing === 'patrol' ? t('farm.circuitInfo', { soft })
            : b.combat === 's' ? t('farm.searchInfo', { soft })
            : t('farm.baseInfo', { sec: seconds, soft })}
          {b.mode !== 'normal' && <small className="camp-stats">{t('farm.campInfo',{
            n:b.bossCampKills ?? 5, sec:b.bossRespawnS ?? 60, limit:b.bossDailyLimit === 0?t('farm.noLimit'):b.bossDailyLimit ?? 5
          })}</small>}
        </p>})}
        {!bases.length && <p>{t('farm.none')}</p>}
      </section>}
  </Dialog>
}
