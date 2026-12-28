import { ChevronDown, ChevronRight } from 'lucide-react'
import type { Summary } from '../model'
import { t } from '../text'
import './routeGroup.css'

export function RouteGroupHeader({ toggle, name, rows, selected, folded, disabled, onFold }: {
  toggle: (ids: string[], add: boolean) => void
  name: string; rows: Summary[]; selected: { has: (id: string) => boolean }; folded: boolean; disabled: boolean; onFold: () => void
}) {
  const runnable = rows.filter(row => !row.previewOnly).map(row => row.id)
  const count = runnable.filter(id => selected.has(id)).length
  const Chevron = folded ? ChevronRight : ChevronDown
  return <div className="route-group">
    <input type="checkbox" checked={count > 0 && count === runnable.length}
      title={t('patrol.selectGroup', { name })} aria-label={t('patrol.selectGroup', { name })}
      ref={el => { if (el) el.indeterminate = count > 0 && count < runnable.length }}
      disabled={disabled || !runnable.length} onChange={e => toggle(runnable, e.currentTarget.checked)} />
    <button type="button" aria-expanded={!folded} title={t(folded ? 'patrol.expandGroup' : 'patrol.foldGroup', { name })}
      onClick={onFold}>
      <span className="line">{name}</span><span>{count}/{runnable.length}</span><Chevron size={14}/>
    </button>
  </div>
}
