import { afterEach, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { BankInstitutionPreparationPanel } from '../ai/BankInstitutionPreparationPanel'
import { BankInstitutionsPage } from './CollateralPoliciesPage'
import { FINANCE_POLICY_TEXT } from './financePolicyText'
import { COLLATERAL_POLICY_TEXT } from './collateralPolicyText'
import { BANK_PREPARATION_STATE } from '../ai/bankInstitutionPreparation'
import { BANK_PREPARATION_TEXT } from '../ai/bankInstitutionPreparationText'
import { clearPendingFinancePolicies } from './pendingFinancePolicies'
const identity = vi.hoisted(() => ({ company: '11111111-1111-4111-8111-111111111111', actor: '22222222-2222-4222-8222-222222222222', epoch: 0, revision: 1 }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ phase: 'idle', sessionEpoch: identity.epoch, routeEntryGeneration: 1, committedContextRevision: identity.revision, requestFenceGeneration: identity.revision,
  activeContext: { userId: identity.actor, companyId: identity.company, scopeMode: 'single', capabilityGeneration: 'synthetic', capabilities: ['settings.finance-policies.prepare', 'settings.bank-institutions.prepare'] } }) }))
const boundary = vi.hoisted(() => ({ capture: () => 'Synthetic', report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
const bank = '33333333-3333-4333-8333-333333333333'
const proposal = { expectedVersion: '1', bankInstitutionId: bank, name: 'Yeni sentetik', eftCode: '0007', active: false, validFrom: '2026-11-29', validThrough: null, reason: 'Açık gerekçe' }
const preparation = () => ({ companyId: identity.company, actorId: identity.actor, sourceSha256: 'a'.repeat(64), screenPath: '/ayarlar/banka-kurumlari',
  nativeRequest: { expectedVersion: '1', validFrom: proposal.validFrom, validThrough: null, entries: [{ bankInstitutionId: bank, name: proposal.name, eftCode: '0007', active: false }], reason: proposal.reason },
  changes: [{ field: 'name', before: 'Eski sentetik', after: proposal.name }], hasSegregationOfDutiesConflict: null, affectedOperations: null })
const workspace = () => ({ companyId: identity.company, businessDate: '2026-11-29', versions: [{ companyId: identity.company, policyId: '44444444-4444-4444-8444-444444444444', version: 1, stateVersion: 2, state: 'Published', validFrom: '2026-11-29', validThrough: null, retiredFrom: null,
  preparedBy: 'Synthetic', preparedAtUtc: '2026-11-29T00:00:00Z', publishedBy: 'Other', publishedAtUtc: '2026-11-29T00:00:00Z', reason: 'Synthetic', entries: [{ bankInstitutionId: bank, name: 'Eski sentetik', eftCode: '0007', active: true, sourceVersion: 'settings.bank-institutions:synthetic:1' }] }] })
const json = (value: unknown, status = 200) => new Response(JSON.stringify(value), { status, headers: { 'Content-Type': 'application/json' } })
function show() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  const page = () => <MemoryRouter initialEntries={[{ pathname: '/ayarlar/banka-kurumlari', state: { [BANK_PREPARATION_STATE]: { proposal, preparation: preparation() } } }]}><QueryClientProvider client={client}><BankInstitutionsPage /></QueryClientProvider></MemoryRouter>
  const view = render(page()); return { ...view, refresh: () => view.rerender(page()) }
}
afterEach(() => { cleanup(); vi.unstubAllGlobals(); clearPendingFinancePolicies(); identity.epoch = 0; identity.revision = 1 })
it('revalidates actual source, fills the native human form, and creates no draft until its original submit', async () => {
  const nativeWrites: unknown[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (url.includes('/ai/preparations/')) { expect(JSON.parse(String(init?.body))).toEqual(proposal); expect(new Headers(init?.headers).get('Idempotency-Key')).toBeNull(); return json(preparation()) }
    if (init?.method === 'POST') { nativeWrites.push(JSON.parse(String(init.body))); return new Response(null, { status: 204 }) }
    return json(workspace())
  }))
  show(); await screen.findByText(BANK_PREPARATION_TEXT.handoff)
  expect(nativeWrites).toHaveLength(0); expect(screen.getByLabelText(COLLATERAL_POLICY_TEXT.name)).toHaveProperty('value', proposal.name)
  fireEvent.click(screen.getByRole('button', { name: FINANCE_POLICY_TEXT.prepare }))
  await waitFor(() => expect(nativeWrites).toHaveLength(1)); expect(nativeWrites[0]).toEqual(preparation().nativeRequest)
})
it('refuses changed native evidence and never copies tampered or stale navigation state into the form', async () => {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => url.includes('/ai/preparations/') ? json({ ...preparation(), sourceSha256: 'b'.repeat(64) }) : json(workspace())))
  show(); await screen.findByText(BANK_PREPARATION_TEXT.stale)
  expect(screen.queryByLabelText(COLLATERAL_POLICY_TEXT.name)).toBeNull()
})

it('preparation entry uses actual catalog identity and only reads a structured proposal before form navigation', async () => {
  const proposals: unknown[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') { expect(url).toContain('/ai/preparations/bank-institutions'); proposals.push(JSON.parse(String(init.body))); return json(preparation()) }
    return json(workspace())
  }))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<MemoryRouter><QueryClientProvider client={client}><BankInstitutionPreparationPanel companyId={identity.company} /></QueryClientProvider></MemoryRouter>)
  await screen.findByLabelText(BANK_PREPARATION_TEXT.choose)
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.choose), { target: { value: bank } })
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.name), { target: { value: proposal.name } })
  fireEvent.click(screen.getByLabelText(BANK_PREPARATION_TEXT.active))
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.reason), { target: { value: proposal.reason } })
  fireEvent.click(screen.getByRole('button', { name: BANK_PREPARATION_TEXT.preview }))
  await screen.findByRole('button', { name: BANK_PREPARATION_TEXT.open })
  expect(proposals).toEqual([proposal]); expect(screen.getByRole('note').textContent).toBe(BANK_PREPARATION_TEXT.unknown)
})

it.each(['session', 'company'])('discards a late owner handoff response after the %s boundary changes', async change => {
  let release: ((response: Response) => void) | undefined
  const pending = new Promise<Response>(resolve => { release = resolve })
  let preparationReads = 0
  vi.stubGlobal('fetch', vi.fn(async (url: string) => url.includes('/ai/preparations/') ? ++preparationReads === 1 ? pending : json({}, 503) : json(workspace())))
  const oldPreparation = preparation(), view = show()
  await waitFor(() => expect(release).toBeDefined())
  // Readiness is asserted against an actual in-flight POST, not just an allocated promise.
  await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).includes('/ai/preparations/'))).toBe(true))
  const originalCompany = identity.company
  if (change === 'session') identity.epoch++
  else { identity.company = '55555555-5555-4555-8555-555555555555'; identity.revision++ }
  view.refresh()
  await act(async () => { release?.(json(oldPreparation)); await pending })
  expect(screen.queryByText(BANK_PREPARATION_TEXT.handoff)).toBeNull()
  expect(screen.queryByDisplayValue(proposal.name)).toBeNull()
  identity.company = originalCompany
})
it('discards the panel proposal result when the same actor starts a new session before its response', async () => {
  let release: ((response: Response) => void) | undefined
  const pending = new Promise<Response>(resolve => { release = resolve })
  vi.stubGlobal('fetch', vi.fn(async (url: string) => url.includes('/ai/preparations/') ? pending : json(workspace())))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  const page = () => <MemoryRouter><QueryClientProvider client={client}><BankInstitutionPreparationPanel companyId={identity.company} /></QueryClientProvider></MemoryRouter>
  const view = render(page()); await screen.findByLabelText(BANK_PREPARATION_TEXT.choose)
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.choose), { target: { value: bank } })
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.reason), { target: { value: proposal.reason } })
  fireEvent.click(screen.getByRole('button', { name: BANK_PREPARATION_TEXT.preview }))
  await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).includes('/ai/preparations/'))).toBe(true))
  identity.epoch++; view.rerender(page())
  await act(async () => { release?.(json(preparation())); await pending })
  expect(screen.queryByRole('button', { name: BANK_PREPARATION_TEXT.open })).toBeNull()
})

it('language preparation consumes the native gateway schema result and reuses the existing form handoff', async () => {
  const requests: unknown[] = [], question = 'Kurum adını Yeni sentetik yap, etkinliği kapat. Gerekçe Açık gerekçe.'
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') { expect(url).toContain('/from-text'); requests.push(JSON.parse(String(init.body))); return json({ proposal, preparation: preparation() }) }
    return json(workspace())
  }))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } })
  render(<MemoryRouter><QueryClientProvider client={client}><BankInstitutionPreparationPanel companyId={identity.company} /></QueryClientProvider></MemoryRouter>)
  await screen.findByLabelText(BANK_PREPARATION_TEXT.choose)
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.choose), { target: { value: bank } })
  fireEvent.change(screen.getByLabelText(BANK_PREPARATION_TEXT.question), { target: { value: question } })
  fireEvent.click(screen.getByRole('button', { name: BANK_PREPARATION_TEXT.fromText }))
  await screen.findByRole('button', { name: BANK_PREPARATION_TEXT.open })
  expect(requests).toEqual([{ question, expectedVersion: '1', bankInstitutionId: bank }])
  expect(screen.getByText(BANK_PREPARATION_TEXT.unknown)).not.toBeNull()
})
