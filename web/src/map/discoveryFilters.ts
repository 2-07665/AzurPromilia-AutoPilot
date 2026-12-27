import type { Discovery } from '../model'
import type { Layers } from './mapLayers'

export const categories = ['special', 'egg', 'suspect', 'manual'] as const
export type Category = typeof categories[number]

// Keep the fetched rows unchanged so ending or switching attempts restores the reviewed category.
export function patrolDisplay(rows: Discovery[], runId: number) {
  if (!runId) return rows
  const source = 'patrol:' + runId
  const visible: Discovery[] = []
  for (const row of rows) {
    if (row.source !== source || !row.previewKind || row.review) visible.push(row)
    else if (row.previewPosition && !row.unlocated)
      visible.push({ ...row, kind: row.previewKind, position: row.previewPosition })
  }
  return visible
}

// Both a better fix for a track and a second track at the same site are silent.
export function patrolPops(rows: Discovery[], runId: number, mapId: string | undefined, seen: Set<string>, now: number) {
  const fresh: Discovery[] = []
  const source = 'patrol:' + runId
  for (const row of rows) {
    if (row.mapId !== mapId || row.source !== source || row.kind !== row.previewKind || !row.previewPosition ||
        row.review || now - Date.parse(row.time) > 3000) continue
    const track = 'track:' + row.id
    const site = row.kind + ':' + row.previewPosition.x + ',' + row.previewPosition.y
    if (!seen.has(track) && !seen.has(site)) fresh.push(row)
    seen.add(track)
    seen.add(site)
  }
  return fresh
}

export function markerType(mark: Discovery): Category {
  if (mark.kind === 'discovery.suspectSpecial' || mark.kind === 'discovery.suspectEgg') return 'suspect'
  return mark.kind === 'discovery.egg' ? 'egg' : mark.kind === 'discovery.special' ? 'special' : 'manual'
}
export function isFarm(mark: Discovery) {
  return !!mark.farm || mark.source.startsWith('farm_shiny:')
}
export function fromFarmShiny(mark: Discovery) {
  return mark.kind === 'discovery.special' && isFarm(mark)
}

export function farmImage(item: Discovery, view: 'mini' | 'thumb' | 'full') {
  const name = item.sceneImage
  if (!name || !/^found-[a-z0-9-]+\.jpg$/i.test(name)) return undefined
  const path = view === 'mini' ? 'found-mini.png' : view === 'thumb' ? 'found-thumb.jpg' : 'found.jpg'
  return 'https://atlas.next.invalid/' + path + '?name=' + encodeURIComponent(name)
}

export function farmLineId(item: Discovery) {
  const prefix = 'farm_shiny:'
  const end = item.source.lastIndexOf(':')
  return item.source.startsWith(prefix) && end > prefix.length ? item.source.slice(prefix.length, end) : undefined
}
export function discoveryLayer(mark: Discovery) {
  return fromFarmShiny(mark) ? 'farmShiny' : markerType(mark)
}

export function caughtShape(item: Discovery) {
  if (item.review !== 'caught') return
  if (item.kind === 'discovery.egg' || item.kind === 'discovery.suspectEgg') return 'taken-egg'
  if (item.kind === 'discovery.special' || item.kind === 'discovery.suspectSpecial') return 'taken-special'
}

export function estimatedDiscovery(item: Discovery) {
  return markerType(item) === 'suspect' || item.counts?.key === 'discovery.estimate' ||
    item.counts?.key === 'discovery.patrolSite'
}

export function filterDiscoveries(data: Discovery[], mapId: string, source: 'patrol' | 'farm', layers: Layers,
  review: 'all' | 'pending' | 'caught' | 'falsePositive', category: Category | 'all', reveal?: number) {
  const local = data.filter(item => item.mapId === mapId && isFarm(item) === (source === 'farm'))
  const shown = local.filter(item => layers[discoveryLayer(item)] || item.id === reveal)
  const match = (item: Discovery) => category === 'all' || markerType(item) === category
  const byKind = shown.filter(match)
  const byReview = shown.filter(item => review === 'all' || (item.review || 'pending') === review)
  const listed = byReview.filter(match)
  return { local, byKind, byReview, listed, visible: listed.filter(item => !item.unlocated) }
}
