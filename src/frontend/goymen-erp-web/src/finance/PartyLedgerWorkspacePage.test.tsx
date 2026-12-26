/**
 * B-05 (KLN-D3): the party-ledger workspace opened from Muhasebe > Cari Hesaplar and Cari > Cari Hesap Takibi — the
 * Cari search-and-choose box, the address that carries the choice, and the existing ledger and balance card underneath.
 * Component evidence only (SENTETIK).
 */

import { fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { PartyLedgerWorkspacePage } from './PartyLedgerWorkspacePage'
import { ITEMS_EMPTY } from './partyAccountsText'
import { LEDGER_ACCOUNT, LEDGER_PARTY, LEDGER_TRY, ledgerBody } from './partyLedgerFixtures'
import { WORKSPACE_PICK_LABEL, WORKSPACE_TITLE_CARI } from './partyLedgerText'
import { PARTY_PICKER_TEXT } from '../cari/partyPickerText'
import { COMPANY_A, found, recordingPort, renderFinance } from './testHarness'

function counterparties(items: unknown[], status = 200) {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({
    items,
    nextCursor: null,
    hasMore: false,
    totalCount: null,
    countScope: null,
  }), { status, headers: { 'Content-Type': 'application/json' } })))
}

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))

function counterpartiesSpy(items: unknown[]) {
  const fetchMock = vi.fn(async (..._args: unknown[]) => new Response(JSON.stringify({
    items, nextCursor: null, hasMore: false, totalCount: null, countScope: null,
  }), { status: 200, headers: { 'Content-Type': 'application/json' } }))
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const PARTY_ROW = {
  id: LEDGER_PARTY,
  code: 'C-100',
  kind: 1,
  legalName: 'SENTETIK Alici',
  tradeName: null,
  isActive: true,
  version: 1,
  companyAccounts: [{ id: LEDGER_ACCOUNT, companyId: COMPANY_A, roles: 1, isActive: true, version: 1 }],
}

const balance = {
  companyId: COMPANY_A, partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, currencies: [],
}

afterEach(() => {
  vi.unstubAllGlobals()
  boundary.report.mockClear()
})

describe('party ledger workspace (B-05)', () => {
  const box = () => screen.getByRole('combobox', { name: WORKSPACE_PICK_LABEL }) as HTMLInputElement

  it('searches the Cari list on the server and opens the chosen account in the ledger under the same address', async () => {
    const user = userEvent.setup()
    const fetchMock = counterpartiesSpy([PARTY_ROW])
    const { port, reads } = recordingPort((method) => method === 'partyBalance' ? found(balance) : found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />,
      { port, router: true })

    expect(screen.getByRole('heading', { name: WORKSPACE_TITLE_CARI })).toBeTruthy()
    await user.type(box(), 'Alici{Enter}')
    await waitFor(() => expect(fetchMock.mock.calls.some((call) => String(call[0]).includes('q=Alici'))).toBe(true))
    // Nothing is read before an account is chosen.
    expect(reads).toEqual([])

    await user.click(await screen.findByRole('option', { name: 'C-100 - SENTETIK Alici' }))
    await waitFor(() => expect(reads.find((read) => read.method === 'partyBalance')?.request)
      .toEqual({ partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT }))
    expect(reads.some((read) => read.method === 'partyLedger')).toBe(true)
    expect(box().value).toBe('C-100 - SENTETIK Alici')
    expect(box().getAttribute('data-value')).toBe(`${LEDGER_PARTY}|${LEDGER_ACCOUNT}`)
  })

  it('says no account matches and reads no ledger', async () => {
    const user = userEvent.setup()
    counterparties([])
    const { port, reads } = recordingPort(() => found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/muhasebe/cari-hesaplar" title="Cari Hesaplar" />,
      { port, router: true })

    await user.click(box())
    expect((await screen.findAllByText(PARTY_PICKER_TEXT.picker.empty)).length).toBeGreaterThan(0)
    expect(reads).toEqual([])
  })

  it.each([
    [401, 'Oturum sonlandı', false],
    [403, 'Yetkiniz yok', false],
    [503, 'Servis geçici olarak kullanılamıyor', true],
  ])('shows a distinct state for an account list answered %i and reports 401/403 to the boundary', async (status, title, retry) => {
    counterparties([], status)
    const { port, reads } = recordingPort(() => found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />,
      { port, router: true })

    expect(await screen.findByText(new RegExp(title))).toBeTruthy()
    expect(Boolean(screen.queryByRole('button', { name: /tekrar/i }))).toBe(retry)
    expect(boundary.report).toHaveBeenCalledTimes(status === 401 || status === 403 ? 1 : 0)
    expect(reads).toEqual([])
  })

  it('says the response is unexpected when the list does not match the contract, and retries', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ items: 'x' }), {
      status: 200, headers: { 'Content-Type': 'application/json' },
    }))
    vi.stubGlobal('fetch', fetchMock)
    const { port } = recordingPort(() => found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />,
      { port, router: true })

    expect(await screen.findByText(/Beklenmeyen yanıt/)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: /tekrar/i }))
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
  })

  it('reopens the same ledger from the address, names the account and reads the current month by default', async () => {
    const user = userEvent.setup()
    counterparties([PARTY_ROW])
    const { port, reads } = recordingPort((method) => method === 'partyBalance' ? found(balance) : found(ledgerBody()))
    const page = <PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />
    const view = renderFinance(page, { port, router: true })
    await user.click(box())
    await user.click(await screen.findByRole('option', { name: 'C-100 - SENTETIK Alici' }))
    await waitFor(() => expect(reads.some((read) => read.method === 'partyLedger')).toBe(true))

    const now = new Date()
    const pad = (value: number) => String(value).padStart(2, '0')
    const month = `${now.getFullYear()}-${pad(now.getMonth() + 1)}`
    const first = reads.find((read) => read.method === 'partyLedger')?.request as { from: string; to: string }
    expect(first.from).toBe(`${month}-01`)
    expect(first.to).toBe(`${month}-${pad(now.getDate())}`)

    // The shell stays; the page is opened again under the same address.
    view.remount(page)
    await waitFor(() => expect(box().getAttribute('data-value')).toBe(`${LEDGER_PARTY}|${LEDGER_ACCOUNT}`))
    await waitFor(() => expect(box().value).toBe('C-100 - SENTETIK Alici'))
    await waitFor(() => expect(reads.filter((read) => read.method === 'partyLedger').length).toBeGreaterThan(1))
  })

  it('closes the ledger when the choice is cleared', async () => {
    const user = userEvent.setup()
    counterparties([PARTY_ROW])
    const { port } = recordingPort((method) => method === 'partyBalance' ? found(balance) : found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />,
      { port, router: true })
    await user.click(box())
    await user.click(await screen.findByRole('option', { name: 'C-100 - SENTETIK Alici' }))
    await waitFor(() => expect(document.querySelector('#finance-party-ledger-title')).not.toBeNull())

    await user.clear(box())
    await user.tab()
    await waitFor(() => expect(document.querySelector('#finance-party-ledger-title')).toBeNull())
    expect(box().getAttribute('data-value')).toBe('')
  })

  it('asks the account list of the company the page is opened for', async () => {
    const fetchMock = counterpartiesSpy([PARTY_ROW])
    const { port } = recordingPort(() => found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />,
      { port, router: true })

    await waitFor(() => expect(fetchMock).toHaveBeenCalled())
    const init = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect((init[1].headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY_A)
  })

  it('shows Muhasebe\'s open accounts named from the Cari list (following its cursor) and, once chosen, the open items', async () => {
    const user = userEvent.setup()
    const json = (body: unknown) => new Response(JSON.stringify(body), {
      status: 200, headers: { 'Content-Type': 'application/json' },
    })
    const other = { ...PARTY_ROW, id: 'ffffffff-0000-4000-8000-000000000006', code: 'C-200', legalName: 'SENTETIK Ikinci',
      companyAccounts: [{ ...PARTY_ROW.companyAccounts[0], id: 'ffffffff-0000-4000-8000-000000000007' }] }
    const fetchMock = vi.fn(async (url: unknown) => {
      const path = String(url)
      if (path.endsWith(`/finance/party-accounts/${LEDGER_PARTY}/${LEDGER_ACCOUNT}`)) {
        return json({ ...balance, openItemsDisclosure: 'Visible', openItems: [], pendingApprovalReceipts: [], pendingApprovalReceiptsTruncated: false,
          tryEquivalent: { state: 'Unavailable', rateDay: '2026-12-09', side: null, amount: null } })
      }
      if (path.endsWith('/finance/party-accounts')) {
        return json({
          companyId: COMPANY_A,
          accounts: [{
            partyId: LEDGER_PARTY, companyAccountId: LEDGER_ACCOUNT, currencies: [{
              currencyId: LEDGER_TRY, receivableCount: 1, openReceivable: { amount: '12.50', currencyId: LEDGER_TRY },
              payableCount: 0, openPayable: { amount: '0', currencyId: LEDGER_TRY },
              net: { side: 'Debit', amount: { amount: '12.50', currencyId: LEDGER_TRY } },
            }],
            tryEquivalent: { state: 'Calculated', rateDay: '2026-12-09', side: 'Debit',
              amount: { amount: '12.50', currencyId: LEDGER_TRY } },
          }],
        })
      }
      // The name read pages with a cursor; the search box reads one page.
      if (path.includes('pageSize=100') && !path.includes('cursor=')) {
        return json({ items: [other], nextCursor: 'c1', hasMore: true, totalCount: null, countScope: null })
      }
      return json({ items: [PARTY_ROW], nextCursor: null, hasMore: false, totalCount: null, countScope: null })
    })
    vi.stubGlobal('fetch', fetchMock)
    const { port } = recordingPort((method) => method === 'partyBalance' ? found(balance) : found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/muhasebe/cari-hesaplar" title="Cari Hesaplar"
      openAccounts />, { port, router: true })

    const row = await screen.findByRole('row', { name: /C-100 - SENTETIK Alici/ })
    expect(row.textContent).toContain('12,50')
    await user.click(box())
    await user.click(await screen.findByRole('option', { name: 'C-100 - SENTETIK Alici' }))
    expect(await screen.findByText(ITEMS_EMPTY)).toBeTruthy()
  })

  it('reads no name list and shows no open-account panel on the Cari route', async () => {
    const fetchMock = counterpartiesSpy([PARTY_ROW])
    const { port } = recordingPort(() => found(ledgerBody()))
    renderFinance(<PartyLedgerWorkspacePage companyId={COMPANY_A} base="/cari/hesap-takibi" title={WORKSPACE_TITLE_CARI} />,
      { port, router: true })

    await waitFor(() => expect(fetchMock).toHaveBeenCalled())
    expect(fetchMock.mock.calls.some((call) => String(call[0]).includes('/finance/party-accounts'))).toBe(false)
    expect(fetchMock.mock.calls.filter((call) => String(call[0]).includes('/counterparties'))).toHaveLength(1)
  })
})
