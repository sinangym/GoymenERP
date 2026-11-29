import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../shell/shellState'
import { BaseUnitTransferPlanPanel } from './BaseUnitTransferPlanPanel'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
import { TRANSFER_PLAN_CAPABILITY } from './transferPlanApi'
import type { BasePlanRequest, BaseTransfer } from './transferBaseV2Contract'
const C = '11111111-1111-4111-8111-111111111111', L = '22222222-2222-4222-8222-222222222222', D = '33333333-3333-4333-8333-333333333333'
const ID = '44444444-4444-4444-8444-444444444444', P = '55555555-5555-4555-8555-555555555555'
let shell: ShellState
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ companyId: '11111111-1111-4111-8111-111111111111', sessionEpoch: 1 })), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
const physical = { companyId: C, labelId: ID, labelVersion: '7', labelCode: 'SENTETIK-BASE', productId: P, productVersion: 'SENTETIK-v1', lotId: P,
  quantityKind: 'BaseUnit', unitId: P, unitProfileId: P, unitProfileVersion: 3, quantityScale: 2, physicalQuantity: '10.25', freePhysicalQuantity: '10.25', blockedPhysicalQuantity: '0',
  quantityKg: null, costStatus: 'NotProjected', balances: [{ ownerKind: 'Company', ownerId: C, custodianKind: 'Company', custodianId: C, locationId: L, block: 'Free', quantity: '10.25', quantityKg: null, pieceCount: null }] }
const destination = { locationId: D, locationCode: 'SENTETIK-HEDEF', locationName: 'Sentetik hedef', siteId: P, siteCode: 'TESIS', siteName: 'Tesis', locationVersion: 1, custodianKind: 'Company', custodianId: C }
const json = (raw: unknown, status = 200, headers?: Record<string,string>) => new Response(JSON.stringify(raw), { status, headers })
const planned = (request: BasePlanRequest) => ({ ...request, companyId: C, version: '1', status: 'Planned', dispatchedAtUtc: null,
  lines: request.lines.map(line => ({ ...line, unitId: P, unitProfileId: P, unitProfileVersion: '3', quantityScale: 2, dispatchedQuantity: null, acceptedQuantity: '0', remainingTransitQuantity: null, status: 'Planned' })) })
let calls: { url: string; init?: RequestInit }[], onPlanned: ReturnType<typeof vi.fn<(transfer: BaseTransfer) => void>>, client: QueryClient
let send: (body: BasePlanRequest) => Promise<Response>, sourceCompany: string
beforeEach(() => {
  sessionStorage.clear(); calls = []; onPlanned = vi.fn<(transfer: BaseTransfer) => void>(); sourceCompany = C
  shell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, sessionBinding: 'SENTETIK-session', committedContextRevision: 1,
    activeContext: { userId: 'SENTETIK-actor', scopeMode: 'single', companyId: C, capabilityGeneration: 'g1', capabilities: [TRANSFER_PLAN_CAPABILITY] } }
  send = async body => json(planned(body), 201)
  let id = 0; vi.stubGlobal('crypto', { randomUUID: () => `aaaaaaaa-aaaa-4aaa-8aaa-${String(++id).padStart(12,'0')}` })
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input); calls.push({ url, init })
    if (init?.method === 'POST') return send(JSON.parse(String(init.body)) as BasePlanRequest)
    if (url.includes('/destinations')) return json({ companyId: C, query: null, limit: 25, items: [destination], searchWindowFull: false })
    return json({ companyId: sourceCompany, query: null, limit: 25, items: [{ physical, hasActiveAllocation: false }], searchWindowFull: false })
  }))
  client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, refetchOnWindowFocus: false } } })
})
afterEach(() => { cleanup(); client.clear(); sessionStorage.clear(); vi.unstubAllGlobals(); vi.restoreAllMocks() })
function mount() {
  const element = () => <QueryClientProvider client={client}><BaseUnitTransferPlanPanel onPlanned={onPlanned} /></QueryClientProvider>
  const result = render(element()); return { ...result, refresh: () => result.rerender(element()) }
}
async function choose() {
  fireEvent.click(await screen.findByRole('checkbox', { name: `${T.select}: SENTETIK-BASE` }))
  fireEvent.change(screen.getByRole('combobox', { name: T.destination }), { target: { value: D } })
  fireEvent.change(screen.getByLabelText(T.at), { target: { value: '2026-11-29T10:00:00' } })
  fireEvent.click(screen.getByRole('button', { name: T.submit }))
}
it('uses actual source/version/full native quantity and real destination without fabricated kilograms or manual identifiers', async () => {
  mount(); await choose()
  await screen.findByText(T.saved)
  const request = calls.find(call => call.init?.method === 'POST')!
  const body = JSON.parse(String(request.init?.body)) as BasePlanRequest
  expect(request.url).toBe('/api/v2/inventory/transfers')
  expect(body.lines[0]).toEqual(expect.objectContaining({ labelId: ID, expectedLabelVersion: '7', plannedQuantity: '10.25' }))
  expect(body.sourceLocationId).toBe(L); expect(body.destinationLocationId).toBe(D)
  expect(String(request.init?.body)).not.toContain('Kg'); expect(onPlanned).toHaveBeenCalledTimes(1)
})
it('retries unknown outcome using the exact original persisted key and payload', async () => {
  send = async () => { throw new TypeError('SENTETIK unknown') }; mount(); await choose()
  await screen.findByText(T.unknown)
  const first = calls.find(call => call.init?.method === 'POST')!
  const body = JSON.parse(String(first.init?.body)) as BasePlanRequest
  send = async () => json(planned(body), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-original' })
  fireEvent.click(screen.getByRole('button', { name: T.retry }))
  await screen.findByText(T.saved)
  const posts = calls.filter(call => call.init?.method === 'POST')
  expect(posts).toHaveLength(2); expect(posts[1]!.init?.body).toBe(first.init?.body)
  expect(new Headers(posts[1]!.init?.headers).get('Idempotency-Key')).toBe(new Headers(first.init?.headers).get('Idempotency-Key'))
})
it('does not obtain general stock/report authority from the transfer form or accept foreign source proof', async () => {
  sourceCompany = D; mount()
  await waitFor(() => expect(calls.length).toBeGreaterThan(0))
  expect(screen.queryByRole('checkbox', { name: `${T.select}: SENTETIK-BASE` })).toBeNull()
  expect(calls.every(call => call.url.includes('transfer-plan-candidates'))).toBe(true)
  expect(calls.some(call => call.init?.method === 'POST')).toBe(false)
})
it('drops a late success when the actual actor changes', async () => {
  let resolve!: (response: Response) => void
  send = () => new Promise(done => { resolve = done }); const view = mount(); await choose()
  await waitFor(() => expect(typeof resolve).toBe('function'))
  const body = JSON.parse(String(calls.find(call => call.init?.method === 'POST')!.init?.body)) as BasePlanRequest
  shell = { ...shell, committedContextRevision: 2, activeContext: { ...shell.activeContext!, userId: 'SENTETIK-next-actor' } }
  view.refresh(); await act(async () => { resolve(json(planned(body), 201)) })
  expect(onPlanned).not.toHaveBeenCalled(); expect(screen.queryByText(T.saved)).toBeNull()
})
