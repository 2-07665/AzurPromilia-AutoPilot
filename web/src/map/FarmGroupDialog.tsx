import { useState } from 'react'
import type { Summary } from '../model'
import { t } from '../text'
import { Dialog, Field } from '../ui'
import type { RouteGroup } from './routeOrder'

export function FarmGroupDialog({ rows, groups, previous, selected, locked, close, save }: {
  rows: Summary[]; groups: RouteGroup[]; previous: string; selected: Map<string, number>
  locked: boolean; close: () => void; save: (name?: string, ids?: string[]) => void
}) {
  const [name, rename] = useState(previous)
  const [removing, remove] = useState(false)
  const owner = new Map(groups.flatMap(g => g.ids.map(id => [id, g.name] as const)))
  const [ids, choose] = useState(() => rows.filter(row => previous
    ? owner.get(row.id) === previous : !owner.has(row.id) && selected.has(row.id)).map(row => row.id))
  const title = name.trim()
  const duplicate = title === t('farmGroup.other') ||
    groups.some(g => g.name !== previous && g.name.toLowerCase() === title.toLowerCase())
  const moving = ids.filter(id => owner.has(id) && owner.get(id) !== previous).length
  if (removing) return <Dialog title={t('farmGroup.remove')} focusBody close={close} footer={<>
    <button className="button" onClick={() => remove(false)}>{t('common.cancel')}</button>
    <button className="button danger" disabled={locked} onClick={() => save()}>{t('farmGroup.remove')}</button>
  </>}>
    <p>{t('farmGroup.confirm', { name: previous })}</p>
  </Dialog>
  return <Dialog title={t(previous ? 'farmGroup.edit' : 'farmGroup.add')} className="farm-group-dialog" close={close} footer={<>
    {previous && <button className="link danger" disabled={locked} onClick={() => remove(true)}>{t('farmGroup.remove')}</button>}
    <span className="fill"/>
    <button className="button" onClick={close}>{t('common.cancel')}</button>
    <button className="button primary" disabled={locked || !title || duplicate}
      onClick={() => save(title, ids)}>{t(previous ? 'common.apply' : 'farmGroup.add')}</button>
  </>}>
    <Field label={t('farmGroup.name')}>
      <input maxLength={32} placeholder={t('farmGroup.example')} value={name}
        aria-invalid={duplicate} onChange={event => rename(event.target.value)}/>
    </Field>
    {duplicate && <small className="danger" role="alert">{t('farmGroup.duplicate')}</small>}
    <div className="caption">
      <b>{t('farmGroup.members', { n: ids.length, total: rows.length })}</b>
      {!!rows.length && <button className="link" onClick={() => choose(ids.length === rows.length ? [] : rows.map(row => row.id))}>
        {t(ids.length === rows.length ? 'patrol.clear' : 'common.selectAll')}
      </button>}
    </div>
    <div className="farm-group-members">
      {!rows.length && <small>{t('farmGroup.empty')}</small>}
      {rows.map(row => <label className="check" key={row.id}>
        <input type="checkbox" checked={ids.includes(row.id)} onChange={event => choose(event.target.checked
          ? [...ids, row.id] : ids.filter(id => id !== row.id))}/>
        <span className="line" title={row.name}>{row.name}</span>
        {owner.has(row.id) && owner.get(row.id) !== previous && <small className="line">{owner.get(row.id)}</small>}
      </label>)}
    </div>
    {!!moving && <small className="warn-ink">{t('farmGroup.move', { n: moving })}</small>}
  </Dialog>
}
