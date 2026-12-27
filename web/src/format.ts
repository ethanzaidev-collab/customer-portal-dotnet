import type { Category, Change, Decimal, Progress, Stage, Status } from './types'

/** Intl.NumberFormat reads decimal text exactly. Never call Number() on an amount. */
export function money(amount: Decimal, currency: string): string {
  try {
    return new Intl.NumberFormat('en-GB', { style: 'currency', currency, currencyDisplay: 'code' }).format(amount)
  } catch {
    return `${currency} ${amount}`
  }
}

const units: Record<string, string> = { PC: 'pcs', M: 'm', KG: 'kg' }

export function unitName(unit: string): string {
  return units[unit] ?? unit
}

export function quantity(amount: Decimal, unit?: string): string {
  const number = new Intl.NumberFormat('en-GB', { maximumFractionDigits: 3 }).format(amount)
  return unit === undefined ? number : `${number} ${unitName(unit)}`
}

/** Days are days, not moments: "2026-12-24" stays the 24th in every time zone. */
export function dayNumber(iso: string): number {
  return Date.parse(iso + 'T00:00:00Z') / 86_400_000
}

export function day(iso: string | null, withYear = false): string {
  if (!iso) return 'no date'
  return new Date(iso + 'T00:00:00Z').toLocaleDateString('en-GB', {
    day: 'numeric',
    month: 'short',
    year: withYear ? 'numeric' : undefined,
    timeZone: 'UTC',
  })
}

export function today(now = new Date()): string {
  return now.toISOString().slice(0, 10)
}

export function moment(iso: string, now = new Date()): string {
  const at = new Date(iso)
  const time = at.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })
  const dayOf = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime()
  const days = Math.round((dayOf(now) - dayOf(at)) / 86_400_000)
  if (days === 0) return `today, ${time}`
  if (days === 1) return `yesterday, ${time}`
  return `${at.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}, ${time}`
}

export function waited(since: string, now = new Date()): string {
  const minutes = Math.max(0, Math.floor((now.getTime() - new Date(since).getTime()) / 60_000))
  if (minutes < 60) return `${minutes} min`
  const hours = Math.floor(minutes / 60)
  return hours < 48 ? `${hours} h` : `${Math.floor(hours / 24)} days`
}

export function plural(count: number, one: string, many = one + 's'): string {
  return `${count} ${count === 1 ? one : many}`
}

/** What a customer wants to know first: where it is. */
export function headline(p: Progress): string {
  switch (p.stage) {
    case 'unconfirmed':
      return 'Not confirmed yet'
    case 'partlyConfirmed':
      return p.expectedOn ? `Partly confirmed for ${day(p.expectedOn)}` : 'Partly confirmed'
    case 'confirmed':
      return `Confirmed for ${day(p.expectedOn)}`
    case 'inPreparation':
      return `Being packed for ${day(p.expectedOn ?? p.requestedOn)}`
    case 'partlyShipped':
      return `Partly shipped ${day(p.shippedOn)}`
    case 'shipped':
      return `Shipped ${day(p.shippedOn)}`
    case 'delivered':
      return `Delivered, shipped ${day(p.shippedOn)}`
    case 'cancelled':
      return 'Cancelled'
  }
}

/** And second: is it late, and by how much. */
export function lateness(p: Progress, now = today()): string | null {
  if (!p.late) return null
  const due = p.expectedOn ?? p.requestedOn
  if (due && dayNumber(due) < dayNumber(now)) return `Overdue since ${day(due)}`
  if (p.expectedOn && p.requestedOn) {
    const days = dayNumber(p.expectedOn) - dayNumber(p.requestedOn)
    if (days > 0) return `${plural(days, 'day')} later than you asked`
  }
  return 'Late'
}

export const statusNames: Record<Status, string> = {
  new: 'New',
  inProgress: 'In progress',
  waiting: 'Waiting for customer',
  resolved: 'Resolved',
}

/** The customer is not "the customer" to themselves. */
export const statusForCustomer: Record<Status, string> = {
  new: 'Received',
  inProgress: 'In progress',
  waiting: 'Waiting for your answer',
  resolved: 'Resolved',
}

export const categoryNames: Record<Category, string> = {
  lateDelivery: 'Late delivery',
  wrongQuantity: 'Wrong quantity',
  damaged: 'Damaged goods',
  wrongItem: 'Wrong item',
  paperwork: 'Papers and certificates',
  other: 'Something else',
}

export function changeText(c: Change): string {
  switch (c.kind) {
    case 'confirmedDateMoved':
      if (!c.newValue) return `Item ${c.subject}: the confirmed date ${day(c.oldValue)} no longer stands`
      return c.oldValue
        ? `Item ${c.subject}: confirmed date moved from ${day(c.oldValue)} to ${day(c.newValue)}`
        : `Item ${c.subject}: confirmed for ${day(c.newValue)}`
    case 'quantityChanged':
      return `Item ${c.subject}: quantity changed from ${withUnit(c.oldValue)} to ${withUnit(c.newValue)}`
    case 'itemAdded':
      return `Item ${c.subject} added: ${c.newValue}`
    case 'itemCancelled':
      return `Item ${c.subject} cancelled: ${c.newValue}`
    case 'itemRemoved':
      return `Item ${c.subject} removed: ${c.oldValue}`
    case 'deliveryPlanned':
      return `Delivery ${c.subject} is being packed, planned to leave ${day(c.newValue)}`
    case 'deliveryShipped':
      return `Delivery ${c.subject} shipped ${day(c.newValue)}`
    case 'deliveryReceived':
      return `Delivery ${c.subject} received ${day(c.newValue)}`
    case 'deliveryWithdrawn':
      return `Delivery ${c.subject} was withdrawn`
  }
}

function withUnit(text: string | null): string {
  const [amount, unit] = (text ?? '').split(' ')
  return amount ? quantity(amount as Decimal, unit ?? '') : 'nothing'
}

export function isMoving(stage: Stage): boolean {
  return stage !== 'shipped' && stage !== 'delivered' && stage !== 'cancelled'
}
