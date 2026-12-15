/**
 * H-4 — the customer cheque / note list: bank and drawer columns, the server-side filters, the server footer per
 * currency, the empty / filtered-empty / loading / error states, and the entry / exit slip PDF buttons. Component/DOM
 * evidence only (the filters, footer and PDF are the backend's; SQL and HTTP are the relational acceptance tests).
 * SENTETIK data only.
 */

import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { CustomerInstrumentPortfolio } from './CustomerInstruments'
import { INSTRUMENT_COMPANY, INSTRUMENT_CURRENCY, instrumentBody, instrumentPageBody, instrumentTotalBody } from './customerInstrumentFixtures'
import { LIST_FILTER, LIST_FOOTER, LIST_TABLE_LABEL, PORTFOLIO_EMPTY, SLIP } from './customerInstrumentText'
import { AMOUNT_UNAVAILABLE } from './financeText'
import { NO_REPLY, body, found, recordingPort, renderFinance } from './testHarness'

const boundary = vi.hoisted(() => ({ capture: () => ({ actorId: 'SENTETIK-actor' }), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))

type ListRequest = { readonly cursor: string | null; readonly filter: Record<string, unknown> }

function listPort(answer: (request: ListRequest) => ReturnType<typeof found> | Promise<ReturnType<typeof found>>) {
  return recordingPort((method, _scope, request) => {
    if (method === 'listCustomerInstruments') return answer(request as ListRequest)
    return NO_REPLY
  })
}

function listRequests(reads: readonly { readonly method: string; readonly request: unknown }[]): ListRequest[] {
  return reads.filter((read) => read.method === 'listCustomerInstruments').map((read) => read.request as ListRequest)
}

afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  boundary.report.mockReset()
})

describe('CustomerInstrumentPortfolio — H-4 list', () => {
  it('shows the bank and drawer columns and the server footer per currency without adding anything', async () => {
    const second = instrumentBody({
      id: 'c1000000-0000-4000-8000-000000000002', serialNumber: 'SENTETIK-CEK-2', drawer: 'SENTETIK İkinci Keşideci',
      bankName: 'SENTETIK Beta Bankası', branchName: 'SENTETIK Şube',
    })
    // The footer is the server's: 7 instruments, 7.777,77 and a remaining 7.000,00 although only two rows are on this page.
    const { port } = listPort(() => found(instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody(), second], [
      instrumentTotalBody({
        count: 7,
        amount: { disclosure: 'Visible', money: { amount: '7777.77', currencyId: INSTRUMENT_CURRENCY } },
        remaining: { disclosure: 'Visible', money: { amount: '7000.00', currencyId: INSTRUMENT_CURRENCY } },
      }),
    ])))
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port, router: true })

    const table = await screen.findByRole('table', { name: LIST_TABLE_LABEL })
    within(table).getByRole('columnheader', { name: 'Banka' })
    within(table).getByRole('columnheader', { name: 'Keşideci / borçlu' })
    const row = within(table).getByRole('cell', { name: 'SENTETIK-CEK-2' }).closest('tr') as HTMLElement
    within(row).getByText('SENTETIK İkinci Keşideci')
    within(row).getByText('SENTETIK Beta Bankası / SENTETIK Şube')

    const footer = screen.getByRole('table', { name: LIST_FOOTER.label })
    const totalRow = within(footer).getAllByRole('row')[1]
    within(totalRow).getByText('7')
    within(totalRow).getByText('7.777,77')
    within(footer).getByRole('columnheader', { name: LIST_FOOTER.remaining })
    within(totalRow).getByText('7.000,00')
    screen.getByText(LIST_FOOTER.notice)
  })

  it('shows a remaining sum the server could not answer as unavailable, never as a number', async () => {
    const { port } = listPort(() => found(instrumentPageBody(INSTRUMENT_COMPANY, [instrumentBody()], [
      instrumentTotalBody({ remaining: { disclosure: 'Unavailable', money: null } }),
    ])))
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port, router: true })
    const footer = await screen.findByRole('table', { name: LIST_FOOTER.label })
    const cell = footer.querySelector('[data-footer-remaining]') as HTMLElement
    expect(cell.getAttribute('data-amount-kind')).toBe('unavailable')
    expect(cell.textContent).toBe(AMOUNT_UNAVAILABLE)
  })

  it('sends the filters to the server, shows the filtered-empty state apart from the empty one, and clears them', async () => {
    const { port, reads } = listPort(() => found(instrumentPageBody(INSTRUMENT_COMPANY, [], [])))
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port, router: true })
    // No filter: the plain empty portfolio.
    await screen.findByText(PORTFOLIO_EMPTY)

    const form = screen.getByRole('form', { name: LIST_FILTER.title })
    fireEvent.change(within(form).getByLabelText(LIST_FILTER.dueFrom), { target: { value: '2026-11-01' } })
    fireEvent.change(within(form).getByLabelText(LIST_FILTER.dueTo), { target: { value: '2026-11-30' } })
    fireEvent.change(within(form).getByLabelText(LIST_FILTER.status), { target: { value: 'AtBankForCollection' } })
    fireEvent.change(within(form).getByLabelText(LIST_FILTER.bank), { target: { value: '  SENTETIK Beta  ' } })
    fireEvent.click(within(form).getByRole('button', { name: LIST_FILTER.apply }))

    await waitFor(() => expect(listRequests(reads).at(-1)).toEqual({
      cursor: null,
      filter: { dueFrom: '2026-11-01', dueTo: '2026-11-30', status: 'AtBankForCollection', bankName: 'SENTETIK Beta' },
    }))
    // A filter matching nothing is "no result for the filter", not "no instrument".
    const filteredEmpty = await screen.findByText('Sonuç yok — çek/senet listesi')
    expect(filteredEmpty.closest('[data-state]')?.getAttribute('data-state')).toBe('empty-filtered')
    expect(screen.queryByText(PORTFOLIO_EMPTY)).toBeNull()

    fireEvent.click(within(form).getByRole('button', { name: LIST_FILTER.clear }))
    await waitFor(() => expect(listRequests(reads).at(-1)).toEqual({
      cursor: null, filter: { dueFrom: null, dueTo: null, status: null, bankName: null },
    }))
    await screen.findByText(PORTFOLIO_EMPTY)
  })

  it('refuses a reversed due range on the screen without asking the server', async () => {
    const { port, reads } = listPort(() => found(instrumentPageBody(INSTRUMENT_COMPANY)))
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port, router: true })
    await screen.findByRole('table', { name: LIST_TABLE_LABEL })
    const before = listRequests(reads).length
    const form = screen.getByRole('form', { name: LIST_FILTER.title })
    fireEvent.change(within(form).getByLabelText(LIST_FILTER.dueFrom), { target: { value: '2026-12-01' } })
    fireEvent.change(within(form).getByLabelText(LIST_FILTER.dueTo), { target: { value: '2026-11-01' } })
    fireEvent.click(within(form).getByRole('button', { name: LIST_FILTER.apply }))
    await within(form).findByText(LIST_FILTER.invalidRange)
    expect(listRequests(reads).length).toBe(before)
  })

  it('shows loading while the server has not answered, and a malformed page (no footer) as an unexpected answer', async () => {
    let release: (() => void) | null = null
    const pending = listPort(() => new Promise((resolve) => {
      release = () => resolve(found(instrumentPageBody(INSTRUMENT_COMPANY)))
    }))
    const first = renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port: pending.port, router: true })
    const loading = await screen.findByText('Yükleniyor — çek/senet portföyü')
    expect(loading.closest('[data-state]')?.getAttribute('data-state')).toBe('initial-loading')
    await waitFor(() => expect(release).not.toBeNull())
    release!()
    await screen.findByRole('table', { name: LIST_TABLE_LABEL })
    first.unmount()

    const malformed = listPort(() => found({ companyId: INSTRUMENT_COMPANY, items: [instrumentBody()], nextCursor: null }))
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port: malformed.port, router: true })
    const error = await screen.findByText('Beklenmeyen yanıt — çek/senet portföyü')
    expect(error.closest('[data-state]')?.getAttribute('data-state')).toBe('malformed-response')
    expect(screen.queryByRole('table', { name: LIST_TABLE_LABEL })).toBeNull()
  })

  it('shows a network failure with a retry that asks the server again', async () => {
    let answer = NO_REPLY
    const { port, reads } = listPort(() => answer as ReturnType<typeof found>)
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port, router: true })
    const failure = await screen.findByText('Sunucuya ulaşılamadı — çek/senet portföyü')
    const block = failure.closest('[data-state]') as HTMLElement
    expect(block.getAttribute('data-state')).toBe('network-error')
    expect(screen.queryByRole('table', { name: LIST_TABLE_LABEL })).toBeNull()
    const before = listRequests(reads).length
    answer = body({ outcome: 'Found', resource: instrumentPageBody(INSTRUMENT_COMPANY) })
    fireEvent.click(within(block).getByRole('button', { name: 'Tekrar dene' }))
    await screen.findByRole('table', { name: LIST_TABLE_LABEL })
    expect(listRequests(reads).length).toBeGreaterThan(before)
  })
})

describe('CustomerInstrumentPortfolio — H-4 slip PDF', () => {
  function stubPdf(response: () => Response) {
    const fetchMock = vi.fn(async () => response())
    vi.stubGlobal('fetch', fetchMock)
    const created = vi.fn(() => 'blob:sentetik')
    const revoked = vi.fn()
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: created, revokeObjectURL: revoked }))
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    return { fetchMock, click }
  }

  async function renderList() {
    const { port } = listPort(() => found(instrumentPageBody(INSTRUMENT_COMPANY)))
    renderFinance(<CustomerInstrumentPortfolio selectedId={null} onSelect={() => {}} />, { port, router: true })
    await screen.findByRole('table', { name: LIST_TABLE_LABEL })
    const slip = screen.getByRole('region', { name: SLIP.title })
    return slip
  }

  it('asks the server for the entry and exit slips of the range and saves the server file', async () => {
    const { fetchMock, click } = stubPdf(() => new Response(new Blob(['%PDF-1.7 SENTETIK'], { type: 'application/pdf' }), {
      status: 200,
      headers: {
        'Content-Type': 'application/pdf',
        'Content-Disposition': "attachment; filename=\"x.pdf\"; filename*=UTF-8''Cek_Giris_Bordrosu_20260901-20260930.pdf",
      },
    }))
    const slip = await renderList()
    fireEvent.change(within(slip).getByLabelText(SLIP.from), { target: { value: '2026-09-01' } })
    fireEvent.change(within(slip).getByLabelText(SLIP.to), { target: { value: '2026-09-30' } })
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.entry }))
    await within(slip).findByText(SLIP.saved('Cek_Giris_Bordrosu_20260901-20260930.pdf'))
    expect(click).toHaveBeenCalledTimes(1)
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toBe('/api/v1/finance/customer-instruments/slip-pdf?direction=Entry&from=2026-09-01&to=2026-09-30')
    expect((init.headers as Record<string, string>)['X-Company-Id']).toBe(INSTRUMENT_COMPANY)

    fireEvent.click(within(slip).getByRole('button', { name: SLIP.exit }))
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
    expect((fetchMock.mock.calls[1] as unknown as [string])[0])
      .toBe('/api/v1/finance/customer-instruments/slip-pdf?direction=Exit&from=2026-09-01&to=2026-09-30')
  })

  it('refuses an incomplete or reversed range without a request and says why the server refused', async () => {
    let status = 403
    let code: string | null = null
    const { fetchMock } = stubPdf(() => new Response(JSON.stringify(code === null ? {} : { code }), {
      status, headers: { 'Content-Type': 'application/problem+json' },
    }))
    const slip = await renderList()
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.entry }))
    await within(slip).findByText(SLIP.invalid)
    fireEvent.change(within(slip).getByLabelText(SLIP.from), { target: { value: '2026-10-01' } })
    fireEvent.change(within(slip).getByLabelText(SLIP.to), { target: { value: '2026-09-01' } })
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.exit }))
    await within(slip).findByText(SLIP.invalid)
    expect(fetchMock).not.toHaveBeenCalled()

    fireEvent.change(within(slip).getByLabelText(SLIP.to), { target: { value: '2026-10-31' } })
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.entry }))
    await within(slip).findByText(SLIP.denied)

    status = 422
    code = 'finance_customer_instrument_slip_too_many_lines'
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.entry }))
    await within(slip).findByText(SLIP.tooMany)

    status = 503
    code = null
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.exit }))
    await within(slip).findByText(SLIP.unavailable)
  })

  it('reports a 401 or 403 slip answer to the shell auth boundary with the snapshot taken before the request', async () => {
    let status = 401
    const { fetchMock } = stubPdf(() => new Response(null, { status }))
    const slip = await renderList()
    fireEvent.change(within(slip).getByLabelText(SLIP.from), { target: { value: '2026-09-01' } })
    fireEvent.change(within(slip).getByLabelText(SLIP.to), { target: { value: '2026-09-30' } })
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.entry }))
    await within(slip).findByText(SLIP.unauthenticated)
    expect(boundary.report).toHaveBeenCalledWith(401, { actorId: 'SENTETIK-actor' })

    status = 403
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.exit }))
    await within(slip).findByText(SLIP.denied)
    expect(boundary.report).toHaveBeenLastCalledWith(403, { actorId: 'SENTETIK-actor' })

    // Any other refusal is the slip's own message, not the shell's.
    status = 503
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.exit }))
    await within(slip).findByText(SLIP.unavailable)
    expect(boundary.report).toHaveBeenCalledTimes(2)
    expect(fetchMock).toHaveBeenCalledTimes(3)
  })

  it('does not save an answer that is not a PDF', async () => {
    const { click } = stubPdf(() => new Response('<html>SENTETIK</html>', { status: 200, headers: { 'Content-Type': 'text/html' } }))
    const slip = await renderList()
    fireEvent.change(within(slip).getByLabelText(SLIP.from), { target: { value: '2026-09-01' } })
    fireEvent.change(within(slip).getByLabelText(SLIP.to), { target: { value: '2026-09-30' } })
    fireEvent.click(within(slip).getByRole('button', { name: SLIP.entry }))
    await within(slip).findByText(SLIP.failed)
    expect(click).not.toHaveBeenCalled()
  })
})
