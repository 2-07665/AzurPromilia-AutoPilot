// node --experimental-strip-types --test scripts/route-order.test.mjs
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { sortedRoutes, restoreOrder, selectRoutes, reorderRoutes, workflowSections, patrolGroups, listedRoutes, restoreRoutes } from '../src/map/routeOrder.ts'

const ids = ['a1', 'b1', 'a2', 'b2', 'a3', 'a4', 'a5']
test('original patrol group precedes numbered Low20 lines unless reordered', () => {
  const lines = ['谷地 11 · 默认路线2', '001', '谷地 02 · 默认路线2'].map((name, i) =>
    ({ id: String(i), name, source: 'builtin' }))
  assert.deepEqual(sortedRoutes(lines).map(r => r.id), ['1', '2', '0'])
  assert.deepEqual(sortedRoutes(lines, ['0', '1']).map(r => r.id), ['0', '1', '2'])
})

const rows = ids.map((id, i) => ({
  id, name: i + ' · ' + (i < 3 ? 'A' : 'B'), mapId: id[0], previewOnly: id === 'a5', source: 'local',
}))

test('workflow group selection stays on one map and only changes matching lines in this step', () => {
  const groups = [
    { mapId: 'a', name: 'Daily', ids: ['a3','a2','a1','a5'] },
    { mapId: 'b', name: 'Daily', ids: ['b1','b2'] },
    { mapId: 'a', name: 'Empty', ids: ['missing'] },
  ]
  const visible = rows.filter(r => !r.previewOnly && r.id !== 'a2')
  const sections = workflowSections(visible, groups)
  assert.deepEqual(sections.map(s => [s.mapId, s.name, s.rows.map(r => r.id)]), [
    ['a', 'Daily', ['a1','a3']], ['a', '', ['a4']], ['b', 'Daily', ['b1','b2']],
  ])
  const original = ['b2','a2','a3']
  const group = sections[0].rows.map(r => r.id)
  const checked = selectRoutes(rows, original, group, true)
  assert.deepEqual(checked, ['b2','a1','a2','a3'])
  assert.deepEqual(selectRoutes(rows, checked, group, false), ['b2','a2'])
  assert.deepEqual(original, ['b2','a2','a3'])
})

test('workflow patrol sections follow the page grouping and preserve route order within each map', () => {
  const groups = patrolGroups(rows, r => r.name.split(' · ')[1])
  const sections = workflowSections(rows.filter(r => !r.previewOnly), groups)
  assert.deepEqual(sections.map(s => [s.mapId, s.name, s.rows.map(r => r.id)]), [
    ['a', 'A', ['a1','a2']], ['a', 'B', ['a3','a4']], ['b', 'A', ['b1']], ['b', 'B', ['b2']],
  ])
})

test('checking routes out of list order follows the list, preserving map priority', () => {
  const checked = ['b2', 'a3']
  const next = selectRoutes(rows, checked, ['b1', 'a1', 'a4', 'a2', 'a3', 'a5'], true)
  assert.deepEqual(next, ['b1', 'b2', 'a1', 'a2', 'a3', 'a4'])
  assert.deepEqual(selectRoutes(rows, next, ['b2', 'a3'], false), ['b1', 'a1', 'a2', 'a4'])
  assert.deepEqual(checked, ['b2', 'a3'])
})

test('a filtered move preserves hidden slots and updates actual execution order', () => {
  const checked = ['b2', 'a1', 'a2', 'a3']
  const result = reorderRoutes(rows, checked, 'a', ['a3', 'a4', 'a1'])
  assert.deepEqual(result.order, ['a3', 'b1', 'a2', 'b2', 'a4', 'a1', 'a5'])
  assert.deepEqual(result.checked, ['b2', 'a3', 'a2', 'a1'])
  const displayed = sortedRoutes(rows, result.order)
  assert.deepEqual(selectRoutes(displayed, result.checked, ['a4'], true), ['b2', 'a3', 'a2', 'a4', 'a1'])
  assert.deepEqual(restoreOrder(rows, result.order, result.checked), result.order)
  assert.deepEqual(reorderRoutes(displayed, result.checked, 'a', ids.filter(id => id.startsWith('a'))), { order: ids, checked })
})

test('legacy selection order survives migration, including interleaved maps and missing routes', () => {
  const checked = ['a4', 'b2', 'missing', 'a1', 'b1']
  const restored = restoreOrder(rows, ids, checked)
  assert.deepEqual(restored, ['a4', 'b2', 'a2', 'b1', 'a3', 'a1', 'a5'])
  assert.deepEqual(restoreOrder(rows, restored, checked), restored)
  const moved = reorderRoutes(sortedRoutes(rows, restored), checked, 'a', ['a1', 'a4'])
  assert.deepEqual(moved.checked, ['a1', 'b2', 'missing', 'a4', 'b1'])
  assert.deepEqual(moved.order, ['a1', 'b2', 'a2', 'b1', 'a3', 'a4', 'a5'])
})

test('new routes are appended to a saved custom list without replacing its order', () => {
  const custom = ['b2', 'a4', 'a3', 'a2', 'a1']
  const checked = ['a4', 'a1']
  assert.deepEqual(restoreOrder(rows, custom, checked), custom)
  assert.deepEqual(sortedRoutes(rows, custom).map(row => row.id), [...custom, 'b1', 'a5'])
  assert.deepEqual(restoreOrder(rows, [], []), [])
})

test('removing or restoring packaged routes is limited to this page and map, without changing local files', () => {
  const catalog = rows.map(r => ({ ...r, source: r.id === 'a1' ? 'builtin' : r.id === 'a2' ? 'local' : 'workshop' }))
  const prefs = { removed: ['a1','a3','b1','other-page'], checked: ['a2','b2'], groups: patrolGroups(catalog, () => 'All') }
  const listed = listedRoutes(catalog, [...prefs.removed, 'a2'])
  assert.deepEqual(listed.routes.map(r => r.id), ['a2','b2','a4','a5'])
  assert.deepEqual(listed.removed.map(r => r.id), ['a1','b1','a3'])
  const restored = restoreRoutes(catalog, prefs, 'a', ['a1','b1','other-page'])
  assert.deepEqual(restored, { removed: ['a3','b1','other-page'] })
  const state = { ...prefs, ...restored }
  assert.deepEqual(state.checked, ['a2','b2'])
  const { routes } = listedRoutes(catalog, state.removed)
  assert.deepEqual(workflowSections(routes, state.groups)[0].rows.map(r => r.id), ['a1','a2','a4','a5'])
})

test('restoring default groups and sorting independently preserves other maps and all personal routes', () => {
  const catalog = sortedRoutes(rows, ['a3','b2','a1','b1','a2'])
  const other = { mapId: 'b', name: 'Mine', ids: ['b2','b1'] }
  const groups = [{ mapId: 'a', name: 'Mine', ids: ['a3','a1'] }, other]
  const prefs = { checked: ['a3','b2','a1','b1','a2'], removed: [], groups }
  const ordered = restoreRoutes(catalog, prefs, 'a', [], undefined, true)
  assert.deepEqual(ordered.groups, groups)
  assert.deepEqual(ordered.checked, ['a1','b2','a3','b1','a2'])
  const defaults = patrolGroups(catalog.filter(r => r.mapId === 'a'), r => r.name.split(' · ')[1])
  const reset = restoreRoutes(catalog, prefs, 'a', [], defaults, true)
  assert.deepEqual(reset.groups, [other, ...defaults])
  assert.deepEqual(reset.order, ['a1','b2','a2','b1','a3','a4','a5'])
  assert.deepEqual(reset.checked, ['a1','b2','a2','b1','a3'])
  assert.deepEqual(restoreRoutes(catalog, prefs, 'a', [], []).groups, [other])
  assert.deepEqual(prefs.checked, ['a3','b2','a1','b1','a2'])
})
