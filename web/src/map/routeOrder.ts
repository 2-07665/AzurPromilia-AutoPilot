import type { Summary } from '../model'

// 旧版清空勾选时会把 XYZ 线路写入隐藏名单，和手动隐藏无法区分。
export function restorePatrolHidden(routes: Summary[], hidden: string[], manualVisibility?: boolean) {
  if (manualVisibility || !hidden.length) return hidden
  const spatial = new Set(routes.filter(row => row.spatialVersion).map(row => row.id))
  return hidden.filter(id => !spatial.has(id))
}

export function sortedRoutes(rows: Summary[], order: string[] = []) {
  const priority = new Map(order.map((id, index) => [id, index]))
  // The original built-in patrol set has no suffix and comes before named sets.
  const group = (r: Summary) => r.name.split(' · ')[1] || (r.source === 'builtin' ? '' : r.source)
  return rows.slice().sort((a, b) =>
    (priority.get(a.id) ?? Infinity) - (priority.get(b.id) ?? Infinity) ||
    group(a).localeCompare(group(b), 'zh-CN') || a.name.localeCompare(b.name, 'zh-CN', { numeric: true }))
}

// 只替换指定路线所占的位置。另一张地图、折叠组和搜索未命中的路线仍留在原处。
export function replaceSlots<T extends string>(order: T[], reordered: T[]) {
  const slots = new Set(reordered)
  let index = 0
  return order.map(id => slots.has(id) ? reordered[index++] : id)
}

// 旧版按点击次序执行，可能与显示次序不一致。保留已选路线的执行顺序与跨图穿插。
export function restoreOrder(rows: Summary[], saved: string[], checked: string[]) {
  const routes = sortedRoutes(rows, saved)
  const byId = new Map(routes.map(row => [row.id, row]))
  let order = routes.map(row => row.id)
  for (const map of new Set(rows.map(row => row.mapId))) {
    order = replaceSlots(order, checked.filter(id => byId.get(id)?.mapId === map))
  }
  return order.every((id, i) => id === routes[i].id) ? saved : order
}

export function selectRoutes(routes: Summary[], checked: string[], ids: string[], add: boolean) {
  const targets = new Set(ids)
  if (!add) return checked.filter(id => !targets.has(id))
  const indexes = new Map(routes.map((row, i) => [row.id, i]))
  const selected = new Set(checked)
  const next = checked.slice()
  // 保留其他地图的相对次序，新地图首次勾选时追加，后续按当前列表插到同图的相邻项旁。
  routes.forEach((row, index) => {
    if (!targets.has(row.id) || row.previewOnly || selected.has(row.id)) return
    let at = next.length
    for (let i = 0; i < next.length; i++) {
      const j = indexes.get(next[i])
      if (j === undefined || routes[j].mapId !== row.mapId) continue
      if (j > index) { at = i; break }
      at = i + 1
    }
    next.splice(at, 0, row.id)
  })
  return next
}

export function reorderRoutes(routes: Summary[], checked: string[], map: string, desired: string[]) {
  const local = new Set(routes.filter(row => row.mapId === map).map(row => row.id))
  const order = replaceSlots(routes.map(row => row.id), desired.filter(id => local.has(id)))
  const selected = new Set(checked)
  return { order, checked: replaceSlots(checked, order.filter(id => local.has(id) && selected.has(id))) }
}

export type RouteGroup = { mapId: string; name: string; ids: string[] }

function groupRoutes(rows: Summary[], key: (row: Summary) => string) {
  const grouped = new Map<string, Summary[]>()
  for (const row of rows) {
    const name = key(row)
    if (!grouped.has(name)) grouped.set(name, [])
    grouped.get(name)!.push(row)
  }
  return grouped
}

// One-time import of the old patrol headings. An explicitly saved [] means the user dissolved them.
export function patrolGroups(rows: Summary[], label: (row: Summary) => string) {
  return [...groupRoutes(sortedRoutes(rows), row => row.mapId)].flatMap(([mapId, local]) =>
    [...groupRoutes(local, label)].map(([name, members]) => ({ mapId, name, ids: members.map(r => r.id) })))
}

export function listedRoutes(rows: Summary[], removed: string[]) {
  const archived = new Set(removed)
  return {
    routes: rows.filter(row => row.source === 'local' || !archived.has(row.id)),
    removed: rows.filter(row => row.source !== 'local' && archived.has(row.id)),
  }
}

export function restoreRoutes(catalog: Summary[], prefs: { removed: string[]; groups: RouteGroup[]; checked: string[] },
  map: string, ids: string[], defaults?: RouteGroup[], resetOrder = false) {
  const local = catalog.filter(row => row.mapId === map)
  const eligible = new Set(local.filter(row => row.source !== 'local').map(row => row.id))
  const selected = new Set(ids.filter(id => eligible.has(id)))
  const removed = prefs.removed.filter(id => !selected.has(id))
  if (!defaults && !resetOrder) return { removed }
  const groups = defaults ? [...prefs.groups.filter(g => g.mapId !== map), ...defaults] : prefs.groups
  const sections = routeSections(resetOrder ? sortedRoutes(local) : local, groups.filter(g => g.mapId === map))
  return { removed, groups, ...reorderRoutes(catalog, prefs.checked, map, sections.flatMap(s => s.rows.map(r => r.id))) }
}

export function readGroups(value: unknown): RouteGroup[] {
  if (!Array.isArray(value)) return []
  return value.filter(g => g && typeof g.mapId === 'string' && typeof g.name === 'string' && g.name.trim() &&
    Array.isArray(g.ids) && g.ids.every((id: unknown) => typeof id === 'string'))
}

// A route belongs to one group on its own map. Removing a group releases its members.
export function editGroups(groups: RouteGroup[], mapId: string, previous: string, next?: RouteGroup) {
  const moved = new Set(next?.ids)
  const result = groups.flatMap(group => {
    if (group.mapId !== mapId) return [group]
    if (group.name === previous) return next ? [next] : []
    return [{ ...group, ids: group.ids.filter(id => !moved.has(id)) }]
  })
  if (next && !previous) result.push(next)
  return result
}

// Keep the existing drag order inside each section. Empty named groups remain editable.
export function routeSections(rows: Summary[], groups: RouteGroup[]) {
  const rest = new Set(rows)
  const sections = groups.map(({ name, ids }) => {
    const members = new Set(ids)
    return { name, rows: rows.filter(row => members.has(row.id) && rest.delete(row)) }
  })
  if (rest.size) sections.push({ name: '', rows: [...rest] })
  return sections
}

// Map boundaries keep identically named groups independent, including ungrouped routes.
export function workflowSections(shown: Summary[], groups: RouteGroup[]) {
  return [...groupRoutes(shown, row => row.mapId)].flatMap(([mapId, local]) => {
    const sections = routeSections(local, groups.filter(group => group.mapId === mapId))
    return sections.filter(section => section.rows.length).map(section => ({ mapId, ...section }))
  })
}

// A drop on a group heading appends. A row anchor also works in a filtered list:
// the hidden members keep their relative order and other maps keep their queue slots.
export function transferRoute(routes: Summary[], checked: string[], groups: RouteGroup[], mapId: string,
  id: string, destination: string, anchor?: string, after = false) {
  const local = routes.filter(row => row.mapId === mapId)
  const sections = routeSections(local, groups.filter(group => group.mapId === mapId))
  const source = sections.find(section => section.rows.some(row => row.id === id))
  if (!source || source.name === destination) return
  if (!destination && !sections.some(section => !section.name)) sections.push({ name: '', rows: [] })
  const target = sections.find(section => section.name === destination)
  if (!target) return
  const at = anchor === undefined ? target.rows.length : target.rows.findIndex(row => row.id === anchor)
  if (at < 0) return
  const ids = sections.flatMap(section => {
    const members = section.rows.filter(row => row.id !== id).map(row => row.id)
    if (section === target) members.splice(at + (anchor !== undefined && after ? 1 : 0), 0, id)
    return members
  })
  const updated = groups.map(group => {
    if (group.mapId !== mapId) return group
    if (group.name === source.name) return { ...group, ids: group.ids.filter(key => key !== id) }
    if (group.name === destination) return { ...group, ids: [...group.ids, id] }
    return group
  })
  return { groups: updated, ...reorderRoutes(routes, checked, mapId, ids) }
}
