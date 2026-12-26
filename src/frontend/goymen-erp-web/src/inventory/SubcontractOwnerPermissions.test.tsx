/** Q06: a customer's permission to send its goods to a subcontractor, on the screen. SENTETIK data. */
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetPendingPoolAttempts } from '../sales/pendingPoolAttempts'
import { decodeOwnerPermission } from './subcontractOwnerPermissionApi'
import { ShipmentOwnerPermissions, WaitingOwnerPermissions } from './SubcontractOwnerPermissions'
import { OWNER_PERMISSION_TEXT as T } from './subcontractOwnerPermissionText'
import { decodeSubcontractShipment } from './subcontractShipmentApi'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const ORDER = '22222222-2222-4222-8222-222222222222'
const PARTY = '33333333-3333-4333-8333-333333333333'
const OTHER = '44444444-4444-4444-8444-444444444444'
const PERMISSION = '55555555-5555-4555-8555-555555555555'
const WRITE = 'inventory.stock-transfer.write'
const DECIDE = 'purchasing.service-orders.approve'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ token: 1 })), report: vi.fn() }))
const held = vi.hoisted(() => ({ capabilities: [] as string[] }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('../shell/shellContext', async (original) => {
  const { initialShellState } = await import('../shell/shellState')
  return { ...await original<typeof import('../shell/shellContext')>(),
    useShellState: () => ({ ...initialShellState, phase: 'idle', sessionEpoch: 1, committedContextRevision: 1,
      activeContext: { scopeMode: 'single', companyId: '11111111-1111-4111-8111-111111111111', userId: 'SENTETIK-user', capabilityGeneration: '1', capabilities: held.capabilities } }) }
})
vi.mock('../cari/detailApi', () => ({ fetchCounterpartyDetail: async () => ({ type: 'ok-single', data: { code: 'M-1', legalName: 'SENTETIK Müşteri' } }) }))

const permission = (over: object = {}) => ({ permissionId: PERMISSION, subcontractOrderId: ORDER, ownerPartyId: PARTY, quantityKg: '5000', document: 'IZIN-1', reason: 'Yazılı izin',
  status: 'PendingApproval', isOwnRecord: false, recordedAtUtc: '2026-12-26T06:00:00Z', decisionReason: null, ...over })
const owner = (over: object = {}) => ({ ownerPartyId: PARTY, permittedKg: '2000', waitingKg: '0', previouslySentKg: '0', sendingKg: '3000', missingKg: '1000', ...over })
const json = (body: unknown, status = 200, extra: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...extra } })

let items: unknown[]
let writes: (() => Response | Promise<Response>)[]
let posts: { readonly url: string; readonly body: Record<string, unknown>; readonly key: string | null }[]
beforeEach(() => {
  items = []; writes = []; posts = []; held.capabilities = [WRITE, 'cari.parties.detail']; auth.report.mockClear()
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    if (init.method !== 'POST') return json({ items, windowFull: false })
    posts.push({ url: url.replace(/^.*\/subcontract-owner-permissions/, ''), body: JSON.parse(String(init.body)), key: new Headers(init.headers).get('Idempotency-Key') })
    return writes.shift()!()
  }))
})
afterEach(() => { cleanup(); resetPendingPoolAttempts(); vi.unstubAllGlobals() })
const mount = (node: React.ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } })}>
  <MemoryRouter>{node}</MemoryRouter></QueryClientProvider>)

describe('ShipmentOwnerPermissions', () => {
  it('shows nothing for our own goods', () => {
    mount(<ShipmentOwnerPermissions companyId={COMPANY} orderId={ORDER} owners={[]} onChanged={vi.fn()} />)
    expect(screen.queryByRole('heading')).toBeNull()
    expect(fetch).not.toHaveBeenCalled()
  })

  it('records a missing permission, never sends the goods with Enter, and reads the figures again', async () => {
    const user = userEvent.setup(); const changed = vi.fn(); const dispatched = vi.fn((event: Event) => event.preventDefault())
    writes = [() => json(permission({ permissionId: posts[0]!.body.permissionId, quantityKg: '1000' }), 201)]
    mount(<form onSubmit={(event) => dispatched(event.nativeEvent)}><ShipmentOwnerPermissions companyId={COMPANY} orderId={ORDER} owners={[owner()]} onChanged={changed} /><button type="submit">SENTETIK sevk</button></form>)
    expect(screen.getByText(T.notCovered)).toBeTruthy()
    expect(await screen.findByText('M-1 · SENTETIK Müşteri')).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(screen.getByText(T.invalid)).toBeTruthy()
    await user.type(screen.getByLabelText(T.quantity), '1000{Enter}')
    await user.type(screen.getByLabelText(T.reason), 'Telefonla izin')
    expect(dispatched).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: T.save }))
    await waitFor(() => expect(changed).toHaveBeenCalledOnce())
    expect(posts).toHaveLength(1)
    expect(posts[0]).toEqual({ url: '', key: expect.any(String), body: { permissionId: posts[0]!.body.permissionId, subcontractOrderId: ORDER, ownerPartyId: PARTY,
      quantityKg: '1000', document: null, reason: 'Telefonla izin' } })
  })

  it('asks for the customer when goods of two are on the shipment and tells a refusal', async () => {
    const user = userEvent.setup()
    writes = [() => json({ code: 'inventory_subcontract_owner_permission_owner_not_on_order' }, 409)]
    mount(<ShipmentOwnerPermissions companyId={COMPANY} orderId={ORDER} owners={[owner(), owner({ ownerPartyId: OTHER })]} onChanged={vi.fn()} />)
    await user.type(screen.getByLabelText(T.quantity), '1000')
    await user.type(screen.getByLabelText(T.reason), 'Telefonla izin')
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(posts).toHaveLength(0)
    await user.selectOptions(screen.getByLabelText(T.customer), OTHER)
    await user.click(screen.getByRole('button', { name: T.save }))
    expect(await screen.findByText(T.refusal('inventory_subcontract_owner_permission_owner_not_on_order')!)).toBeTruthy()
    expect(posts[0]!.body.ownerPartyId).toBe(OTHER)
  })
})

describe('WaitingOwnerPermissions', () => {
  it('is only for whoever approves subcontract orders', () => {
    mount(<WaitingOwnerPermissions companyId={COMPANY} />)
    expect(screen.queryByRole('heading')).toBeNull()
  })

  it('shows document and reason, decides with a reason and keeps the key when the answer is lost', async () => {
    const user = userEvent.setup(); held.capabilities = [DECIDE, 'cari.parties.detail']; items = [permission()]
    writes = [() => Promise.reject(new TypeError('lost')), () => { items = []; return json(permission({ status: 'Approved', decisionReason: 'Belge görüldü' }), 200,
      { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK' }) }]
    mount(<WaitingOwnerPermissions companyId={COMPANY} />)
    const row = await screen.findByRole('row', { name: /IZIN-1/ })
    expect(within(row).getByText('5.000 kg')).toBeTruthy(); expect(within(row).getByText('Yazılı izin')).toBeTruthy()
    const approve = within(row).getByRole<HTMLButtonElement>('button', { name: T.approve })
    expect(approve.disabled).toBe(true)
    fireEvent.change(within(row).getByLabelText(T.decisionReason), { target: { value: 'Belge görüldü' } })
    await user.click(approve)
    await user.click(await screen.findByRole('button', { name: T.retry }))
    expect(await screen.findByText(T.none)).toBeTruthy()
    expect(posts.map((post) => [post.url, post.body])).toEqual([[`/${PERMISSION}/decision`, { approve: true, reason: 'Belge görüldü' }], [`/${PERMISSION}/decision`, { approve: true, reason: 'Belge görüldü' }]])
    expect(posts[1]!.key).toBe(posts[0]!.key)
  })

  it('does not let the person who recorded it decide, and shows only the asked order', async () => {
    held.capabilities = [DECIDE]; items = [permission({ isOwnRecord: true }), permission({ permissionId: OTHER, subcontractOrderId: OTHER, document: 'IZIN-2' })]
    mount(<WaitingOwnerPermissions companyId={COMPANY} orderId={ORDER} />)
    expect(await screen.findByText(T.ownRecord)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull(); expect(screen.queryByText('IZIN-2')).toBeNull()
    expect(screen.getByText(T.partyNoRead)).toBeTruthy()
  })
})

it('reads a permission and a shipment strictly', () => {
  expect(decodeOwnerPermission(permission())).not.toBeNull()
  for (const wrong of [{ quantityKg: '0' }, { status: 'Approved' }, { reason: ' ' }, { extra: 1 }, { ownerPartyId: 'x' }]) expect(decodeOwnerPermission(permission(wrong))).toBeNull()
  const shipment = (owners: unknown) => ({ transferId: PERMISSION, transferVersion: '1', subcontractOrderId: ORDER, outcome: 'WithinOrder', excessKg: '0',
    products: [{ productId: PARTY, orderedKg: '1', previouslySentKg: '0', remainingKg: '1', sendingKg: '1', excessKg: '0', returnedUnprocessedKg: '0' }],
    labels: [{ labelId: PARTY, productId: PARTY, kilograms: '1', coilNumber: null, isWholeCoil: false }], owners })
  expect(decodeSubcontractShipment(shipment([owner()]), PERMISSION, ORDER)).not.toBeNull()
  for (const wrong of [null, [owner({ missingKg: '-1' })], [{ ownerPartyId: PARTY }]]) expect(decodeSubcontractShipment(shipment(wrong), PERMISSION, ORDER)).toBeNull()
})
