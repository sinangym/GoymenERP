import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetPendingPoolAttempts } from '../sales/pendingPoolAttempts'
import { decodeLabelCostClass } from './labelCostClassApi'
import { LabelCostClassPanel } from './LabelCostClassPanel'
import { LABEL_COST_CLASS_TEXT as T } from './labelCostClassText'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const LABEL = '22222222-2222-4222-8222-222222222222'
const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({
    sessionEpoch: 1, routeEntryGeneration: 0, requestFenceGeneration: 0, committedContextRevision: 1,
    activeContext: { scopeMode: 'single', companyId: '11111111-1111-4111-8111-111111111111', userId: 'SENTETIK-user', capabilityGeneration: '1', capabilities: [] },
  }),
}))

const unclassed = { labelId: LABEL, costClass: null, command: 'Give', allowed: true, choices: [{ costClass: 'Trade', kinds: [] }, { costClass: 'Production', kinds: [] }], costStatus: null, costWaitingSinceUtc: null }
const trade = { labelId: LABEL, costClass: 'Trade', command: 'Change', allowed: true, choices: [{ costClass: 'Production', kinds: ['PurposeChange', 'Correction'] }], costStatus: 'Provisional', costWaitingSinceUtc: null }
const answer = (to: string) => ({ changeId: LABEL, kind: 'FirstClass', labelIds: [LABEL], toCostClass: to })
const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })

let reads: unknown[]
let writes: (() => Response)[]
let posts: { readonly url: string; readonly body: unknown; readonly key: string | null }[]
const onChanged = vi.fn()

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}>
    <LabelCostClassPanel labelId={LABEL} labelVersion="3" companyId={COMPANY} namespace="SENTETIK" onChanged={onChanged} />
  </QueryClientProvider>)
}

beforeEach(() => {
  reads = []; writes = []; posts = []
  onChanged.mockClear(); auth.report.mockClear()
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    if (init.method !== 'POST') {
      const next = reads.length > 1 ? reads.shift() : reads[0]
      return next instanceof Response ? next.clone() : json(next)
    }
    posts.push({ url, body: JSON.parse(String(init.body)), key: new Headers(init.headers).get('Idempotency-Key') })
    return writes.shift()!()
  }))
})
afterEach(() => { cleanup(); resetPendingPoolAttempts(); vi.unstubAllGlobals() })

describe('LabelCostClassPanel', () => {
  it('says that nobody chose the class, gives it, and shows the stored class when it is read again', async () => {
    reads = [unclassed, trade]
    writes = [() => json(answer('Trade'), 201)]
    const user = userEvent.setup()
    mount()
    expect(await screen.findByText(`${T.current}: ${T.notChosen}`)).toBeTruthy()
    expect(screen.getByText(T.notChosenHelp)).toBeTruthy()
    await user.selectOptions(screen.getByLabelText(T.next), 'Trade')
    expect(screen.queryByLabelText(T.kind)).toBeNull()
    expect((screen.getByRole('button', { name: T.save }) as HTMLButtonElement).disabled).toBe(true)
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK satmak icin')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(`${T.current}: ${T.className('Trade')}`)).toBeTruthy()
    expect(screen.getByText(`${T.costStatus}: ${T.costStatusText.Provisional}`)).toBeTruthy()
    expect(decodeLabelCostClass({ ...trade, costStatus: 'Sure' }, LABEL)).toBeNull()
    expect(decodeLabelCostClass({ ...trade, costStatus: 'Arriving' }, LABEL)).toBeNull()
    expect(decodeLabelCostClass({ ...trade, costWaitingSinceUtc: '2026-12-20T08:00:00Z' }, LABEL)).toBeNull()
    expect(screen.getByText(T.saved)).toBeTruthy()
    expect(posts.map(({ url, body }) => [url.replace(/^.*\/inventory/, ''), body]))
      .toEqual([[`/labels/${LABEL}/cost-class`, { costClass: 'Trade', reason: 'SENTETIK satmak icin' }]])
    expect(onChanged).toHaveBeenCalledTimes(1)
  })

  it('tells since when an invoice waits for goods on the way', async () => {
    const since = (days: number) => new Date(Date.now() - days * 86_400_000 - 1000).toISOString()
    reads = [{ ...trade, costStatus: 'Arriving', costWaitingSinceUtc: since(3) }]
    mount()
    expect(await screen.findByText(`${T.costStatus}: ${T.costStatusText.Arriving} (3 gündür bekliyor)`)).toBeTruthy()
    cleanup()
    reads = [{ ...trade, costStatus: 'Arriving', costWaitingSinceUtc: since(0) }]
    mount()
    expect(await screen.findByText(`${T.costStatus}: ${T.costStatusText.Arriving} (bugünden beri bekliyor)`)).toBeTruthy()
  })

  it('says when a later price cannot be followed to its goods', async () => {
    reads = [{ ...trade, costStatus: 'DistributionReview' }]
    mount()
    expect(await screen.findByText(`${T.costStatus}: ${T.costStatusText.DistributionReview}`)).toBeTruthy()
    expect(T.costStatusText.DistributionReview).toMatch(/^Dağıtım incelemesi bekliyor/)
  })

  it('asks why a class changes and explains why a correction was refused', async () => {
    reads = [trade]
    writes = [() => json({ status: 409, code: 'inventory_cost_class_same_person' }, 409)]
    const user = userEvent.setup()
    mount()
    await user.selectOptions(await screen.findByLabelText(T.next), 'Production')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK yanlis')
    expect((screen.getByRole('button', { name: T.save }) as HTMLButtonElement).disabled).toBe(true)
    await user.selectOptions(screen.getByLabelText(T.kind), 'Correction')
    expect(screen.getByText(T.correctionHelp)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.save }))
    expect((await screen.findByRole('alert')).textContent).toBe(T.refusal('inventory_cost_class_same_person'))
    expect(posts[0].url).toContain(`/labels/${LABEL}/cost-class-changes`)
    expect(posts[0].body).toEqual({ kind: 'Correction', fromCostClass: 'Trade', toCostClass: 'Production', reason: 'SENTETIK yanlis' })
    expect(onChanged).not.toHaveBeenCalled()
  })

  it('sends an output of production to its own command', async () => {
    reads = [{ ...unclassed, command: 'GiveOutput', choices: [{ costClass: 'FinishedProduced', kinds: [] }] }]
    writes = [() => json({ labelId: LABEL, accountClass: 'FinishedProduced', reason: 'x', setBy: 'x', setAtUtc: '2026-12-24T00:00:00Z' }, 201)]
    const user = userEvent.setup()
    mount()
    await user.selectOptions(await screen.findByLabelText(T.next), 'FinishedProduced')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK mamul')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.saved)).toBeTruthy()
    expect(posts[0].url).toContain(`/inventory/output-account-classes/${LABEL}`)
    expect(posts[0].body).toEqual({ accountClass: 'FinishedProduced', reason: 'SENTETIK mamul' })
  })

  it('keeps an unknown outcome over a remount and sends the same key and body again', async () => {
    reads = [unclassed]
    writes = [() => json({ status: 503 }, 503), () => json(answer('Trade'), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' })]
    const user = userEvent.setup()
    const first = mount()
    await user.selectOptions(await screen.findByLabelText(T.next), 'Trade')
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.save }))
    await screen.findByRole('button', { name: T.retry })
    first.unmount()
    mount()
    expect((await screen.findByLabelText(T.reason) as HTMLInputElement).value).toBe('SENTETIK')
    await user.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1))
    expect(posts[1]).toEqual(posts[0])
  })

  it('offers nothing without the permission or for goods without a class, and reports a lost session', async () => {
    reads = [{ ...trade, allowed: false }]
    const first = mount()
    expect(await screen.findByText(T.notAllowed)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.save })).toBeNull()
    first.unmount()
    reads = [{ ...unclassed, command: null, allowed: false, choices: [] }]
    const second = mount()
    expect(await screen.findByText(`${T.current}: ${T.notChosen}`)).toBeTruthy()
    expect(screen.queryByText(T.notChosenHelp)).toBeNull()
    second.unmount()
    reads = [json({ status: 401 }, 401)]
    mount()
    await waitFor(() => expect(auth.report).toHaveBeenCalledWith(401, { token: 1 }))
  })

  it('refuses an answer that is not the contract', () => {
    expect(decodeLabelCostClass(trade, LABEL)).toEqual(trade)
    for (const wrong of [{ ...trade, extra: 1 }, { ...trade, labelId: COMPANY }, { ...trade, costClass: '153' }, { ...trade, command: 'Give' },
      { ...trade, choices: [] }, { ...unclassed, choices: trade.choices }, { ...unclassed, allowed: 'true' }, null]) {
      expect(decodeLabelCostClass(wrong, LABEL)).toBeNull()
    }
  })
})
