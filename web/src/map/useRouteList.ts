import { useEffect, useMemo, useRef, useState } from 'react'
import type { Home, Summary } from '../model'
import { routesFor } from '../routes'
import { report } from '../ui'
import { farmShinyRoutesKey, readChecked } from '../workflowPlan'
import { transferRoute, editGroups, readGroups, routeSections, type RouteGroup, reorderRoutes, restoreOrder, restorePatrolHidden, selectRoutes, sortedRoutes } from './routeOrder'

type RoutePrefs = { checked: string[]; hidden: string[]; order: string[]; groups?: RouteGroup[] }
const noGroups: RouteGroup[] = []
type Purpose = 'patrol' | 'farm_shiny'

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
        groups: purpose === 'farm_shiny' ? readGroups(prefs.groups) : undefined }
    }
    if (purpose === 'farm_shiny') {
      const checked = readChecked(localStorage.getItem(farmShinyRoutesKey))
      const hidden = readChecked(localStorage.getItem('farmShiny.hidden.v1'))
      return { checked, hidden, order: restoreOrder(rows, [], checked) }
    }
  } catch { /* 无有效本地偏好时按线路库排序。 */ }
  const preferred = purpose === 'patrol' && rows.find(row => row.id === home?.preferredRoute && !row.previewOnly)
  return { checked: preferred ? [preferred.id] : [], hidden: [], order: [] }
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
  const routes = useMemo(() => sortedRoutes(routesFor(home?.routes, purpose), prefs.order), [home?.routes, purpose, prefs.order])
  const byId = useMemo(() => new Map(routes.map(item => [item.id, item])), [routes])
  const checked = useMemo(() => prefs.checked.map(id => byId.get(id))
    .filter((r): r is Summary => !!r && !r.previewOnly), [prefs.checked, byId])
  function clear() {
    set(p => ({ ...p, checked: [] }))
  }
  function forget(id: string) {
    const keep = (key: string) => key !== id
    set(p => ({ checked: p.checked.filter(keep), hidden: p.hidden.filter(keep), order: p.order.filter(keep),
      groups: p.groups?.map(group => ({ ...group, ids: group.ids.filter(keep) })) }))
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
    set(p => ({ ...p, ...reorderRoutes(routes, p.checked, visible[from].mapId, ids) }))
  }
  function transfer(row: Summary, destination: string, anchor?: string, after?: boolean) {
    set(p => {
      const result = transferRoute(routes, p.checked, p.groups ?? [], row.mapId, row.id, destination, anchor, after)
      return result ? { ...p, ...result } : p
    })
  }
  function saveGroup(mapId: string, previous: string, next?: RouteGroup) {
    set(p => {
      const groups = editGroups(p.groups ?? [], mapId, previous, next)
      const sections = routeSections(routesFor(routes, purpose, mapId), groups.filter(g => g.mapId === mapId))
      const ids = sections.flatMap(section => section.rows.map(row => row.id))
      return { ...p, groups, ...reorderRoutes(routes, p.checked, mapId, ids) }
    })
  }
  function resetOrder(map: string) {
    const sorted = sortedRoutes(routesFor(routes, purpose, map))
    const ids = routeSections(sorted, prefs.groups?.filter(g => g.mapId === map) ?? []).flatMap(s => s.rows.map(row => row.id))
    set(p => ({ ...p, ...reorderRoutes(routes, p.checked, map, ids) }))
  }
  return { routes, checked, toggle, clear, forget, groups: prefs.groups ?? noGroups, saveGroup, transfer, hasSelection: !!prefs.checked.length, hidden: prefs.hidden, visibility, move, resetOrder }
}
