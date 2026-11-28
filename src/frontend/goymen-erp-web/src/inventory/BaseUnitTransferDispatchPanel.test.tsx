import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../shell/shellState'
import { BaseUnitTransferDispatchPanel } from './BaseUnitTransferDispatchPanel'
import { TRANSFER_DISPATCH_TEXT as D } from './transferDispatchText'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
import type { BaseTransfer } from './transferBaseV2Contract'
const C = '11111111-1111-4111-8111-111111111111', ID = '22222222-2222-4222-8222-222222222222'
const LINE = '33333333-3333-4333-8333-333333333333', DOC = '44444444-4444-4444-8444-444444444444', AT = '2026-11-29T08:00:00Z'
let shell: ShellState, client: QueryClient
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ companyId: '11111111-1111-4111-8111-111111111111', sessionEpoch: 1 })), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
const transfer = (): BaseTransfer => ({ companyId: C, transferId: ID, version: '7', status: 'Planned', sourceLocationId: C, destinationLocationId: ID,
  sourceCustodianKind: 'Company', sourceCustodianId: C, destinationCustodianKind: 'Company', destinationCustodianId: C, plannedAtUtc: AT, dispatchedAtUtc: null,
  lines: [{ lineId: LINE, labelId: ID, expectedLabelVersion: '2', unitId: C, unitProfileId: C, unitProfileVersion: '1', quantityScale: 2, plannedQuantity: '10.25',
    dispatchedQuantity: null, remainingTransitQuantity: null, acceptedQuantity: '0', status: 'Planned' }] })
const document = { companyId: C, documentId: DOC, transferId: ID, orderedTransferLineIds: [LINE], eDispatchNumber: null, version: 2, status: 'Effective',
  createdBy: 'SENTETIK-actor', createdAtUtc: AT, effectiveBy: 'SENTETIK-actor', effectiveAtUtc: AT, cancelledBy: null, cancelledAtUtc: null, cancellationReason: null }
let posts: RequestInit[], send: (init: RequestInit) => Promise<Response>
beforeEach(() => {
  sessionStorage.clear(); posts = []
  shell = { ...initialShellState, sessionBinding: 'SENTETIK-session', sessionEpoch: 1, phase: 'idle', committedContextRevision: 1,
    activeContext: { userId: 'SENTETIK-actor', scopeMode: 'single', companyId: C, capabilityGeneration: 'g1', capabilities: ['inventory.stock-transfer.write','logistics.transfer-outgoing-documents.read'] } }
  client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, refetchOnWindowFocus: false } } })
  send = async init => {
    const payload = JSON.parse(String(init.body)) as { dispatchedAtUtc: string }
    return new Response(JSON.stringify({ ...transfer(), version: '8', status: 'InTransit', dispatchedAtUtc: payload.dispatchedAtUtc,
      lines: transfer().lines.map(line => ({ ...line, dispatchedQuantity: line.plannedQuantity, remainingTransitQuantity: line.plannedQuantity, status: 'InTransit' })) }), { status: 201 })
  }
  vi.stubGlobal('fetch', vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
    if (init?.method === 'POST') { posts.push(init); return send(init) }
    return new Response(JSON.stringify({ document, association: 1, departureVersion: 1 }), { status: 200 })
  }))
})
afterEach(() => { cleanup(); client.clear(); sessionStorage.clear(); vi.unstubAllGlobals() })
function mount() { const changed = vi.fn(); render(<QueryClientProvider client={client}><BaseUnitTransferDispatchPanel transfer={transfer()} namespace="SENTETIK" onChanged={changed} /></QueryClientProvider>); return changed }
async function dispatch() {
  await screen.findByRole('button', { name: D.dispatch })
  fireEvent.change(screen.getByLabelText(D.dispatchedAt), { target: { value: '2026-11-29T11:00:00' } })
  fireEvent.click(screen.getByRole('button', { name: D.dispatch }))
}
it('uses the actual effective outgoing document and current typed version from the native owner', async () => {
  const changed = mount(); await dispatch(); await screen.findByText(T.actionSaved)
  expect(changed).toHaveBeenCalledTimes(1)
  expect(JSON.parse(String(posts[0]!.body))).toEqual(expect.objectContaining({ expectedTransferVersion: '7', outgoingDocumentId: DOC, expectedOutgoingDocumentVersion: '2' }))
  expect(String(posts[0]!.body)).not.toContain('Kg')
})
it('keeps unknown dispatch frozen and retries the exact original request and key', async () => {
  const originalSend = send; send = async () => { throw new TypeError('SENTETIK unknown') }
  mount(); await dispatch(); await screen.findByText(T.unknown)
  expect((screen.getByLabelText(D.dispatchedAt) as HTMLInputElement).disabled).toBe(true)
  send = originalSend; fireEvent.click(screen.getByRole('button', { name: T.retry })); await screen.findByText(T.actionSaved)
  expect(posts).toHaveLength(2); expect(posts[1]!.body).toBe(posts[0]!.body)
  expect(new Headers(posts[1]!.headers).get('Idempotency-Key')).toBe(new Headers(posts[0]!.headers).get('Idempotency-Key'))
})
it('does not acquire document read or expose dispatch when that actual capability is absent', async () => {
  shell = { ...shell, activeContext: { ...shell.activeContext!, capabilities: ['inventory.stock-transfer.write'] } }; mount()
  expect(await screen.findByText(D.noRead)).toBeTruthy()
  expect(screen.queryByRole('button', { name: D.dispatch })).toBeNull()
  expect(fetch).not.toHaveBeenCalled()
})
