import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { INVENTORY_STOCK_POSITIONS_CAPABILITY } from '../inventory/capabilities'
import { decodeShiftRecords } from './shiftRecordsApi'
import { SHIFT_RECORDS_TEXT as T } from './shiftRecordsText'
import { ORDER, READER_CAPABILITIES, ROLL_1, WORK_CENTER, installFetch, json, order, problem, renderAt, requestsFor } from './testHarness'

// URT-D125 over SYNTHETIC answers: one line, one shift day, every order; the time of the work and of the entry apart.
const OTHER_ORDER = 'd0000000-0000-4000-8000-0000000000aa'
const DAY = '2027-01-04'
const record = (overrides: Record<string, unknown> = {}) => ({
  factId: 'f0000000-0000-4000-8000-000000000001', kind: 'InputIssue', orderId: ORDER, parentRollId: ROLL_1, kg: '1000', reversedKg: '0',
  outputClass: null, pieceCount: null, occurredAtUtc: '2027-01-04T06:00:00+00:00', recordedAtUtc: '2027-01-05T07:30:00+00:00',
  shiftStatus: 'Shift', shift: { start: '08:00', end: '16:00' }, ...overrides,
})
const answer = (records: readonly unknown[], overrides: Record<string, unknown> = {}) => ({
  workCenterId: WORK_CENTER, day: DAY, timeZoneId: 'Europe/Istanbul', shifts: [{ start: '08:00', end: '16:00' }], records, hasMore: false, ...overrides,
})
const page = async (read: () => Response, extra: readonly string[] = []) => {
  const calls = installFetch({
    capabilities: [...READER_CAPABILITIES, ...extra],
    respond: (url) => url.includes('/manufacturing/shift-records') ? read() : /\/manufacturing\/orders\/[^/]+$/.test(url) ? json(order()) : undefined,
  })
  renderAt(`/uretim/emir/${ORDER}`)
  return { calls, section: await screen.findByRole('region', { name: T.heading }) }
}
const show = async (section: HTMLElement) => {
  fireEvent.change(within(section).getByLabelText(T.day), { target: { value: DAY } })
  await userEvent.click(within(section).getByRole('button', { name: T.show }))
}

afterEach(() => { vi.unstubAllGlobals() })

describe('URT-D125 shift records of a line', () => {
  it('reads nothing until a day is asked for, then lists every order with both times', async () => {
    const { calls, section } = await page(() => json(answer([
      record(),
      record({ factId: 'f0000000-0000-4000-8000-000000000002', kind: 'OutputDeclaration', orderId: OTHER_ORDER, kg: '400', reversedKg: '20',
        outputClass: 'GoodProduct', pieceCount: 10, shiftStatus: 'OutsideShift', shift: null }),
      record({ factId: 'f0000000-0000-4000-8000-000000000003', shiftStatus: 'Unknown', shift: null }),
    ])))
    expect(requestsFor(calls, '/shift-records')).toHaveLength(0)
    expect((within(section).getByRole('button', { name: T.show }) as HTMLButtonElement).disabled).toBe(true)
    await show(section)
    const rows = within(await within(section).findByRole('table')).getAllByRole('row').slice(1)
    expect(rows.map((row) => within(row).getAllByRole('cell')[0].textContent)).toEqual(['08:00–16:00', T.outside, T.unknown])
    expect(rows[0].textContent).toContain(T.thisOrder)
    expect(rows[0].textContent).toContain('04.01.2027 09:00')
    expect(rows[0].textContent).toContain('05.01.2027 10:30')
    expect(rows[1].textContent).toContain(T.reversed('20'))
    expect(within(rows[1]).getByRole('link').getAttribute('href')).toBe(`/uretim/emir/${OTHER_ORDER}`)
    const url = new URL(String(requestsFor(calls, '/shift-records')[0].url), 'http://x')
    expect([url.searchParams.get('workCenterId'), url.searchParams.get('day')]).toEqual([WORK_CENTER, DAY])
  })

  it.each([[[INVENTORY_STOCK_POSITIONS_CAPABILITY], 1], [[], 0]])('opens the roll trace to the sale only for a stock reader (%j)', async (extra, links) => {
    const { section } = await page(() => json(answer([record()])), extra)
    await show(section)
    await within(section).findByRole('table')
    const found = within(section).queryAllByRole('link')
    expect(found).toHaveLength(links)
    if (links === 1) expect(found[0].getAttribute('href')).toBe(`/stok/etiket-izi?etiket=${ROLL_1}&yon=ileri`)
  })

  it('says a day without work and without records apart from an unreadable answer', async () => {
    const { section } = await page(() => json(answer([], { shifts: [] })))
    await show(section)
    expect(await within(section).findByText(T.noShift)).toBeTruthy()
    expect(within(section).getByText(T.empty)).toBeTruthy()
  })

  it('does not show a list when the calendar cannot be read', async () => {
    const { section } = await page(() => problem(503))
    await show(section)
    await waitFor(() => expect(section.textContent).toContain(T.subject))
    expect(within(section).queryByRole('table')).toBeNull()
  })

  it.each([
    ['another day', answer([], { day: '2027-01-05' })],
    ['another line', answer([], { workCenterId: OTHER_ORDER })],
    ['an extra field', answer([record({ extra: 1 })])],
    ['a shift without hours', answer([record({ shift: null })])],
    ['hours on an unknown shift', answer([record({ shiftStatus: 'Unknown' })])],
    ['an input with an output class', answer([record({ outputClass: 'Scrap' })])],
    ['a missing hour', answer([], { shifts: [{ start: '08:00' }] })],
  ])('refuses %s', (_, value) => {
    expect(decodeShiftRecords(value, WORK_CENTER, DAY)).toBeNull()
  })
})
