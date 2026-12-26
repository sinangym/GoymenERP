/** Synthetic component sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { contextKey, contextKeyString, initialShellState, type ShellState } from '../../shell/shellState'
import { PRODUCT_CAPABILITY, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY } from '../capabilities'
import { decidePurpose, fetchPurpose, proposePurpose } from './api'
import { resetPurposeAttemptsForTests } from './attempt'
import { PURPOSE_SOURCE, type PurposeView } from './contract'
import { PurposeProfilePanel } from './PurposeProfilePanel'
import { PURPOSE_TEXT as T } from './text'

const COMPANY = '11111111-1111-1111-1111-111111111111'
const PRODUCT = '22222222-2222-2222-2222-222222222222'
const ACTOR = '44444444-4444-4444-4444-444444444444'
const OTHER = '55555555-5555-5555-5555-555555555555'
const PROPOSAL = '66666666-6666-6666-6666-666666666666'
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ actorId: 'synthetic-actor', sessionEpoch: 1,
  companyId: '11111111-1111-1111-1111-111111111111', committedContextRevision: 1,
  requestFenceGeneration: 1, capabilityGeneration: 'g1', namespace: 'synthetic-namespace' })), report: vi.fn() }))
let currentShell: ShellState
vi.mock('../../shell/shellContext', () => ({ useShellState: () => currentShell }))
vi.mock('../../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
vi.mock('./api', () => ({ PURPOSE_API_BASE: '/api/v1', fetchPurpose: vi.fn(), proposePurpose: vi.fn(), decidePurpose: vi.fn() }))
const clients: QueryClient[] = []
const NONE = { purchasable: null, sellable: null, productionInput: null, productionOutput: null }
const unset = (overrides: Partial<PurposeView> = {}): PurposeView => ({ companyId: COMPANY, productId: PRODUCT, productVersion: '7',
  isDraft: false, roles: NONE, derivedRoles: [], profileVersion: '0', boughtForResale: null, customerGoodsProcessing: null, defaultPurchasePurpose: null,
  workCenters: [], allowedClasses: [], updatedAtUtc: null, pending: null, sourceVersion: PURPOSE_SOURCE, ...overrides })
const pending = (proposedBy: string): PurposeView => unset({ pending: { proposalId: PROPOSAL, status: 1, expectedProfileVersion: '0',
  profile: { roles: { purchasable: true, sellable: true, productionInput: true, productionOutput: false }, boughtForResale: true, customerGoodsProcessing: false,
    defaultPurchasePurpose: 3, workCenters: [] }, proposedBy, proposedInCompanyId: COMPANY,
  reason: 'SENTETIK öneri', proposedAtUtc: '2026-12-26T06:00:00Z', decidedBy: null, decisionReason: null, decidedAtUtc: null } })

function shell(capabilities: string[]) {
  currentShell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
    activeContext: { userId: ACTOR, scopeMode: 'single', companyId: COMPANY, capabilityGeneration: 'g1', capabilities } }
}
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0, refetchOnWindowFocus: false } } })
  clients.push(client)
  render(<QueryClientProvider client={client}><PurposeProfilePanel companyId={COMPANY} productId={PRODUCT}
    queryNamespace={contextKeyString(contextKey(currentShell)!)} /></QueryClientProvider>)
}
beforeEach(() => {
  vi.clearAllMocks()
  let key = 0
  vi.stubGlobal('crypto', { randomUUID: () => `77777777-7777-7777-7777-${String(++key).padStart(12, '0')}` })
  shell([PRODUCT_CAPABILITY.productsDetail, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY])
  vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: unset() })
  vi.mocked(proposePurpose).mockResolvedValue({ type: 'applied', data: { profile: pending(ACTOR), isReplay: false, originalCorrelationId: 'synthetic-original' } })
  vi.mocked(decidePurpose).mockResolvedValue({ type: 'applied', data: { profile: unset(), isReplay: false, originalCorrelationId: 'synthetic-original' } })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetPurposeAttemptsForTests(); vi.unstubAllGlobals() })

describe('Z-01 card purpose profile', () => {
  it('shows an unset card as unset and manufactures no default purpose or account', async () => {
    mount()
    expect(await screen.findByText(T.unset)).toBeTruthy()
    expect(document.body.textContent).not.toMatch(/150|153/)
  })

  it('refuses a default purpose that its attributes do not back, and sends nothing', async () => {
    mount()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.propose }))
    // Purchasable and sellable alone do not allow Trade: it needs its own resale flag.
    await user.click(screen.getByRole('checkbox', { name: T.purchasable }))
    await user.click(screen.getByRole('checkbox', { name: T.sellable }))
    await user.selectOptions(screen.getByLabelText(T.purpose), '2')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK gerekçe')
    await user.click(screen.getByRole('button', { name: T.submit }))
    expect(await screen.findByText(T.purposeMismatch)).toBeTruthy()
    expect(proposePurpose).not.toHaveBeenCalled()
  })

  it('proposes the same sheet as production input and bought for resale with the purpose decided on the order', async () => {
    mount()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.propose }))
    await user.click(screen.getByRole('checkbox', { name: T.productionInput }))
    await user.click(screen.getByRole('checkbox', { name: T.purchasable }))
    await user.click(screen.getByRole('checkbox', { name: T.sellable }))
    await user.selectOptions(screen.getByLabelText(T.purpose), '3')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK gerekçe')
    await user.click(screen.getByRole('button', { name: T.submit }))
    await waitFor(() => expect(proposePurpose).toHaveBeenCalledTimes(1))
    const [company, product, body] = vi.mocked(proposePurpose).mock.calls[0]
    expect([company, product]).toEqual([COMPANY, PRODUCT])
    expect(body).toMatchObject({ expectedProductVersion: '7', expectedProfileVersion: '0',
      roles: { purchasable: true, sellable: true, productionInput: true, productionOutput: false }, boughtForResale: false, customerGoodsProcessing: false,
      defaultPurchasePurpose: 3, workCenters: [], reason: 'SENTETIK gerekçe' })
  })

  it('locks a family-derived role and offers no proposal on a draft card', async () => {
    vi.mocked(fetchPurpose).mockResolvedValueOnce({ type: 'ok-single', data: unset({ roles: { ...NONE, purchasable: true }, derivedRoles: ['purchasable'] }) })
    mount()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.propose }))
    expect((screen.getByRole('checkbox', { name: new RegExp(T.purchasable) }) as HTMLInputElement).disabled).toBe(true)
    cleanup()
    vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: unset({ isDraft: true }) })
    mount()
    expect(await screen.findByText(T.draftCard)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.propose })).toBeNull()
  })

  it('shows the self-decision refusal as a clear message, not a locked unknown', async () => {
    vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: pending(OTHER) })
    vi.mocked(decidePurpose).mockResolvedValue({ type: 'refused', status: 409, code: 'product_purpose_profile_self_decision', terminalReplay: false })
    mount()
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText(T.decisionReason), 'SENTETIK onay')
    await user.click(screen.getByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.selfDecision)).toBeTruthy()
    expect(screen.queryByText(T.unknown)).toBeNull()
  })

  it('never lets the proposer decide their own proposal', async () => {
    vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: pending(ACTOR) })
    mount()
    expect(await screen.findByText(T.ownProposal)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(screen.queryByRole('button', { name: T.propose })).toBeNull()
  })

  it('lets another person approve with a reason', async () => {
    vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: pending(OTHER) })
    mount()
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: T.approve }))
    expect(await screen.findByText(T.decisionRequired)).toBeTruthy()
    expect(decidePurpose).not.toHaveBeenCalled()
    await user.type(screen.getByLabelText(T.decisionReason), 'SENTETIK onay')
    await user.click(screen.getByRole('button', { name: T.approve }))
    await waitFor(() => expect(decidePurpose).toHaveBeenCalledWith(COMPANY, PRODUCT, PROPOSAL, { decision: 1, reason: 'SENTETIK onay' },
      expect.any(String)))
  })

  it('without either grant the card is read-only', async () => {
    shell([PRODUCT_CAPABILITY.productsDetail])
    vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: pending(OTHER) })
    mount()
    expect(await screen.findByText(T.readOnly)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    expect(screen.queryByRole('button', { name: T.propose })).toBeNull()
  })

  it('names every unevaluated role that a proposal or a decision would save as "Hayır" (never silently)', async () => {
    mount()
    await userEvent.click(await screen.findByRole('button', { name: T.propose }))
    expect(screen.getByText(`${T.savedAsNo}${T.purchasable}, ${T.sellable}, ${T.productionInput}, ${T.productionOutput}`)).toBeTruthy()
    await userEvent.click(screen.getByLabelText(T.purchasable))
    expect(screen.getByText(`${T.savedAsNo}${T.sellable}, ${T.productionInput}, ${T.productionOutput}`)).toBeTruthy()
    cleanup()
    vi.mocked(fetchPurpose).mockResolvedValue({ type: 'ok-single', data: pending('55555555-5555-5555-5555-555555555555') })
    mount()
    expect(await screen.findByText(`${T.savedAsNo}${T.productionOutput}`)).toBeTruthy()
  })
})
