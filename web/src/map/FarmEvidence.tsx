import { useState } from 'react'
import { createPortal } from 'react-dom'
import { Expand, ImageOff } from 'lucide-react'
import type { Discovery } from '../model'
import { discoveryDetail, mapName, pointLabel, t, time } from '../text'
import { Dialog } from '../ui'
import { useWorkspace } from '../workspace'
import { farmImage, farmLineId } from './discoveryFilters'
import { useRelief } from './TerrainMap'

function Photo({ item, view, original }: { item: Discovery; view: 'mini' | 'thumb' | 'full'; original?: string }) {
  const src = original ?? farmImage(item, view)
  const [broken, setBroken] = useState<string>()
  return !src || broken === src
    ? <span className="farm-photo-missing" title={t('kibo.evidenceLost')}><ImageOff size={16}/>{view !== 'thumb' && t('kibo.evidenceLost')}</span>
    : <img src={src} loading={view === 'thumb' ? 'lazy' : 'eager'} decoding="async"
        alt={t(view === 'mini' ? 'find.miniProof' : 'find.gameShot')} onError={() => setBroken(src)}/>
}

function SceneDialog({ item, close }: { item: Discovery; close: () => void }) {
  const { farmShiny } = useWorkspace()
  const relief = useRelief()
  const line = farmLineId(item)
  const name = line && farmShiny.catalog.find(row => row.id === line)?.name
  return createPortal(<div className="farm-photo-overlay" onKeyDown={e => e.stopPropagation()}>
    <Dialog title={t('find.sceneDetail')} className="farm-photo-dialog" close={close} focusBody
      footer={<button className="button" onClick={close}>{t('common.close')}</button>}>
      <div className="farm-photo-layout">
        <div className="farm-photo-main"><Photo item={item} view="full"/></div>
        <section>
          <div className="farm-photo-mini"><Photo item={item} view="mini"/></div>
          <strong>{name || line || t(item.kind)}</strong>
          <small>{time(item.time, true)}</small>
          <span>{mapName(item.mapId)}</span>
          <code>{item.unlocated ? t('find.noFix') : pointLabel(item.position, relief)}</code>
          <small>{discoveryDetail(item)}</small>
          <span>{t('find.' + (item.review || 'pending'))}</span>
        </section>
      </div>
    </Dialog>
  </div>, document.body)
}

export function FarmThumbnail({ item }: { item: Discovery }) {
  const [open, setOpen] = useState(false)
  return <>
    <button type="button" className="farm-photo-thumb" aria-label={t('find.previewScene')} title={t('find.previewScene')}
      onClick={e => { e.stopPropagation(); setOpen(true) }}>
      <Photo item={item} view="thumb"/><Expand size={13}/>
    </button>
    {open && <SceneDialog item={item} close={() => setOpen(false)}/>}
  </>
}

export function FarmEvidence({ item, original }: { item: Discovery; original?: string }) {
  return <section className="farm-photo-evidence kibo-evidence">
    <h3>{t('find.miniProof')}</h3>
    <div className="farm-photo-mini"><Photo item={item} view="mini" original={original}/></div>
    <h3>{t('find.gameShot')}</h3>
    <FarmThumbnail item={item}/>
  </section>
}
