/**
 * FX-E (Muhasebe > Cari Hesaplar): the realized exchange difference report — read only when asked, the server's
 * figures as they came, the notes, the stated refusals, the failure states and the Excel sheets. Component evidence
 * only (SENTETIK).
 */

import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { LEDGER_ACCOUNT, LEDGER_PARTY } from './partyLedgerFixtures'
import { RealizedExchangeReport } from './RealizedExchangeReport'
import { EXCHANGE_FROM_DAY, EXCHANGE_TO_DAY, exchangeReport } from './realizedExchangeFixtures'
import { REALIZED_EXCHANGE_RANGE_INVALID_CODE, REALIZED_EXCHANGE_TOO_MANY_CODE } from './realizedExchangeHttp'
import {
  EXCHANGE_DOWNLOAD_CANDIDATES,
  EXCHANGE_DOWNLOAD_FAILED,
  EXCHANGE_EMPTY,
  EXCHANGE_FORBIDDEN,
  EXCHANGE_FROM,
  EXCHANGE_LATE_ENTRY_NOTE,
  EXCHANGE_RANGE_INVALID,
  EXCHANGE_REFUSED_RANGE,
  EXCHANGE_REFUSED_TOO_MANY,
  EXCHANGE_SHOW,
  EXCHANGE_TO,
  EXCHANGE_VAT_NOTE,
} from './realizedExchangeText'
import { COMPANY_A, renderFinance } from './testHarness'

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
const saved = vi.hoisted(() => ({ save: vi.fn() }))
vi.mock('../sales/orderPdf', async (original) => ({
  ...(await original<typeof import('../sales/orderPdf')>()),
  saveOrderPdf: saved.save,
}))

const LABEL = 'C-100 - SENTETIK Alici'
const LABELS = new Map([[`${LEDGER_PARTY}:${LEDGER_ACCOUNT}`, LABEL]])

function reply(body: unknown, status = 200) {
  const fetchMock = vi.fn(async (..._args: unknown[]) => new Response(JSON.stringify(body), {
    status, headers: { 'Content-Type': 'application/json' },
  }))
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

function show() {
  renderFinance(<RealizedExchangeReport companyId={COMPANY_A} labels={LABELS} />, { port: null })
  fireEvent.change(screen.getByLabelText(EXCHANGE_FROM), { target: { value: EXCHANGE_FROM_DAY } })
  fireEvent.change(screen.getByLabelText(EXCHANGE_TO), { target: { value: EXCHANGE_TO_DAY } })
  fireEvent.click(screen.getByRole('button', { name: EXCHANGE_SHOW }))
}

afterEach(() => {
  vi.unstubAllGlobals()
  boundary.report.mockClear()
  saved.save.mockClear()
})

describe('RealizedExchangeReport', () => {
  it('reads nothing until asked and always shows the late-entry and VAT notes', () => {
    const fetchMock = reply(exchangeReport())
    renderFinance(<RealizedExchangeReport companyId={COMPANY_A} labels={LABELS} />, { port: null })
    expect(screen.getByText(EXCHANGE_LATE_ENTRY_NOTE)).toBeTruthy()
    expect(screen.getByText(EXCHANGE_VAT_NOTE)).toBeTruthy()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('shows the server lines, pending and reversed lines and candidates as they came', async () => {
    const fetchMock = reply(exchangeReport())
    show()

    const lines = await screen.findByRole('table', { name: 'Hesaplanan satırlar' })
    expect(lines.textContent).toContain(LABEL)
    expect(lines.textContent).toContain('3.450,00')
    expect(lines.textContent).toContain('50,00')
    expect(lines.textContent).toContain('Kur farkı geliri')
    expect(screen.getByRole('table', { name: 'Tamamlanmayı bekleyen satırlar' }).textContent).toContain('Kur bekleniyor')
    expect(screen.getByRole('table', { name: 'Geri alınan satırlar' }).textContent).toContain('07.12.2026')
    expect(screen.getByRole('table', { name: 'Kur farkı faturası adayları' }).textContent).toContain('Tahsilat')
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toContain(`from=${EXCHANGE_FROM_DAY}&to=${EXCHANGE_TO_DAY}`)
    expect((init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY_A)
  })

  it('names an account it does not know by its reference, never a guess', async () => {
    reply(exchangeReport())
    renderFinance(<RealizedExchangeReport companyId={COMPANY_A} labels={new Map()} />, { port: null })
    fireEvent.change(screen.getByLabelText(EXCHANGE_FROM), { target: { value: EXCHANGE_FROM_DAY } })
    fireEvent.change(screen.getByLabelText(EXCHANGE_TO), { target: { value: EXCHANGE_TO_DAY } })
    fireEvent.click(screen.getByRole('button', { name: EXCHANGE_SHOW }))
    const lines = await screen.findByRole('table', { name: 'Hesaplanan satırlar' })
    expect(lines.textContent).toContain(`Cari ref. …${LEDGER_PARTY.slice(-8)}`)
  })

  it('says an empty range is empty', async () => {
    reply(exchangeReport({ lines: [], pending: [], reversed: [], candidates: [], gainTry: '0.00' }))
    show()
    expect(await screen.findByText(EXCHANGE_EMPTY)).toBeTruthy()
  })

  it('refuses a reversed range on the screen without a read', () => {
    const fetchMock = reply(exchangeReport())
    renderFinance(<RealizedExchangeReport companyId={COMPANY_A} labels={LABELS} />, { port: null })
    fireEvent.change(screen.getByLabelText(EXCHANGE_FROM), { target: { value: EXCHANGE_TO_DAY } })
    fireEvent.change(screen.getByLabelText(EXCHANGE_TO), { target: { value: EXCHANGE_FROM_DAY } })
    fireEvent.click(screen.getByRole('button', { name: EXCHANGE_SHOW }))
    expect(screen.getByRole('alert').textContent).toBe(EXCHANGE_RANGE_INVALID)
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it.each([
    [REALIZED_EXCHANGE_RANGE_INVALID_CODE, EXCHANGE_REFUSED_RANGE],
    [REALIZED_EXCHANGE_TOO_MANY_CODE, EXCHANGE_REFUSED_TOO_MANY],
  ])('states the %s refusal', async (code, text) => {
    reply({ code, title: 'x', status: 422 }, 422)
    show()
    expect((await screen.findByRole('alert')).textContent).toBe(text)
  })

  it('treats any other 422 as malformed, not as a refusal', async () => {
    reply({ code: 'something_else' }, 422)
    show()
    await waitFor(() => expect(screen.queryByRole('table')).toBeNull())
    expect(screen.queryByText(EXCHANGE_REFUSED_RANGE)).toBeNull()
    expect(await screen.findByRole('button', { name: /tekrar|Tekrar/ })).toBeTruthy()
  })

  it('reports a 403 to the auth boundary and says the report is not visible', async () => {
    reply({}, 403)
    show()
    expect(await screen.findByText(EXCHANGE_FORBIDDEN)).toBeTruthy()
    expect(boundary.report).toHaveBeenCalledWith(403, { token: 1 })
  })

  it('fails closed on a report of another company', async () => {
    reply(exchangeReport({ companyId: 'bbbbbbbb-0000-4000-8000-000000000002' }))
    show()
    await waitFor(() => expect(screen.queryByText('Kur farkı raporu hesaplanıyor...')).toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('saves the server sheet under its file name and says when it could not', async () => {
    reply(exchangeReport())
    show()
    await screen.findByRole('table', { name: 'Hesaplanan satırlar' })
    const xlsx = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
    const fetchMock = vi.fn(async (..._args: unknown[]) => new Response(new Blob(['PK']), {
      status: 200,
      headers: { 'Content-Type': xlsx, 'Content-Disposition': 'attachment; filename="kur-farki-adaylari.xlsx"' },
    }))
    vi.stubGlobal('fetch', fetchMock)
    fireEvent.click(screen.getByRole('button', { name: EXCHANGE_DOWNLOAD_CANDIDATES }))
    expect(await screen.findByText('kur-farki-adaylari.xlsx indirildi.')).toBeTruthy()
    expect(String(fetchMock.mock.calls[0][0])).toContain('list=candidates')
    expect(saved.save).toHaveBeenCalledTimes(1)

    vi.stubGlobal('fetch', vi.fn(async () => new Response('{}', { status: 503 })))
    fireEvent.click(screen.getByRole('button', { name: EXCHANGE_DOWNLOAD_CANDIDATES }))
    expect(await screen.findByText(EXCHANGE_DOWNLOAD_FAILED)).toBeTruthy()
    expect(saved.save).toHaveBeenCalledTimes(1)
  })
})
