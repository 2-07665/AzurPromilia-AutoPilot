import { useState } from 'react'
import { Clock3, Crosshair, Crown, Sparkles, Swords } from 'lucide-react'
import type { ArchiveFilter, FarmGroup, FarmReport } from './model'
import { mapName, pointLabel, t, time } from './text'
import { useWorkspace } from './workspace'

function rate(n?: number) {
  return n == null ? t('archive.unmeasured') : n.toFixed(1)
}
function label(row: FarmGroup) {
  const location = row.position ? pointLabel(row.position) + ' · ' + t('farmLog.layer', { n: row.layer }) : ''
  return [mapName(row.map), row.name, location, row.version?.slice(0, 7)].filter(Boolean).join(' · ')
}

export function FarmArchive({ data, filter, update, duration }: {
  data: FarmReport; filter: ArchiveFilter; update: (patch: Partial<ArchiveFilter>) => void; duration: (ms: number) => string
}) {
  const { showDiscoveries } = useWorkspace()
  const { lines, stations, timeline, total } = data
  const station = stations.find(row => row.key === filter.farmGroup)
  const [byStation, setByStation] = useState(!!station)
  const groups = byStation ? stations : lines
  const measured = total.activeMs > 0
  const noTime = t('archive.unmeasured')
  if (filter.plugin && !filter.plugin.startsWith('farm')) return <section className="archive-panel">
    <button className="link" onClick={() => update({ plugin: '' })}>{t('farmLog.resetMode')}</button>
  </section>
  return <>
    <section className="archive-panel">
      <div className="archive-controls">
        <h2>{t('archive.farm')}</h2>
        <select className="farm-log-scope" value={filter.farmGroup} aria-label={t('farmLog.range')}
          onChange={e => update({ farmGroup: e.target.value })}>
          <option value="">{t('farmLog.all')}</option>
          {[lines, stations].map((list, i) => list.length > 0 &&
            <optgroup key={i} label={t(i ? 'farmLog.stations' : 'farmLog.lines')}>
              {list.map(row => <option key={row.key} value={row.key}>{label(row)}</option>)}
            </optgroup>)}
        </select>
        {filter.farmGroup && <button className="link" onClick={() => update({ farmGroup: '' })}>{t('farmLog.all')}</button>}
      </div>
      <div className="archive-scans farm-log-head">
        <span><Clock3/>{t(station ? 'farmLog.dwell' : 'farmLog.time')}<b>{measured ? duration(total.activeMs) : noTime}</b></span>
        <span><Crosshair/>{t('farmLog.searches')}<b>{total.searches}</b>
          <small>{t('farmLog.hour', { n: rate(total.searchesPerHour) })}</small></span>
        <span><Sparkles/>{t('farmLog.found')}<b>{total.found}</b>
          <small>{t('farmLog.open', { n: total.dry })}</small></span>
        <span><Swords/>{t('farmLog.clear')}<b>{total.clears}</b>
          <small>{t('farmLog.hour', { n: rate(total.clearsPerHour) })}</small></span>
        <span><Crown/>{t('farmLog.boss')}<b>{total.bossKills}</b>
          <small>{t('farmLog.hour', { n: rate(total.bossPerHour) })}</small></span>
      </div>
      <small>{t('farmLog.method')}</small>
      <small>{t('farmLog.rule', { interrupted: total.interrupted, unobserved: total.unobserved })}</small>
      {(data.legacyRuns > 0 || total.legacyBossKills > 0) && <small>{t('farmLog.old', { runs: data.legacyRuns, n: total.legacyBossKills })}</small>}
      {!timeline.total && <p>{t('farmLog.none')}</p>}
    </section>
    {groups.length > 0 && <section className="archive-panel">
      <div className="archive-controls">
        <h2>{t(byStation ? 'farmLog.stations' : 'farmLog.lines')}</h2>
        {stations.length > 0 && <button className="link" onClick={() => setByStation(!byStation)}>
          {t(byStation ? 'farmLog.lines' : 'farmLog.stations')}</button>}
      </div>
      <div className="archive-table farm-log-table"><table>
        <thead><tr>{['scope', 'time', 'searches', 'found', 'dry', 'boss', 'clear', 'speed'].map(k =>
          <th key={k}>{t('farmLog.' + k)}</th>)}</tr></thead>
        <tbody>{groups.map(row => <tr key={row.key} className={filter.farmGroup === row.key ? 'chosen' : ''}>
          <td><button className="link" onClick={() => update({ farmGroup: row.key })}>{label(row)}</button></td>
          <td>{row.totals.activeMs ? duration(row.totals.activeMs) : t('common.empty')}</td>
          <td>{row.totals.searches}</td><td>{row.totals.found}</td><td>{row.totals.dry}</td>
          <td>{row.totals.bossKills}</td><td>{row.totals.clears}</td><td>{rate(row.totals.clearsPerHour)}</td>
        </tr>)}</tbody>
      </table></div>
    </section>}
    {timeline.total > 0 && <section className="archive-panel">
      <div className="archive-controls"><h2>{t('farmLog.timeline')} · {timeline.total}</h2>
        <small>{t('farmLog.intervals')}</small>
      </div>
      {timeline.items.map((row, i) => {
        const mark = row.discovery
        const result = row.result.startsWith('task.') ? row.result : 'farmLog.result.' + row.result
        return <div className="farm-log-entry" key={i}>
          <span>{time(row.time, true)}<small>{mapName(row.map)}</small></span>
          <span>{row.line || t('farmLog.legacy')}
            <small>{[row.site, row.position && pointLabel(row.position), row.mode && t('farmLog.mode.' + row.mode)].filter(Boolean).join(' · ')}</small>
          </span>
          <span>{t(result)}
            {row.interval != null && <small>{t('farmLog.interval', { n: row.interval })}</small>}
            {row.cooldownMs > 0 && <small>{t('farmLog.cooldown', { time: duration(row.cooldownMs) })}</small>}
          </span>
          <span>{mark && <button className="link" onClick={() => showDiscoveries(mark.mapId, mark, true)}>{t('farmLog.evidence')}</button>}
            {row.activeMs > 0 && <small>{t('farmLog.active', { time: duration(row.activeMs) })}</small>}
            {!row.mode && <small>{t('farmLog.elapsed', { time: duration(row.durationMs) })}</small>}
          </span>
        </div>
      })}
      {timeline.total > 25 && <div className="archive-controls">
        <button className="button" disabled={filter.farmPage === 1} onClick={() => update({ farmPage: filter.farmPage - 1 })}>{t('archive.prev')}</button>
        {filter.farmPage} / {Math.ceil(timeline.total / 25)}
        <button className="button" disabled={filter.farmPage * 25 >= timeline.total} onClick={() => update({ farmPage: filter.farmPage + 1 })}>{t('wf.nextPage')}</button>
      </div>}
    </section>}
  </>
}
