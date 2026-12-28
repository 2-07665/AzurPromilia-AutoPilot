import { useEffect, useId, useRef } from 'react'
import { CircleAlert, ListChecks, X } from 'lucide-react'
import { t } from '../text'
import { IconButton } from '../ui'
import { useWorkspace } from '../workspace'
import './farmForms.css'

const forms = ['star', 'flash', 'alternate', 'flashStar', 'flashAlternate']
export function FarmForms({ open, toggle }: { open: boolean; toggle: () => void }) {
  const { farmShiny: { forms: { slots, check } } } = useWorkspace()
  const id = useId()
  const root = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    function outside(e: PointerEvent) {
      if (e.target instanceof Node && !root.current?.contains(e.target)) toggle()
    }
    document.addEventListener('pointerdown', outside)
    return () => document.removeEventListener('pointerdown', outside)
  }, [open, toggle])
  const normal = slots.filter(slot => slot % 5 < 3).length
  const title = t('farmForms.title')
  return <div className="farm-forms-anchor" ref={root}>
    <IconButton className="float farm-forms-button" icon={ListChecks} label={title}
      aria-controls={open ? id : undefined} aria-expanded={open} active={open} onClick={toggle}/>
    {open && <section id={id} className="float farm-forms-panel" aria-label={title}>
      <div className="farm-forms-heading">
        <IconButton icon={CircleAlert} label={t('farmForms.help')} title={t('farmForms.tip')}/>
        <strong>{title}</strong>
        <span aria-live="polite">{slots.length}/25</span>
        <IconButton icon={X} label={t('common.close')} onClick={toggle}/>
      </div>
      <table aria-label={title}>
        <thead><tr>
          <th scope="col">{t('farmForms.form')}</th>
          <th scope="colgroup" colSpan={3}>{t('farmForms.normal')} <b>{normal}/15</b></th>
          <th scope="colgroup" colSpan={2}>{t('farmForms.boss')} <b>{slots.length - normal}/10</b></th>
        </tr></thead>
        <tbody>{forms.map((key, row) => {
          const name = t('farmForms.' + key)
          return <tr key={key}>
            <th scope="row">{name}</th>
            {[0, 1, 2, 3, 4].map(col => {
              const slot = row * 5 + col
              return <td key={col}><label>
                <input type="checkbox" checked={slots.includes(slot)}
                  aria-label={t('farmForms.cell', { name, kind: t(col < 3 ? 'farmForms.normal' : 'farmForms.boss'), n: col < 3 ? col + 1 : col - 2 })}
                  onChange={e => check(slot, e.currentTarget.checked)}/>
              </label></td>
            })}
          </tr>
        })}</tbody>
      </table>
      <small>{t('farmForms.reset')}</small>
    </section>}
  </div>
}
