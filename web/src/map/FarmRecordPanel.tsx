import { useLayoutEffect, useState } from 'react'
import { ArrowDown, ArrowRight, CircleDot, Footprints, MapPin, PencilLine, Save, Swords, Trash2 } from 'lucide-react'
import { desktop, request, useActive, useSnapshot } from '../bridge'
import { t } from '../text'
import { Dialog, Field, useAction } from '../ui'
import { useWorkspace } from '../workspace'

export function FarmRecordPanel({ mapId, locked }: { mapId?: string; locked: boolean }) {
  const { home, refreshRoutes, setSelected, edit } = useWorkspace()
  const live = useSnapshot()
  const tape = live?.farmRecording
  const active = useActive()
  const recording = active && live?.plugin === 'farm_record'
  const { busy, run } = useAction()
  const [dialog, show] = useState<'start' | 'discard' | 'saved'>()
  const [name, setName] = useState(() => t('farmRecord.default'))
  const [speed, setSpeed] = useState('900')
  const [ids, saved] = useState<string[]>([])
  const formation = home?.settings.bindings.formation || 'L'
  const [seconds, setSeconds] = useState(3)
  const close = () => show(undefined)
  const blocked = seconds > 0 || busy || active || locked || !!tape || !mapId || !name.trim() || !(+speed >= 300 && +speed <= 2500)
  useLayoutEffect(() => {
    if (dialog !== 'start') return
    const due = performance.now() + 3000
    let timer: number
    const tick = () => {
      const left = due - performance.now()
      const remaining = Math.max(0, Math.ceil(left / 1000))
      setSeconds(remaining)
      if (remaining) timer = window.setTimeout(tick, Math.ceil(left - (remaining - 1) * 1000))
    }
    tick()
    return () => window.clearTimeout(timer)
  }, [dialog])
  function begin() {
    if (blocked || !mapId) return
    void run(async () => {
      await request('farmRecordStart', { mapId, name: name.trim(), speed: +speed })
      close()
    })
  }
  const finish = (discard: boolean) => run(async () => {
    const lines = await request('farmRecordFinish', { discard })
    if (!lines.length) { close(); return }
    saved(lines)
    await refreshRoutes(lines[0])
    setSelected(lines[0])
    show('saved')
  })
  if (!desktop) return null
  return <>
    {!tape && <button className="button compact farm-record-start" disabled={busy || active || locked || !mapId}
      onClick={() => show('start')}><CircleDot size={15}/>{t('farmRecord.record')}</button>}
    {tape && <div className="farm-record-live">
      <strong><CircleDot size={15}/>{t(recording ? live?.state === 'paused' ? 'farmRecord.paused' : 'farmRecord.active' : 'farmRecord.pending')}</strong>
      <small>{t('farmRecord.stats', { samples: tape.samples, stations: tape.stations, flights: tape.flights,
        confirmed: tape.confirmed, relocks: tape.relocks })}</small>
      {tape.missed > 0 && <small className="warn-ink">{t('farmRecord.missed', { n: tape.missed })}</small>}
      <small>{recording && live?.status && live.status !== 'farmRecord.active' ? t(live.status) :
        t('farmRecord.hint', { key: formation })}</small>
      <div className="actions">
        <button className="button primary fill" disabled={busy || active && !recording || tape.stations === 0}
          onClick={() => finish(false)}><Save size={14}/>{t(recording ? 'farmRecord.finish' : 'farmRecord.save')}</button>
        <button className="button danger" disabled={busy || active && !recording} onClick={() => show('discard')}>
          <Trash2 size={14}/>{t('farmRecord.discard')}</button>
      </div>
    </div>}
    {dialog === 'start' && <Dialog className="farm-record-dialog" title={t('farmRecord.title')} focusBody close={close} busy={busy} footer={<>
      <span className="farm-record-clock" role="status" aria-atomic="true">
        {seconds > 0 ? t('farmRecord.countdown', { n: seconds }) : t('farmRecord.ready')}
      </span>
      <button className="button" disabled={busy} onClick={close}>{t('common.cancel')}</button>
      <button className="button primary" disabled={blocked} onClick={begin}>{t('farmRecord.begin')}</button>
    </>}>
      <FarmRecordFlow forward={home?.settings.bindings.forward || 'W'} formation={formation}/>
      <div className="farm-record-guide">
        <div className="two">
          <Field label={t('farmRecord.name')}><input disabled={busy} value={name} maxLength={52} onChange={e => setName(e.target.value)}/></Field>
          <Field label={t('farmRecord.speed')}><input disabled={busy} type="number" value={speed} min="300" max="2500"
            onChange={e => setSpeed(e.target.value)}/></Field>
        </div>
        <p>{t('farmRecord.instructions')}</p>
        <div className="farm-record-keys">
          <div><kbd>{t('farmRecord.middle')}</kbd><strong>{t('farmRecord.lock')}</strong><span>{t('farmRecord.lockNote')}</span></div>
          <div><kbd>{formation}</kbd><strong>{t('farmRecord.formation')}</strong><span>{t('farmRecord.formationNote')}</span></div>
        </div>
        <p>{t('farmRecord.notes')}</p>
      </div>
    </Dialog>}
    {dialog === 'discard' && <Dialog title={t('farmRecord.discard')} close={close} busy={busy} focusBody footer={<>
      <button className="button" onClick={close}>{t('common.cancel')}</button>
      <button className="button danger" disabled={busy} onClick={() => finish(true)}>{t('farmRecord.discard')}</button>
    </>}><p>{t('farmRecord.discardWarn')}</p></Dialog>}
    {dialog === 'saved' && <Dialog title={t('farmRecord.complete', { n: ids.length })} close={close} focusBody
      footer={<button className="button" onClick={close}>{t('common.close')}</button>}>
      <p>{t('farmRecord.check')}</p>
      {ids.map(id => <button key={id} className="button" onClick={() => { close(); edit(id) }}>
        <PencilLine size={14}/>{home?.routes.find(r => r.id === id)?.name ?? id}
      </button>)}
    </Dialog>}
  </>
}

function FarmRecordFlow({ forward, formation }: { forward: string; formation: string }) {
  const lock = <kbd>{t('farmRecord.middle')}</kbd>
  const steps = [
    { icon: MapPin, label: 'farmRecord.teleport', keys: <kbd>{forward}</kbd> },
    { icon: Footprints, label: 'farmRecord.move', keys: lock },
    { icon: Swords, label: 'farmRecord.battle', keys: <>
      <kbd>{formation}</kbd><ArrowRight size={14} aria-hidden="true"/><kbd>{t('farmRecord.escape')}</kbd>
    </> },
    { icon: Footprints, label: 'farmRecord.move', keys: lock },
    { icon: Swords, label: 'farmRecord.battle' },
  ]
  return <ol className="farm-record-flow" aria-label={t('farmRecord.flow')}>
    {steps.map(({ icon: Icon, label, keys }, index) => <li key={index}>
      <strong><Icon size={17} aria-hidden="true"/>{t(label)}</strong>
      {keys && <div><ArrowDown size={17} aria-hidden="true"/>{keys}</div>}
    </li>)}
  </ol>
}
