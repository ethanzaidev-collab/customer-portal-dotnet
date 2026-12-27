import { describe, expect, test } from 'vitest'
import { changeText, day, headline, lateness, money, quantity, waited } from './format'
import { position, scaleFor, ticks } from './rail'
import type { Progress } from './types'

const base: Progress = { stage: 'confirmed', late: false, requestedOn: '2027-01-04', expectedOn: '2027-01-04', shippedOn: null }
const plain = (text: string) => text.replace(/\u00a0/g, ' ')

describe('amounts', () => {
  test('keep every digit, also those a JavaScript number would lose', () => {
    expect(plain(money('9999999999999.99', 'EUR'))).toBe('EUR 9,999,999,999,999.99')
    expect(plain(money('9007199254740993.01', 'EUR'))).toBe('EUR 9,007,199,254,740,993.01')
    expect(quantity('9999999999999.999')).toBe('9,999,999,999,999.999')
  })
  test('follow the currency and the unit', () => {
    expect(plain(money('302272', 'JPY'))).toBe('JPY 302,272')
    expect(plain(money('342.5', 'EUR'))).toBe('EUR 342.50')
    expect(money('1.5', 'not a currency')).toBe('not a currency 1.5')
    expect(quantity('12.125', 'M')).toBe('12.125 m')
    expect(quantity('3', 'CAR')).toBe('3 CAR')
  })
})

describe('dates', () => {
  test('a day stays the same day in every time zone', () => {
    expect(day('2026-12-31', true)).toBe('31 Dec 2026')
    expect(day(null)).toBe('no date')
  })
  test('waiting times are readable', () => {
    const now = new Date('2026-12-27T12:00:00Z')
    expect(waited('2026-12-27T11:18:00Z', now)).toBe('42 min')
    expect(waited('2026-12-26T06:00:00Z', now)).toBe('30 h')
    expect(waited('2026-12-20T06:00:00Z', now)).toBe('7 days')
  })
})

describe('where an order is', () => {
  test('is said in one sentence', () => {
    expect(headline(base)).toBe('Confirmed for 4 Jan')
    expect(headline({ ...base, stage: 'unconfirmed', expectedOn: null })).toBe('Not confirmed yet')
    expect(headline({ ...base, stage: 'shipped', shippedOn: '2026-12-30' })).toBe('Shipped 30 Dec')
  })
  test('lateness is counted against what was asked for, or against today', () => {
    expect(lateness(base, '2026-12-27')).toBeNull()
    expect(lateness({ ...base, late: true, expectedOn: '2027-01-05' }, '2026-12-27')).toBe('1 day later than you asked')
    expect(lateness({ ...base, late: true }, '2027-01-06')).toBe('Overdue since 4 Jan')
    expect(lateness({ ...base, late: true, expectedOn: null, stage: 'unconfirmed' }, '2027-01-06')).toBe('Overdue since 4 Jan')
  })
  test('changes read like sentences', () => {
    const change = { noticedAt: '', kind: 'confirmedDateMoved' as const, subject: '10', oldValue: '2027-01-04', newValue: '2027-01-10' }
    expect(changeText(change)).toBe('Item 10: confirmed date moved from 4 Jan to 10 Jan')
    expect(changeText({ ...change, oldValue: null })).toBe('Item 10: confirmed for 10 Jan')
    expect(changeText({ ...change, newValue: null })).toBe('Item 10: the confirmed date 4 Jan no longer stands')
    expect(changeText({ ...change, kind: 'quantityChanged', oldValue: '4 M', newValue: '4.125 M' })).toBe('Item 10: quantity changed from 4 m to 4.125 m')
  })
})

describe('the date rail', () => {
  test('shows today and every date, in the right order', () => {
    const scale = scaleFor([base, { ...base, requestedOn: '2026-12-20', expectedOn: '2027-01-12' }], '2026-12-27')
    const places = ['2026-12-20', '2026-12-27', '2027-01-04', '2027-01-12'].map((d) => position(d, scale))
    expect(places).toEqual([...places].sort((a, b) => a - b))
    expect(places[0]).toBeGreaterThan(0)
    expect(places[3]).toBeLessThan(100)
  })
  test('a very old order does not squeeze the others together', () => {
    const scale = scaleFor([base, { ...base, requestedOn: '2020-01-01' }], '2026-12-27')
    expect(scale.to - scale.from).toBeLessThanOrEqual(65)
    expect(position('2020-01-01', scale)).toBe(0)
  })
  test('labels are Mondays', () => {
    const labels = ticks(scaleFor([base], '2026-12-27')).filter((t) => t.label)
    expect(labels.length).toBeGreaterThan(0)
    for (const t of labels) expect(new Date(t.at * 86_400_000).getUTCDay()).toBe(1)
  })
})
