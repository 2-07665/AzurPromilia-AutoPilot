import type { PatrolDuration } from '../model'

// Beijing 04:00 is 20:00 UTC on the preceding calendar day.
export function scanStart(now = Date.now()) {
  const shift = 4 * 3600000
  return Math.floor((now + shift) / 86400000) * 86400000 - shift
}

export function patrolTotal(lines: { id: string }[], rounds: number, estimates: Record<string, PatrolDuration>) {
  if (!Number.isInteger(rounds) || rounds < 1 || rounds > 999 || lines.length > 256) return
  let durationMs = 0, rough = 0
  for (const line of lines) {
    const estimate = estimates[line.id]
    if (!estimate || !Number.isFinite(estimate.durationMs) || estimate.durationMs <= 0) return
    durationMs += estimate.durationMs * rounds
    if (!estimate.samples) rough++
  }
  return { durationMs, rough }
}

// The 25 slots are shared by both maps. A slot is one manual check, not a discovery.
export type FormChecks = { day: number; slots: number[] }
export function readFormChecks(value: unknown, day: number): FormChecks {
  const parsed = value as Partial<FormChecks> | null
  const slots = parsed?.day === day && Array.isArray(parsed.slots)
    ? parsed.slots.filter(n => Number.isInteger(n) && n >= 0 && n < 25) : []
  return { day, slots: [...new Set(slots)] }
}

export function markForm(state: FormChecks, day: number, slot: number, checked: boolean): FormChecks {
  const slots = new Set(state.day === day ? state.slots : [])
  if (checked) slots.add(slot)
  else slots.delete(slot)
  return { day, slots: [...slots] }
}
