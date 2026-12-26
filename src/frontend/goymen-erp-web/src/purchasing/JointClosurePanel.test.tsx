/** Synthetic UI sources only; real HTTP/SQL/browser acceptance is not shown here. */
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { JointClosurePanel } from './JointClosurePanel'
import { invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import { fetchJointClosure, submitJointClosure } from './jointClosureApi'
import type { JointClosure } from './jointClosureContract'
import { jointClosureFixture, jointDocumentFixture, jointGoodsFixture, jointItemFixture, jointPendingFixture, jointWorkFixture } from './jointClosureFixtures.testSupport'
import { JOINT_CLOSURE_PROBLEM, JOINT_CLOSURE_TEXT as T, JOINT_MATERIAL_PLACE, jointClosureOpenText } from './jointClosureText'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'

const auth = vi.hoisted(() => ({ capture: vi.fn(() => ({ synthetic: true })), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => auth }))
vi.mock('./jointClosureApi', () => ({ fetchJointClosure: vi.fn(), submitJointClosure: vi.fn() }))
const clients: QueryClient[] = [], settled = vi.fn()
const answered = (value: JointClosure) => vi.mocked(fetchJointClosure).mockResolvedValue({ type: 'ok-single', data: value })
function mount(cardPath: ((id: string) => string) | null = (party) => `/kart/${party}`) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 0, gcTime: 0 } } }); clients.push(client)
  return render(<MemoryRouter><QueryClientProvider client={client}><JointClosurePanel company={id(2)} fenceKey="synthetic" orderId={id(1)} orderVersion="5"
    firms={{ supplierPartyId: id(50), supplier: 'SENTETIK Tedarikçi', cardPath }} onSettled={settled} /></QueryClientProvider></MemoryRouter>)
}
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const button = (name: string) => screen.getByRole('button', { name }) as HTMLButtonElement
const choice = (role: 'radio' | 'checkbox', name: string) => screen.getByRole(role, { name }) as HTMLInputElement
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const sent = () => vi.mocked(submitJointClosure).mock.calls.map((call) => call[2])
const cells = (name: string) => within(screen.getByRole('table', { name })).getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))
beforeEach(() => { vi.clearAllMocks(); resetAdjustmentAttemptsForTests(); answered(jointClosureFixture()); vi.mocked(submitJointClosure).mockResolvedValue({ type: 'unknown', reason: 'network-error' }) })
afterEach(() => { cleanup(); clients.splice(0).forEach((client) => client.clear()); resetAdjustmentAttemptsForTests() })

describe('ALS-D167 joint closure panel (SENTETIK)', () => {
  it('shows loading, then nothing on an order without a bound service document', async () => {
    answered(jointClosureFixture({ isJoint: false, canRequest: false, isSuggested: false, goods: [], services: [], serviceOrders: [] }))
    const { container } = mount()
    expect(container.querySelector('[data-state="initial-loading"]')).not.toBeNull()
    await waitFor(() => expect(screen.queryByTestId('joint-closure')).toBeNull())
  })
  it.each([[{ type: 'http', status: 403 } as const, 'forbidden'], [{ type: 'http', status: 404 } as const, 'not-found'], [{ type: 'http', status: 503 } as const, 'service-unavailable'],
    [{ type: 'malformed' } as const, 'malformed-response'], [{ type: 'network-error' } as const, 'network-error']])('a failed read %o is its own state', async (outcome, state) => {
    vi.mocked(fetchJointClosure).mockResolvedValue(outcome)
    mount()
    await waitFor(() => expect(screen.getByTestId('joint-closure').querySelector(`[data-state="${state}"]`)).not.toBeNull())
    expect(auth.report).toHaveBeenCalledTimes(state === 'forbidden' ? 1 : 0)
  })
  it('offers the single pair as picked, shows what each side gives up and sends the versions that were seen', async () => {
    mount(); await screen.findByText(T.suggested); expect(screen.getByText(T.limits)).toBeTruthy()
    expect([choice('radio', jointClosureOpenText(jointGoodsFixture())).checked, choice('checkbox', jointClosureOpenText(jointWorkFixture())).checked]).toEqual([true, true])
    expect(cells(T.preview)).toEqual([['Sipariş satırı 1', '10 kg', '6 kg', '4 kg'], ['SENTETIK-HS-1 — SENTETIK dilme', '10 kg', '4 kg', '6 kg']])
    click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); expect(sent()).toEqual([])
    type(T.reason, ' SENTETIK '); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', goodsLineId: id(11), serviceOrders: [{ serviceOrderId: id(20), expectedVersion: '3' }],
      serviceLineIds: [id(21)], noLinkedLine: false, reason: 'SENTETIK' } }])
  })
  it('picks nothing when there is more than one line', async () => {
    const other = jointGoodsFixture({ lineId: id(12), lineNo: 2, accepted: '0', ordered: '5', remaining: '5' })
    answered(jointClosureFixture({ isSuggested: false, goods: [jointGoodsFixture(), other] }))
    mount(); await screen.findByText(T.choose)
    expect(choice('radio', T.noGoods).checked).toBe(true)
    expect(choice('checkbox', jointClosureOpenText(jointWorkFixture())).checked).toBe(false)
    expect(screen.queryByRole('table', { name: T.preview })).toBeNull()
    type(T.reason, 'SENTETIK'); click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidLines); expect(sent()).toEqual([])
  })
  it('one side alone needs the statement that nothing is linked', async () => {
    mount(); await screen.findByText(T.suggested); type(T.reason, 'SENTETIK')
    expect(screen.queryByRole('checkbox', { name: T.noLinked })).toBeNull()
    fireEvent.click(choice('checkbox', jointClosureOpenText(jointWorkFixture())))
    click(T.request); expect(screen.getByRole('alert').textContent).toBe(T.invalidLink); expect(sent()).toEqual([])
    fireEvent.click(choice('checkbox', T.noLinked)); click(T.request)
    expect(sent()).toEqual([{ action: 'request', request: { expectedVersion: '5', goodsLineId: id(11), serviceOrders: [], serviceLineIds: [], noLinkedLine: true, reason: 'SENTETIK' } }])
  })
  it('a service document that waits for its own approval cannot be picked', async () => {
    answered(jointClosureFixture({ services: [jointWorkFixture({ canSelect: false })] }))
    mount(); await screen.findByText(T.waiting)
    const work = choice('checkbox', jointClosureOpenText(jointWorkFixture()))
    expect([work.checked, work.disabled]).toEqual([false, true])
  })
  it.each(['AtSubcontractor', 'OnTheWayOut', 'OnTheWayBack'] as const)('goods that are away (%s) are named with their firm, weight and what has to be done', async (place) => {
    const item = { subcontractorPartyId: id(50), transferId: id(51), place, labelCode: 'SENTETIK-BOBIN', quantityKg: '2000.5' }
    answered(jointClosureFixture({ serviceOrders: [jointDocumentFixture({ materialState: 'Found', materials: [item, { ...item, transferId: id(52), subcontractorPartyId: id(53), quantityKg: null, sharedWithOtherSource: true }] })] }))
    mount(); await screen.findByText(T.materialHeading('SENTETIK-HS-1'))
    const [own, other] = screen.getAllByRole('listitem').map((entry) => entry.textContent)
    for (const part of ['SENTETIK-BOBIN', '2000,5 kg', JOINT_MATERIAL_PLACE[place].where, JOINT_MATERIAL_PLACE[place].action, 'SENTETIK Tedarikçi']) expect(own).toContain(part)
    expect([own, other].map((entry) => entry?.includes('Bu etikette başka alıştan mal da var.'))).toEqual([false, true])
    expect(other).toContain('kilosu bilinmiyor'); expect(other).toContain(T.otherFirm)
    expect(screen.getByRole('link', { name: T.openFirm }).getAttribute('href')).toBe(`/kart/${id(53)}`)
    expect(button(T.request).disabled).toBe(true)
  })
  it('an unknown answer about the goods is said as unknown and blocks both the request and the approval', async () => {
    const serviceOrders = [jointDocumentFixture({ materialState: 'Unavailable' })]
    answered(jointClosureFixture({ serviceOrders })); mount(); await screen.findByText(T.materialUnknown('SENTETIK-HS-1'))
    expect(button(T.request).disabled).toBe(true)
    cleanup(); answered({ ...jointPendingFixture(), serviceOrders }); mount(); await screen.findByTestId('joint-closure-pending')
    expect([button(T.approve).disabled, button(T.refuse).disabled]).toEqual([true, false])
  })
  it('the approver sees the lines, the statement and the reason, and approves without having to write', async () => {
    answered(jointPendingFixture({ services: [], noLinkedLine: true })); mount(); await screen.findByTestId('joint-closure-pending')
    expect(cells(T.preview)).toEqual([['Sipariş satırı 1', '10 kg', '6 kg', '4 kg']])
    expect(screen.getByText(T.statedNoLink)).toBeTruthy(); expect(screen.getByText(/SENTETIK kalan gelmeyecek/)).toBeTruthy()
    expect(screen.queryByRole('button', { name: T.request })).toBeNull()
    click(T.approve); expect(sent()).toEqual([{ action: 'decision', closureId: id(40), request: { approved: true, reason: null } }])
  })
  it('the proposer cannot approve but can take the proposal back with a reason', async () => {
    answered(jointPendingFixture({ canApprove: false })); mount(); await screen.findByText(T.otherPerson)
    expect(screen.queryByRole('button', { name: T.approve })).toBeNull()
    click(T.refuse); expect(screen.getByRole('alert').textContent).toBe(T.invalidReason); expect(sent()).toEqual([])
    type(T.note, 'SENTETIK'); click(T.refuse)
    expect(sent()).toEqual([{ action: 'decision', closureId: id(40), request: { approved: false, reason: 'SENTETIK' } }])
  })
  it('a changed balance is said and leaves only the refusal', async () => {
    answered(jointPendingFixture({ canApprove: false, balanceChanged: true })); mount(); await screen.findByText(T.changed)
    expect(screen.queryByText(T.otherPerson)).toBeNull(); expect(screen.queryByRole('button', { name: T.approve })).toBeNull(); expect(button(T.refuse)).toBeTruthy()
  })
  it.each(Object.keys(JOINT_CLOSURE_PROBLEM))('explains %s without showing the code and reads the order again', async (code) => {
    vi.mocked(submitJointClosure).mockResolvedValue({ type: 'failed', status: 409, code, isReplay: false })
    mount(); await screen.findByText(T.suggested); type(T.reason, 'SENTETIK'); click(T.request)
    await screen.findByText(JOINT_CLOSURE_PROBLEM[code]!); expect(screen.queryByText(new RegExp(code))).toBeNull()
    await waitFor(() => expect(fetchJointClosure).toHaveBeenCalledTimes(2)); expect(settled).toHaveBeenCalledTimes(1)
  })
  it('an unresolved answer locks the form and is checked again with the same key', async () => {
    mount(); await screen.findByText(T.suggested); type(T.reason, 'SENTETIK'); click(T.request); await screen.findByText(T.unknown)
    expect((screen.getByRole('group', { name: T.suggested }) as HTMLFieldSetElement).disabled).toBe(true)
    vi.mocked(submitJointClosure).mockResolvedValue({ type: 'applied', response: { closureId: id(40), order: jointPendingFixture(), isReplay: true, originalCorrelationId: 'SENTETIK' } })
    answered(jointPendingFixture({ canApprove: false })); click(T.retry); await screen.findByText(T.requested)
    const [first, second] = vi.mocked(submitJointClosure).mock.calls
    expect(second![3]).toBe(first![3]); expect(second![2]).toEqual(first![2]); await screen.findByTestId('joint-closure-pending')
  })
  it('keeps the decided closures in view', async () => {
    answered(jointClosureFixture({ canRequest: false, goods: [], services: [], serviceOrders: [], isSuggested: false, closures: [jointItemFixture({ state: 'Refused',
      decidedAtUtc: '2026-12-24T10:00:00Z', decisionReason: 'SENTETIK gelecek', canApprove: false, canRefuse: false })] }))
    mount(); expect(within(await screen.findByRole('region', { name: T.history })).getByText('SENTETIK gelecek')).toBeTruthy()
  })
})
