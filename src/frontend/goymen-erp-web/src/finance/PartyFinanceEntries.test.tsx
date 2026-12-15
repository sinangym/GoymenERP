/**
 * The Finance entries that start from one Cari account: the Cari 360 links (each only under its own route capability,
 * each opened with the account chosen), the receipt list's "Yeni" entry with the Cari search box and the cheque / note
 * form opened from the "Çek/senet al" link. Component evidence only (SENTETIK).
 */

import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes, matchPath, useLocation } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  FINANCE_CAPABILITY,
  FINANCE_ROUTE,
  GIVEN_INSTRUMENT_QUERY,
  manualBankPaymentStartPath,
  receiptDraftPath,
} from './capabilities'
import { PartyFinanceActions } from './PartyFinanceActions'
import { PARTY_FINANCE_ACTIONS_TEXT as A, RECEIPT_NEW_ENTRY_TEXT as N } from './partyFinanceEntryText'
import { ReceiptDraftPage, ReceiptListPage } from './ReceiptPages'
import { COMPANY_A, NO_REPLY, recordingPort, renderFinance, shellFor } from './testHarness'

vi.mock('./CustomerInstrumentRisk', () => ({ CustomerInstrumentRiskBlock: () => null }))
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))

const PARTY = 'cccccccc-0000-4000-8000-000000000003'
const ACCOUNT = 'dddddddd-0000-4000-8000-000000000004'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function Location() {
  const location = useLocation()
  return <output data-testid="location">{`${location.pathname}${location.search}`}</output>
}

function renderActions(capabilities: readonly string[]) {
  return renderFinance(<MemoryRouter><PartyFinanceActions partyId={PARTY} companyAccountId={ACCOUNT} /></MemoryRouter>,
    { port: null, shell: shellFor(COMPANY_A, 1, capabilities) })
}

const href = (name: string) => screen.getByRole('link', { name }).getAttribute('href') ?? ''

describe('Cari 360 Finance entries', () => {
  it('offers every entry with this account chosen when each route capability is published', () => {
    renderActions([
      FINANCE_CAPABILITY.receiptsDraft,
      FINANCE_CAPABILITY.givenInstrumentsList,
      FINANCE_CAPABILITY.manualBankPaymentsCreate,
    ])
    expect(screen.getByRole('navigation', { name: A.label })).toBeTruthy()

    const receipt = new URL(href(A.receiptDraft), 'http://shell.invalid')
    expect(receipt.pathname).toBe(FINANCE_ROUTE.receiptsDraft)
    expect(receipt.searchParams.get('partyId')).toBe(PARTY)
    expect(receipt.searchParams.get('companyAccountId')).toBe(ACCOUNT)
    expect(receipt.searchParams.has('arac')).toBe(false)

    const cheque = new URL(href(A.receiveInstrument), 'http://shell.invalid')
    expect(cheque.pathname).toBe(FINANCE_ROUTE.receiptsDraft)
    expect(cheque.searchParams.get('arac')).toBe('cek')
    expect(cheque.searchParams.get('partyId')).toBe(PARTY)

    const given = new URL(href(A.givenInstrument), 'http://shell.invalid')
    expect(given.pathname).toBe(FINANCE_ROUTE.givenInstrumentsList)
    expect(given.searchParams.get('partyId')).toBe(PARTY)
    expect(given.searchParams.get('companyAccountId')).toBe(ACCOUNT)
    expect(given.searchParams.has(GIVEN_INSTRUMENT_QUERY)).toBe(false)

    const payment = new URL(href(A.outgoingPayment), 'http://shell.invalid')
    expect(payment.pathname).toBe(FINANCE_ROUTE.manualBankPaymentsCreate)
    expect([...payment.searchParams.keys()].sort()).toEqual(['companyAccountId', 'partyId'])
  })

  it('offers only the entries whose own capability is published', () => {
    renderActions([FINANCE_CAPABILITY.manualBankPaymentsCreate])
    expect(screen.getByRole('link', { name: A.outgoingPayment })).toBeTruthy()
    expect(screen.queryByRole('link', { name: A.receiptDraft })).toBeNull()
    expect(screen.queryByRole('link', { name: A.receiveInstrument })).toBeNull()
    expect(screen.queryByRole('link', { name: A.givenInstrument })).toBeNull()
  })

  it('renders nothing without any of the capabilities (a receipt-list grant is not a draft grant)', () => {
    renderActions([FINANCE_CAPABILITY.receiptsList, FINANCE_CAPABILITY.manualBankPaymentsList])
    expect(screen.queryByTestId('party-finance-actions')).toBeNull()
  })

  it('builds entry addresses that the static create routes match, never a record id route', () => {
    expect(matchPath(FINANCE_ROUTE.receiptsDraft, new URL(receiptDraftPath(PARTY, ACCOUNT, 'cheque'), 'http://x').pathname))
      .not.toBeNull()
    expect(matchPath(FINANCE_ROUTE.manualBankPaymentsCreate,
      new URL(manualBankPaymentStartPath(PARTY, ACCOUNT), 'http://x').pathname)).not.toBeNull()
  })
})

describe('receipt entries', () => {
  it('opens the cheque / note form when the Cari card asked for it', async () => {
    const { port } = recordingPort(() => NO_REPLY)
    renderFinance(<MemoryRouter initialEntries={[receiptDraftPath(PARTY, ACCOUNT, 'cheque')]}><ReceiptDraftPage /></MemoryRouter>,
      { port })
    await waitFor(() => expect((screen.getByLabelText('Tahsilat aracı') as HTMLSelectElement).value).toBe('instrument'))
  })

  it('opens the bank / POS draft by default', async () => {
    const { port } = recordingPort(() => NO_REPLY)
    renderFinance(<MemoryRouter initialEntries={[receiptDraftPath(PARTY, ACCOUNT)]}><ReceiptDraftPage /></MemoryRouter>,
      { port })
    await waitFor(() => expect((screen.getByLabelText('Tahsilat aracı') as HTMLSelectElement).value).toBe('transfer'))
  })

  function renderList(capabilities: readonly string[]) {
    const { port } = recordingPort(() => NO_REPLY)
    return renderFinance(
      <MemoryRouter initialEntries={[FINANCE_ROUTE.receiptsList]}>
        <Routes>
          <Route path={FINANCE_ROUTE.receiptsList} element={<ReceiptListPage />} />
          <Route path={FINANCE_ROUTE.receiptsDraft} element={<Location />} />
        </Routes>
      </MemoryRouter>,
      { port, shell: shellFor(COMPANY_A, 1, capabilities) },
    )
  }

  it('starts a new draft from the list for the account chosen in the Cari search box', async () => {
    const fetchMock = vi.fn(async (url: string) => new Response(JSON.stringify({
      items: url.includes('q=Musteri') ? [{
        id: PARTY, code: 'C-100', kind: 1, legalName: 'SENTETIK Musteri', tradeName: null, isActive: true, version: 1,
        companyAccounts: [{ id: ACCOUNT, companyId: COMPANY_A, roles: 1, isActive: true, version: 1 }],
      }] : [],
      nextCursor: null, hasMore: false, totalCount: null, countScope: null,
    }), { status: 200, headers: { 'Content-Type': 'application/json' } }))
    vi.stubGlobal('fetch', fetchMock)
    renderList([FINANCE_CAPABILITY.receiptsList, FINANCE_CAPABILITY.receiptsDraft])

    expect(screen.getByRole('heading', { name: N.heading })).toBeTruthy()
    // Nothing is opened without a chosen account.
    fireEvent.click(screen.getByRole('button', { name: N.open }))
    expect(await screen.findByText(N.partyRequired)).toBeTruthy()
    expect(screen.queryByTestId('location')).toBeNull()

    const box = screen.getByRole('combobox')
    fireEvent.change(box, { target: { value: 'Musteri' } })
    fireEvent.keyDown(box, { key: 'Enter' })
    await waitFor(() => expect(fetchMock.mock.calls.some((call) => String(call[0]).includes('q=Musteri'))).toBe(true))
    fireEvent.click(await screen.findByRole('option', { name: 'C-100 - SENTETIK Musteri' }))
    fireEvent.click(screen.getByRole('button', { name: N.open }))
    expect((await screen.findByTestId('location')).textContent).toBe(receiptDraftPath(PARTY, ACCOUNT))
  })

  it('offers no new-draft entry on the list without the draft capability', () => {
    vi.stubGlobal('fetch', vi.fn())
    renderList([FINANCE_CAPABILITY.receiptsList])
    expect(screen.queryByRole('heading', { name: N.heading })).toBeNull()
    expect(screen.queryByRole('combobox')).toBeNull()
  })
})
