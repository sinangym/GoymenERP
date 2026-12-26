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
import { ALLOCATION, EVIDENCE, OVERDUE, RELEASE_KIND_LABEL } from './customerInstrumentText'
import { NO_REPLY, body, found, recordingPort, renderFinance } from './testHarness'
import { TURKISH_LIRA_CURRENCY_ID, crossAmountCurrencies } from './currencyCodes'

vi.mock('./openItemReadHttp', () => ({ fetchOpenItems: vi.fn(), fetchOpenItem: vi.fn() }))

const SECOND_ID = 'c1000000-0000-4000-8000-000000000002'
const OPEN_ITEM = 'd1000000-0000-4000-8000-000000000001'
const ALLOCATION_ID = 'd2000000-0000-4000-8000-000000000002'
const TRY_CURRENCY = TURKISH_LIRA_CURRENCY_ID
const CROSS_ITEM = 'd1000000-0000-4000-8000-00000000000f'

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

/** FNS-D276: fill one selected instrument's evidence block (its own fieldset, named by the serial). */
function fillEvidence(panel: HTMLElement, serial: string, reference: string) {
  const group = within(panel).getByRole('group', { name: EVIDENCE.itemLegend(serial) })
  fireEvent.change(within(group).getByLabelText(EVIDENCE.kind), { target: { value: 'BankStatementLine' } })
  fireEvent.change(within(group).getByLabelText(EVIDENCE.reference), { target: { value: ` ${reference} ` } })
  fireEvent.change(within(group).getByLabelText(EVIDENCE.documentOn), { target: { value: '2026-10-19' } })
}

function evidence(reference: string) {
  return { kind: 'BankStatementLine', reference, documentOn: '2026-10-19' }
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
    itemCurrencyId: null, itemAmount: null, exchangeRate: null, rateDay: null, allocationPartyId: null,
    allocationAccountId: null,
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
    // FNS-D276: nothing leaves while a selected instrument has no document.
    fillEvidence(panel, 'SENTETIK-CEK-1', 'SENTETIK-EKSTRE-1')
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await within(panel).findByText(`SENTETIK-CEK-2: ${EVIDENCE.required}`)
    expect(commands).toHaveLength(0)
    fillEvidence(panel, 'SENTETIK-CEK-2', 'SENTETIK-EKSTRE-2')
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].method).toBe('settleEndorsements')
    expect(commands[0].request).toEqual({
      occurredOn: '2026-10-20',
      items: [{ instrumentId: INSTRUMENT_ID, expectedVersion: '2', evidence: evidence('SENTETIK-EKSTRE-1') },
        { instrumentId: SECOND_ID, expectedVersion: '2', evidence: evidence('SENTETIK-EKSTRE-2') }],
      note: null,
    })

    // No answer: the same key AND the first request are sent again (#1292 review P3-1); the inputs are frozen meanwhile.
    await commands[0].resolve(NO_REPLY)
    await within(panel).findByText('Sonuç bilinmiyor. Yeni işlem başlatmayın; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.')
    expect(within(panel).getByRole('checkbox', { name: OVERDUE.selectAll })).toHaveProperty('disabled', true)
    expect(within(panel).getByRole('checkbox', { name: `${OVERDUE.select}: SENTETIK-CEK-2` })).toHaveProperty('disabled', true)
    expect(within(panel).getByLabelText(OVERDUE.occurredOn)).toHaveProperty('readOnly', true)
    expect(within(panel).getByLabelText(OVERDUE.note)).toHaveProperty('readOnly', true)
    expect(within(within(panel).getByRole('group', { name: EVIDENCE.itemLegend('SENTETIK-CEK-1') }))
      .getByLabelText(EVIDENCE.reference)).toHaveProperty('readOnly', true)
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
    fillEvidence(panel, 'SENTETIK-CEK-1', 'SENTETIK-EKSTRE-1')
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))

    items = []
    await commands[0].resolve(bulkResult([settledItem(INSTRUMENT_ID, 'SENTETIK-CEK-1')]))
    await within(panel).findByText(OVERDUE.empty)
    const result = within(panel).getByRole('status', { name: OVERDUE.resultTitle })
    expect(within(result).getAllByRole('listitem').map((line) => line.textContent))
      .toEqual([`SENTETIK-CEK-1: ${OVERDUE.succeeded}`])
  })

  it('clears the bulk result when the as-of day changes (#1292 review A P3)', async () => {
    const items = [endorsed({ serialNumber: 'SENTETIK-CEK-1' })]
    const { port, commands } = overduePort(() => items)
    renderFinance(<OverdueEndorsementsPanel />, { port })
    const panel = await screen.findByRole('region', { name: OVERDUE.title })
    await within(panel).findByRole('table', { name: OVERDUE.caption })
    fireEvent.click(within(panel).getByRole('checkbox', { name: OVERDUE.selectAll }))
    fillEvidence(panel, 'SENTETIK-CEK-1', 'SENTETIK-EKSTRE-1')
    fireEvent.click(within(panel).getByRole('button', { name: OVERDUE.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))
    await commands[0].resolve(bulkResult([refusedItem(INSTRUMENT_ID, 'VersionConflict', 'version_conflict')]))
    await screen.findByRole('status', { name: OVERDUE.resultTitle })

    fireEvent.change(within(panel).getByLabelText(OVERDUE.asOf), { target: { value: '2026-11-30' } })
    await waitFor(() => expect(screen.queryByRole('status', { name: OVERDUE.resultTitle })).toBeNull())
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
      items: [openItem(), openItem({ id: CROSS_ITEM, currencyId: TRY_CURRENCY }),
        openItem({ id: 'd1000000-0000-4000-8000-00000000000e', direction: 'Payable' })],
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
    // The customer's open receivable items are offered — P2-f1d: another currency too (a cross-currency allocation);
    // a payable item never.
    expect(within(select).getAllByRole('option')).toHaveLength(3)
    expect(within(form).queryByLabelText(ALLOCATION.amountCurrency)).toBeNull()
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
    // A same-currency allocation names no amount currency (its idempotency hash stays the P2-f1c one).
    expect('amountCurrencyId' in request).toBe(false)

    await commands[0].resolve(NO_REPLY)
    await within(form).findByText('Sonuç bilinmiyor. Yeni işlem başlatmayın; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.')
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

  it('allocates to an item in another currency with the foreign amount currency the user names (P2-f1d madde 1)', async () => {
    vi.mocked(fetchOpenItems).mockResolvedValue({ type: 'ok-single', data: { companyId: INSTRUMENT_COMPANY,
      items: [openItem({ id: CROSS_ITEM, currencyId: TRY_CURRENCY, version: '7' })], nextCursor: null } } as never)
    const cross = allocation({ id: 'd2000000-0000-4000-8000-000000000009', amount: '100.00', itemCurrencyId: TRY_CURRENCY,
      itemAmount: { disclosure: 'Visible', money: { amount: '3512.34', currencyId: TRY_CURRENCY } },
      exchangeRate: '35.1234', rateDay: '2026-09-26', openItemId: CROSS_ITEM })
    const page = allocationPage([cross], '900.00')
    const { port, commands } = recordingPort((method) => method === 'customerInstrumentAllocations' ? found(page) : NO_REPLY)
    const instrument = decodeCustomerInstrument(endorsed(), INSTRUMENT_COMPANY)
    if (!instrument.ok) throw new Error('fixture')
    renderFinance(<EndorsementAllocations instrument={instrument.value} />, { port })
    const section = await screen.findByRole('region', { name: ALLOCATION.title })
    // The server's item side and rate are shown as given, never converted here.
    const itemSide = within(section).getByText(/kur 35\.1234 \(2026-09-26\)/)
    expect(itemSide.getAttribute('data-item-currency')).toBe(TRY_CURRENCY)
    expect(itemSide.textContent).toContain('3.512,34')

    const form = within(section).getByRole('form', { name: ALLOCATION.submit })
    const select = within(form).getByLabelText(ALLOCATION.openItem) as HTMLSelectElement
    await waitFor(() => expect(select.disabled).toBe(false))
    fireEvent.change(select, { target: { value: CROSS_ITEM } })
    const currency = within(form).getByLabelText(ALLOCATION.amountCurrency) as HTMLSelectElement
    expect(within(currency).getAllByRole('option').map((option) => (option as HTMLOptionElement).value))
      .toEqual(['', INSTRUMENT_CURRENCY])
    fireEvent.change(within(form).getByLabelText(ALLOCATION.amount), { target: { value: '100,00' } })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.date), { target: { value: '2026-09-28' } })
    fireEvent.change(within(form).getByLabelText(ALLOCATION.reason), { target: { value: 'SENTETIK dövizli kapama' } })
    // Without the amount's currency nothing leaves.
    fireEvent.click(within(form).getByRole('button', { name: ALLOCATION.submit }))
    await within(form).findByText('Alanları kontrol edin.')
    expect(commands).toHaveLength(0)
    fireEvent.change(currency, { target: { value: INSTRUMENT_CURRENCY } })
    fireEvent.click(within(form).getByRole('button', { name: ALLOCATION.submit }))
    await waitFor(() => expect(commands).toHaveLength(1))
    expect(commands[0].request).toMatchObject({ openItemId: CROSS_ITEM, expectedOpenItemVersion: '7', amount: '100.00',
      amountCurrencyId: INSTRUMENT_CURRENCY })
    // A missing endorsement-day rate is the server's refusal, in the user's words.
    await commands[0].resolve(body({ outcome: 'ValidationFailed', resource: null, isReplay: false,
      originalCorrelationId: 'SENTETIK', issues: [{ field: 'amountCurrencyId', code: 'finance_allocation_rate_unavailable' }] }))
    await within(form).findByText(/Ciro gününün TCMB döviz satış kuru bulunamadı/)
  })

  it('refuses a cross-currency or beneficiary shape the stored checks forbid (P2-f1d)', () => {
    const cross = { itemCurrencyId: TRY_CURRENCY, exchangeRate: '35.1234', rateDay: '2026-09-26',
      itemAmount: { disclosure: 'Visible', money: { amount: '3512.34', currencyId: TRY_CURRENCY } } }
    const decode = (overrides: Record<string, unknown>) =>
      decodeCustomerInstrumentAllocationPage(allocationPage([allocation(overrides)], '600.00'), INSTRUMENT_COMPANY,
        INSTRUMENT_ID).ok
    expect(decode(cross)).toBe(true)
    // All four or none; never the instrument's own currency; the item side in the item's currency, same disclosure.
    expect(decode({ ...cross, rateDay: null })).toBe(false)
    expect(decode({ exchangeRate: '35.1234' })).toBe(false)
    expect(decode({ ...cross, itemCurrencyId: INSTRUMENT_CURRENCY,
      itemAmount: { disclosure: 'Visible', money: { amount: '1', currencyId: INSTRUMENT_CURRENCY } } })).toBe(false)
    expect(decode({ ...cross, itemAmount: money('3512.34') })).toBe(false)
    expect(decode({ ...cross, itemAmount: { disclosure: 'Redacted', money: null } })).toBe(false)
    expect(decode({ ...cross, exchangeRate: '0' })).toBe(false)
    // A beneficiary is both ids or neither.
    expect(decode({ allocationPartyId: SUPPLIER_PARTY, allocationAccountId: SUPPLIER_ACCOUNT })).toBe(true)
    expect(decode({ allocationPartyId: SUPPLIER_PARTY })).toBe(false)
    expect(decode({ allocationAccountId: SUPPLIER_ACCOUNT })).toBe(false)
    // A view without the new keys is not this contract.
    const legacy = allocation() as Record<string, unknown>
    delete legacy.rateDay
    expect(decodeCustomerInstrumentAllocationPage(allocationPage([legacy], '600.00'), INSTRUMENT_COMPANY, INSTRUMENT_ID).ok)
      .toBe(false)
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
    await within(form).findByText('Sonuç bilinmiyor. Yeni işlem başlatmayın; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.')
    // The item moved meanwhile (version 5): the resend is still the first request, under the same key.
    fireEvent.click(within(form).getByRole('button', { name: 'Onayla' }))
    await waitFor(() => expect(commands).toHaveLength(2))
    expect(commands[1].request).toEqual(commands[0].request)
    expect(commands[1].key).toBe(commands[0].key)
    expect(vi.mocked(fetchOpenItem)).toHaveBeenCalledTimes(1)
  })
})

describe('Cross-currency amount side (#1306 review P3)', () => {
  it('offers only the foreign side of a TRY / foreign pair, and both sides of two foreign currencies (the server refuses those)', () => {
    const foreign = 'f1000000-0000-4000-8000-000000000001'
    const other = 'f2000000-0000-4000-8000-000000000002'
    expect(crossAmountCurrencies(foreign, TURKISH_LIRA_CURRENCY_ID)).toEqual([foreign])
    expect(crossAmountCurrencies(TURKISH_LIRA_CURRENCY_ID, foreign)).toEqual([foreign])
    expect(crossAmountCurrencies(TURKISH_LIRA_CURRENCY_ID.toUpperCase(), foreign)).toEqual([foreign])
    expect(crossAmountCurrencies(foreign, other)).toEqual([foreign, other])
  })
})
