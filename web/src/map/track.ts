import type { TrackPoint, Point } from '../model'

export const corridor = 78, pulseRadius = 85, walkingRadius = 35
export const walking = (point: TrackPoint) => point.scanMeters === walkingRadius
export const footprint = (point: TrackPoint) => walking(point) ? walkingRadius : point.pulse ? pulseRadius : corridor

// Keep the centre line continuous, but never extend a wide air band into a walking segment.
export function coverageBands(points: TrackPoint[]) {
  const air: Point[][] = [], ground: Point[][] = []
  let last: TrackPoint | undefined
  for (const p of points) {
    const group = walking(p) ? ground : air
    if (!last || walking(p) !== walking(last) || Math.hypot(p.x - last.x, p.y - last.y) > 30) group.push([p, p])
    else group[group.length - 1].push(p)
    last = p
  }
  return { air, ground }
}

export function segments(points: Point[]) {
  const result: Point[][] = []
  let part: Point[] = []
  for (const point of points) {
    const last = part.at(-1)
    if (!last || Math.hypot(last.x - point.x, last.y - point.y) > 30) {
      part = [point]
      result.push(part)
    }
    part.push(point)
  }
  return result
}

// The bridge sends a rolling window. Keep prior samples in the UI without resending them
// on every tick. Keep pulse centres and never simplify across an unobserved gap.
export function extendTrack(previous: TrackPoint[], count: number, tail: TrackPoint[], total: number) {
  if (total < count || total - count > tail.length) return tail
  if (total === count) return previous
  const joined = previous.concat(tail.slice(tail.length - (total - count)))
  if (joined.length <= 4096) return joined
  return joined.filter((p, i) => i === 0 || i === joined.length - 1 || p.pulse || i % 2 ||
    walking(p) !== walking(joined[i-1]) || walking(p) !== walking(joined[i+1]) ||
    Math.hypot(p.x - joined[i-1].x, p.y - joined[i-1].y) > 30 ||
    Math.hypot(p.x - joined[i+1].x, p.y - joined[i+1].y) > 30 ||
    Math.hypot(joined[i-1].x - joined[i+1].x, joined[i-1].y - joined[i+1].y) > 28)
}
