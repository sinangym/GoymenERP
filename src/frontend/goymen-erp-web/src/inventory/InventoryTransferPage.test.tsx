/**
 * E-14 — the transfer detail keeps its dispatch and cancel panels for every reader, the planner included. The dispatch
 * command runs under the same `inventory.stock-transfer.write` as the plan and the cancel under its own
 * `inventory.stock-transfer.cancel` (KLN-D20); hiding both from a plan holder hid them from exactly the people who may
 * dispatch. Each panel gates its own controls. SENTETIK data; the panels are stubs that record what they receive.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { initialShellState, type ShellState } from '../shell/shellState'
import type { TransferDetail, TransferList } from './transferContract'
import { TRANSFER_TEXT as T } from './transferText'
import { InventoryTransferPage } from './InventoryTransferPage'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const TRANSFER = '22222222-2222-4222-8222-222222222222'
const SOURCE = '33333333-3333-4333-8333-333333333333'
const TARGET = '44444444-4444-4444-8444-444444444444'
const LINE = '55555555-5555-4555-8555-555555555555'
const LABEL = '66666666-6666-4666-8666-666666666666'
const READ = 'inventory.stock-positions.list'
const WRITE = 'inventory.stock-transfer.write'
const CANCEL = 'inventory.stock-transfer.cancel'

const mounts = vi.hoisted(() => ({ dispatch: [] as unknown[], cancel: [] as Array<{ readonly canCancel: boolean }>, plan: 0 }))
let shell: ShellState
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }) }))
vi.mock('./TransferDispatchPanel', () => ({
  TransferDispatchPanel: (props: unknown) => { mounts.dispatch.push(props); return <section aria-label="Sevk paneli" /> },
}))
vi.mock('./TransferCancelPanel', () => ({
  TransferCancelPanel: (props: { readonly canCancel: boolean }) => { mounts.cancel.push(props); return <section aria-label="Sevk iptali paneli" /> },
}))
vi.mock('./TransferPlanPanel', () => ({ TransferPlanPanel: () => { mounts.plan += 1; return <section aria-label="Plan paneli" /> } }))
vi.mock('./TransferReceiptPanel', () => ({ TransferReceiptPanel: () => null }))
vi.mock('./BaseUnitTransferPlanPanel', () => ({ BaseUnitTransferPlanPanel: () => null }))
vi.mock('./BaseUnitTransferWorkspace', () => ({ BaseUnitTransferWorkspace: () => null }))

const summary = { transferId: TRANSFER, companyId: COMPANY, version: '1', status: 'Planned', sourceLocationId: SOURCE,
  destinationLocationId: TARGET, plannedAtUtc: '2026-12-14T08:00:00Z', dispatchedAtUtc: null }
const list: TransferList = { companyId: COMPANY, windowFull: false, items: [{ transfer: summary, sourceLocationCode: 'SENTETIK-A',
  sourceLocationName: 'Kaynak', destinationLocationCode: 'SENTETIK-B', destinationLocationName: 'Hedef' }] }
const detail: TransferDetail = { ...summary, sourceCustodianKind: 'Company', sourceCustodianId: COMPANY, destinationCustodianKind: 'Company',
  destinationCustodianId: COMPANY, lines: [{ lineId: LINE, labelId: LABEL, expectedLabelVersion: '1', plannedKg: '5', actualShippedKg: null,
    differenceKg: null, status: 'Planned' }] }
vi.mock('./transferApi', () => ({
  fetchTransfers: vi.fn(async () => ({ type: 'ok-single', data: list })),
  fetchTransfer: vi.fn(async () => ({ type: 'ok-single', data: detail })),
}))

const clients: QueryClient[] = []
beforeEach(() => { mounts.dispatch = []; mounts.cancel = []; mounts.plan = 0 })
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()) })

function mount(capabilities: readonly string[]) {
  shell = { ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
    activeContext: { userId: 'SENTETIK-actor', scopeMode: 'single', companyId: COMPANY, capabilityGeneration: 'g1', capabilities: [...capabilities] } }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  render(<QueryClientProvider client={client}><MemoryRouter><InventoryTransferPage /></MemoryRouter></QueryClientProvider>)
}

async function inspect() {
  await userEvent.click(await screen.findByRole('button', { name: T.inspect }))
  await screen.findByRole('table', { name: T.detail })
}

describe('E-14 transfer detail dispatch and cancel panels', () => {
  it.each([
    ['a planner (transfer write, which is also the dispatch permission)', [READ, WRITE], 1, false],
    ['a planner who may also cancel', [READ, WRITE, CANCEL], 1, true],
    ['a reader without the plan', [READ], 0, false],
    ['a canceller without the plan', [READ, CANCEL], 0, true],
  ] as const)('shows both panels to %s; the cancel panel gets its own capability', async (_who, capabilities, plans, canCancel) => {
    mount(capabilities)
    await inspect()
    expect(screen.getByRole('region', { name: 'Sevk paneli' })).toBeTruthy()
    expect(screen.getByRole('region', { name: 'Sevk iptali paneli' })).toBeTruthy()
    expect((mounts.dispatch.at(-1) as { readonly transfer: TransferDetail }).transfer.transferId).toBe(TRANSFER)
    expect(mounts.cancel.at(-1)?.canCancel).toBe(canCancel)
    expect(mounts.plan > 0).toBe(plans > 0)
  })

  it('draws no detail and no panel before a transfer is chosen', async () => {
    mount([READ, WRITE, CANCEL])
    await screen.findByRole('button', { name: T.inspect })
    expect(screen.queryByRole('region', { name: 'Sevk paneli' })).toBeNull()
    expect(mounts.dispatch).toHaveLength(0)
    expect(mounts.cancel).toHaveLength(0)
  })
})
