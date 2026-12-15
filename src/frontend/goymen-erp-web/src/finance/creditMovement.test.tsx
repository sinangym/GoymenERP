import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { decodeCreditMovement, sendCreditMovement, type CreditMovement, type CreditMovementInput } from './creditMovementApi'
import { CreditMovementsPanel } from './CreditMovementsPanel'
import type { CreditAccount } from './creditAccountApi'
import { decodeCreditPostingProposals } from './CreditAccountingProposalsPanel'
import { CREDIT_MOVEMENT_TEXT as T } from './creditMovementText'

const Company = 'ce691111-1111-4111-8111-111111111111'
const Account = 'ce692222-2222-4222-8222-222222222222'
const Movement = 'ce693333-3333-4333-8333-333333333333'
const Currency = 'ce694444-4444-4444-8444-444444444444'
const input = (): CreditMovementInput => ({ creditAccountId: Account, expectedCreditVersion: '2', kind: 'Drawdown',
  sourceDocument: { reference: 'SENTETIK actual source', documentDate: '2026-11-17', revision: '1' }, transactionDate: '2026-11-17', accountingDate: '2026-11-17',
  components: [{ kind: 'principal', amount: '100.00', functionalAmount: null }], bankEffect: null, replacesOpeningMovementId: null, expectedOpeningMovementVersion: null, reason: 'SENTETIK source' })
const row = (): CreditMovement => ({ id: Movement, companyId: Company, version: '1', status: 'Proposed', source: input(), currencyId: Currency,
  isOwnProposal: false, proposedAtUtc: '2026-11-17T09:00:00Z', decidedAtUtc: null, rejectionReason: null, reversedByMovementId: null, openingPeriodVersion: null,
  moneyProfile: { profileId: Currency, profileVersion: 1, currencyScale: 2, smallestCurrencyUnit: '0.01' } })
const account = { id: Account, companyId: Company, version: '2', status: 'Approved', currencyId: Currency, group: 'Cash' } as CreditAccount
const json = (value: unknown, status = 200) => new Response(JSON.stringify(value), { status, headers: {
  'Content-Type': 'application/json',
  // Contract: a body replay is announced by the same headers (K3 P2-3).
  ...(typeof value === 'object' && value !== null && ((value as { isReplay?: unknown }).isReplay === true)
    ? { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': String((value as { originalCorrelationId?: unknown }).originalCorrelationId) } : {}),
} })
const boundary = vi.hoisted(() => ({ capture: () => ({}), report: vi.fn(), propose: false }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ routeEntryGeneration: 0 }) }))
vi.mock('../shell/shellState', () => ({ hasCapability: (_: unknown, name: string) => name === 'finance.credits.approve' || boundary.propose && name === 'finance.credits.propose' }))
afterEach(() => { cleanup(); vi.unstubAllGlobals(); boundary.propose = false })
describe('actual credit movements', () => {
  it('does not present an unreadable accounting proposal as an empty or posted result', () => {
    expect(decodeCreditPostingProposals({ companyId: Company, items: [] }, Company)).toEqual([])
    expect(decodeCreditPostingProposals({ companyId: Account, items: [] }, Company)).toBeNull()
    expect(decodeCreditPostingProposals({ companyId: Company, items: [{ proposalId: Movement, status: 'Posted' }] }, Company)).toBeNull()
  })
  it('keeps an accepted source as waiting and rejects missing bank provenance or duplicate source components', () => {
    const source = { eventId: Movement, companyId: Company, movementId: Movement, creditAccountId: Account, currencyId: Currency,
      kind: 'Drawdown', sourceDocument: input().sourceDocument, transactionDate: '2026-11-17', accountingDate: '2026-11-17',
      components: input().components, bankEffect: null, reversesMovementId: null, approvedBy: 'SENTETIK checker', reason: 'SENTETIK source' }
    const proposal = { proposalId: Movement, companyId: Company, status: 'AwaitingMapping', mappingStatus: 'MappingMissing', mappingVersion: null,
      waitingReasons: ['credit_mapping_details_pending_TK30', 'credit_mapping_missing', 'credit_functional_source_amount_missing'], receivedAtUtc: '2026-11-17T09:00:00Z', source }
    expect(decodeCreditPostingProposals({ companyId: Company, items: [proposal] }, Company)?.[0]?.source.components[0]?.functionalAmount).toBeNull()
    const ready = { ...proposal, status: 'ReadyForPreparation', mappingStatus: 'MappingReady', waitingReasons: [] }
    expect(decodeCreditPostingProposals({ companyId: Company, items: [ready] }, Company)?.[0]?.status).toBe('ReadyForPreparation')
    expect(decodeCreditPostingProposals({ companyId: Company, items: [{ ...ready, waitingReasons: ['credit_mapping_missing'] }] }, Company)).toBeNull()
    expect(decodeCreditPostingProposals({ companyId: Company, items: [{ ...proposal, mappingStatus: 'MappingReady' }] }, Company)).toBeNull()
    expect(decodeCreditPostingProposals({ companyId: Company, items: [{ ...proposal, source: { ...source, bankEffect: {} } }] }, Company)).toBeNull()
    expect(decodeCreditPostingProposals({ companyId: Company, items: [{ ...proposal, source: { ...source, components: [...source.components, ...source.components] } }] }, Company)).toBeNull()
  })
  it('accepts a posting proposal only with the exact contract key set at every level', () => {
    const bankEffect = { bankAccountId: Account, amount: '100.00', sourceReference: 'SENTETIK bank line' }
    const source = { eventId: Movement, companyId: Company, movementId: Movement, creditAccountId: Account, currencyId: Currency,
      kind: 'Drawdown', sourceDocument: input().sourceDocument, transactionDate: '2026-11-17', accountingDate: '2026-11-17',
      components: input().components, bankEffect, reversesMovementId: null, approvedBy: 'SENTETIK checker', reason: 'SENTETIK source' }
    const proposal = { proposalId: Movement, companyId: Company, status: 'AwaitingMapping', mappingStatus: 'MappingMissing', mappingVersion: null,
      waitingReasons: ['credit_mapping_missing'], receivedAtUtc: '2026-11-17T09:00:00Z', source }
    const without = (value: Record<string, unknown>, key: string) => Object.fromEntries(Object.entries(value).filter(([name]) => name !== key))
    const decode = (item: unknown, list: Record<string, unknown> = {}) => decodeCreditPostingProposals({ companyId: Company, items: [item], ...list }, Company)
    const withSource = (changed: unknown) => ({ ...proposal, source: changed })
    expect(decode(proposal)).toHaveLength(1)
    // list
    expect(decode(proposal, { nextCursor: null })).toBeNull()
    expect(decodeCreditPostingProposals({ items: [proposal] }, Company)).toBeNull()
    // proposal row
    expect(decode({ ...proposal, postedAtUtc: null })).toBeNull()
    expect(decode(without(proposal, 'mappingVersion'))).toBeNull()
    // source
    expect(decode(withSource({ ...source, lenderName: 'SENTETIK' }))).toBeNull()
    expect(decode(withSource(without(source, 'reversesMovementId')))).toBeNull()
    expect(decode(withSource(without(source, 'bankEffect')))).toBeNull()
    // source document
    expect(decode(withSource({ ...source, sourceDocument: { ...source.sourceDocument, note: 'SENTETIK' } }))).toBeNull()
    expect(decode(withSource({ ...source, sourceDocument: without(source.sourceDocument, 'revision') }))).toBeNull()
    // component
    expect(decode(withSource({ ...source, components: [{ ...source.components[0], rate: '1' }] }))).toBeNull()
    expect(decode(withSource({ ...source, components: [without(source.components[0]!, 'functionalAmount')] }))).toBeNull()
    // bank effect
    expect(decode(withSource({ ...source, bankEffect: { ...bankEffect, valueDate: '2026-11-17' } }))).toBeNull()
    expect(decode(withSource({ ...source, bankEffect: without(bankEffect, 'sourceReference') }))).toBeNull()
  })
  it('keeps unknown TL and source text while refusing numeric money, foreign company and wrong account', () => {
    expect(decodeCreditMovement(row(), Company, Account)?.source.components[0]?.functionalAmount).toBeNull()
    expect(decodeCreditMovement({ ...row(), companyId: Account }, Company, Account)).toBeNull()
    expect(decodeCreditMovement(row(), Company, Movement)).toBeNull()
    expect(decodeCreditMovement({ ...row(), source: { ...input(), components: [{ kind: 'principal', amount: 100, functionalAmount: null }] } }, Company, Account)).toBeNull()
  })
  it('matches a successful source response irrespective of JSON member order but never accepts changed amounts', async () => {
    const request = { ...input(), sourceDocument: { revision: '1', reference: 'SENTETIK actual source', documentDate: '2026-11-17' } }
    vi.stubGlobal('fetch', vi.fn(async () => json({ outcome: 'Succeeded', resource: row(), isReplay: false, originalCorrelationId: 'SENTETIK', issues: [] })))
    expect((await sendCreditMovement(Company, Account, { key: 'SENTETIK-key', operation: 'propose', request })).type).toBe('applied')
    expect((await sendCreditMovement(Company, Account, { key: 'SENTETIK-other', operation: 'propose', request: { ...request, components: [{ kind: 'principal', amount: '101.00', functionalAmount: null }] } })).type).toBe('unknown')
  })
  it('retains an unknown approval across remount and a later authorization refusal until the same receipt is resolved', async () => {
    const posted: RequestInit[] = []; let status = 503
    vi.stubGlobal('fetch', vi.fn(async (_: string, init: RequestInit = {}) => {
      if (init.method !== 'POST') return json({ companyId: Company, items: [row()] })
      posted.push(init)
      return status === 200 ? json({ outcome: 'Succeeded', resource: { ...row(), version: '2', status: 'Approved', decidedAtUtc: '2026-11-17T10:00:00Z' }, isReplay: true, originalCorrelationId: 'SENTETIK', issues: [] }) : json({}, status)
    }))
    const namespace = `SENTETIK:${crypto.randomUUID()}`
    const mount = () => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><CreditMovementsPanel account={account} namespace={namespace} /></QueryClientProvider>)
    const first = mount(); fireEvent.click(await screen.findByRole('button', { name: 'Onayla' }))
    await screen.findByText('Sonuç doğrulanamadı. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı isteği yeniden gönderin. Böylece işlem iki kez kaydedilmez.')
    first.unmount(); status = 403; const second = mount()
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await waitFor(() => { expect(posted).toHaveLength(2); expect((screen.getByRole('button', { name: 'Aynı isteği yeniden gönder' }) as HTMLButtonElement).disabled).toBe(false) })
    second.unmount(); status = 200; mount()
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı isteği yeniden gönder' }))
    await screen.findByText('Hareket kaydedildi.')
    expect(posted).toHaveLength(3); expect(posted[0]?.body).toBe(posted[1]?.body); expect(posted[0]?.body).toBe(posted[2]?.body)
    expect(new Headers(posted[0]?.headers).get('Idempotency-Key')).toBe(new Headers(posted[1]?.headers).get('Idempotency-Key'))
    expect(new Headers(posted[0]?.headers).get('Idempotency-Key')).toBe(new Headers(posted[2]?.headers).get('Idempotency-Key'))
  })
})

const Compensation = 'ce695555-5555-4555-8555-555555555555'
const Bank = 'ce696666-6666-4666-8666-666666666666'
function nonCashInput(mode: 'own' | 'direct' | 'repayment'): CreditMovementInput {
  return { ...input(), kind: mode === 'repayment' ? 'NonCashRepayment' : 'NonCashCompensation',
    bankEffect: mode === 'own' ? null : { bankAccountId: Bank, amount: '30.00', sourceReference: 'SENTETIK actual debit' },
    nonCashActual: { occurrenceReference: 'SENTETIK partial occurrence', funding: mode === 'own' ? 'BankOwnFunds' : mode === 'direct' ? 'CompanyDirectDebit' : null,
      originalDebt: mode === 'repayment' ? { compensationMovementId: Compensation, expectedCompensationVersion: '9007199254740993' } : null,
      principalSettledAtCompensation: mode === 'direct' ? '30.00' : null } }
}
function approvedCompensation(): CreditMovement {
  return { ...row(), id: Compensation, version: '9007199254740993', status: 'Approved', decidedAtUtc: '2026-11-17T10:00:00Z', source: nonCashInput('own') }
}
const bankPage = () => ({ companyId: Company, items: [{ account: { id: Bank, companyId: Company, currencyId: Currency, displayName: 'SENTETIK bank', isActive: true, isUsableForReceipt: true, version: '2' },
  isOwnProposal: false, isOwnPendingIbanProposal: false, card: { bankName: 'SENTETIK', accountType: 'SENTETIK', branchName: null, branchCode: null, iban: null, accountNumber: null, moneyEligibility: 'Eligible', pendingIbanChange: null, code: null } }] })
function mountNonCash(namespace = `SENTETIK-noncash:${crypto.randomUUID()}`) {
  boundary.propose = true
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const rendered = render(<QueryClientProvider client={client}><CreditMovementsPanel account={{ ...account, group: 'NonCash' }} namespace={namespace} /></QueryClientProvider>)
  return { ...rendered, client }
}
function fillNativeForm() {
  for (const [label, value] of [[T.reference, 'SENTETIK document'], [T.revision, '1'], [T.documentDate, '2026-11-17'], [T.date, '2026-11-17'], [T.amount, '100.00'], [T.reason, 'SENTETIK reason']])
    fireEvent.change(screen.getByLabelText(label!), { target: { value } })
  fireEvent.change(screen.getByLabelText(T.component), { target: { value: 'principal' } })
}
describe('FNS-D129 explicit noncash facts', () => {
  it.each(['1\n', '1\r', '1\r\n', '1'.repeat(129), '١', '1e2', '-1', '.1'])('refuses a non-native explicit settled principal %j', text => {
    const source = nonCashInput('direct')
    const changed = { ...source, nonCashActual: { ...source.nonCashActual!, principalSettledAtCompensation: text } }
    expect(decodeCreditMovement({ ...row(), source: changed }, Company, Account)).toBeNull()
  })
  it.each(['1'.repeat(128), '0.' + '1'.repeat(126), '0000.0000000000000000000000000000000001'])('preserves native raw settled text without JS or decimal28 rounding: %s', text => {
    const source = nonCashInput('direct')
    const changed = { ...source, nonCashActual: { ...source.nonCashActual!, principalSettledAtCompensation: text } }
    expect(decodeCreditMovement({ ...row(), source: changed }, Company, Account)?.source.nonCashActual?.principalSettledAtCompensation).toBe(text)
  })
  it.each(['NonCash', 'Cash'] as const)('shows only the four native %s movement kinds and keeps the empty explicit choice', async group => {
    boundary.propose = true
    vi.stubGlobal('fetch', vi.fn(async () => json({ companyId: Company, items: [] })))
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <CreditMovementsPanel account={{ ...account, group }} namespace={`SENTETIK-kind-options:${crypto.randomUUID()}`} />
    </QueryClientProvider>)
    fireEvent.click(await screen.findByRole('button', { name: T.add }))
    const selector = screen.getByLabelText(T.kind) as HTMLSelectElement
    expect(Array.from(selector.options).map(option => option.value)).toEqual(group === 'NonCash'
      ? ['', 'InterestAccrual', 'OpeningBalance', 'NonCashCompensation', 'NonCashRepayment']
      : ['', 'Drawdown', 'Repayment', 'InterestAccrual', 'OpeningBalance'])
    expect(selector.value).toBe('')
  })
  it.each(['own', 'direct', 'repayment'] as const)('decodes exact %s source and accounting proposal without introducing defaults', mode => {
    const source = nonCashInput(mode); const movement = { ...row(), source }
    expect(decodeCreditMovement(movement, Company, Account)).toEqual(movement)
    const { expectedCreditVersion: unused, replacesOpeningMovementId: replacement, expectedOpeningMovementVersion: original, ...eventSource } = source
    expect(unused).toBe('2'); expect(replacement).toBeNull(); expect(original).toBeNull()
    const proposal = { proposalId: Movement, companyId: Company, status: 'AwaitingMapping', mappingStatus: 'MappingMissing', mappingVersion: null, waitingReasons: ['credit_mapping_missing'], receivedAtUtc: row().proposedAtUtc,
      source: { ...eventSource, eventId: Movement, companyId: Company, movementId: Movement, currencyId: Currency, reversesMovementId: null, approvedBy: 'SENTETIK checker' } }
    expect(decodeCreditPostingProposals({ companyId: Company, items: [proposal] }, Company)?.[0]?.source.nonCashActual).toEqual(source.nonCashActual)
  })
  it.each(['missing', 'unknown', 'funding', 'own-bank', 'own-settled', 'rep-debt', 'rep-version', 'rep-funding', 'numeric-settled', 'rep-bank'] as const)('rejects malformed or incompatible carrier %s', fault => {
    const source = nonCashInput(fault.startsWith('rep-') ? 'repayment' : 'own')
    const a = source.nonCashActual!
    const changed = fault === 'missing' ? { ...source, nonCashActual: undefined }
      : fault === 'unknown' ? { ...source, nonCashActual: { ...a, remainingDebt: '70' } }
      : fault === 'funding' ? { ...source, nonCashActual: { ...a, funding: 'Drawdown' } }
      : fault === 'own-bank' ? { ...source, bankEffect: nonCashInput('direct').bankEffect }
      : fault === 'own-settled' ? { ...source, nonCashActual: { ...a, principalSettledAtCompensation: '0' } }
      : fault === 'rep-debt' ? { ...source, nonCashActual: { ...a, originalDebt: null } }
      : fault === 'rep-version' ? { ...source, nonCashActual: { ...a, originalDebt: { ...a.originalDebt!, expectedCompensationVersion: '9223372036854775808' } } }
      : fault === 'rep-funding' ? { ...source, nonCashActual: { ...a, funding: 'BankOwnFunds' } }
      : fault === 'rep-bank' ? { ...source, bankEffect: null }
      : { ...nonCashInput('direct'), nonCashActual: { ...nonCashInput('direct').nonCashActual!, principalSettledAtCompensation: 30 } }
    expect(decodeCreditMovement({ ...row(), source: changed }, Company, Account)).toBeNull()
  })
  it('preserves absent legacy carrier, zero-principal fee-only repayment and raw explicit zero settlement', () => {
    expect(JSON.stringify(input())).not.toContain('nonCashActual')
    expect(decodeCreditMovement({ ...row(), source: { ...input(), nonCashActual: nonCashInput('own').nonCashActual } }, Company, Account)).toBeNull()
    const fee = { ...nonCashInput('repayment'), components: [{ kind: 'fee', amount: '30.00', functionalAmount: null }] }
    expect(decodeCreditMovement({ ...row(), source: fee }, Company, Account)?.source.components).toEqual(fee.components)
    const source = nonCashInput('direct'); const zero = { ...source, nonCashActual: { ...source.nonCashActual!, principalSettledAtCompensation: '0.000' } }
    expect(decodeCreditMovement({ ...row(), source: zero }, Company, Account)?.source.nonCashActual?.principalSettledAtCompensation).toBe('0.000')
  })
  it('sends bank-own-funds with explicit occurrence and no invented bank or settled principal', async () => {
    const posts: RequestInit[] = []; const fetch = vi.fn(async (url: string, init: RequestInit = {}) => {
      if (init.method === 'POST') { posts.push(init); return json({}, 503) }
      expect(url).not.toContain('bank-accounts'); return json({ companyId: Company, items: [] })
    }); vi.stubGlobal('fetch', fetch); mountNonCash()
    fireEvent.click(await screen.findByRole('button', { name: T.add })); fireEvent.change(screen.getByLabelText(T.kind), { target: { value: 'NonCashCompensation' } })
    fireEvent.change(screen.getByLabelText(T.nonCashFields.funding), { target: { value: 'BankOwnFunds' } })
    fireEvent.change(screen.getByLabelText(T.nonCashFields.occurrenceReference), { target: { value: 'SENTETIK occurrence 1' } }); fillNativeForm()
    fireEvent.click(screen.getByRole('button', { name: T.propose })); await screen.findByText(T.unknown)
    expect(posts).toHaveLength(1); expect(JSON.parse(String(posts[0]?.body)).nonCashActual).toEqual({ occurrenceReference: 'SENTETIK occurrence 1', funding: 'BankOwnFunds', originalDebt: null, principalSettledAtCompensation: null })
    expect(JSON.parse(String(posts[0]?.body)).bankEffect).toBeNull()
  })
  it('selects actual approved compensation id/version and retains frozen repayment body/key across unknown remount', async () => {
    const posts: RequestInit[] = []; let comp = approvedCompensation()
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      if (init.method === 'POST') { posts.push(init); comp = { ...comp, version: '9007199254740994' }; return json({}, 503) }
      if (url.includes('/bank-accounts/master')) return json(bankPage())
      return json({ companyId: Company, items: [comp, { ...comp, id: Account, status: 'Rejected', rejectionReason: 'SENTETIK rejected' }] })
    }))
    const namespace = `SENTETIK-frozen-noncash:${crypto.randomUUID()}`; const first = mountNonCash(namespace)
    fireEvent.click(await screen.findByRole('button', { name: T.add })); fireEvent.change(screen.getByLabelText(T.kind), { target: { value: 'NonCashRepayment' } })
    const selector = await screen.findByLabelText(T.nonCashFields.originalDebt)
    expect((selector as HTMLSelectElement).options).toHaveLength(2)
    fireEvent.change(selector, { target: { value: Compensation } }); fireEvent.change(screen.getByLabelText(T.nonCashFields.occurrenceReference), { target: { value: 'SENTETIK repayment occurrence' } })
    fillNativeForm(); fireEvent.change(await screen.findByLabelText(T.bankAccount), { target: { value: Bank } })
    fireEvent.change(screen.getByLabelText(T.bankAmount), { target: { value: '100.00' } }); fireEvent.change(screen.getByLabelText(T.bankReference), { target: { value: 'SENTETIK bank reference' } })
    fireEvent.click(screen.getByRole('button', { name: T.propose })); await screen.findByText(T.unknown)
    expect(JSON.parse(String(posts[0]?.body)).nonCashActual).toEqual({ occurrenceReference: 'SENTETIK repayment occurrence', funding: null, originalDebt: { compensationMovementId: Compensation, expectedCompensationVersion: '9007199254740993' }, principalSettledAtCompensation: null })
    first.unmount(); mountNonCash(namespace); fireEvent.click(await screen.findByRole('button', { name: T.retry })); await waitFor(() => expect(posts).toHaveLength(2))
    expect(posts[1]?.body).toBe(posts[0]?.body); expect(new Headers(posts[1]?.headers).get('Idempotency-Key')).toBe(new Headers(posts[0]?.headers).get('Idempotency-Key'))
  })
  it('never carries a hidden bank or explicit settled value into a changed bank-own-funds selection', async () => {
    const posts: RequestInit[] = []; vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      if (init.method === 'POST') { posts.push(init); return json({ outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'SENTETIK', issues: [{ field: 'nonCashActual', code: 'credit_non_cash_actual_invalid' }] }, 422) }
      return url.includes('/bank-accounts/master') ? json(bankPage()) : json({ companyId: Company, items: [] })
    })); mountNonCash(); fireEvent.click(await screen.findByRole('button', { name: T.add }))
    fireEvent.change(screen.getByLabelText(T.kind), { target: { value: 'NonCashCompensation' } })
    fireEvent.change(screen.getByLabelText(T.nonCashFields.funding), { target: { value: 'CompanyDirectDebit' } })
    fireEvent.change(await screen.findByLabelText(T.bankAccount), { target: { value: Bank } })
    fireEvent.change(screen.getByLabelText(T.bankAmount), { target: { value: '30.00' } }); fireEvent.change(screen.getByLabelText(T.bankReference), { target: { value: 'SENTETIK actual debit' } })
    fireEvent.change(screen.getByLabelText(T.nonCashFields.principalSettledAtCompensation), { target: { value: '30.00' } })
    fireEvent.change(screen.getByLabelText(T.nonCashFields.funding), { target: { value: 'BankOwnFunds' } }); fillNativeForm()
    fireEvent.change(screen.getByLabelText(T.nonCashFields.occurrenceReference), { target: { value: 'SENTETIK separate occurrence' } })
    expect(screen.queryByLabelText(T.bankAccount)).toBeNull(); expect(screen.queryByLabelText(T.nonCashFields.principalSettledAtCompensation)).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: T.propose })); await screen.findByText(/credit_non_cash_actual_invalid/)
    expect(posts).toHaveLength(1); const body = JSON.parse(String(posts[0]?.body))
    expect(body.bankEffect).toBeNull(); expect(body.nonCashActual.principalSettledAtCompensation).toBeNull()
  })
  it('does not replace a selected compensation version when the native list refreshes', async () => {
    let comp = approvedCompensation(); const posts: RequestInit[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
      if (init.method === 'POST') { posts.push(init); return json({}, 503) }
      return url.includes('/bank-accounts/master') ? json(bankPage()) : json({ companyId: Company, items: [comp] })
    })); const { client } = mountNonCash(); fireEvent.click(await screen.findByRole('button', { name: T.add }))
    fireEvent.change(screen.getByLabelText(T.kind), { target: { value: 'NonCashRepayment' } })
    fireEvent.change(await screen.findByLabelText(T.nonCashFields.originalDebt), { target: { value: Compensation } })
    comp = { ...comp, version: '9007199254740994' }; await act(async () => { await client.refetchQueries({ queryKey: [] }) })
    await screen.findByText(T.compensationChanged)
    expect((screen.getByLabelText(T.nonCashFields.originalDebt) as HTMLSelectElement).value).toBe('')
    expect(screen.getByRole('button', { name: T.propose }).matches(':disabled')).toBe(true); expect(posts).toHaveLength(0)
  })
  it('cannot submit linked repayment when no actual approved compensation is readable', async () => {
    const fetch = vi.fn(async (_url: RequestInfo | URL, _init?: RequestInit) => json({ companyId: Company, items: [] })); vi.stubGlobal('fetch', fetch); mountNonCash()
    fireEvent.click(await screen.findByRole('button', { name: T.add })); fireEvent.change(screen.getByLabelText(T.kind), { target: { value: 'NonCashRepayment' } })
    await screen.findByText(T.noCompensations); expect(screen.queryByLabelText(T.nonCashFields.originalDebt)).toBeNull()
    expect(screen.getByRole('button', { name: T.propose }).matches(':disabled')).toBe(true)
    expect(fetch.mock.calls.every(([, init]) => (init as RequestInit | undefined)?.method !== 'POST')).toBe(true)
  })
})
