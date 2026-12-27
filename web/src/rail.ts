import type { Progress } from './types'
import { day, dayNumber } from './format'

/** One date scale for a whole list, so that rows can be compared at a glance. */
export interface Scale {
  from: number
  to: number
  today: number
}

export interface Tick {
  at: number
  label: string | null
}

const margin = 2
const longest = 63

export function scaleFor(rows: Progress[], today: string): Scale {
  const now = dayNumber(today)
  const days = rows.flatMap((r) => [r.requestedOn, r.expectedOn, r.shippedOn]).filter((d): d is string => d !== null).map(dayNumber)
  // Keep today in view, and do not let one very old order squeeze the others together.
  const from = Math.max(Math.min(now - 5, ...days) - margin, now - longest / 2)
  const to = Math.min(Math.max(now + 14, ...days) + margin, from + longest)
  return { from: Math.floor(from), to: Math.ceil(to), today: now }
}

/** Where a day lies on the scale, in percent. The middle of the day, so that "today" is not its first second. */
export function position(iso: string | number, scale: Scale): number {
  const at = (typeof iso === 'number' ? iso : dayNumber(iso)) + 0.5
  return Math.min(100, Math.max(0, ((at - scale.from) / (scale.to - scale.from + 1)) * 100))
}

export function ticks(scale: Scale): Tick[] {
  const everyWeeks = scale.to - scale.from > 45 ? 2 : 1
  const result: Tick[] = []
  let mondays = 0
  for (let d = scale.from; d <= scale.to; d++) {
    // Day 4 after 1 January 1970, a Thursday, was a Monday.
    const monday = (((d - 4) % 7) + 7) % 7 === 0
    if (monday) mondays++
    const nearToday = Math.abs(d - scale.today) < 4 * everyWeeks
    const nearEnd = position(d, scale) > 94
    const labelled = monday && mondays % everyWeeks === 0 && !nearToday && !nearEnd
    result.push({ at: d, label: labelled ? day(new Date(d * 86_400_000).toISOString().slice(0, 10)) : null })
  }
  return result
}
