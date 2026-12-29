import { useEffect, useId, useMemo, useState, type ReactNode } from 'react'
import { ChevronDown, Ellipsis, Eye, EyeOff, FileInput, FolderInput, FolderPlus, PencilLine, Plus, RotateCcw, Search, Settings2, Trash2, Waypoints, X } from 'lucide-react'
import { desktop, request, useActive, useTaskActive } from '../bridge'
import { DragHandle } from '../DragHandle'
import type { Summary } from '../model'
import { routesFor } from '../routes'
import { t } from '../text'
import { Blank, Dialog, IconButton, notify, useAction, validNumber } from '../ui'
import { useWorkspace } from '../workspace'
import { RestoreRoutesDialog, RouteGroupDialog } from './RouteGroupDialog'
import { RouteGroupHeader } from './RouteGroupHeader'
import { routeSections } from './routeOrder'

export type RouteControls = { name: string; index: number; grip: ReactNode; actions: ReactNode }

export const patrolRoundLimits = { min: 1, max: 999, step: 1 }

function RouteMenu({ name, disabled, children }: { name?: string; disabled: boolean; children: ReactNode }) {
  const id = useId()
  const label = name ? t('routeList.more', { name }) : t('routeList.manage')
  return <>
    {name ? <IconButton icon={Ellipsis} label={label} popoverTarget={id} disabled={disabled}/>
      : <button className="route-manage" type="button" popoverTarget={id} disabled={disabled}>{label}<ChevronDown size={14}/></button>}
    <div popover="auto" id={id} key={String(disabled)} className="route-actions-popup" role="group" aria-label={label}
      onClick={e => { if ((e.target as Element).closest('button')) e.currentTarget.hidePopover() }}>
      {children}
    </div>
  </>
}

export function useRoutePanel(map: string | undefined, hover: (id: string) => void, runningId: string) {
  const { page, patrol, farmShiny, home, edit, selected: previewId, setSelected, refreshRoutes, starting, switchingMap, selectMap, enqueue } = useWorkspace()
  const list = page === 'map' ? patrol : page === 'farm_shiny' ? farmShiny : undefined
  const lines = list?.routes ?? routesFor(home?.routes, 'farm')
  const here = useMemo(() => lines.filter(row => row.mapId === map), [lines, map])
  const groups = useMemo(() => list?.groups.filter(group => group.mapId === map) ?? [], [list?.groups, map])
  const sections = useMemo(() => routeSections(here, groups), [here, groups])
  const selected = new Set(list?.checked.map(row => row.id))
  const { busy, run } = useAction()
  const active = useTaskActive()
  const mapLocked = useActive()
  const locked = busy || active || starting || switchingMap
  const [query, search] = useState('')
  const [filter, setFilter] = useState('')
  const [groupDraft, setGroupDraft] = useState<string>()
  const [folded, fold] = useState<string[]>([])
  const [only, showOnly] = useState(false)
  const [restoring, restore] = useState(false)
  const [deleting, askDelete] = useState<{ row: Summary; baseHash?: string }>()
  const match = query.trim().toLowerCase()
  const visible = sections.filter(section => !filter.startsWith('group:') || filter === 'group:' + section.name)
    .map(section => ({ ...section, rows: section.rows.filter(row =>
      (!filter || filter.startsWith('group:') || row.source === filter) &&
      (!only || selected.has(row.id)) && (row.name + row.id).toLowerCase().includes(match)) }))
    .filter(section => section.rows.length || section.name && !match && !only && (!filter || filter.startsWith('group:')))
  // A filtered or empty destination remains reachable without clearing the current view.
  const extraTargets = groups.length ? [...groups.map(group => group.name), '']
    .filter(name => !visible.some(section => section.name === name)) : []
  const runnable = visible.flatMap(section => section.rows.filter(row => !row.previewOnly).map(row => row.id))
  const all = !!runnable.length && runnable.every(id => selected.has(id))
  function clearSearch() { search(''); setFilter(''); showOnly(false); fold([]) }
  useEffect(() => {
    clearSearch()
    setGroupDraft(undefined)
    askDelete(undefined)
    restore(false)
  }, [map, page, active])
  function confirmRemove(row: Summary) {
    if (row.source !== 'local') askDelete({ row })
    else void run(async () => {
      const route = await request('route', { id: row.id })
      askDelete({ row, baseHash: route.baseHash })
    })
  }
  function deleteLine() {
    if (!list || !deleting || locked || mapLocked || !here.some(r => r.id === deleting.row.id && r.source === deleting.row.source)) return
    const { row, baseHash } = deleting
    void run(async () => {
      if (row.source === 'local') await request('deleteRoute', { id: row.id, baseHash })
      askDelete(undefined)
      hover('')
      list.forget(row)
      if (previewId === row.id) setSelected('')
      if (list === patrol && patrol.previewId === row.id) patrol.preview('')
      if (row.source === 'local') await refreshRoutes()
      notify(t(row.source === 'local' ? 'editor.deleted' : 'routeList.removedOk'))
    })
  }
  async function importLine() {
    const next = await request('importRoute', page === 'farm_shiny' ? { purpose: 'farm_shiny' } : {})
    if (!next) return
    await refreshRoutes(next.id)
    if (next.mapId !== map) await selectMap(next.mapId)
    setSelected(next.id)
    clearSearch()
    notify(t('editor.imported'))
  }
  const tools = <>
    <button className="button compact" disabled={locked || !home} onClick={() => edit('')}>
      <Plus size={15}/>{t('editor.create')}</button>
    <RouteMenu disabled={locked || !map} key={page + map}>
      {list && <button onClick={() => setGroupDraft('')}><FolderPlus/>{t('farmGroup.add')}</button>}
      <button disabled={!desktop || locked} onClick={() => run(importLine)}><FileInput/>{t('editor.import')}</button>
      {list && <button onClick={() => restore(true)}><RotateCcw/>{t('routeList.restore')}</button>}
    </RouteMenu>
  </>
  function actions(row: Summary) {
    if (!list) return null
    const invisible = list.hidden.includes(row.id)
    return <div className="route-tools">
      <IconButton icon={invisible ? Eye : EyeOff} label={t(invisible ? 'patrol.show' : 'patrol.hide')}
        className={invisible ? 'route-hidden' : 'route-hide'} disabled={locked} onClick={() => list.visibility(row.id)}/>
      <RouteMenu name={row.name} disabled={locked}>
        <button disabled={locked} onClick={() => edit(row.id)}><PencilLine/>{t('nav.editor')}</button>
        {list === patrol && <button disabled={locked || row.previewOnly || !validNumber(patrol.rounds, patrolRoundLimits)}
          onClick={() => enqueue(patrol.jobs([row]))}><FolderInput/>{t('wf.append')}</button>}
        <button className="route-delete" disabled={locked || mapLocked || row.source === 'local' && !desktop}
          onClick={() => confirmRemove(row)}><Trash2/>{t(row.source === 'local' ? 'editor.delete' : 'routeList.remove')}</button>
      </RouteMenu>
    </div>
  }
  const filters = <div className="patrol-filter">
    <label><Search size={14}/><input value={query} aria-label={t('patrol.search')} placeholder={t('patrol.search')}
      onChange={e => { search(e.target.value); fold([]) }}/>
      {query && <IconButton icon={X} label={t('common.clear')} onClick={() => search('')}/>}</label>
    <select value={filter} aria-label={t('patrol.group')} onChange={e => { setFilter(e.target.value); fold([]) }}>
      <option value="">{t('patrol.all')}</option>
      {!!groups.length && sections.map(({ name }) => <option value={'group:' + name} key={'group:' + name}>
        {name || t('farmGroup.other')}
      </option>)}
      {[...new Set(here.map(row => row.source))].map(key => <option value={key} key={key}>{t('task.' + key)}</option>)}
    </select>
  </div>
  const selection = list && <>
    <label className="check"><input type="checkbox" disabled={locked || !runnable.length} checked={all}
      ref={el => { if (el) el.indeterminate = !all && runnable.some(id => selected.has(id)) }}
      onChange={e => list.toggle(runnable, e.currentTarget.checked)}/>{t('common.selectAll')} · {runnable.length}</label>
    <button className="link" disabled={active} aria-pressed={only} onClick={() => showOnly(!only)}>{t(only ? 'patrol.showAll' : 'patrol.onlyChecked')}</button>
  </>
  function renderList(card: (row: Summary, controls: RouteControls) => ReactNode) {
    return <div className="route-list panel-scroll"
      onScroll={e => {
        const menu = e.currentTarget.querySelector<HTMLElement>('.route-actions-popup:popover-open')
        const button = menu?.previousElementSibling?.getBoundingClientRect()
        if (!button) return
        const list = e.currentTarget.getBoundingClientRect()
        if (button.bottom <= list.top || button.top >= list.bottom) menu?.hidePopover()
      }}
      data-sort-groups={groups.length || undefined} aria-label={t(page === 'map' ? 'task.route' : 'farm.runTitle')}>
      {visible.map(({ name, rows }) => {
        const collapsed = folded.includes(name) && !(active && rows.some(row => row.id === runningId))
        const title = name || t('farmGroup.other')
        return <div key={name} data-sort-list data-sort-group={name} data-sort-label={title} className="farm-section">
          {list && !!groups.length && <div className="farm-section-head">
            <RouteGroupHeader name={title} rows={rows} selected={selected} toggle={list.toggle}
              folded={collapsed} disabled={locked} onFold={() => fold(current => current.includes(name)
                ? current.filter(value => value !== name) : current.concat(name))}/>
            {name && <IconButton icon={Settings2} disabled={locked} label={t('farmGroup.manage', { name })}
              onClick={() => setGroupDraft(name)}/>}
          </div>}
          {!collapsed && !rows.length && <button className="link farm-section-empty" disabled={locked}
            onClick={() => setGroupDraft(name)}>{t('farmGroup.pick')}</button>}
          {!collapsed && rows.map((line, index) => {
            const grip = list && <DragHandle index={index} count={rows.length} label={line.name}
              disabled={locked} onMove={(from, to) => list.move(rows, from, to)}
              onTransfer={!groups.length ? undefined : (target, anchor, after) => {
                hover('')
                list.transfer(line, target, anchor, after)
                fold(current => current.filter(group => group !== target))
                if (filter.startsWith('group:')) setFilter('group:' + target)
                requestAnimationFrame(() => {
                  const moved = document.querySelector<HTMLElement>(`.patrol-panel [data-sort-id="${CSS.escape(line.id)}"]`)
                  moved?.querySelector<HTMLElement>('[data-sort-grip]')?.focus({ preventScroll: true })
                  moved?.scrollIntoView({ block: 'nearest' })
                })
              }}/>
            return <div key={line.id} data-sort-id={line.id} className="route-wrap"
              onPointerEnter={e => { if (!e.buttons && e.pointerType !== 'touch') hover(line.id) }}
              onPointerLeave={() => hover('')} onPointerCancel={() => hover('')}>
              {card(line, { name, index, grip, actions: actions(line) })}
            </div>
          })}
        </div>
      })}
      {extraTargets.map(name => <div key={name} className="farm-group-target"
        data-sort-group={name} data-sort-label={name || t('farmGroup.other')}>
        <FolderInput size={15}/><span className="line">{name || t('farmGroup.other')}</span>
      </div>)}
      {!visible.length && <Blank icon={Waypoints} title={t(here.length ? 'patrol.none' : 'task.empty')}
        text={!here.length ? t(page === 'farm_shiny' ? 'farmShiny.noLines' : 'task.emptyHelp') : undefined}
        action={here.length ? <button className="link" onClick={clearSearch}>{t('common.reset')}</button>
          : home && <button className="link" disabled={locked} onClick={() => edit('')}>{t('editor.create')}</button>}/>}
    </div>
  }
  const local = deleting?.row.source === 'local'
  const dialogs = map && list && <>
    {groupDraft !== undefined && <RouteGroupDialog previous={groupDraft} rows={here} groups={groups}
      selected={selected} locked={locked} close={() => setGroupDraft(undefined)} save={(name, ids = []) => {
        list.saveGroup(map, groupDraft, name ? { mapId: map, name, ids } : undefined)
        setGroupDraft(undefined)
        clearSearch()
      }}/>}
    {restoring && <RestoreRoutesDialog map={map} rows={list.removed.filter(r => r.mapId === map)} locked={locked}
      close={() => restore(false)} restore={(ids, resetGroups, order) => {
        list.restore(map, ids, resetGroups, order)
        restore(false)
        clearSearch()
        notify(t('routeList.restored'))
      }}/>}
    {deleting && <Dialog title={t(local ? 'editor.delete' : 'routeList.remove')} busy={busy} focusBody
      close={() => askDelete(undefined)} footer={<>
        <button className="button" disabled={busy} onClick={() => askDelete(undefined)}>{t('common.cancel')}</button>
        <button className="button danger" disabled={locked || mapLocked} onClick={deleteLine}>
          {t(local ? 'common.delete' : 'routeList.remove')}</button>
      </>}>
      <p>{t(local ? 'editor.deleteHelp' : 'routeList.removeHelp', { name: deleting.row.name })}</p>
    </Dialog>}
  </>
  return { lines, here, tools, filters, selection, renderList, dialogs, runnable, active, mapLocked, locked, busy, run }
}
