/** Synthetic component sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../../shell/shellState'
import { PRODUCT_CAPABILITY, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY } from '../capabilities'
import { decidePurpose, proposePurpose } from '../purposeProfile/api'
import { fetchMappingPage } from './api'
import type { MappingRow } from './contract'
import { PurposeMappingPage } from './PurposeMappingPage'
import { MAPPING_TEXT as T } from './text'
import { PURPOSE_TEXT as P } from '../purposeProfile/text'

const COMPANY = '11111111-1111-1111-1111-111111111111'
const A = '22222222-2222-2222-2222-222222222222'
const B = '33333333-3333-3333-3333-333333333333'
const C = '66666666-6666-6666-6666-666666666666'
const PROPOSAL = '66666666-6666-6666-6666-666666666666'
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ actorId: 'synthetic-actor', sessionEpoch: 1,
  companyId: '11111111-1111-1111-1111-111111111111', committedContextRevision: 1,
  requestFenceGeneration: 1, capabilityGeneration: 'g1', namespace: 'synthetic-namespace' })), report: vi.fn() }))
let currentShell: ShellState
vi.mock('../../shell/shellContext', () => ({ useShellState: () => currentShell }))
vi.mock('../../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
vi.mock('./api', () => ({ fetchMappingPage: vi.fn() }))
vi.mock('../purposeProfile/api', () => ({ PURPOSE_API_BASE: '/api/v1', fetchPurpose: vi.fn(), proposePurpose: vi.fn(), decidePurpose: vi.fn() }))
const clients: QueryClient[] = []
const PENDING = { proposalId: PROPOSAL, status: 1 as const, expectedProfileVersion: '0',
  profile: { roles: { purchasable: true, sellable: true, productionInput: false, productionOutput: true }, boughtForResale: true,
    customerGoodsProcessing: false, defaultPurchasePurpose: 2 as const, workCenters: [] },
  proposedBy: '55555555-5555-5555-5555-555555555555', proposedInCompanyId: COMPANY, reason: 'SENTETIK toplu oneri',
  proposedAtUtc: '2026-12-26T06:00:00Z', decidedBy: null, decidedAtUtc: null, decisionReason: null }
const row = (over: Partial<MappingRow> = {}): MappingRow => ({ productId: A, code: 'MAM-0001', name: 'SENTETIK mamul A', productVersion: '3', isDraft: false,
  roles: { purchasable: true, sellable: true, productionInput: true, productionOutput: true }, profileVersion: '0', boughtForResale: null,
  customerGoodsProcessing: null, defaultPurchasePurpose: null, workCenters: [], allowedClasses: [1], pending: null,
  missing: ['defaultPurchasePurpose', 'workCenters'], ...over })

function shell(capabilities: string[]) {
  currentShell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
    activeContext: { userId: '44444444-4444-4444-4444-444444444444', scopeMode: 'single', companyId: COMPANY, capabilityGeneration: 'g1', capabilities } }
}
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0, refetchOnWindowFocus: false } } })
  clients.push(client)
  render(<MemoryRouter><QueryClientProvider client={client}><PurposeMappingPage /></QueryClientProvider></MemoryRouter>)
}
beforeEach(() => {
  vi.clearAllMocks()
  let key = 0
  vi.stubGlobal('crypto', { randomUUID: () => `77777777-7777-7777-7777-${String(++key).padStart(12, '0')}` })
  shell([PRODUCT_CAPABILITY.productsList, PRODUCT_PROPOSE_PURPOSE_PROFILE_CAPABILITY, PRODUCT_DECIDE_PURPOSE_PROFILE_CAPABILITY])
  vi.mocked(fetchMappingPage).mockResolvedValue({ type: 'ok-single', data: { companyId: COMPANY, nextAfter: null,
    items: [row(), row({ productId: B, code: 'MAM-0002', name: 'SENTETIK mamul B', pending: PENDING,
      roles: { purchasable: true, sellable: true, productionInput: null, productionOutput: true } })] } })
})
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); vi.unstubAllGlobals() })

describe('Z-01 bulk mapping / capacity list', () => {
  it('lists the gaps and shows accounts and quantities as unreadable, never as zero', async () => {
    mount()
    expect(await screen.findByText('SENTETIK mamul A')).toBeTruthy()
    expect(screen.getAllByText('varsayılan amaç, izinli hat')).toHaveLength(2)
    expect(screen.getAllByText(T.unreadable)).toHaveLength(12)
    expect(screen.queryByText('0,00')).toBeNull()
  })

  it('refuses a bulk proposal that includes a card with a pending proposal, and sends one op 8 proposal per card otherwise', async () => {
    vi.mocked(proposePurpose).mockResolvedValue({ type: 'unknown', reason: 'network-error' })
    mount()
    await screen.findByText('SENTETIK mamul A')
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0001`))
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0002`))
    await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK toplu')
    await userEvent.selectOptions(screen.getByRole('combobox'), '1')
    await userEvent.click(screen.getByRole('button', { name: T.submitPropose }))
    expect((await screen.findByRole('alert')).textContent).toBe(`MAM-0002: ${T.notProposable}`)
    expect(proposePurpose).not.toHaveBeenCalled()
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0002`))
    await userEvent.click(screen.getByRole('button', { name: T.submitPropose }))
    await waitFor(() => expect(proposePurpose).toHaveBeenCalledTimes(1))
    const [company, product, body] = vi.mocked(proposePurpose).mock.calls[0]
    expect([company, product, body.defaultPurchasePurpose, body.expectedProductVersion, body.workCenters]).toEqual([COMPANY, A, 1, '3', []])
    // An unknown outcome is re-sent with the SAME key and body, never a new one.
    await userEvent.click(await screen.findByRole('button', { name: T.retry }))
    await waitFor(() => expect(proposePurpose).toHaveBeenCalledTimes(2))
    expect(vi.mocked(proposePurpose).mock.calls[1]).toEqual(vi.mocked(proposePurpose).mock.calls[0])
  })

  it('decides only the selected pending proposals (op 9) and shows no write action without the capabilities', async () => {
    vi.mocked(decidePurpose).mockResolvedValue({ type: 'refused', status: 409, code: 'product_purpose_profile_self_decision', terminalReplay: false })
    mount()
    await screen.findByText('SENTETIK mamul B')
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0001`))
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0002`))
    await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK karar')
    await userEvent.click(screen.getByRole('button', { name: T.approve }))
    await waitFor(() => expect(decidePurpose).toHaveBeenCalledTimes(1))
    expect(vi.mocked(decidePurpose).mock.calls[0].slice(1, 4)).toEqual([B, PROPOSAL, { decision: 1, reason: 'SENTETIK karar' }])
    // inceleme: the selected card without a proposal is named as skipped; the refusal says why nothing happened.
    expect(await screen.findByText(`(${T.rowSkipped})`)).toBeTruthy()
    expect(await screen.findByText(`(${T.rowNotDone}: ${P.selfDecision} — ${T.rowWaiting})`)).toBeTruthy()
    cleanup()
    shell([PRODUCT_CAPABILITY.productsList])
    mount()
    expect(await screen.findByText(T.readOnly)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.submitPropose })).toBeNull()
  })

  it('is forbidden without the list capability', () => {
    shell([])
    mount()
    expect(fetchMappingPage).not.toHaveBeenCalled()
  })

  it('shows what each pending proposal approves and keeps the approval closed until a shown proposal is selected', async () => {
    mount()
    const summary = await screen.findByLabelText(`${P.pending}: MAM-0002`)
    expect(summary.textContent).toContain('SENTETIK toplu oneri')
    expect(summary.textContent).toContain(P.purposeTrade)
    // inceleme: today's roles and every change written "before → after" (four roles + the resale flag).
    expect(summary.textContent).toContain(`${T.rolesToday}: ${P.purchasable} ${P.yes}`)
    expect(summary.textContent).toContain(`${P.productionInput}: ${P.unsetShort} → ${P.no}`)
    expect(summary.textContent).toContain(`${P.boughtForResale}: ${P.unsetShort} → ${P.yes}`)
    expect(summary.textContent).not.toContain(`${P.purchasable}: `)
    expect(summary.textContent).toContain(`${P.customerGoodsProcessing}: ${P.no}`)
    expect((screen.getByRole('button', { name: T.approve }) as HTMLButtonElement).disabled).toBe(true)
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0001`))
    expect((screen.getByRole('button', { name: T.approve }) as HTMLButtonElement).disabled).toBe(true)
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0002`))
    expect((screen.getByRole('button', { name: T.approve }) as HTMLButtonElement).disabled).toBe(false)
  })

  it("stops the loop on a 401/403 and keeps an unclear card's key through another action", async () => {
    vi.mocked(fetchMappingPage).mockResolvedValue({ type: 'ok-single', data: { companyId: COMPANY, nextAfter: null,
      items: [row(), row({ productId: B, code: 'MAM-0002', name: 'SENTETIK mamul B' }),
        row({ productId: C, code: 'MAM-0003', name: 'SENTETIK mamul C' })] } })
    vi.mocked(proposePurpose).mockResolvedValueOnce({ type: 'unknown', reason: 'network-error' })
      .mockResolvedValueOnce({ type: 'refused', status: 403, code: null, terminalReplay: false })
    mount()
    await screen.findByText('SENTETIK mamul C')
    for (const code of ['MAM-0001', 'MAM-0002', 'MAM-0003']) await userEvent.click(screen.getByLabelText(`${T.select}: ${code}`))
    await userEvent.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await userEvent.selectOptions(screen.getByRole('combobox'), '1')
    await userEvent.click(screen.getByRole('button', { name: T.submitPropose }))
    await waitFor(() => expect(proposePurpose).toHaveBeenCalledTimes(2))
    // The 403 on the second card stopped the loop: the third was never sent.
    expect(await screen.findByText(`(${T.rowNotSent})`)).toBeTruthy()
    const firstKey = vi.mocked(proposePurpose).mock.calls[0][3]
    // A new action on the unclear card does not make a second key for it; the retry sends the stored one.
    await userEvent.click(screen.getByLabelText(`${T.select}: MAM-0001`))
    await userEvent.click(screen.getByRole('button', { name: T.submitPropose }))
    expect(await screen.findByText(`(${T.rowUnknown})`)).toBeTruthy()
    vi.mocked(proposePurpose).mockResolvedValue({ type: 'unknown', reason: 'network-error' })
    await userEvent.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(vi.mocked(proposePurpose).mock.calls.some((call, index) => index >= 2 && call[1] === A)).toBe(true))
    expect(vi.mocked(proposePurpose).mock.calls.filter((call) => call[1] === A).every((call) => call[3] === firstKey)).toBe(true)
  })
})
