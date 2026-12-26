// @vitest-environment jsdom
// SENTETIK / NOT_ENV: FNS-D121 panel over mocked transport; KIM-D64 (AG-034) requests, decisions and unrecorded payments.
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { CariPartyIbanPanel } from './CariPartyIbanPanel'
import { PARTY_IBAN_TEXT as T } from './partyIbanText'
import { addPartyIban, decidePartyIbanChange, fetchPartyIbans, fetchPartyUnrecordedPayments } from './partyIbanApi'

vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: vi.fn(() => ({})), report: vi.fn() }) }))
vi.mock('./partyIbanApi', () => ({ fetchPartyIbans: vi.fn(), addPartyIban: vi.fn(), deactivatePartyIban: vi.fn(),
  decidePartyIbanChange: vi.fn(), fetchPartyUnrecordedPayments: vi.fn() }))

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const party = '11111111-1111-4111-8111-111111111111'
const row = { id: '22222222-2222-4222-8222-222222222222', companyId: company, partyId: party, iban: 'TR130006200000000000000002',
  bankName: 'SENTETIK Banka', description: null, isActive: true, version: '1', addedBy: 'SENTETIK', addedAtUtc: '2026-11-23T08:00:00+00:00',
  deactivatedBy: null, deactivatedAtUtc: null, deactivationReason: null }
const request = { id: '33333333-3333-4333-8333-333333333333', companyId: company, partyId: party, action: 'Add' as const,
  ibanId: row.id, iban: row.iban, bankName: row.bankName, description: null, reason: null, status: 'Pending' as const, version: '1',
  requestedBy: 'SENTETIK-maker', requestedAtUtc: '2026-12-22T08:00:00+00:00', decidedBy: null, decidedAtUtc: null, decisionNote: null }
const list = (ibans: typeof row[], requests: typeof request[] = []) => ({ type: 'ok' as const, data: { companyId: company, partyId: party, ibans, requests } })

function renderPanel(canManage = true, canApprove = false, canSeePayments = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><CariPartyIbanPanel partyId={party} companyId={company} namespace="ns"
    canManage={canManage} canApprove={canApprove} canSeePayments={canSeePayments} /></QueryClientProvider>)
}
afterEach(() => { cleanup(); vi.clearAllMocks() })

describe('cari IBAN panel', () => {
  it('lists the IBANs grouped and shows the empty and forbidden states', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValueOnce(list([row]))
    renderPanel()
    expect(await screen.findByText('TR13 0006 2000 0000 0000 0000 02')).toBeTruthy()
    cleanup()
    vi.mocked(fetchPartyIbans).mockResolvedValueOnce(list([]))
    renderPanel()
    expect(await screen.findByText(T.empty)).toBeTruthy()
    cleanup()
    vi.mocked(fetchPartyIbans).mockResolvedValueOnce({ type: 'http', status: 403 })
    renderPanel()
    expect(await screen.findByText(T.forbidden)).toBeTruthy()
  })

  it('draws no add form and no deactivate button without the manage control', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValueOnce(list([row]))
    renderPanel(false)
    expect(await screen.findByText('TR13 0006 2000 0000 0000 0000 02')).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.add })).toBeNull()
    expect(screen.queryByRole('button', { name: T.deactivate })).toBeNull()
    expect(screen.queryByLabelText(T.iban)).toBeNull()
  })

  it('FNS-D122: sends a foreign IBAN and shows the server Turkish refusal for an unknown country', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValue(list([]))
    vi.mocked(addPartyIban)
      .mockResolvedValueOnce({ kind: 'answered', result: { outcome: 'Succeeded', resource: null, code: null, replayed: false,
        request: { ...request, iban: 'DE89370400440532013000' } } })
      .mockResolvedValueOnce({ kind: 'answered', result: { outcome: 'ValidationFailed', resource: null,
        code: 'counterparty_party_iban_country_unknown', replayed: false, request: null } })
    renderPanel()
    await screen.findByText(T.empty)
    fireEvent.change(screen.getByLabelText(T.iban), { target: { value: 'de89 3704 0044 0532 0130 00' } })
    fireEvent.change(screen.getByLabelText(T.bank), { target: { value: 'SENTETIK Bank' } })
    fireEvent.click(screen.getByRole('button', { name: T.add }))
    expect(await screen.findByText(T.added)).toBeTruthy()
    expect(vi.mocked(addPartyIban).mock.calls[0][3].iban).toBe('DE89370400440532013000')
    // A shape-valid IBAN of a country outside the registry: the server decides, the screen shows its message.
    fireEvent.change(screen.getByLabelText(T.iban), { target: { value: 'XX46370400440532013000' } })
    fireEvent.change(screen.getByLabelText(T.bank), { target: { value: 'SENTETIK Bank' } })
    fireEvent.click(screen.getByRole('button', { name: T.add }))
    expect(await screen.findByText(T.codes.counterparty_party_iban_country_unknown)).toBeTruthy()
  })

  it('refuses an invalid IBAN locally and retries an unknown add with the same key and body', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValue(list([]))
    vi.mocked(addPartyIban).mockResolvedValueOnce({ kind: 'unknown' })
      .mockResolvedValueOnce({ kind: 'answered', result: { outcome: 'Succeeded', resource: null, code: null, replayed: true, request } })
    renderPanel()
    await screen.findByText(T.empty)
    fireEvent.change(screen.getByLabelText(T.iban), { target: { value: 'TR130006200000000000000003' } })
    fireEvent.change(screen.getByLabelText(T.bank), { target: { value: 'SENTETIK Banka' } })
    fireEvent.click(screen.getByRole('button', { name: T.add }))
    expect(await screen.findByText(T.invalidIban)).toBeTruthy()
    expect(addPartyIban).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText(T.iban), { target: { value: 'TR13 0006 2000 0000 0000 0000 02' } })
    fireEvent.click(screen.getByRole('button', { name: T.add }))
    expect(await screen.findByText(T.unknown)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.added)).toBeTruthy()
    const calls = vi.mocked(addPartyIban).mock.calls
    expect(calls[0][2]).toBe(calls[1][2])
    expect(calls[0][3]).toEqual(calls[1][3])
    expect(calls[0][3].iban).toBe('TR130006200000000000000002')
  })

  it('AG-034: lists a pending request and draws no decision buttons without the approve control', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValueOnce(list([], [request]))
    renderPanel(true, false)
    expect(await screen.findByText(T.statuses.Pending)).toBeTruthy()
    expect(screen.getByText(T.actions.Add)).toBeTruthy()
    expect(screen.queryByRole('button', { name: `${T.approve} / ${T.reject}` })).toBeNull()
    expect(fetchPartyUnrecordedPayments).not.toHaveBeenCalled()
  })

  it('AG-034: another person approves; a rejection needs a note and the own-request refusal is shown in Turkish', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValue(list([], [request]))
    vi.mocked(decidePartyIbanChange)
      .mockResolvedValueOnce({ kind: 'answered', result: { outcome: 'ValidationFailed', resource: null,
        code: 'counterparty_party_iban_own_request', replayed: false, request: null } })
      .mockResolvedValueOnce({ kind: 'answered', result: { outcome: 'Succeeded', resource: row, code: null, replayed: false,
        request: { ...request, status: 'Approved', version: '2', decidedBy: 'SENTETIK-checker', decidedAtUtc: '2026-12-22T09:00:00+00:00' } } })
    renderPanel(false, true)
    fireEvent.click(await screen.findByRole('button', { name: `${T.approve} / ${T.reject}` }))
    fireEvent.click(screen.getByRole('button', { name: T.reject }))
    expect(await screen.findByText(T.noteRequired)).toBeTruthy()
    expect(decidePartyIbanChange).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.codes.counterparty_party_iban_own_request)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: `${T.approve} / ${T.reject}` }))
    fireEvent.click(screen.getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.approved)).toBeTruthy()
    const calls = vi.mocked(decidePartyIbanChange).mock.calls
    expect(calls[1][2]).toBe(request.id)
    expect(calls[1][4]).toEqual({ expectedVersion: '1', approve: true, note: null })
    expect(calls[0][3]).not.toBe(calls[1][3])
  })

  it('AG-034: a pending change lists the party\'s unrecorded payments with a warning, and their failure is shown', async () => {
    vi.mocked(fetchPartyIbans).mockResolvedValue(list([row], [request]))
    vi.mocked(fetchPartyUnrecordedPayments).mockResolvedValueOnce({ type: 'ok', data: { companyId: company, nextCursor: null, items: [
      { id: '44444444-4444-4444-8444-444444444444', status: 'Draft',
        preparation: { occurredOn: '2026-12-20', money: { amount: '1250.50' } } },
    ] } } as never)
    renderPanel(true, false, true)
    expect(await screen.findByText(T.paymentsWarning)).toBeTruthy()
    expect(screen.getByText('1250.50')).toBeTruthy()
    expect(screen.getByText(T.paymentStatuses.Draft)).toBeTruthy()
    expect(vi.mocked(fetchPartyUnrecordedPayments).mock.calls[0].slice(0, 2)).toEqual([party, company])
    cleanup()
    vi.mocked(fetchPartyUnrecordedPayments).mockResolvedValueOnce({ type: 'http', status: 503 })
    renderPanel(true, false, true)
    expect(await screen.findByText(T.paymentsUnavailable)).toBeTruthy()
  })
})
