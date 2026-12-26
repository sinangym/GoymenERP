import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../shell/shellState'
import { PRODUCT_CAPABILITY } from '../product/capabilities'
import { productCard, productCore } from '../product/testHarness'
import { SERVICE_ORDER_CAPABILITY } from '../purchasing/serviceOrderContract'
import { BaseUnitTransferDispatchPanel } from './BaseUnitTransferDispatchPanel'
import { TransferDispatchPanel } from './TransferDispatchPanel'
import type { BaseTransfer } from './transferBaseV2Contract'
import type { TransferDetail } from './transferContract'
import { resetTransferDispatchAttemptsForTests } from './transferDispatchApi'
import { TRANSFER_DISPATCH_TEXT as T } from './transferDispatchText'

const C = '11111111-1111-4111-8111-111111111111', ID = '22222222-2222-4222-8222-222222222222', LINE = '33333333-3333-4333-8333-333333333333'
const DOC = '44444444-4444-4444-8444-444444444444', PARTY = '55555555-5555-4555-8555-555555555555', ORDER = '66666666-6666-4666-8666-666666666666'
const LABEL = '77777777-7777-4777-8777-777777777777', AT = '2026-11-29T08:00:00Z', ACTOR = 'SENTETIK-actor'
let shell: ShellState, client: QueryClient, posts: string[], reply: () => Response, orders: () => Response, shipment: () => Response, product: () => Response
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ companyId: '11111111-1111-4111-8111-111111111111', sessionEpoch: 1 })), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))

const outside = { companyId: C, transferId: ID, status: 'Planned', sourceLocationId: C, destinationLocationId: ID, sourceCustodianKind: 'Company',
  sourceCustodianId: C, destinationCustodianKind: 'Counterparty', destinationCustodianId: PARTY, plannedAtUtc: AT, dispatchedAtUtc: null } as const
const kilogram = (): TransferDetail => ({ ...outside, version: '1', lines: [{ lineId: LINE, labelId: LABEL, expectedLabelVersion: '3', plannedKg: '5000',
  actualShippedKg: null, differenceKg: null, status: 'Planned' }] })
const base = (): BaseTransfer => ({ ...outside, version: '1', lines: [{ lineId: LINE, labelId: LABEL, expectedLabelVersion: '2', unitId: C, unitProfileId: C,
  unitProfileVersion: '1', quantityScale: 2, plannedQuantity: '10.25', dispatchedQuantity: null, remainingTransitQuantity: null, acceptedQuantity: '0', status: 'Planned' }] })
const document = { companyId: C, documentId: DOC, transferId: ID, orderedTransferLineIds: [LINE], eDispatchNumber: null, version: 2, status: 'Effective',
  createdBy: ACTOR, createdAtUtc: AT, effectiveBy: ACTOR, effectiveAtUtc: AT, cancelledBy: null, cancelledAtUtc: null, cancellationReason: null }
const order = (id: string, number: string, change: object = {}) => ({ companyId: C, orderId: id, documentNumber: number, version: '2',
  kind: 'OwnMaterialSubcontract', status: 'Approved', supplierPartyId: PARTY, companyAccountId: C, businessDate: '2026-11-28', currencyId: C, currencyCode: 'TRY',
  isOpen: true, priceDisclosure: 'Withheld', lines: [{ lineId: LINE, serviceTypeId: C, serviceTypeVersion: '1', serviceName: 'SENTETIK kesim', unitId: C, unitCode: 'KG',
    quantity: '5000', acceptedQuantity: '0', unitPrice: null, amount: null }],
  materials: [{ labelId: LABEL, labelVersion: '3', productId: C, productVersion: '1', quantityKg: '5000' }],
  expectedOutputs: [{ productId: C, productVersion: '1', expectedQuantityKg: '4900' }], acceptances: [], ...change })
const compared = (change: object = {}, sent: object = {}) => ({ transferId: ID, transferVersion: '1', subcontractOrderId: ORDER, outcome: 'WithinOrder', excessKg: '0',
  products: [{ productId: C, orderedKg: '10000', previouslySentKg: '0', remainingKg: '10000', sendingKg: '5000', excessKg: '0', returnedUnprocessedKg: '0', ...sent }],
  labels: [{ labelId: LABEL, productId: C, kilograms: '5000', coilNumber: 'SENTETIK-R1', isWholeCoil: true }], owners: [], ...change })
const over = (outcome: string) => () => json(compared({ outcome, excessKg: '400' }, { previouslySentKg: '5200', remainingKg: '4800', sendingKg: '5200', excessKg: '400' }))
const json = (raw: unknown, status = 200) => new Response(JSON.stringify(raw), { status })

beforeEach(() => {
  sessionStorage.clear(); posts = []
  shell = { ...initialShellState, sessionBinding: 'SENTETIK-session', sessionEpoch: 1, phase: 'idle', committedContextRevision: 1,
    activeContext: { userId: ACTOR, scopeMode: 'single', companyId: C, capabilityGeneration: 'g1',
      capabilities: ['inventory.stock-transfer.write', 'logistics.transfer-outgoing-documents.read', SERVICE_ORDER_CAPABILITY.list] } }
  client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, refetchOnWindowFocus: false } } })
  orders = () => json([order(ORDER, 'SENTETIK-FAS-1'), order(DOC, 'SENTETIK-BASKA', { supplierPartyId: ID }), order(LINE, 'SENTETIK-TASLAK', { status: 'Draft', isOpen: false })])
  shipment = () => json(compared()); product = () => json(null, 503)
  reply = () => json({ code: 'inventory_transfer_subcontract_order_not_open' }, 409)
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    if (init?.method === 'POST') { posts.push(String(init.body)); return reply() }
    if (String(input).endsWith(`/inventory/transfers/${ID}/subcontract-orders/${ORDER}/shipment`)) return shipment()
    if (String(input).endsWith(`/products/${C}`)) return product()
    return String(input).includes('/purchasing/service-orders') ? orders() : json({ document, association: 1, departureVersion: 1 })
  }))
})
afterEach(() => { cleanup(); client.clear(); sessionStorage.clear(); resetTransferDispatchAttemptsForTests(); vi.unstubAllGlobals() })

const panels = [['kg', () => <TransferDispatchPanel transfer={kilogram()} onChanged={vi.fn()} />],
  ['base unit', () => <BaseUnitTransferDispatchPanel transfer={base()} namespace="SENTETIK" onChanged={vi.fn()} />]] as const
const mount = (panel: () => React.ReactNode) => render(<QueryClientProvider client={client}>{panel()}</QueryClientProvider>)
async function send(chosen: string | null) {
  await screen.findByRole('button', { name: T.dispatch })
  fireEvent.change(screen.getByLabelText(T.dispatchedAt), { target: { value: '2026-11-29T11:00:00' } })
  if (chosen !== null) fireEvent.change(await screen.findByLabelText(T.subcontractOrder), { target: { value: chosen } })
  if (chosen === ORDER) await waitFor(() => expect(screen.queryByText(/yükleniyor/i)).toBeNull())
  fireEvent.click(screen.getByRole('button', { name: T.dispatch }))
}

it.each(panels)('offers only the open approved orders of this party and sends the chosen one (%s)', async (_name, panel) => {
  mount(panel); const select = await screen.findByLabelText(T.subcontractOrder)
  expect([...select.querySelectorAll('option')].map((option) => option.value)).toEqual(['', ORDER, 'storage'])
  await send(ORDER)
  await waitFor(() => expect(posts).toHaveLength(1))
  expect(JSON.parse(posts[0]!)).toEqual(expect.objectContaining({ subcontractOrderId: ORDER }))
  expect(await screen.findByText(T.refusedByCode.inventory_transfer_subcontract_order_not_open!)).toBeTruthy()
})
it.each(panels)('sends nothing while no order is chosen (%s)', async (_name, panel) => {
  mount(panel); await screen.findByLabelText(T.subcontractOrder); await send(null)
  expect((await screen.findAllByRole('alert')).length).toBeGreaterThan(0); expect(posts).toHaveLength(0)
})
it.each(panels)('sends no order when the goods only go into storage (%s)', async (_name, panel) => {
  orders = () => json([]); reply = () => json({ code: 'inventory_transfer_destination_kind_undecided' }, 409)
  mount(panel); await screen.findByLabelText(T.subcontractOrder); await send('storage')
  await waitFor(() => expect(posts).toHaveLength(1)); expect(JSON.parse(posts[0]!)).not.toHaveProperty('subcontractOrderId')
  expect(await screen.findByText(T.refusedByCode.inventory_transfer_destination_kind_undecided!)).toBeTruthy()
})
it.each(['required', 'not_found', 'mismatch'])('says why the server kept the goods (%s)', async (reason) => {
  const code = `inventory_transfer_subcontract_order_${reason}`; reply = () => json({ code }, 422)
  mount(panels[0][1]); await screen.findByLabelText(T.subcontractOrder); await send(ORDER)
  expect(await screen.findByText(T.refusedByCode[code]!)).toBeTruthy()
})
it('names the earlier dispatch whose kilograms are missing', async () => {
  const earlier = '9f000000-0000-4000-8000-0000000000ff'
  reply = () => json({ code: 'inventory_transfer_subcontract_sent_weight_unknown', relatedTransferId: earlier }, 409)
  mount(panels[0][1]); await screen.findByLabelText(T.subcontractOrder); await send(ORDER)
  expect(await screen.findByText(`${T.refusedByCode.inventory_transfer_subcontract_sent_weight_unknown!} ${T.relatedTransfer(earlier)}`)).toBeTruthy()
})
it('shows what was ordered, sent before, remaining and sent now, and sends no statement within the order', async () => {
  mount(panels[0][1]); await send(ORDER)
  expect(await screen.findByText(T.shipmentWithin)).toBeTruthy(); expect(screen.getByRole('table', { name: T.shipmentCaption })).toBeTruthy()
  await waitFor(() => expect(posts).toHaveLength(1)); expect(JSON.parse(posts[0]!)).not.toHaveProperty('wholeCoilExcess')
})
it('does not send goods of a customer without enough permission for this order', async () => {
  const owner = { ownerPartyId: PARTY, permittedKg: '4000', waitingKg: '1000', previouslySentKg: '0', sendingKg: '5000', missingKg: '1000' }
  shipment = () => json(compared({ owners: [owner] })); mount(panels[0][1]); await send(ORDER)
  expect(await screen.findByText(T.refusedByCode.inventory_transfer_subcontract_owner_permission_required!)).toBeTruthy(); expect(posts).toHaveLength(0)
})
it('names the product and never shows its internal id', async () => {
  const within = mount(panels[0][1]); await send(ORDER); const table = await screen.findByRole('table', { name: T.shipmentCaption })
  expect(table.textContent).toContain(T.productNoRead); expect(table.textContent).not.toContain(C); within.unmount(); client.clear()
  shell = { ...shell, activeContext: { ...shell.activeContext!, capabilities: [...shell.activeContext!.capabilities, PRODUCT_CAPABILITY.productsDetail] } }
  mount(panels[0][1]); await send(ORDER); expect(await screen.findByText(T.productUnread)).toBeTruthy(); cleanup(); client.clear()
  product = () => json(productCard({ product: productCore({ id: C, code: 'SYN-CELIK', name: 'Sentetik çelik' }) })); mount(panels[0][1]); await send(ORDER)
  expect(await screen.findByText('SYN-CELIK · Sentetik çelik')).toBeTruthy()
})
it('sends whole coils over the order only with both statements and a reason', async () => {
  shipment = over('UnavoidableCoilDifference'); mount(panels[0][1]); await send(ORDER)
  const needed = T.refusedByCode.inventory_transfer_subcontract_excess_statement_required!
  expect(await screen.findByText(needed)).toBeTruthy(); expect(screen.getByText(T.shipmentCoil('SENTETIK-R1', '5000'))).toBeTruthy()
  const press = () => fireEvent.click(screen.getByRole('button', { name: T.dispatch }))
  fireEvent.click(screen.getByLabelText(T.excessUnavoidable)); press()
  fireEvent.click(screen.getByLabelText(T.excessSeparable)); press()
  expect(posts).toHaveLength(0)
  fireEvent.change(screen.getByLabelText(T.excessReason), { target: { value: ' SENTETIK bölünemez ' } }); press()
  await waitFor(() => expect(posts).toHaveLength(1))
  expect(JSON.parse(posts[0]!).wholeCoilExcess).toEqual({ excessKg: '400', unavoidableCoilDifference: true, excessCanBeKeptApart: true, reason: 'SENTETIK bölünemez' })
})
it('sends nothing when the order has to be revised first', async () => {
  shipment = over('OrderRevisionRequired'); mount(panels[0][1]); await send(ORDER)
  expect((await screen.findAllByText(T.shipmentRevision('400'))).length).toBeGreaterThan(0); expect(screen.queryByLabelText(T.excessUnavoidable)).toBeNull(); expect(posts).toHaveLength(0)
})
it.each([['a refusal', () => json({ code: 'inventory_transfer_subcontract_order_not_open' }, 409)], ['no service', () => json(null, 503)],
  ['an unknown field', () => json({ ...compared(), extra: 1 })], ['another order', () => json(compared({ subcontractOrderId: DOC }))],
  ['an outcome against its figures', () => json(compared({ outcome: 'UnavoidableCoilDifference' }))]] as const)('sends nothing while the comparison answers with %s', async (_, answer) => {
  shipment = answer; mount(panels[0][1]); await send(ORDER)
  expect(await screen.findByText(T.shipmentNotRead)).toBeTruthy(); expect(posts).toHaveLength(0)
})
it('says that a transfer kept in another unit cannot be compared with the kilograms of the order', async () => {
  mount(panels[1][1]); const select = await screen.findByLabelText(T.subcontractOrder); expect(screen.queryByText(T.subcontractNotCompared)).toBeNull()
  fireEvent.change(select, { target: { value: ORDER } }); expect(await screen.findByText(T.subcontractNotCompared)).toBeTruthy()
})
it('names the missing order, the missing right and an unreadable list apart', async () => {
  orders = () => json([]); const first = mount(panels[0][1]); expect(await screen.findByText(T.subcontractNone)).toBeTruthy(); first.unmount(); client.clear()
  orders = () => json({}, 503); const second = mount(panels[0][1]); await screen.findByRole('button', { name: T.dispatch })
  await waitFor(() => expect(screen.queryByText(T.subcontractNone)).toBeNull()); expect(screen.queryByLabelText(T.subcontractOrder)).toBeNull(); second.unmount(); client.clear()
  shell = { ...shell, activeContext: { ...shell.activeContext!, capabilities: shell.activeContext!.capabilities.filter((value) => value !== SERVICE_ORDER_CAPABILITY.list) } }
  mount(panels[0][1]); expect(await screen.findByText(T.subcontractNoRead)).toBeTruthy()
})
