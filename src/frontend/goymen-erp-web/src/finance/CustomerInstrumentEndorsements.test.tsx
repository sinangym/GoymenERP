/**
 * P2-f1c (SINAN-CEVAP 7568133617 maddeler 1 ve 2) — the overdue endorsed list with its per-item bulk "paid" action and the
 * endorsement allocations on the portfolio screen: the exact commands, one key kept across an unknown answer, every
 * item's own outcome in the user's words, the server's unallocated figure, and the strict decoders. Component/DOM and
 * decoder evidence only; SENTETIK data.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { fetchOpenItem, fetchOpenItems } from './openItemReadHttp'
import { EndorsementAllocations, OverdueEndorsementsPanel } from './CustomerInstrumentEndorsements'
import {
  decodeCustomerInstrument,
  decodeCustomerInstrumentAllocationPage,
  decodeCustomerInstrumentBulkSettleResult,
  decodeCustomerInstrumentOverdueEndorsementPage,
} from './customerInstrumentContract'
import {
  INSTRUMENT_COMPANY,
  INSTRUMENT_CURRENCY,
  INSTRUMENT_ID,
  SUPPLIER_ACCOUNT,
  SUPPLIER_PARTY,
  instrumentBody,
} from './customerInstrumentFixtures'
import { ALLOCATION, OVERDUE, RELEASE_KIND_LABEL } from './customerInstrumentText'
import { NO_REPLY, body, found, recordingPort, renderFinance } from './testHarness'

vi.mock('./openItemReadHttp', () => ({ fetchOpenItems: vi.fn(), fetchOpenItem: vi.fn() }))

const SECOND_ID = 'c1000000-0000-4000-8000-000000000002'
const OPEN_ITEM = 'd1000000-0000-4000-8000-000000000001'
const ALLOCATION_ID = 'd2000000-0000-4000-8000-000000000002'

function endorsed(overrides: Record<string, unknown> = {}) {
  return instrumentBody({ status: 'Endorsed', version: '2', statusChangedOn: '2026-09-26', endorseePartyId: SUPPLIER_PARTY,
    endorseeCompanyAccountId: SUPPLIER_ACCOUNT, ...overrides })
}

function settledItem(id: string, serial: string) {
  return {
    instrumentId: id, outcome: 'Succeeded', isReplay: false, originalCorrelationId: 'SENTETIK-bulk', issues: [],
    resource: endorsed({ id, serialNumber: serial, status: 'EndorsementSettled', version: '3' }),
  }
}

function refusedItem(id: string, outcome: string, code: string) {
  return { instrumentId: id, outcome, isReplay: false, originalCorrelationId: 'SENTETIK-bulk', resource: null,
    issues: [{ field: 'expectedVersion', code }] }
}

function bulkResult(items: readonly unknown[]) {
  return body({ outcome: 'Succeeded', companyId: INSTRUMENT_COMPANY, items, isReplay: false,
    originalCorrelationId: 'SENTETIK-bulk', issues: [] })
}

function overduePort(items: () => readonly unknown[], outcome: 'Found' | 'Denied' = 'Found') {
  return recordingPort((method, scope, request) => {
    if (method === 'overdueEndorsements') {
      const { asOf } = request as { asOf: string }
      return outcome === 'Found'
        ? found({ companyId: scope.companyId, asOf, items: items(), windowFull: false })
        : body({ outcome: 'Denied', resource: null })
    }
    return NO_REPLY
  })
}

function money(amount: string) {
  return { disclosure: 'Visible', money: { amount, currencyId: INSTRUMENT_CURRENCY } }
}

function allocation(overrides: Record<string, unknown> = {}) {
  const shaped = typeof overrides.amount === 'string' ? { ...overrides, amount: money(overrides.amount) } : overrides
  return {
    id: ALLOCATION_ID, companyId: INSTRUMENT_COMPANY, instrumentId: INSTRUMENT_ID, openItemId: OPEN_ITEM,
    currencyId: INSTRUMENT_CURRENCY, amount: money('400.00'), status: 'Active', version: '1', reason: 'SENTETIK dağıtım',
    economicDate: '2026-09-28', createdBy: 'SENTETIK-clerk', createdAtUtc: '2026-09-28T09:00:00+00:00',
    releaseKind: null, releasedBy: null, releasedAtUtc: null, releaseReason: null, releaseEconomicDate: null,
    ...shaped,
  }
}

function allocationPage(items: readonly unknown[], unallocated: string | null, status = 'Endorsed') {
  // `null`: the reader has no amount grant — every amount is masked (#1292 review A P2-1).
  const masked = { disclosure: 'Redacted', money: null }
  return { companyId: INSTRUMENT_COMPANY, instrumentId: INSTRUMENT_ID, instrumentVersion: '2', instrumentStatus: status,
    currencyId: INSTRUMENT_CURRENCY, originalAmount: unallocated === null ? masked : money('1000.00'),
    unallocatedAmount: unallocated === null ? masked : money(unallocated), items }
}

function openItem(overrides: Record<string, unknown> = {}) {
  return {
    id: OPEN_ITEM, companyId: INSTRUMENT_COMPANY, sourceKind: 'official.invoice-installment.v1',
    sourceId: 'd3000000-0000-4000-8000-000000000003', sourceLineId: 'd4000000-0000-4000-8000-000000000004',
    sourceVersion: 'invoice:v1', partyId: 'c5000000-0000-4000-8000-000000000005',
    companyAccountId: 'c6000000-0000-4000-8000-000000000006', currencyId: INSTRUMENT_CURRENCY, version: '3', dueOn: '2026-10-15',
    status: 'Open', createdAtUtc: '2026-09-21T09:00:00+00:00',
    initialAmount: { disclosure: 'Visible', money: { amount: '1000.00', currencyId: INSTRUMENT_CURRENCY } },
    outstandingAmount: { disclosure: 'Visible', money: { amount: '600.00', currencyId: INSTRUMENT_CURRENCY } },
    direction: 'Receivable',
    ...overrides,
  }
}

afterEach(() => {
  vi.mocked(fetchOpenItems).mockReset()
  vi.mocked(fetchOpenItem).mockReset()
})

describe('Overdue endorsed instruments (P2-f1c madde 1)', () => {
  it('settles the selected instruments in one request and shows every item its own outcome', async () => {
    let items = [endorsed({ serialNumber: 'SENTETIK-CEK-1' }), endorsed({ id: SECOND_ID, serialNumber: 'SENTETIK-CEK-2' })]
    const { port, commands } = overduePort(() => items)
    renderFinance(<OverdueEndorsementsPanel />, { port })
    const panel = await screen.findByRole('region', { name: OVERDUE.title })
    await within(panel).findByRole('table', { name: OVERDUE.caption })

    // Nothing leaves without a selection.
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await within(panel).findByText(OVERDUE.nothingSelected)
    expect(commands).toHaveLength(0)

    fireEvent.click(within(panel).getByRole('checkbox', { name: OVERDUE.selectAll }))
    fireEvent.change(within(panel).getByLabelText(OVERDUE.occurredOn), { target: { value: '2026-10-20' } })
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('settleEndorsements')
    expect(commands[0].request).toEqual({
      occurredOn: '2026-10-20',
      items: [{ instrumentId: INSTRUMENT_ID, expectedVersion: '2' }, { instrumentId: SECOND_ID, expectedVersion: '2' }],
      note: null,
    })

    // No answer: the same key AND the first request are sent again (#1292 review P3-1); the inputs are frozen meanwhile.
    await commands[0].resolve(NO_REPLY)
    await within(panel).findByText('Sonuç bilinmiyor. Aynı işlem aynı anahtarla yeniden gönderilebilir.')
    expect(within(panel).getByRole('checkbox', { name: OVERDUE.selectAll })).toHaveProperty('disabled', true)
    expect(within(panel).getByRole('checkbox', { name: `${OVERDUE.select}: SENTETIK-CEK-2` })).toHaveProperty('disabled', true)
    expect(within(panel).getByLabelText(OVERDUE.occurredOn)).toHaveProperty('readOnly', true)
    expect(within(panel).getByLabelText(OVERDUE.note)).toHaveProperty('readOnly', true)
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect(commands[1].key).toBe(commands[0].key)
    expect(commands[1].request).toEqual(commands[0].request)

    // A definite answer: one settled, one stale — each reported on its own line, even though the refreshed list (the
    // settled row gone, the stale one at a new version) remounts the form (#1292 review A P2-2).
    items = [endorsed({ id: SECOND_ID, serialNumber: 'SENTETIK-CEK-2', version: '4' })]
    await commands[1].resolve(bulkResult([settledItem(INSTRUMENT_ID, 'SENTETIK-CEK-1'),
      refusedItem(SECOND_ID, 'VersionConflict', 'version_conflict')]))
    await waitFor(() => expect(within(panel).queryByRole('checkbox', { name: `${OVERDUE.select}: SENTETIK-CEK-1` })).toBeNull())
    const result = await screen.findByRole('status', { name: OVERDUE.resultTitle })
    const lines = within(result).getAllByRole('listitem')
    expect(lines.map((line) => line.getAttribute('data-outcome'))).toEqual(['Succeeded', 'VersionConflict'])
    expect(lines[0].textContent).toBe(`SENTETIK-CEK-1: ${OVERDUE.succeeded}`)
    expect(lines[1].textContent).toContain('Kayıt başka bir işlemle değişti; listeyi yenileyip tekrar deneyin.')
    // The remounted form is a fresh request: unlocked, nothing selected.
    expect(within(panel).getByRole('checkbox', { name: `${OVERDUE.select}: SENTETIK-CEK-2` })).toHaveProperty('disabled', false)
  })

  it('keeps the bulk result when every item settles and the list empties', async () => {
    let items = [endorsed({ serialNumber: 'SENTETIK-CEK-1' })]
    const { port, commands } = overduePort(() => items)
    renderFinance(<OverdueEndorsementsPanel />, { port })
    const panel = await screen.findByRole('region', { name: OVERDUE.title })
    await within(panel).findByRole('table', { name: OVERDUE.caption })
    fireEvent.click(within(panel).getByRole('checkbox', { name: OVERDUE.selectAll }))
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))

    items = []
    await commands[0].resolve(bulkResult([settledItem(INSTRUMENT_ID, 'SENTETIK-CEK-1')]))
    await within(panel).findByText(OVERDUE.empty)
    const result = within(panel).getByRole('status', { name: OVERDUE.resultTitle })
    expect(within(result).getAllByRole('listitem').map((line) => line.textContent))
      .toEqual([`SENTETIK-CEK-1: ${OVERDUE.succeeded}`])
  })

  it('shows the empty list, hides itself without the grant and refuses an answer for another day', async () => {
    const empty = overduePort(() => [])
    const { unmount } = renderFinance(<OverdueEndorsementsPanel />, { port: empty.port })
    await screen.findByText(OVERDUE.empty)
    unmount()

    const denied = overduePort(() => [], 'Denied')
    const second = renderFinance(<OverdueEndorsementsPanel />, { port: denied.port })
    await waitFor(() => expect(denied.reads.length).toBeGreaterThan(0))
    await waitFor(() => expect(screen.queryByRole('region', { name: OVERDUE.title })).toBeNull())
    second.unmount()

    // An item that is not endorsed (or not overdue) for the asked day is never rendered.
    const page = { companyId: INSTRUMENT_COMPANY, asOf: '2026-10-20', items: [endorsed()], windowFull: false }
    expect(decodeCustomerInstrumentOverdueEndorsementPage(page, INSTRUMENT_COMPANY, '2026-10-20').ok).toBe(true)
    expect(decodeCustomerInstrumentOverdueEndorsementPage(page, INSTRUMENT_COMPANY, '2026-10-15').ok).toBe(false)
    expect(decodeCustomerInstrumentOverdueEndorsementPage({ ...page, items: [instrumentBody()] }, INSTRUMENT_COMPANY,
      '2026-10-20').ok).toBe(false)
    expect(decodeCustomerInstrumentOverdueEndorsementPage({ ...page, extra: 1 }, INSTRUMENT_COMPANY, '2026-10-20').ok).toBe(false)
  })

  it('decodes a bulk answer only when it answers every requested instrument once, in order', () => {
    const answer = { outcome: 'Succeeded', companyId: INSTRUMENT_COMPANY, isReplay: false, originalCorrelationId: 'SENTETIK',
      issues: [], items: [settledItem(INSTRUMENT_ID, 'SENTETIK-CEK-1'), refusedItem(SECOND_ID, 'ValidationFailed',
        'instrument_endorsement_not_due')] }
    expect(decodeCustomerInstrumentBulkSettleResult(answer, INSTRUMENT_COMPANY, [INSTRUMENT_ID, SECOND_ID]).ok).toBe(true)
    expect(decodeCustomerInstrumentBulkSettleResult(answer, INSTRUMENT_COMPANY, [SECOND_ID, INSTRUMENT_ID]).ok).toBe(false)
    expect(decodeCustomerInstrumentBulkSettleResult(answer, INSTRUMENT_COMPANY, [INSTRUMENT_ID]).ok).toBe(false)
    // A "settled" item whose resource is not settled, or a refused item carrying a resource, is not an answer.
    const wrong = { ...answer, items: [{ ...settledItem(INSTRUMENT_ID, 'SENTETIK-CEK-1'), resource: endorsed() }, answer.items[1]] }
    expect(decodeCustomerInstrumentBulkSettleResult(wrong, INSTRUMENT_COMPANY, [INSTRUMENT_ID, SECOND_ID]).ok).toBe(false)
    const carrying = { ...answer, items: [answer.items[0], { ...answer.items[1], resource: endorsed({ id: SECOND_ID }) }] }
    expect(decodeCustomerInstrumentBulkSettleResult(carrying, INSTRUMENT_COMPANY, [INSTRUMENT_ID, SECOND_ID]).ok).toBe(false)
    // A refused request answers no item.
    expect(decodeCustomerInstrumentBulkSettleResult({ ...answer, outcome: 'ValidationFailed' }, INSTRUMENT_COMPANY,
      [INSTRUMENT_ID, SECOND_ID]).ok).toBe(false)
  })
})

describe('Endorsement allocations (P2-f1c madde 2)', () => {
  it('shows the server unallocated figure and allocates to a chosen open item with one key and id across an unknown answer', async () => {
    vi.mocked(fetchOpenItems).mockResolvedValue({ type: 'ok-single', data: { companyId: INSTRUMENT_COMPANY,
      items: [openItem(), openItem({ id: 'd1000000-0000-4000-8000-00000000000f', currencyId: 'e1000000-0000-4000-8000-000000000001' })],
      nextCursor: null } } as never)
    let page = allocationPage([allocation(), allocation({ id: 'd2000000-0000-4000-8000-000000000003', status: 'Released',
      version: '2', releaseKind: 'Dishonour', releasedBy: 'SENTETIK', releasedAtUtc: '2026-10-20T09:00:00+00:00',
      releaseReason: 'SENTETIK karşılıksız', releaseEconomicDate: '2026-10-20' })], '600.00')
    const { port, commands } = recordingPort((method) =>
      method === 'customerInstrumentAllocations' ? found(page) : NO_REPLY)
    const instrument = decodeCustomerInstrument(endorsed(), INSTRUMENT_COMPANY)
    if (!instrument.ok) throw new Error('fixture')
    renderFinance(<EndorsementAllocations instrument={instrument.value} />, { port })
    const section = await screen.findByRole('region', { name: ALLOCATION.title })
    expect(within(section).getByText('600,00').closest('dd')?.getAttribute('data-unallocated')).toBe('600.00')
    within(section).getByText(`${RELEASE_KIND_LABEL.Dishonour} (2026-10-20)`)

    const form = within(section).getByRole('form', { name: ALLOCATION.submit })
    const select = within(form).getByLabelText(ALLOCATION.openItem) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    // Only the customer's open receivable items in the instrument's currency are offered.
    expect(within(select).getAllByRole('option')).toHaveLength(2)
    fireEvent.change(select, { target: { value: OPEN_ITEM } })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.amount), { target: { value: '600,00' } })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.date), { target: { value: '2026-09-28' } })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.reason), { target: { value: ' SENTETIK kapama ' } })
    fireEvent.click(within(form).getByRole('button', { name: ALLOCATION.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('allocateCustomerInstrument')
    const request = commands[0].request as unknown as Record<string, unknown>
    expect(request).toMatchObject({ instrumentId: INSTRUMENT_ID, expectedInstrumentVersion: '2', openItemId: OPEN_ITEM,
      expectedOpenItemVersion: '3', amount: '600.00', reason: 'SENTETIK kapama', economicDate: '2026-09-28' })

    await commands[0].resolve(NO_REPLY)
    await within(form).findByText('Sonuç bilinmiyor. Aynı işlem aynı anahtarla yeniden gönderilebilir.')
    fireEvent.click(within(form).getByRole('button', { name: ALLOCATION.submit }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect((commands[1].request as unknown as Record<string, unknown>).allocationId).toBe(request.allocationId)
    expect(commands[1].key).toBe(commands[0].key)

    page = allocationPage([allocation({ id: request.allocationId, amount: '600.00' }), ...page.items], '0.00')
    await commands[1].resolve(body({ outcome: 'Succeeded', resource: allocation({ id: request.allocationId, amount: '600.00' }),
      isReplay: true, originalCorrelationId: 'SENTETIK-allocate', issues: [] }))
    await within(section).findByText(ALLOCATION.done)
    // Fully allocated: no form is offered any more.
    await waitFor(() => expect(within(section).queryByRole('form', { name: ALLOCATION.submit })).toBeNull())
  })

  it('refuses an allocation page or view that breaks the stored rules', () => {
    const page = allocationPage([allocation()], '600.00')
    expect(decodeCustomerInstrumentAllocationPage(page, INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(true)
    expect(decodeCustomerInstrumentAllocationPage(page, INSTRUMENT_COMPANY, SECOND_ID).ok).toBe(false)
    expect(decodeCustomerInstrumentAllocationPage(allocationPage([allocation({ status: 'Released' })], '600.00'),
      INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(false)
    expect(decodeCustomerInstrumentAllocationPage(allocationPage([allocation({ releaseKind: 'Dishonour' })], '600.00'),
      INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(false)
    expect(decodeCustomerInstrumentAllocationPage(allocationPage([allocation({ status: 'Released', version: '2',
      releaseKind: 'Dishonour', releasedBy: 'SENTETIK', releasedAtUtc: '2026-10-20T09:00:00+00:00', releaseReason: 'SENTETIK',
      releaseEconomicDate: '2026-09-01' })], '600.00'), INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(false)
    expect(decodeCustomerInstrumentAllocationPage(allocationPage([allocation({ currencyId: 'e1000000-0000-4000-8000-000000000001' })],
      '600.00'), INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(false)
    expect(decodeCustomerInstrumentAllocationPage({ ...page, unallocatedAmount: money('-1') }, INSTRUMENT_COMPANY, INSTRUMENT_ID).ok)
      .toBe(false)
    // One disclosure decision for the page: a visible face value with a masked remainder is not an answer.
    expect(decodeCustomerInstrumentAllocationPage({ ...page, unallocatedAmount: { disclosure: 'Redacted', money: null } },
      INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(false)
    expect(decodeCustomerInstrumentAllocationPage(allocationPage([allocation({ amount: '400.00' })], null),
      INSTRUMENT_COMPANY, INSTRUMENT_ID).ok).toBe(true)
  })

  it('shows every amount masked without the amount grant and still offers the allocation the server measures', async () => {
    vi.mocked(fetchOpenItems).mockResolvedValue({ type: 'ok-single', data: { companyId: INSTRUMENT_COMPANY, items: [],
      nextCursor: null } } as never)
    const page = allocationPage([allocation({ amount: { disclosure: 'Redacted', money: null } })], null)
    const { port } = recordingPort((method) => method === 'customerInstrumentAllocations' ? found(page) : NO_REPLY)
    const instrument = decodeCustomerInstrument(endorsed(), INSTRUMENT_COMPANY)
    if (!instrument.ok) throw new Error('fixture')
    renderFinance(<EndorsementAllocations instrument={instrument.value} />, { port })
    const section = await screen.findByRole('region', { name: ALLOCATION.title })
    expect(within(section).queryByText(/1\.000|400/)).toBeNull()
    expect(within(section).getByText(ALLOCATION.unallocated).nextElementSibling?.getAttribute('data-unallocated')).toBe('Redacted')
    within(section).getByRole('form', { name: ALLOCATION.submit })
  })

  it('keeps the first release payload, item version included, across an unknown answer', async () => {
    vi.mocked(fetchOpenItem).mockResolvedValueOnce({ type: 'ok-single', data: openItem({ version: '4' }) } as never)
      .mockResolvedValue({ type: 'ok-single', data: openItem({ version: '5' }) } as never)
    vi.mocked(fetchOpenItems).mockResolvedValue({ type: 'ok-single', data: { companyId: INSTRUMENT_COMPANY, items: [],
      nextCursor: null } } as never)
    const page = allocationPage([allocation()], '600.00')
    const { port, commands } = recordingPort((method) => method === 'customerInstrumentAllocations' ? found(page) : NO_REPLY)
    const instrument = decodeCustomerInstrument(endorsed(), INSTRUMENT_COMPANY)
    if (!instrument.ok) throw new Error('fixture')
    renderFinance(<EndorsementAllocations instrument={instrument.value} />, { port })
    const section = await screen.findByRole('region', { name: ALLOCATION.title })
    fireEvent.click(within(section).getByRole('button', { name: ALLOCATION.release }))
    const form = within(section).getByRole('form', { name: ALLOCATION.release })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.releaseReason), { target: { value: 'SENTETIK yanlış fatura' } })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.releaseDate), { target: { value: '2026-09-29' } })
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].request).toEqual({ allocationId: ALLOCATION_ID, expectedAllocationVersion: '1',
      expectedOpenItemVersion: '4', reason: 'SENTETIK yanlış fatura', economicDate: '2026-09-29' })
    await commands[0].resolve(NO_REPLY)
    await within(form).findByText('Sonuç bilinmiyor. Aynı işlem aynı anahtarla yeniden gönderilebilir.')
    // The item moved meanwhile (version 5): the resend is still the first request, under the same key.
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect(commands[1].request).toEqual(commands[0].request)
    expect(commands[1].key).toBe(commands[0].key)
    expect(vi.mocked(fetchOpenItem)).toHaveBeenCalledTimes(1)
  })
})
