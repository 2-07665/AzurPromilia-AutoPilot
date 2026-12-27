import test from 'node:test'
import assert from 'node:assert/strict'
import { extendTrack, segments, coverageBands, footprint } from '../src/map/track.ts'

test('isolated scan samples retain a footprint without joining distant visits', () => {
  const a = { x: 5, y: 2 }, b = { x: 11, y: 2 }, c = { x: 300, y: 84 }
  assert.deepEqual(segments([]), [])
  assert.deepEqual(segments([a, b, c]), [[a, a, b], [c, c]])
})

test('walking stays at 35 m and splits air coverage without breaking the track', () => {
  const a = { x: 0, y: 0 }, b = { x: 6, y: 0, scanMeters: 35 }, c = { ...b, x: 8, pulse: true }
  const d = { x: 10, y: 0, pulse: true }, e = { ...b, x: 50 }
  assert.deepEqual([a,b,c,d].map(footprint), [78,35,35,85])
  assert.deepEqual(coverageBands([a,b,c,d,e]), { air: [[a,a],[d,d]], ground: [[b,b,c],[e,e]] })
  assert.equal(segments([a,b,c,d]).length, 1)
  const points = Array.from({ length: 4096 }, (_,x) => ({ x, y: 0, scanMeters: x === 2 ? 35 : 0 }))
  const joined = extendTrack(points,4096,[{x:4096,y:0}],4097)
  assert.deepEqual(coverageBands(joined).ground, [[points[2],points[2]]])
})

test('rolling tail keeps pulse locations and does not duplicate overlapping updates', () => {
  const a = { x: 5, y: 2 }, b = { x: 11, y: 2, pulse: true }, c = { x: 12, y: 2 }
  const old = [a, b]
  assert.equal(extendTrack(old, 2, [a, b], 2), old)
  assert.deepEqual(extendTrack(old, 2, [b, c], 3), [a, b, c])
  assert.deepEqual(extendTrack(old, 2, [c], 1), [c])
})
test('long track compaction keeps a solitary visit and all refresh positions', () => {
  const points = Array.from({ length: 4096 }, (_,i) => ({x:i, y:0, pulse:i === 2}))
  points[12].y = 300
  const joined = extendTrack(points,4096,[{x:4096,y:0}],4097)
  assert.ok(joined.length < points.length)
  assert.ok(joined.includes(points[2]))
  assert.equal(segments(joined).length,3)
})
