// SENTETIK — synthetic identities only. Peşin müşteri kuralı.
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { WorkingTermsPanel } from './WorkingTermsPanel'
import { WORKING_TERMS_ISSUE, WORKING_TERMS_TEXT as T } from './WorkingTermsText'

const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({ actorId: 'a', namespace: 'ns' })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))

const COMPANY = 'aaaaaaaa-0000-4000-8000-000000000001'
const PARTY = '11111111-1111-4111-8111-111111111111'
const ACCOUNT = '44444444-4444-4444-8444-444444444444'
const RECORD = '55555555-5555-4555-8555-555555555555'

const record = (over: Record<string, unknown> = {}) => ({
  id: RECORD, companyId: COMPANY, partyId: PARTY, companyAccountId: ACCOUNT, terms: 'Credit', status: 'Approved',
  source: 'Direct', reason: 'SENTETIK gerekçe', revision: '1', rejectionReason: null, proposedAtUtc: '2026-12-22T10:00:00+00:00',
  decidedAtUtc: '2026-12-22T10:00:00+00:00', supersededAtUtc: null, version: '1', ...over,
})
const notSelected = { companyId: COMPANY, partyId: PARTY, companyAccountId: ACCOUNT, terms: 'NotSelected', effective: null,
  pending: null, revision: '0', isOwnPending: false }
const credit = { ...notSelected, terms: 'Credit', effective: record(), revision: '1' }

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })

interface Call { readonly url: string; readonly init: RequestInit | undefined }

function install(...replies: (() => Response)[]) {
  const calls: Call[] = []
  let index = 0
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    calls.push({ url: typeof input === 'string' ? input : input.toString(), init })
    const reply = replies[Math.min(index, replies.length - 1)]!
    index += 1
    return reply()
  }))
  return calls
}

function renderPanel(props: { canPropose?: boolean; canApprove?: boolean } = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  render(<QueryClientProvider client={client}>
    <WorkingTermsPanel companyId={COMPANY} namespace="ns" partyId={PARTY} companyAccountId={ACCOUNT}
      canPropose={props.canPropose ?? false} canApprove={props.canApprove ?? false} />
  </QueryClientProvider>)
}

describe('WorkingTermsPanel', () => {
  beforeEach(() => { boundary.capture.mockClear(); boundary.report.mockClear() })
  afterEach(() => { cleanup(); vi.unstubAllGlobals() })

  it('shows NotSelected as "Seçilmedi" (never Vadeli) and offers no command to a reader', async () => {
    const calls = install(() => json(notSelected))
    renderPanel()
    const current = await screen.findByTestId('working-terms-current')
    expect(current.querySelector('[data-working-terms]')?.getAttribute('data-working-terms')).toBe('NotSelected')
    expect(current.textContent).toContain('Seçilmedi')
    expect(screen.queryByTestId('working-terms-change')).toBeNull()
    expect(calls[0]?.url).toContain(`/finance/working-terms/parties/${PARTY}/accounts/${ACCOUNT}`)
    expect(new Headers(calls[0]?.init?.headers).get('X-Company-Id')).toBe(COMPANY)
  })

  it('lets an approver set the terms in one step with a reason and the revision it looked at', async () => {
    const calls = install(() => json(notSelected),
      () => json({ outcome: 'Succeeded', resource: record(), isReplay: false, originalCorrelationId: 'c', issues: [] }),
      () => json(credit))
    const user = userEvent.setup()
    renderPanel({ canApprove: true })
    await screen.findByTestId('working-terms-change')
    expect((screen.getByRole('button', { name: T.setCredit }) as HTMLButtonElement).disabled).toBe(true)
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK vadeli')
    await user.click(screen.getByRole('button', { name: T.setCredit }))
    expect(await screen.findByTestId('working-terms-saved')).toBeTruthy()
    const command = calls[1]!
    expect(command.url).toMatch(/\/finance\/working-terms$/)
    expect(JSON.parse(String(command.init?.body))).toEqual({
      partyId: PARTY, companyAccountId: ACCOUNT, terms: 'Credit', reason: 'SENTETIK vadeli', expectedRevision: '0',
    })
    expect(new Headers(command.init?.headers).get('Idempotency-Key')).toMatch(/^[0-9a-f]{32}$/)
  })

  it('shows the server refusal of Credit → Cash while a limit is live', async () => {
    install(() => json(credit), () => json({
      outcome: 'ValidationFailed', resource: null, isReplay: false, originalCorrelationId: 'c',
      issues: [{ field: 'terms', code: 'working_terms_cash_has_credit_limit' }],
    }, 422), () => json(credit))
    const user = userEvent.setup()
    renderPanel({ canApprove: true })
    await screen.findByTestId('working-terms-change')
    expect(screen.queryByRole('button', { name: T.setCredit })).toBeNull()
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK pesin')
    await user.click(screen.getByRole('button', { name: T.setCash }))
    expect((await screen.findByTestId('working-terms-issues')).textContent)
      .toBe(WORKING_TERMS_ISSUE.working_terms_cash_has_credit_limit)
  })

  it('keeps the same key for an unknown outcome and resends it unchanged', async () => {
    const calls = install(() => json(notSelected), () => new Response(null, { status: 503 }),
      () => json({ outcome: 'Succeeded', resource: record(), isReplay: true, originalCorrelationId: 'first', issues: [] }, 200,
        { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'first' }),
      () => json(credit))
    const user = userEvent.setup()
    renderPanel({ canPropose: true })
    await screen.findByTestId('working-terms-change')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK öneri')
    await user.click(screen.getByRole('button', { name: T.proposeCredit }))
    await screen.findByTestId('working-terms-unknown')
    await user.click(screen.getByRole('button', { name: T.resend }))
    expect((await screen.findByTestId('working-terms-saved')).textContent).toBe(T.replayed)
    const first = new Headers(calls[1]?.init?.headers).get('Idempotency-Key')
    expect(new Headers(calls[2]?.init?.headers).get('Idempotency-Key')).toBe(first)
    expect(calls[2]?.init?.body).toBe(calls[1]?.init?.body)
    expect(calls[1]?.url).toMatch(/\/finance\/working-terms\/proposals$/)
  })

  it('lets another approver decide a pending proposal and never the proposer', async () => {
    const pending = record({ id: '66666666-6666-4666-8666-666666666666', terms: 'Cash', status: 'Proposed', source: 'Proposal',
      revision: null, decidedAtUtc: null })
    install(() => json({ ...credit, pending, isOwnPending: true }))
    renderPanel({ canApprove: true })
    await screen.findByTestId('working-terms-pending')
    expect(screen.queryByTestId('working-terms-decision')).toBeNull()
    cleanup()
    install(() => json({ ...credit, pending, isOwnPending: false }))
    renderPanel({ canApprove: true })
    expect(await screen.findByTestId('working-terms-decision')).toBeTruthy()
  })

  it('reports 403 to the shell boundary and shows a malformed answer as such', async () => {
    install(() => new Response(null, { status: 403 }))
    renderPanel()
    await waitFor(() => expect(boundary.report).toHaveBeenCalledWith(403, expect.anything()))
    cleanup()
    install(() => json({ ...notSelected, terms: 'Credit' }))
    renderPanel()
    await waitFor(() => expect(screen.getByTestId('working-terms-panel').getAttribute('data-state')).toBe('malformed-response'))
  })
})
