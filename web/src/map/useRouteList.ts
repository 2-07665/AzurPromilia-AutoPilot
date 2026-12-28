import { useEffect, useMemo, useRef, useState } from 'react'
import type { Home, Summary } from '../model'
import { routesFor } from '../routes'
import { t } from '../text'
import { report } from '../ui'
import { farmShinyRoutesKey, readChecked } from '../workflowPlan'
import { transferRoute, editGroups, listedRoutes, patrolGroups, readGroups, routeSections, type RouteGroup, reorderRoutes, restoreOrder, restorePatrolHidden, restoreRoutes, selectRoutes, sortedRoutes } from './routeOrder'

type RoutePrefs = { checked: string[]; hidden: string[]; order: string[]; groups: RouteGroup[]; removed: string[] }
type Purpose = 'patrol' | 'farm_shiny'

function defaultGroups(rows: Summary[], purpose: Purpose) {
  if (purpose === 'farm_shiny') return []
  return patrolGroups(rows, row => {
    const suffix = row.name.split(' · ')[1]?.trim()
    return suffix && suffix !== t('farmGroup.other') ? suffix
      : t(row.source === 'builtin' ? 'patrol.defaultGroup' : 'task.' + row.source)
  })
}

function initial(home: Home | undefined, purpose: Purpose, storage: string): RoutePrefs {
  const rows = routesFor(home?.routes, purpose)
  try {
    const prefs = JSON.parse(localStorage.getItem(storage) || 'null')
    const ids = (a: unknown) => Array.isArray(a) && a.every(v => typeof v === 'string')
    if (prefs && ids(prefs.checked) && ids(prefs.hidden) && ids(prefs.order)) {
      const checked = [...new Set<string>(prefs.checked)]
      const order = [...new Set<string>(prefs.order)]
      const hidden = purpose === 'patrol' ? restorePatrolHidden(rows, prefs.hidden, prefs.manualVisibility) : prefs.hidden
      return { checked, hidden, order: restoreOrder(rows, order, checked),
        removed: ids(prefs.removed) ? prefs.removed : [],
        groups: Array.isArray(prefs.groups) ? readGroups(prefs.groups) : defaultGroups(rows, purpose) }
    }
    if (purpose === 'farm_shiny') {
      const checked = readChecked(localStorage.getItem(farmShinyRoutesKey))
      const hidden = readChecked(localStorage.getItem('farmShiny.hidden.v1'))
      return { checked, hidden, order: restoreOrder(rows, [], checked), groups: [], removed: [] }
    }
  } catch { /* 无有效本地偏好时按线路库排序。 */ }
  const preferred = purpose === 'patrol' && rows.find(row => row.id === home?.preferredRoute && !row.previewOnly)
  return { checked: preferred ? [preferred.id] : [], hidden: [], order: [], groups: defaultGroups(rows, purpose), removed: [] }
}

export function useRouteList(home: Home | undefined, purpose: Purpose) {
  const storage = purpose === 'patrol' ? 'patrol.routes.v1' : 'farmShiny.list.v1'
  const [prefs, set] = useState(() => initial(home, purpose, storage))
  const [loaded, loadedFor] = useState(home?.dataRoot)
  useEffect(() => {
    if (home && loaded !== home.dataRoot) {
      set(initial(home, purpose, storage))
      loadedFor(home.dataRoot)
    }
  }, [home, loaded, purpose, storage])
  const saveFailed = useRef(false)
  useEffect(() => {
    if (!loaded || loaded !== home?.dataRoot) return
    try {
      localStorage.setItem(storage, JSON.stringify(purpose === 'patrol' ? { ...prefs, manualVisibility: true } : prefs))
      saveFailed.current = false
    } catch {
      if (!saveFailed.current) report(new Error('patrol.prefsFailed'))
      saveFailed.current = true
    }
  }, [prefs, loaded, home?.dataRoot, storage, purpose])
  const catalog = useMemo(() => sortedRoutes(routesFor(home?.routes, purpose), prefs.order), [home?.routes, purpose, prefs.order])
  const { routes, removed } = useMemo(() => listedRoutes(catalog, prefs.removed), [catalog, prefs.removed])
  const byId = useMemo(() => new Map(routes.map(item => [item.id, item])), [routes])
  const checked = useMemo(() => prefs.checked.map(id => byId.get(id))
    .filter((r): r is Summary => !!r && !r.previewOnly), [prefs.checked, byId])
  function clear() {
    set(p => ({ ...p, checked: [] }))
  }
  function forget({ id, source }: Summary) {
    const keep = (key: string) => key !== id
    // Package files are read-only. Keep their slot and membership for an eventual restore.
    set(p => ({ ...p, checked: p.checked.filter(keep), hidden: p.hidden.filter(keep),
      ...(source === 'local' ? { order: p.order.filter(keep),
        groups: p.groups.map(group => ({ ...group, ids: group.ids.filter(keep) })) }
        : { removed: [...p.removed.filter(keep), id] }) }))
  }
  function toggle(ids: string[], add: boolean) {
    set(p => ({ ...p, checked: selectRoutes(routes, p.checked, ids, add) }))
  }
  function visibility(id: string) {
    set(p => ({ ...p, hidden: p.hidden.includes(id) ? p.hidden.filter(v => v !== id) : p.hidden.concat(id) }))
  }
  function move(visible: Summary[], from: number, to: number) {
    const ids = visible.map(row => row.id)
    const [moved] = ids.splice(from, 1)
    ids.splice(to, 0, moved)
    set(p => ({ ...p, ...reorderRoutes(catalog, p.checked, visible[from].mapId, ids) }))
  }
  function transfer(row: Summary, destination: string, anchor?: string, after?: boolean) {
    set(p => {
      const result = transferRoute(catalog, p.checked, p.groups, row.mapId, row.id, destination, anchor, after)
      return result ? { ...p, ...result } : p
    })
  }
  function saveGroup(mapId: string, previous: string, next?: RouteGroup) {
    set(p => {
      const original = p.groups.find(g => g.mapId === mapId && g.name === previous)
      const absent = original?.ids.filter(id => !byId.has(id)) ?? []
      const groups = editGroups(p.groups, mapId, previous, next && { ...next, ids: [...next.ids, ...absent] })
      const sections = routeSections(catalog.filter(row => row.mapId === mapId), groups.filter(g => g.mapId === mapId))
      const ids = sections.flatMap(section => section.rows.map(row => row.id))
      return { ...p, groups, ...reorderRoutes(catalog, p.checked, mapId, ids) }
    })
  }
  function restore(map: string, ids: string[], resetGroups: boolean, resetOrder: boolean) {
    const defaults = resetGroups ? defaultGroups(catalog.filter(row => row.mapId === map), purpose) : undefined
    set(p => ({ ...p, ...restoreRoutes(catalog, p, map, ids, defaults, resetOrder) }))
  }
  return { catalog, routes, checked, toggle, clear, forget, removed, groups: prefs.groups, saveGroup, transfer,
    hasSelection: !!checked.length, hidden: prefs.hidden, visibility, move, restore }
}
export type RouteList = ReturnType<typeof useRouteList>
