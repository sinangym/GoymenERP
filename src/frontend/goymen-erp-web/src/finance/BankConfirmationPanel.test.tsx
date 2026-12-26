// @vitest-environment jsdom
// SENTETIK / NOT_ENV: component evidence over mocked transport, not SQL or browser acceptance.
import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react'
import { BankConfirmationPanel } from './BankConfirmationPanel'
import { BANK_CONFIRMATION_TEXT as T } from './BankConfirmationText'
import { formatDecimalTextTr } from './decimalText'
import { COMPANY_A, renderFinance, shellFor } from './testHarness'
import { decideConfirmation, fetchConfirmations, fetchReconciliation, recordConfirmation, revokeConfirmation } from './BankConfirmationHttp'
import { decodeConfirmation, type BankConfirmation } from './BankConfirmationContract'

vi.mock('./BankConfirmationHttp', () => ({ fetchConfirmations: vi.fn(), fetchReconciliation: vi.fn(), recordConfirmation: vi.fn(),
  decideConfirmation: vi.fn(), openReuse: vi.fn(), revokeConfirmation: vi.fn() }))
const BANK = '33333333-3333-4333-8333-333333333333'
vi.mock('./creditMovementApi', () => ({ fetchCreditBanks: vi.fn(async () => ({ type: 'ok-single', data: { companyId: '',
  items: [{ account: { id: '33333333-3333-4333-8333-333333333333', displayName: 'SENTETIK banka', isActive: true } }] } })) }))
afterEach(() => { cleanup(); vi.clearAllMocks() })

const pending = decodeConfirmation({
  id: '11111111-1111-4111-8111-111111111111', version: '1', sourceKind: 'Receipt', sourceId: '22222222-2222-4222-8222-222222222222',
  bankAccountId: BANK, currencyId: '44444444-4444-4444-8444-444444444444', amount: '1000.00', transactionOn: '2026-09-18', direction: 'Incoming',
  referenceNo: 'DEK-1', lineNo: null, status: 'Recorded', reuseOpened: false, reuseReason: null, reuseOpenedBy: null, recordedBy: 'SENTETIK-recorder',
  recordedAtUtc: '2026-09-18T08:00:00Z', decidedBy: null, decidedAtUtc: null, rejectionReason: null, stale: false, earlierUses: [],
  useSequence: 0, similarUses: [], revokedBy: null, revokedAtUtc: null, similarReason: null, sourcePending: false,
}) as BankConfirmation

describe('bank confirmation panel', () => {
  it('confirms a pending number with its own version, shows a refusal code in Turkish and asks a reason before a rejection', async () => {
    vi.mocked(fetchConfirmations).mockResolvedValue({ type: 'ok-single', data: [pending] })
    vi.mocked(decideConfirmation).mockResolvedValueOnce({ kind: 'answered', result: { outcome: 'Denied', resource: null,
      code: 'finance_bank_confirmation_actor_excluded', replayed: false, originalCorrelationId: null } })
    renderFinance(<BankConfirmationPanel namespace="ns" companyId={COMPANY_A} entry={1} />, { port: null, shell: shellFor(COMPANY_A, 1) })
    const row = (await screen.findByText('DEK-1')).closest('tr')!
    expect(within(row).getByText(T.statuses.Recorded)).toBeTruthy()
    fireEvent.click(within(row).getByRole('button', { name: T.confirm }))
    expect(await screen.findByText(T.codes.finance_bank_confirmation_actor_excluded)).toBeTruthy()
    const [, key, request] = vi.mocked(decideConfirmation).mock.calls[0]
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
    expect(request).toEqual({ confirmationId: pending.id, expectedVersion: '1', confirm: true, reason: null })
    fireEvent.click(within(row).getByRole('button', { name: T.reject }))
    fireEvent.click(within(row).getAllByRole('button', { name: T.reject })[0])
    expect(await screen.findByText(T.reasonRequired)).toBeTruthy()
    expect(decideConfirmation).toHaveBeenCalledTimes(1)
  })

  it('sends a virman leg with its amount and direction, and lists the reconciliation of the chosen account', async () => {
    vi.mocked(fetchConfirmations).mockResolvedValue({ type: 'ok-single', data: [] })
    vi.mocked(recordConfirmation).mockResolvedValue({ kind: 'answered', result: { outcome: 'Succeeded', resource: pending, code: null,
      replayed: false, originalCorrelationId: null } })
    vi.mocked(fetchReconciliation).mockResolvedValue({ type: 'ok-single', data: { bankAccountId: BANK, from: '2026-09-18', to: '2026-09-18',
      unmatched: [{ confirmationId: '88888888-8888-4888-8888-888888888888', sourceKind: 'Receipt', sourceId: pending.sourceId, referenceNo: 'DEK-8',
        lineNo: null, transactionOn: '2026-09-19', amount: '80', direction: 'Incoming', reason: 'FactsDiffer',
        statementLine: { statementLineId: '99999999-9999-4999-8999-999999999999', importId: pending.sourceId, lineNumber: 5,
          transactionOn: '2026-09-18', direction: 'Outgoing', amount: '100' } }],
      missing: [{ statementLineId: pending.id, importId: pending.sourceId, lineNumber: 3, transactionOn: '2026-09-18',
        direction: 'Incoming', amount: '50', reference: 'DEK-9' }], duplicates: [],
      pending: [{ confirmationId: pending.id, sourceKind: 'Receipt', sourceId: pending.sourceId, referenceNo: 'DEK-4', lineNo: null,
        transactionOn: '2026-09-18', amount: '20', direction: 'Incoming', recordedBy: 'SENTETIK-kaydeden',
        statementLine: { statementLineId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', importId: pending.sourceId, lineNumber: 9,
          transactionOn: '2026-09-18', direction: 'Incoming', amount: '25' }, factsDiffer: true }],
      unchecked: [{ statementLineId: pending.id, importId: pending.sourceId, lineNumber: 6, transactionOn: '2026-09-18', direction: 'Incoming',
        amount: '5', reference: null, reason: 'NoReference' }], uncheckedCount: 1,
      withoutRecord: [{ confirmationId: '66666666-6666-4666-8666-666666666666', sourceKind: 'TreasuryTransfer',
        sourceId: '55555555-5555-4555-8555-555555555555', referenceNo: 'VRM-9', lineNo: null, transactionOn: '2026-09-18', amount: '50',
        direction: 'Outgoing', confirmedBy: 'SENTETIK-teyitci', sourcePending: true }],
      otherDay: [{ statementLineId: '77777777-7777-4777-8777-777777777777', importId: pending.sourceId, lineNumber: 8,
        transactionOn: '2026-09-18', direction: 'Incoming', amount: '40', reference: 'DEK-2', confirmationId: pending.id,
        confirmedOn: '2026-09-17', confirmedDirection: 'Incoming', confirmedAmount: '40.00' }] } })
    renderFinance(<BankConfirmationPanel namespace="ns" companyId={COMPANY_A} entry={1} />, { port: null, shell: shellFor(COMPANY_A, 1) })
    expect(await screen.findByText(T.none)).toBeTruthy()
    const form = screen.getByRole('group', { name: T.newNumber })
    fireEvent.change(within(form).getByLabelText(T.sourceKind), { target: { value: 'TreasuryTransfer' } })
    fireEvent.change(within(form).getByLabelText(T.sourceId), { target: { value: '55555555-5555-4555-8555-555555555555' } })
    await screen.findAllByRole('option', { name: 'SENTETIK banka' })
    fireEvent.change(within(form).getByLabelText(T.bankAccount), { target: { value: BANK } })
    fireEvent.change(within(form).getByLabelText(T.reference), { target: { value: ' vrm-1 ' } })
    fireEvent.change(within(form).getByLabelText(T.date), { target: { value: '2026-09-18' } })
    const record = within(form).getByRole('button', { name: T.record }) as HTMLButtonElement
    expect(record.disabled).toBe(true)
    fireEvent.change(within(form).getByLabelText(T.amount), { target: { value: '100.00' } })
    fireEvent.change(within(form).getByLabelText(T.similarReasonInput), { target: { value: ' SENTETIK ayrı işlem ' } })
    await act(async () => { fireEvent.click(record) })
    expect(vi.mocked(recordConfirmation).mock.calls[0][2]).toMatchObject({ sourceKind: 'TreasuryTransfer', bankAccountId: BANK,
      referenceNo: 'vrm-1', amount: '100.00', direction: 'Outgoing', transactionOn: '2026-09-18', requestReuse: false, lineNo: null,
      similarReason: 'SENTETIK ayrı işlem' })
    expect(await screen.findByText(T.recorded)).toBeTruthy()

    const lists = screen.getByRole('group', { name: T.reconciliation })
    fireEvent.change(within(lists).getByLabelText(T.bankAccount), { target: { value: BANK } })
    fireEvent.click(within(lists).getByRole('button', { name: T.show }))
    const missing = (await screen.findByText('DEK-9')).closest('table')!
    expect(within(missing).getByText(T.missing)).toBeTruthy()
    const waiting = screen.getByRole('table', { name: T.pendingList })
    expect(within(waiting).getByText('DEK-4')).toBeTruthy()
    expect(within(waiting).getByText('SENTETIK-kaydeden')).toBeTruthy()
    expect(within(waiting).getByText(`2026-09-18 · ${formatDecimalTextTr('25')} ${T.directions.Incoming} — ${T.statementSideDiffers}`)).toBeTruthy()
    const orphan = screen.getByRole('table', { name: T.withoutRecordList })
    expect(within(orphan).getByText('VRM-9')).toBeTruthy()
    expect(within(orphan).getByText(`${T.sources.TreasuryTransfer} — ${T.sourcePending}`)).toBeTruthy()
    // S02 P3-c review: a difference shows the statement line's date, amount and direction beside the record's.
    const differ = screen.getByRole('table', { name: T.unmatched })
    expect(within(differ).getByText('DEK-8')).toBeTruthy()
    expect(within(differ).getByText(`2026-09-18 · ${formatDecimalTextTr('100')} ${T.directions.Outgoing}`)).toBeTruthy()
    const otherDay = screen.getByRole('table', { name: T.otherDayList })
    expect(within(otherDay).getByText('DEK-2')).toBeTruthy()
    expect(within(otherDay).getByText('2026-09-17')).toBeTruthy()
    const unchecked = screen.getByRole('table', { name: T.uncheckedList(1) })
    expect(within(unchecked).getByText(T.uncheckedReasons.NoReference)).toBeTruthy()
    expect(vi.mocked(fetchReconciliation).mock.calls[0].slice(0, 2)).toEqual([COMPANY_A, BANK])
  })

  it('shows look-alike numbers to the confirmer and revokes a confirmed number with a reason', async () => {
    const confirmed = { ...pending, version: '2', status: 'Confirmed' as const, decidedBy: 'SENTETIK-checker', decidedAtUtc: '2026-09-18T09:00:00Z',
      similarUses: [{ confirmationId: '55555555-5555-4555-8555-555555555555', referenceNo: 'DEK1', sourceKind: 'ManualPayment' as const,
        sourceId: pending.sourceId, lineNo: null, transactionOn: '2026-09-18', amount: '5', direction: 'Outgoing' as const, status: 'Recorded' as const }] }
    vi.mocked(fetchConfirmations).mockResolvedValue({ type: 'ok-single', data: [confirmed] })
    vi.mocked(revokeConfirmation).mockResolvedValue({ kind: 'answered', result: { outcome: 'Succeeded', resource: null, code: null,
      replayed: false, originalCorrelationId: null } })
    renderFinance(<BankConfirmationPanel namespace="ns" companyId={COMPANY_A} entry={1} />, { port: null, shell: shellFor(COMPANY_A, 1) })
    const row = (await screen.findByText('DEK-1')).closest('tr')!
    expect(within(row).getByText(T.similar)).toBeTruthy()
    expect(within(row).queryByRole('button', { name: T.confirm })).toBeNull()
    fireEvent.click(within(row).getByRole('button', { name: T.revoke }))
    fireEvent.click(within(row).getByRole('button', { name: T.revoke }))
    expect(await screen.findByText(T.reasonRequired)).toBeTruthy()
    expect(revokeConfirmation).not.toHaveBeenCalled()
    fireEvent.change(within(row).getByLabelText(T.reason), { target: { value: ' SENTETIK virman tamamlanmadı ' } })
    await act(async () => { fireEvent.click(within(row).getByRole('button', { name: T.revoke })) })
    expect(vi.mocked(revokeConfirmation).mock.calls[0][2]).toEqual({ confirmationId: pending.id, expectedVersion: '2',
      reason: 'SENTETIK virman tamamlanmadı' })
    expect(await screen.findByText(T.revoked)).toBeTruthy()
  })
})
