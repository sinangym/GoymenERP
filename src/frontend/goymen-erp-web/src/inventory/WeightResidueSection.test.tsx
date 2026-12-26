import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetPendingPoolAttempts } from '../sales/pendingPoolAttempts'
import { decodeWeightResidues } from './weightResidueApi'
import { WeightResidueSection } from './WeightResidueSection'
import { WEIGHT_RESIDUE_TEXT as T } from './weightResidueText'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const id = (n: number) => `22222222-2222-4222-8222-22222222222${n}`
const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('../shell/shellContext', async (original) => ({
  ...await original<typeof import('../shell/shellContext')>(),
  useShellState: () => ({
    sessionEpoch: 1, routeEntryGeneration: 0, requestFenceGeneration: 0, committedContextRevision: 1,
    activeContext: { scopeMode: 'single', companyId: '11111111-1111-4111-8111-111111111111', userId: 'SENTETIK-user', capabilityGeneration: '1', capabilities: [] },
  }),
}))

const residue = (n: number, over: object = {}) => ({
  labelId: id(n), labelCode: `SENTETIK-${n}`, labelVersion: '4', productId: id(8), locationId: id(9), quantityKg: '12.5', lastShipmentBookedKg: '5000',
  sharePercent: '0.25', shippedAtUtc: '2026-12-23T08:00:00Z', approvableTogether: true, readerMayApprove: true, weigherKnown: true, ...over,
})
const list = (...items: object[]) => ({ togetherBelowPercent: '0.5', items, windowFull: false })
const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
const approved = (...ids: string[]) => ({ labels: ids.map((labelId) => ({ labelId, countId: id(7), movementId: id(6), quantityKg: '12.5' })), reason: 'x', approvedBy: 'x', approvedAtUtc: '2026-12-24T00:00:00Z' })

let reads: unknown[]
let writes: (() => Response)[]
let posts: { readonly url: string; readonly body: unknown; readonly key: string | null }[]

function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })
  return render(<QueryClientProvider client={client}><MemoryRouter>
    <WeightResidueSection companyId={COMPANY} namespace="SENTETIK" />
  </MemoryRouter></QueryClientProvider>)
}
const box = (n: number) => screen.findByRole('checkbox', { name: T.selectLabel(`SENTETIK-${n}`) }) as Promise<HTMLInputElement>

beforeEach(() => {
  reads = []; writes = []; posts = []
  auth.report.mockClear()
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

describe('WeightResidueSection', () => {
  it('approves small residues together and reads the list again', async () => {
    reads = [list(residue(1), residue(2)), list()]
    writes = [() => json(approved(id(1), id(2)), 201)]
    const user = userEvent.setup()
    mount()
    await user.click(await box(1))
    await user.click(await box(2))
    expect(screen.getAllByText('12,5').length).toBe(2)
    expect(screen.getByText(T.rule('0,5'))).toBeTruthy()
    expect((screen.getByRole('button', { name: T.approve(2) }) as HTMLButtonElement).disabled).toBe(true)
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK kantar farki')
    await user.click(screen.getByRole('button', { name: T.approve(2) }))
    expect(await screen.findByText(T.saved(2))).toBeTruthy()
    expect(await screen.findByText(T.empty)).toBeTruthy()
    expect(posts[0].url).toContain('/inventory/weight-residues/approvals')
    expect(posts[0].body).toEqual({
      labels: [{ labelId: id(1), expectedLabelVersion: '4' }, { labelId: id(2), expectedLabelVersion: '4' }], reason: 'SENTETIK kantar farki' })
  })

  it('never puts a residue that needs its own approval into one request with another', async () => {
    reads = [list(residue(1), residue(2, { approvableTogether: false }), residue(3, { approvableTogether: false, weigherKnown: false }))]
    const user = userEvent.setup()
    mount()
    await user.click(await box(1))
    await user.click(await box(2))
    expect([(await box(1)).checked, (await box(2)).checked, (await box(3)).checked]).toEqual([false, true, false])
    await user.click(await box(3))
    expect([(await box(2)).checked, (await box(3)).checked]).toEqual([false, true])
    await user.click(await box(1))
    expect([(await box(1)).checked, (await box(3)).checked]).toEqual([true, false])
    expect(screen.getByText(T.weigherUnknown)).toBeTruthy()
  })

  it('gives whoever shipped or weighed the label nothing to choose', async () => {
    reads = [list(residue(1, { readerMayApprove: false }))]
    mount()
    expect(await screen.findByText(T.samePerson)).toBeTruthy()
    expect(screen.queryByRole('checkbox')).toBeNull()
    expect(screen.queryByLabelText(T.reason)).toBeNull()
  })

  it('explains a refusal and offers the list as it is now', async () => {
    reads = [list(residue(1)), list(residue(1, { labelVersion: '5' }))]
    writes = [() => json({ status: 409, code: 'inventory_label_version_conflict' }, 409)]
    const user = userEvent.setup()
    mount()
    await user.click(await box(1))
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.approve(1) }))
    expect((await screen.findByRole('alert')).textContent).toBe(T.refusal('inventory_label_version_conflict'))
    expect((await box(1)).checked).toBe(false)
    expect((screen.getByLabelText(T.reason) as HTMLInputElement).value).toBe('SENTETIK')
  })

  it('keeps an unknown outcome over a remount and sends the same key and body again', async () => {
    reads = [list(residue(1))]
    writes = [() => json({ status: 503 }, 503), () => json(approved(id(1)), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' })]
    const user = userEvent.setup()
    const first = mount()
    await user.click(await box(1))
    await user.type(screen.getByLabelText(T.reason), 'SENTETIK')
    await user.click(screen.getByRole('button', { name: T.approve(1) }))
    await screen.findByRole('button', { name: T.retry })
    first.unmount()
    mount()
    expect(await screen.findByText(T.held(1))).toBeTruthy()
    expect((await box(1)).checked).toBe(true)
    await user.click(screen.getByRole('button', { name: T.retry }))
    await waitFor(() => expect(posts.length).toBe(2))
    expect(posts[1]).toEqual(posts[0])
  })

  it('reports a lost session and refuses an answer that is not the contract', async () => {
    reads = [json({ status: 401 }, 401)]
    mount()
    await waitFor(() => expect(auth.report).toHaveBeenCalledWith(401, { token: 1 }))
    expect(decodeWeightResidues(list(residue(1)))).not.toBeNull()
    for (const wrong of [list(residue(1), residue(1)), list(residue(1, { quantityKg: 12.5 })), list(residue(1, { extra: 1 })), list(residue(1, { labelVersion: '0' })),
      list(residue(1, { weigherKnown: false })), { ...list(), windowFull: null }, { items: [] }]) {
      expect(decodeWeightResidues(wrong)).toBeNull()
    }
  })
})
