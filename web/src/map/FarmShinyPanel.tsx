import type { Route, Point } from '../model'
import { hasCircuit, ordinaryCircuitTiming, searchLabel } from '../routes'
import { t } from '../text'
import { Dialog } from '../ui'
import './farmShinyPanel.css'

export function FarmDetails({ route, close, locate }: { locate: (point: Point) => void; route?: Route; close: () => void }) {
  const bases = route?.points.flatMap((p,i)=>p.station ? [{...p.station,i}] : []) ?? []
  return <Dialog title={t('farm.details')} close={close}
    footer={<button className="button" onClick={close}>{t('common.close')}</button>}>
      {route && <section className="base-list">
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
