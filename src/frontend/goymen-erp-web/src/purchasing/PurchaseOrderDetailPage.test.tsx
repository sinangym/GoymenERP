import { act, fireEvent, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { PurchaseOrderDetailPage } from './PurchaseOrderDetailPage'
import type { PurchaseOrderAcceptanceHistory, PurchaseOrderLine } from './contract'
import { PURCHASE_ORDER_DETAIL_TEXT as T } from './purchaseOrderDetailText'
import { ORDER_REJECTION_TEXT } from './purchasingText'
import { CERTIFICATE_REQUEST_LABEL } from '../ui/certificateRequest'

const scenario = vi.hoisted(() => ({
  status: 'Draft' as 'Draft' | 'Approved' | 'Cancelled',
  cancellation: undefined as { cancelledBy: string; cancelledAtUtc: string; reason: string } | null | undefined,
  cancelPanelMounts: [] as Array<Record<string, unknown>>,
  pricePanelMounts: [] as Array<Record<string, unknown>>,
  jointMounts: [] as Array<Record<string, unknown>>,
  lineApprovalMounts: [] as Array<Record<string, unknown>>,
  revisionMounts: [] as Array<Record<string, unknown>>,
  shareMounts: [] as Array<Record<string, unknown>>,
  canApprove: true,
  canReadSourceRequest: true,
  capabilities: [] as string[],
  sourceRequestId: null as string | null,
  activeCompanyId: '22222222-2222-4222-8222-222222222222',
  detailCompanyId: '22222222-2222-4222-8222-222222222222',
  detailOrderId: '11111111-1111-4111-8111-111111111111',
  routeEntryGeneration: 1,
  lines: [] as PurchaseOrderLine[],
  acceptances: [] as PurchaseOrderAcceptanceHistory[],
  documentMounts: [] as Array<Record<string, unknown>>,
  supplierDisplay: undefined as unknown,
  pricing: undefined as undefined | Record<string, unknown>,
  pdfMounts: [] as Array<Record<string, unknown>>,
}))
const COMPANY = '22222222-2222-4222-8222-222222222222'
const ORDER = '11111111-1111-4111-8111-111111111111'
const ACTOR = '33333333-3333-4333-8333-333333333333'
const LINE = '77777777-7777-4777-8777-777777777777'
const ACCEPTANCE = '88888888-8888-4888-8888-888888888888'
const OTHER_COMPANY = '99999999-9999-4999-8999-999999999999'
const OTHER_ORDER = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'

function serverLine(): PurchaseOrderLine {
  return {
    lineId: LINE, lineNo: 7, kind: 'General', parentLineId: null, sourceRequestLineId: null,
    productId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', productVersion: '3',
    unitId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', ordered: '10', technical: '0',
    committed: '10', accepted: '4.2500', remaining: '5.7500',
  }
}

function serverAcceptance(): PurchaseOrderAcceptanceHistory {
  return { acceptanceId: ACCEPTANCE, lineId: LINE, quantity: '4.2500', recordedAtUtc: '2026-10-05T18:30:00Z' }
}

function summary() {
  return {
    id: scenario.detailOrderId,
    companyId: scenario.detailCompanyId,
    status: scenario.status,
    version: scenario.status === 'Cancelled' ? '4' : scenario.status === 'Approved' ? '3' : '2',
    supplierPartyId: '44444444-4444-4444-8444-444444444444',
    companyAccountId: '55555555-5555-4555-8555-555555555555',
    sourceRequestId: scenario.sourceRequestId,
    effectiveOn: '2026-09-23',
    createdAtUtc: '2026-09-23T09:00:00Z',
    updatedAtUtc: '2026-09-23T09:00:00Z',
    lineCount: scenario.lines.length,
    ...(scenario.supplierDisplay === undefined ? {} : { supplierDisplay: scenario.supplierDisplay }),
  }
}

const SUPPLIER_PARTY = '44444444-4444-4444-8444-444444444444'
const LONG_LEGAL = 'KARADENİZ ÇELİK DÖKÜM MAKİNA İMALAT SANAYİ VE DIŞ TİCARET ANONİM ŞİRKETİ GEBZE ORGANİZE SANAYİ BÖLGESİ ŞUBESİ'
function supplier(over: Record<string, unknown> = {}) {
  return { partyId: SUPPLIER_PARTY, code: 'CAR-000042', legalName: LONG_LEGAL, tradeName: 'Karadeniz Döküm', ...over }
}

vi.mock('../shell/shellContext', () => ({
  useShellState: () => ({
    phase: 'idle',
    sessionEpoch: 1,
    routeEntryGeneration: scenario.routeEntryGeneration,
    pendingTarget: null,
    activeContext: {
      userId: ACTOR,
      companyId: scenario.activeCompanyId,
      scopeMode: 'single',
      capabilityGeneration: 'published-v1',
      capabilities: [
        ...(scenario.canApprove ? ['purchasing.orders.approve'] : []),
        ...(scenario.canReadSourceRequest ? ['purchasing.requests.detail'] : []),
        ...scenario.capabilities,
      ],
    },
  }),
}))

vi.mock('../shell/shellState', async () => {
  const actual = await vi.importActual<typeof import('../shell/shellState')>('../shell/shellState')
  return { ...actual, contextKey: () => ['fixture'], contextKeyString: () => 'fixture' }
})

vi.mock('../shell/useAuthBoundary', () => ({
  useAuthBoundary: () => ({ capture: () => ({ token: 1 }), report: vi.fn() }),
}))

vi.mock('@tanstack/react-query', () => ({
  useQuery: () => ({
    isPending: false,
    isFetching: false,
    data: { type: 'ok-single', data: {
      order: summary(), lines: scenario.lines, acceptances: scenario.acceptances,
      ...(scenario.cancellation === undefined ? {} : { cancellation: scenario.cancellation }),
      ...(scenario.pricing ?? {}),
    } },
    refetch: vi.fn(async () => undefined),
  }),
}))

vi.mock('./MixedServicePriceRevisionPanel', () => ({ MixedServicePriceRevisionPanel: (props: Record<string, unknown>) => { scenario.pricePanelMounts.push(props); return null } }))
vi.mock('./PurchaseOrderLineApprovalsPanel', () => ({ PurchaseOrderLineApprovalsPanel: (props: Record<string, unknown>) => { scenario.lineApprovalMounts.push(props); return null } }))
vi.mock('./AllocationLinkPanel', () => ({ AllocationLinkPanel: () => null }))
vi.mock('./JointClosurePanel', () => ({ JointClosurePanel: (props: Record<string, unknown>) => { scenario.jointMounts.push(props); return null } }))
vi.mock('./OrderRevisionPanel', () => ({ OrderRevisionPanel: (props: Record<string, unknown>) => { scenario.revisionMounts.push(props); return null } }))
vi.mock('./ReturnSharePanel', () => ({ ReturnSharePanel: (props: Record<string, unknown>) => { scenario.shareMounts.push(props); return null } }))
vi.mock('./PurchaseOrderPdfAction', () => ({
  PurchaseOrderPdfAction: (props: Record<string, unknown>) => { scenario.pdfMounts.push(props); return <div data-testid="purchase-order-pdf" /> },
}))
vi.mock('./api', () => ({ fetchPurchaseOrder: vi.fn() }))

vi.mock('./approvalApi', () => ({
  approvePurchaseOrder: vi.fn(async () => {
    scenario.status = 'Approved'
    return { type: 'applied', replayed: true, detail: { order: summary(), lines: scenario.lines, acceptances: scenario.acceptances }, originalCorrelationId: 'pur01-original' }
  }),
}))

vi.mock('./GoodsReceiptPanel', () => ({
  GoodsReceiptPanel: ({ enabled, attemptBinding }: { readonly enabled: boolean; readonly attemptBinding: string }) => enabled
    ? <section aria-label="Mal kabul paneli" data-attempt-binding={attemptBinding}>Mal kabul</section>
    : null,
}))

vi.mock('./GoodsReceiptDetail', () => ({
  GoodsReceiptDetailRow: (props: { readonly binding: string; readonly acceptanceId: string; readonly name: string;
    readonly colSpan: number; readonly detail: { readonly order: { readonly id: string } } }) =>
    <tr role="row" data-testid={`purchase-order-acceptance-detail-${props.acceptanceId}`}><td role="cell" colSpan={props.colSpan}>
      <button type="button" data-binding={props.binding} data-order={props.detail.order.id}
        data-acceptance={props.acceptanceId} aria-label={props.name}>Ayrıntı</button>
    </td></tr>,
}))

vi.mock('./PurchaseOrderCancellationPanel', () => ({
  PurchaseOrderCancellationPanel: (props: Record<string, unknown>) => {
    scenario.cancelPanelMounts.push(props)
    return <section aria-label="Kalan iptali paneli">İptal</section>
  },
}))

vi.mock('../documents/DocumentsPanel', () => ({
  DocumentsPanel: (props: Record<string, unknown>) => {
    scenario.documentMounts.push(props)
    return <section aria-label="Sipariş belge kasası">Belgeler</section>
  },
}))

function LocationReceipt() {
  const location = useLocation()
  return <output aria-label="Navigation state">{JSON.stringify(location.state)}</output>
}

function DetailRoutes() {
  return (
    <MemoryRouter initialEntries={[`/satinalma/siparisler/${ORDER}`]}>
      <Routes>
        <Route path="/satinalma/siparisler/:orderId" element={<PurchaseOrderDetailPage />} />
        <Route path="/satinalma/talepler/:requestId" element={<LocationReceipt />} />
      </Routes>
    </MemoryRouter>
  )
}

function renderDetail() {
  return render(<DetailRoutes />)
}

// AG-045: the detail is six tabs whose hidden panels stay mounted. A role query sees only the open tab, so a positive check
// opens its tab first and a "not drawn" check is made in every tab — none of them can pass just because a panel is hidden.
const TAB = T.tab
function openTab(label: string) {
  const tab = screen.getAllByRole('tab').find((candidate) => candidate.textContent?.startsWith(label))
  if (tab === undefined) throw new Error(`no tab ${label}`)
  fireEvent.click(tab)
}
function inTab<E>(label: string, find: () => E): E {
  openTab(label)
  return find()
}
function inEveryTab(check: () => void) {
  for (const label of Object.values(TAB)) {
    openTab(label)
    check()
  }
}

beforeEach(() => {
  scenario.status = 'Draft'
  scenario.cancellation = undefined
  scenario.pricing = undefined
  scenario.cancelPanelMounts = []
  scenario.pricePanelMounts = []
  scenario.jointMounts = []
  scenario.lineApprovalMounts = []
  scenario.revisionMounts = []
  scenario.shareMounts = []
  scenario.canApprove = true
  scenario.canReadSourceRequest = true
  scenario.capabilities = []
  scenario.sourceRequestId = null
  scenario.activeCompanyId = COMPANY
  scenario.detailCompanyId = COMPANY
  scenario.detailOrderId = ORDER
  scenario.routeEntryGeneration = 1
  scenario.lines = []
  scenario.acceptances = []
  scenario.documentMounts = []
  scenario.pdfMounts = []
  scenario.supplierDisplay = supplier()
  sessionStorage.clear()
})

describe('PurchaseOrderDetailPage record-bound supplier identity (#661)', () => {
  it('shows the supplier code, the whole long legal name and the trade name beside the existing id facts', () => {
    renderDetail()
    const identity = screen.getByTestId('purchase-order-supplier-identity')
    expect(identity.textContent).toContain(`CAR-000042 — ${LONG_LEGAL}`)
    expect(identity.textContent).toContain(`${T.supplierTradeName}: Karadeniz Döküm`)
    expect(identity.textContent).not.toContain('…')
    // The #660 id facts stay exactly where the browser acceptance reads them.
    const facts = screen.getByTestId('purchase-order-supplier-facts')
    expect(facts.contains(identity)).toBe(true)
    expect(facts.textContent).toContain(SUPPLIER_PARTY)
    expect(facts.textContent).toContain('55555555-5555-4555-8555-555555555555')
  })

  it('links to the Cari card only with cari.parties.detail', () => {
    scenario.capabilities = ['cari.parties.detail']
    renderDetail()
    const link = screen.getByRole('link', { name: `CAR-000042 — ${LONG_LEGAL}` })
    expect(link.getAttribute('href')).toBe(`/cari/${SUPPLIER_PARTY}`)
  })

  it('is plain text without that capability, whatever else the reader holds', () => {
    scenario.capabilities = ['purchasing.orders.detail', 'cari.parties.list']
    renderDetail()
    const identity = screen.getByTestId('purchase-order-supplier-identity')
    expect(identity.textContent).toContain(`CAR-000042 — ${LONG_LEGAL}`)
    expect(identity.querySelector('a')).toBeNull()
  })

  it.each([
    ['null', null],
    ['the same as the legal name', LONG_LEGAL],
  ])('shows the code and legal name with no separate trade-name line when the trade name is %s', (_name, tradeName) => {
    scenario.capabilities = ['cari.parties.detail']
    scenario.supplierDisplay = supplier({ tradeName })
    renderDetail()
    const identity = screen.getByTestId('purchase-order-supplier-identity')
    // The identity itself is there, read from the record and linked — only the trade-name line is left out.
    expect(identity.querySelector('[data-supplier-display="record"]')?.textContent).toBe(`CAR-000042 — ${LONG_LEGAL}`)
    expect(identity.querySelector('[data-supplier-display="unavailable"]')).toBeNull()
    expect(screen.getByRole('link', { name: `CAR-000042 — ${LONG_LEGAL}` }).getAttribute('href')).toBe(`/cari/${SUPPLIER_PARTY}`)
    expect(identity.textContent).not.toContain(T.supplierTradeName)
  })

  it('treats a whitespace-only trade name as a malformed identity: unavailable, with no code, name or link', () => {
    scenario.capabilities = ['cari.parties.detail']
    scenario.supplierDisplay = supplier({ tradeName: '   ' })
    renderDetail()
    const identity = screen.getByTestId('purchase-order-supplier-identity')
    expect(identity.querySelector('[data-supplier-display="unavailable"]')?.textContent).toBe(T.supplierUnavailable)
    expect(identity.querySelector('[data-supplier-display="record"]')).toBeNull()
    expect(identity.querySelector('a')).toBeNull()
    expect(identity.textContent).not.toContain('CAR-000042')
    expect(identity.textContent).not.toContain(LONG_LEGAL)
    expect(identity.textContent).not.toContain(T.supplierTradeName)
  })

  it('never links or names a supplier from an answer for another company or order', () => {
    scenario.capabilities = ['cari.parties.detail']
    scenario.detailCompanyId = OTHER_COMPANY
    renderDetail()
    expect(screen.getByTestId('purchase-order-supplier-identity').querySelector('a')).toBeNull()
  })

  it.each([
    ['absent', undefined],
    ['bound to another party', { partyId: OTHER_ORDER, code: 'CAR-000042', legalName: 'Başka', tradeName: null }],
    ['malformed', { partyId: SUPPLIER_PARTY, code: '', legalName: 'Adı var', tradeName: null }],
  ])('says the identity could not be read when it is %s, and shows no name, link or id in its place', (_name, display) => {
    scenario.capabilities = ['cari.parties.detail']
    scenario.supplierDisplay = display
    renderDetail()
    const identity = screen.getByTestId('purchase-order-supplier-identity')
    expect(identity.querySelector('[data-supplier-display="unavailable"]')?.textContent).toBe(T.supplierUnavailable)
    expect(identity.querySelector('a')).toBeNull()
    expect(identity.textContent).not.toContain('Başka')
    expect(identity.textContent).not.toContain('Adı var')
  })

  it('keeps approval working: the command answers without a supplier identity and the order is re-read', async () => {
    renderDetail()
    openTab(TAB.islemler)
    await userEvent.click(screen.getByRole('button', { name: 'Onayla' }))
    expect(await screen.findByRole('status')).toBeTruthy()
    expect(screen.getByTestId('purchase-order-supplier-identity').textContent).toContain('CAR-000042')
  })
})

describe('PurchaseOrderDetailPage document-vault mount', () => {
  it('binds the exact current order, company, namespace and route generation', () => {
    scenario.routeEntryGeneration = 7
    renderDetail()

    // Mounted once with the page, while its tab is still closed: the record is measured before any tab is opened.
    expect(scenario.documentMounts).toEqual([expect.objectContaining({
      ownerKind: 'purchasing.purchase-order',
      ownerId: ORDER,
      companyId: COMPANY,
      namespace: 'fixture',
      entryGeneration: 7,
    })])
    openTab(TAB.belgeler)
    expect(screen.getByRole('region', { name: 'Sipariş belge kasası' })).toBeTruthy()
  })

  it('shows the server-backed 360 summary, supplier identities, commitment and linked documents', () => {
    scenario.status = 'Approved'
    scenario.lines = [serverLine()]
    renderDetail()

    expect(screen.getByTestId('purchase-order-summary').textContent).toContain(ORDER)
    // The business date is shown as the order list shows it; the wire value stays on the element.
    expect(screen.getByTestId('purchase-order-status-facts').textContent).toContain('23.09.2026')
    expect(screen.getByTestId('purchase-order-status-facts').textContent).not.toContain('2026-09-23')
    expect(screen.getByTestId('purchase-order-supplier-facts').textContent).toContain('44444444-4444-4444-8444-444444444444')
    expect(screen.getByTestId('purchase-order-supplier-facts').textContent).toContain('55555555-5555-4555-8555-555555555555')
    expect(screen.getByTestId('purchase-order-lines').textContent).toContain('5.7500')
    openTab(TAB.belgeler)
    expect(screen.getByRole('region', { name: 'Sipariş belge kasası' })).toBeTruthy()
  })

  it.each([
    { name: 'foreign company answer', detailCompanyId: OTHER_COMPANY, detailOrderId: ORDER },
    { name: 'another order answer', detailCompanyId: COMPANY, detailOrderId: OTHER_ORDER },
  ])('does not mount for $name', ({ detailCompanyId, detailOrderId }) => {
    scenario.detailCompanyId = detailCompanyId
    scenario.detailOrderId = detailOrderId
    renderDetail()

    inEveryTab(() => expect(screen.queryByRole('region', { name: 'Sipariş belge kasası' })).toBeNull())
    expect(scenario.documentMounts).toEqual([])
  })
})

describe('PurchaseOrderDetailPage canonical acceptance history', () => {
  // PUR-RECEIPT-DETAIL-UI addendum: the detail read needs only the order read, so its control sits in the summary every
  // order reader sees — not in the record panel.
  it('offers "Ayrıntı" for each acceptance to a reader without the receipt-record capability', () => {
    scenario.status = 'Approved'
    scenario.lines = [serverLine()]
    scenario.acceptances = [serverAcceptance()]
    renderDetail()

    inEveryTab(() => expect(screen.queryByRole('region', { name: 'Mal kabul paneli' })).toBeNull())
    const detailRow = screen.getByTestId(`purchase-order-acceptance-detail-${ACCEPTANCE}`)
    openTab(TAB.kabul)
    expect(screen.getByRole('region', { name: T.acceptanceHistoryHeading }).contains(detailRow)).toBe(true)
    // It follows its own acceptance row and leaves that row's four cells as they were.
    expect(detailRow.previousElementSibling).toBe(screen.getByTestId(`purchase-order-acceptance-${ACCEPTANCE}`))
    expect(within(detailRow).getAllByRole('cell')).toHaveLength(1)
    expect(within(detailRow).getByRole('cell').getAttribute('colspan')).toBe('4')
    const control = within(detailRow).getByRole('button', { name: 'Mal kabul ayrıntısı: satır 7, miktar 4.2500, 2026-10-05T18:30:00Z' })
    expect(control.textContent).toBe('Ayrıntı')
    // The same order and acceptance, under the page's own context key.
    expect(control.getAttribute('data-acceptance')).toBe(ACCEPTANCE)
    expect(control.getAttribute('data-order')).toBe(summary().id)
    expect(control.getAttribute('data-binding')).toBe('fixture')
  })

  it('offers no "Ayrıntı" when the order has no acceptance', () => {
    scenario.status = 'Approved'
    renderDetail()
    inEveryTab(() => expect(screen.queryByRole('button', { name: /Mal kabul ayrıntısı/ })).toBeNull())
  })

  it('explains an empty normalized history without requiring the receipt-record capability', () => {
    scenario.status = 'Approved'
    renderDetail()

    openTab(TAB.kabul)
    const history = screen.getByRole('region', { name: T.acceptanceHistoryHeading })
    expect(history.textContent).toContain(T.acceptanceHistoryEmpty)
    inEveryTab(() => expect(screen.queryByRole('region', { name: 'Mal kabul paneli' })).toBeNull())
  })

  it('shows exact server quantity and UTC text with the line number from the same detail only', () => {
    scenario.status = 'Approved'
    scenario.lines = [serverLine()]
    scenario.acceptances = [serverAcceptance()]
    renderDetail()

    const row = screen.getByTestId(`purchase-order-acceptance-${ACCEPTANCE}`)
    expect(row.textContent).toContain(ACCEPTANCE)
    expect(row.textContent).toContain('7')
    expect(row.textContent).toContain('4.2500')
    expect(row.textContent).toContain('2026-10-05T18:30:00Z')
    expect(screen.getByText(T.recordedAtUtc)).toBeTruthy()
    inEveryTab(() => expect(screen.queryByRole('region', { name: 'Mal kabul paneli' })).toBeNull())
  })

  it('publishes history only after a fresh server detail replaces the empty detail', () => {
    scenario.status = 'Approved'
    const view = renderDetail()
    expect(screen.getByText(T.acceptanceHistoryEmpty)).toBeTruthy()

    scenario.lines = [serverLine()]
    scenario.acceptances = [serverAcceptance()]
    view.rerender(<DetailRoutes />)

    expect(screen.getByTestId(`purchase-order-acceptance-${ACCEPTANCE}`)).toBeTruthy()
    expect(screen.queryByText(T.acceptanceHistoryEmpty)).toBeNull()
  })

  it('discards history when a fresh shell context no longer matches the server company and record', () => {
    scenario.status = 'Approved'
    scenario.lines = [serverLine()]
    scenario.acceptances = [serverAcceptance()]
    const view = renderDetail()
    expect(screen.getByTestId(`purchase-order-acceptance-${ACCEPTANCE}`)).toBeTruthy()

    scenario.activeCompanyId = OTHER_COMPANY
    scenario.detailOrderId = OTHER_ORDER
    scenario.routeEntryGeneration += 1
    view.rerender(<DetailRoutes />)

    expect(screen.queryByTestId(`purchase-order-acceptance-${ACCEPTANCE}`)).toBeNull()
    inEveryTab(() => expect(screen.queryByRole('region', { name: T.acceptanceHistoryHeading })).toBeNull())
  })
})

describe('PurchaseOrderDetailPage approval outcome', () => {
  it('keeps the replay notice after the refetched order becomes Approved and removes command controls', async () => {
    const user = userEvent.setup()
    renderDetail()

    openTab(TAB.islemler)
    await user.click(screen.getByRole('button', { name: 'Onayla' }))

    expect(await screen.findByText('Önceki onay yanıtı yeniden gösterildi.')).toBeTruthy()
    expect(screen.getByText('Onaylandı')).toBeTruthy()
    inEveryTab(() => expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull())
    inEveryTab(() => expect(screen.queryByRole('button', { name: 'Aynı onayı yeniden gönder' })).toBeNull())
  })

  it('names the separation-of-duties refusal in user words and keeps the order a draft (A2a-5a)', async () => {
    const { approvePurchaseOrder } = await import('./approvalApi')
    vi.mocked(approvePurchaseOrder).mockResolvedValueOnce({ type: 'failed', status: 409, code: 'purchasing_order_same_actor', replayed: false })
    const user = userEvent.setup()
    renderDetail()

    openTab(TAB.islemler)
    await user.click(screen.getByRole('button', { name: 'Onayla' }))

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Onay kaydedilmedi: Siparişi hazırlayan kişi aynı siparişi onaylayamaz; onayı başka bir yetkili vermelidir. (purchasing_order_same_actor). Kayıt yeniden okundu.')
    expect(screen.queryByText('Onaylandı')).toBeNull()
  })

  it('shows no approval outcome or command controls for an already Approved idle order', () => {
    scenario.status = 'Approved'
    renderDetail()

    inEveryTab(() => expect(screen.queryByRole('status')).toBeNull())
    inEveryTab(() => expect(screen.queryByRole('alert')).toBeNull())
    inEveryTab(() => expect(screen.queryByRole('button', { name: 'Onayla' })).toBeNull())
    inEveryTab(() => expect(screen.queryByRole('button', { name: 'Aynı onayı yeniden gönder' })).toBeNull())
  })

  it('links the source request through the canonical route when request detail is authorized', () => {
    scenario.sourceRequestId = '66666666-6666-4666-8666-666666666666'
    renderDetail()

    expect(screen.getByRole('link', { name: scenario.sourceRequestId }).getAttribute('href'))
      .toBe(`/satinalma/talepler/${scenario.sourceRequestId}`)
  })

  it('keeps the source request as non-navigable text when request detail is not authorized', () => {
    const sourceRequestId = '66666666-6666-4666-8666-666666666666'
    scenario.sourceRequestId = sourceRequestId
    scenario.canReadSourceRequest = false
    renderDetail()

    inEveryTab(() => expect(screen.queryByRole('link', { name: sourceRequestId })).toBeNull())
    expect(screen.getByText(sourceRequestId)).toBeTruthy()
  })
})

describe('PurchaseOrderDetailPage source-return hint', () => {
  it('carries only the current namespace and exact server request/order identities', async () => {
    scenario.sourceRequestId = '66666666-6666-4666-8666-666666666666'
    const user = userEvent.setup()
    renderDetail()
    await user.click(screen.getByRole('link', { name: scenario.sourceRequestId }))
    expect(JSON.parse(screen.getByLabelText('Navigation state').textContent ?? 'null')).toEqual({
      ns: 'fixture', requestId: scenario.sourceRequestId, orderId: ORDER,
    })
  })

  it('does not manufacture a request link for an unlinked order', () => {
    renderDetail()
    expect(screen.getByText(T.sourceNotLinked)).toBeTruthy()
    inEveryTab(() => expect(screen.queryByRole('link')).toBeNull())
  })
})

describe('PurchaseOrderDetailPage line approvals mount (AG-031)', () => {
  const mounted = () => scenario.lineApprovalMounts.at(-1) as {
    readonly canClassify: boolean; readonly canDecide: Record<string, boolean>; readonly canOpenServiceOrder: boolean
    readonly onGoToApproval: (() => void) | null
  } & Record<string, unknown>

  it('gives the panel the shown order and only the capabilities the shell published', () => {
    scenario.canApprove = false
    scenario.capabilities = ['purchasing.orders.create', 'purchasing.order-line-general-manager.work-decision']
    renderDetail()
    expect(mounted()).toMatchObject({
      companyId: COMPANY, actorId: ACTOR, canClassify: true, canOpenServiceOrder: false, onGoToApproval: null,
      canDecide: { stock: false, department: false, generalManager: true, secondManager: false },
    })
    expect((mounted().order as { id: string }).id).toBe(ORDER)
  })

  it('leads to the order approval that the page already has', () => {
    renderDetail()
    expect(mounted().canDecide.stock).toBe(true)
    act(() => mounted().onGoToApproval?.())
    expect(document.activeElement).toBe(screen.getByRole('heading', { name: T.approvalHeading }))
  })

  it('is not mounted for an answer of another company', () => {
    scenario.detailCompanyId = OTHER_COMPANY
    renderDetail()
    expect(scenario.lineApprovalMounts).toEqual([])
  })
})

describe('PurchaseOrderDetailPage goods-receipt capability mount', () => {
  it('shows the panel for the exact capability published by the backend', () => {
    scenario.capabilities = ['purchasing.goods-receipts.record']
    renderDetail()

    openTab(TAB.islemler)
    expect(screen.getByRole('region', { name: 'Mal kabul paneli' })).toBeTruthy()
  })

  it('binds a pending receipt to actor, session and company — never to the capability generation (BLG-01)', () => {
    scenario.capabilities = ['purchasing.goods-receipts.record']
    renderDetail()

    openTab(TAB.islemler)
    const attempt = screen.getByRole('region', { name: 'Mal kabul paneli' }).getAttribute('data-attempt-binding') ?? ''
    const fields = JSON.parse(attempt) as string[]
    expect(fields[0]).toBe('goymen.purchasing.receipt.v1')
    expect(fields.slice(1)).toEqual([ACTOR, '1', COMPANY])
    expect(attempt).not.toContain('published-v1')
  })

  it.each([
    { name: 'capability absent', capabilities: [] },
    { name: 'unpublished legacy id', capabilities: ['purchasing.orders.goods-receipt'] },
  ])('hides the panel when $name', ({ capabilities }) => {
    scenario.capabilities = capabilities
    renderDetail()

    inEveryTab(() => expect(screen.queryByRole('region', { name: 'Mal kabul paneli' })).toBeNull())
  })
})

/**
 * PURCHASING-DS-DETAIL-01: the order detail on GOY-DS-001. One real table per record set, for every width: from
 * 768 px a compact table, below it the same rows drawn as labelled cards by the page stylesheet. The cells keep
 * their roles and their order, so nothing is duplicated and nothing has to be found twice.
 */
describe('PurchaseOrderDetailPage on the design system (PURCHASING-DS-DETAIL-01)', () => {
  const nodeProcess = (globalThis as unknown as {
    readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
  }).process
  const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
  const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
  // Vitest runs from the web package (`npm test` in src/frontend/goymen-erp-web).
  const css = fs
    .readFileSync(path.resolve(nodeProcess.cwd(), 'src/purchasing/PurchaseOrderDetailPage.module.css'), 'utf8')
    .replace(/\/\*[\s\S]*?\*\//g, '')
  const phone = css.slice(css.indexOf('@media (max-width: 767px)'))
  const rule = (source: string, selector: string) => {
    // The last rule for a selector: a grouped rule may name it earlier, its own rule comes after.
    const start = source.lastIndexOf(`\n${selector} {`)
    return start < 0 ? '' : source.slice(start, source.indexOf('}', start))
  }
  // A1-3 (No.161 §2): the cancelled share sits between the accepted share and the remaining future supply.
  const LINE_LABELS = ['No', T.productId, T.unitId, T.ordered, T.technical, T.committed, T.accepted, T.cancelledShare, T.remaining, CERTIFICATE_REQUEST_LABEL]
  const ACCEPTANCE_LABELS = [T.acceptanceId, T.lineNo, T.quantity, T.recordedAtUtc]

  it('is one labelled region under its own heading, not a second main landmark', () => {
    renderDetail()
    const heading = screen.getByRole('heading', { level: 1, name: T.heading })
    const region = screen.getByRole('region', { name: T.heading })
    expect(region.getAttribute('aria-labelledby')).toBe(heading.id)
    expect(region.contains(screen.getByTestId('purchase-order-summary'))).toBe(true)
    expect(document.querySelector('main')).toBeNull()
  })

  it('shows the business date in Turkish order and keeps the wire date on the time element', () => {
    renderDetail()
    const time = screen.getByTestId('purchase-order-status-facts').querySelector('time') as HTMLTimeElement
    expect(time.textContent).toBe('23.09.2026')
    expect(time.getAttribute('datetime')).toBe('2026-09-23')
    expect(time.closest('div')?.querySelector('dt')?.textContent).toBe(T.businessDate)
  })

  it.each([['Type31', '3.1'], ['NotSpecified', 'Belirtilmedi'], [undefined, '—']] as const)(
    'ALS-D169: shows the asked certificate %s as %s; a body without it is unknown, not "Belirtilmedi"', (code, shown) => {
      scenario.lines = [{ ...serverLine(), ...(code === undefined ? {} : { certificateRequest: code }) }]
      renderDetail()
      const cell = screen.getByTestId('purchase-order-line-7').querySelector(`[data-label="${CERTIFICATE_REQUEST_LABEL}"]`)
      expect(cell?.textContent).toBe(shown)
    })
  it('ALS-D169: says that the certificate came from the request', () => {
    scenario.lines = [{ ...serverLine(), certificateRequest: 'Type31', certificateFromRequest: true }]
    renderDetail()
    expect(screen.getByTestId('purchase-order-line-7').querySelector(`[data-label="${CERTIFICATE_REQUEST_LABEL}"]`)?.textContent).toBe('3.1 (talepten geldi)')
  })

  it('draws the lines as one named table whose every cell carries its column and its role', () => {
    scenario.lines = [serverLine()]
    renderDetail()
    openTab(TAB.satirlar)
    const table = screen.getByRole('table', { name: T.linesCaption })
    expect(screen.getByTestId('purchase-order-lines').querySelectorAll('table')).toHaveLength(1)
    const headers = within(table).getAllByRole('columnheader')
    expect(headers.map((header) => header.textContent)).toEqual(LINE_LABELS)
    expect(headers.every((header) => header.getAttribute('scope') === 'col')).toBe(true)
    const row = screen.getByTestId('purchase-order-line-7')
    expect(row.getAttribute('role')).toBe('row')
    const cells = within(row).getAllByRole('cell')
    // The label a card shows is the column's own name, in the column's own position.
    expect(cells.map((cell) => cell.getAttribute('data-label'))).toEqual(LINE_LABELS)
    expect(cells.map((cell) => cell.textContent)).toEqual([
      '7', 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', '10', '0', '10', '4.2500', '0', '5.7500', '—',
    ])
    expect(cells.every((cell) => cell.tagName === 'TD' && cell.getAttribute('role') === 'cell')).toBe(true)
  })

  it('draws the acceptance history the same way, with the recorded instant exactly as the server sent it', () => {
    scenario.lines = [serverLine()]
    scenario.acceptances = [serverAcceptance()]
    renderDetail()
    openTab(TAB.kabul)
    const table = screen.getByRole('table', { name: T.acceptanceHistoryHeading })
    expect(within(table).getAllByRole('columnheader').map((header) => header.textContent)).toEqual(ACCEPTANCE_LABELS)
    const cells = within(screen.getByTestId(`purchase-order-acceptance-${ACCEPTANCE}`)).getAllByRole('cell')
    expect(cells.map((cell) => cell.getAttribute('data-label'))).toEqual(ACCEPTANCE_LABELS)
    expect(cells.map((cell) => cell.textContent)).toEqual([ACCEPTANCE, '7', '4.2500', '2026-10-05T18:30:00Z'])
    expect(cells[3].querySelector('time')?.getAttribute('datetime')).toBe('2026-10-05T18:30:00Z')
  })

  it('shows the status as text beside the heading, with a tone that is never the only signal', () => {
    scenario.status = 'Approved'
    const approved = renderDetail()
    const tone = document.querySelector('header [data-tone]') as HTMLElement
    expect([tone.textContent, tone.getAttribute('data-tone')]).toEqual([T.approved, 'success'])
    approved.unmount()
    scenario.status = 'Draft'
    renderDetail()
    const draft = document.querySelector('header [data-tone]') as HTMLElement
    expect([draft.textContent, draft.getAttribute('data-tone')]).toEqual([T.draft, 'warning'])
  })

  it('keeps the related operations in reading order: summary, lines, history, documents, approval, goods receipt', () => {
    scenario.lines = [serverLine()]
    scenario.capabilities = ['purchasing.goods-receipts.record']
    renderDetail()
    const order = [
      screen.getByTestId('purchase-order-summary'),
      screen.getByTestId('purchase-order-lines'),
      screen.getByTestId('purchase-order-acceptance-history'),
      inTab(TAB.belgeler, () => screen.getByRole('region', { name: 'Sipariş belge kasası' })),
      inTab(TAB.islemler, () => screen.getByRole('button', { name: 'Onayla' })),
      screen.getByTestId('purchase-order-receipt-action'),
    ]
    for (let index = 1; index < order.length; index += 1) {
      expect(order[index - 1].compareDocumentPosition(order[index]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    }
    expect(within(screen.getByTestId('purchase-order-receipt-action')).getByRole('region', { name: 'Mal kabul paneli' })).toBeTruthy()
  })

  it('below 768 px draws the same rows as labelled cards without a second copy (page stylesheet)', () => {
    expect(css).toContain('@media (max-width: 767px)')
    // Each cell shows its column's name before its value.
    expect(rule(phone, '  .table td::before')).toMatch(/content:\s*attr\(data-label\)/)
    expect(rule(phone, '  .table tr')).toMatch(/border:\s*1px solid/)
    // The header row is kept for assistive technology, not drawn, and cannot widen the page.
    expect(rule(phone, '  .table thead')).toMatch(/position:\s*absolute/)
    expect(rule(phone, '  .table thead')).toMatch(/overflow:\s*hidden/)
    expect(rule(phone, '  .table thead')).not.toMatch(/display:\s*none/)
    // The table gives up its desktop minimum width and its sideways scroll.
    expect(rule(phone, '  .table')).toMatch(/min-width:\s*0/)
    expect(rule(phone, '  .tableWrap')).toMatch(/overflow-x:\s*visible/)
    // Values wrap; numbers are no longer pushed to the right edge on one line.
    expect(rule(phone, '  .table td')).toMatch(/overflow-wrap:\s*anywhere/)
    expect(rule(phone, '  .number')).toMatch(/white-space:\s*normal/)
  })

  it('keeps long ids and names wrapping and the page on design-system tokens (page stylesheet)', () => {
    expect(rule(css, '.identifier')).toMatch(/overflow-wrap:\s*anywhere/)
    expect(rule(css, '.facts dd')).toMatch(/overflow-wrap:\s*anywhere/)
    expect(rule(css, '.title')).toMatch(/overflow-wrap:\s*anywhere/)
    expect(css).not.toMatch(/text-overflow|line-clamp/)
    expect(css).not.toMatch(/#[0-9a-fA-F]{3,8}\b|rgb\(|hsl\(/)
    // From 768 px the table scrolls inside its own area instead of widening the page.
    expect(rule(css, '.tableWrap')).toMatch(/overflow-x:\s*auto/)
  })
})

describe('PurchaseOrderDetailPage PDF download (WP13)', () => {
  it('offers "PDF indir" only under purchasing.orders.detail, bound to the exact order and company', () => {
    const first = renderDetail()
    expect(screen.queryByTestId('purchase-order-pdf')).toBeNull()
    expect(scenario.pdfMounts).toHaveLength(0)
    first.unmount()

    scenario.capabilities = ['purchasing.orders.detail']
    renderDetail()
    expect(screen.getByTestId('purchase-order-pdf')).toBeTruthy()
    expect(scenario.pdfMounts.at(-1)).toEqual({ orderId: ORDER, companyId: COMPANY, documentNumber: null })
  })

  it('offers no PDF for an answer about another order or company', () => {
    scenario.capabilities = ['purchasing.orders.detail']
    scenario.detailOrderId = OTHER_ORDER
    const first = renderDetail()
    expect(screen.queryByTestId('purchase-order-pdf')).toBeNull()
    first.unmount()

    scenario.detailOrderId = ORDER
    scenario.detailCompanyId = OTHER_COMPANY
    renderDetail()
    expect(screen.queryByTestId('purchase-order-pdf')).toBeNull()
    expect(scenario.pdfMounts).toHaveLength(0)
  })
})

describe('PurchaseOrderDetailPage remainder cancellation (A1-3, plan API-10/UI-05; No.161 §2)', () => {
  it('mounts the cancellation control only behind the purchasing.orders.cancel child capability, with the order and the fence', () => {
    scenario.status = 'Approved'
    const first = renderDetail()
    inEveryTab(() => expect(screen.queryByRole('region', { name: 'Kalan iptali paneli' })).toBeNull())
    expect(scenario.cancelPanelMounts).toHaveLength(0)
    first.unmount()

    scenario.capabilities = ['purchasing.orders.cancel']
    renderDetail()
    openTab(TAB.islemler)
    expect(screen.getByRole('region', { name: 'Kalan iptali paneli' })).toBeTruthy()
    const props = scenario.cancelPanelMounts.at(-1)!
    expect([props.actorId, props.companyId, props.sessionEpoch, props.fenceKey]).toEqual([ACTOR, COMPANY, 1, 'fixture::1'])
    expect((props.order as { readonly version: string }).version).toBe('3')
  })

  it('shows a cancelled order as cancelled, with each line\u2019s cancelled share and the recorded cancellation', () => {
    scenario.status = 'Cancelled'
    scenario.lines = [{
      lineId: LINE, lineNo: 7, kind: 'General', parentLineId: null, sourceRequestLineId: null,
      productId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', productVersion: '3', unitId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc',
      ordered: '10', technical: '0', committed: '10', accepted: '4', remaining: '0', cancelled: '6',
    }]
    scenario.cancellation = { cancelledBy: 'SENTETIK-manager', cancelledAtUtc: '2026-11-03T09:00:00Z', reason: 'SENTETIK kalan gelmeyecek' }
    renderDetail()
    expect(screen.getByText(T.cancelledStatus)).toBeTruthy()
    openTab(TAB.satirlar)
    const cells = within(screen.getByTestId('purchase-order-line-7')).getAllByRole('cell')
    expect(cells.slice(-4).map((cell) => cell.textContent)).toEqual(['4', '6', '0', '—'])
    const facts = screen.getByTestId('purchase-order-cancellation-facts')
    expect(facts.textContent).toContain('SENTETIK-manager')
    expect(facts.textContent).toContain('SENTETIK kalan gelmeyecek')
    expect(facts.querySelector('time')?.getAttribute('datetime')).toBe('2026-11-03T09:00:00Z')
    // A cancelled order offers no approval.
    inEveryTab(() => expect(screen.queryByRole('button', { name: T.approve })).toBeNull())
  })

  it('A2a-1: draws the server’s price, discount, net and line amount in the order currency when the prices are visible', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [
      { ...serverLine(), cancelled: '0', price: { unitPrice: '41.25', priceUnitId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', discountPercent: '2.5', discountAmount: null, netUnitPrice: '40.21875', lineAmount: '402.19' } },
      { ...serverLine(), lineId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd', lineNo: 8, cancelled: '0', price: null },
    ]
    scenario.pricing = { priceDisclosure: 'Visible', currency: { currencyId: 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee', currencyCode: 'TRY', scale: 2 }, pricePending: true }
    renderDetail()
    openTab(TAB.satirlar)
    const header = within(screen.getByRole('table', { name: T.linesCaption })).getAllByRole('columnheader').map((cell) => cell.textContent)
    expect(header.slice(-4)).toEqual([T.unitPrice, T.discount, T.netUnitPrice, T.lineAmount])
    expect(within(screen.getByRole('table', { name: T.linesCaption })).getAllByRole('columnheader').every((cell) => cell.getAttribute('scope') === 'col')).toBe(true)
    const priced = within(screen.getByTestId('purchase-order-line-7')).getAllByRole('cell').slice(-4).map((cell) => cell.textContent)
    expect(priced).toEqual(['41.25 TRY', '%2.5', '40.21875 TRY', '402.19 TRY'])
    const pending = within(screen.getByTestId('purchase-order-line-8')).getAllByRole('cell').slice(-4).map((cell) => cell.textContent)
    expect(pending).toEqual([T.pricePendingCell, T.pricePendingCell, T.pricePendingCell, T.pricePendingCell])
    expect(screen.getByTestId('purchase-order-price-pending').textContent).toBe(T.pricePending)
    expect(screen.getByTestId('purchase-order-status-facts').textContent).toContain('TRY')
  })

  it('AK-5: draws the server’s theoretical and real kg price per kg in the order currency, with the reasons in words', () => {
    // Golden K10: 9 000,00 TL over 500,000 kg theoretical → 18,00 TL/kg; the real price is not wired yet.
    const kgPrice = { theoreticalKgPrice: '18.00', theoreticalUnavailable: null, realKgPrice: null, realUnavailable: 'RealizationNotAvailable' } as const
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [
      { ...serverLine(), cancelled: '0', price: { unitPrice: '45', priceUnitId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', discountPercent: null, discountAmount: null, netUnitPrice: '45', lineAmount: '9000.00' }, kgPrice },
      { ...serverLine(), lineId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd', lineNo: 8, cancelled: '0', price: null,
        kgPrice: { theoreticalKgPrice: null, theoreticalUnavailable: 'AmountUnavailable', realKgPrice: null, realUnavailable: 'RealizationNotAvailable' } as const },
    ]
    scenario.pricing = {
      priceDisclosure: 'Visible', currency: { currencyId: 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee', currencyCode: 'TRY', scale: 2 }, pricePending: true,
      kgPrice: { theoreticalKgPrice: null, theoreticalUnavailable: 'AmountUnavailable', realKgPrice: null, realUnavailable: 'RealizationNotAvailable' },
    }
    renderDetail()
    openTab(TAB.satirlar)
    const header = within(screen.getByRole('table', { name: T.linesCaption })).getAllByRole('columnheader').map((cell) => cell.textContent)
    expect(header.slice(-2)).toEqual([T.theoreticalKgPrice, T.realKgPrice])
    expect(within(screen.getByTestId('purchase-order-line-7')).getAllByRole('cell').slice(-2).map((cell) => cell.textContent))
      .toEqual(['18.00 TRY/kg', T.kgPriceUnavailable.RealizationNotAvailable])
    expect(within(screen.getByTestId('purchase-order-line-8')).getAllByRole('cell').slice(-2).map((cell) => cell.textContent))
      .toEqual([T.kgPriceUnavailable.AmountUnavailable, T.kgPriceUnavailable.RealizationNotAvailable])
    expect(screen.getByTestId('purchase-order-kg-price').textContent).toContain(T.kgPriceUnavailable.AmountUnavailable)
  })

  it('AK-5: without the indicator (switch off) no kg price column or fact is drawn', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [{ ...serverLine(), cancelled: '0', price: null }]
    scenario.pricing = { priceDisclosure: 'Visible', currency: { currencyId: 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee', currencyCode: 'TRY', scale: 2 }, pricePending: true }
    renderDetail()
    inEveryTab(() => expect(screen.queryByRole('columnheader', { name: T.theoreticalKgPrice })).toBeNull())
    expect(screen.queryByTestId('purchase-order-kg-price')).toBeNull()
  })

  it('A2a-1 (PRS-02): with the prices withheld no price column or amount is drawn, only the notice', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [{ ...serverLine(), cancelled: '0', price: null }]
    scenario.pricing = { priceDisclosure: 'Withheld', currency: { currencyId: 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee', currencyCode: 'TRY', scale: 2 }, pricePending: null }
    renderDetail()
    expect(screen.getByTestId('purchase-order-prices-withheld').textContent).toBe(T.pricesWithheld)
    inEveryTab(() => expect(screen.queryByRole('columnheader', { name: T.unitPrice })).toBeNull())
    expect(screen.queryByTestId('purchase-order-price-pending')).toBeNull()
    expect(screen.queryByText(T.pricePendingCell)).toBeNull()
  })

  it('A2a-1: a body from before A2a-1 shows neither a price column nor a currency fact', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [{ ...serverLine(), cancelled: '0' }]
    scenario.pricing = undefined
    renderDetail()
    inEveryTab(() => expect(screen.queryByRole('columnheader', { name: T.unitPrice })).toBeNull())
    expect(screen.getByTestId('purchase-order-status-facts').textContent).not.toContain(T.currency)
  })

  it('shows no cancellation facts for an order that is not cancelled', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    renderDetail()
    expect(screen.queryByTestId('purchase-order-cancellation-facts')).toBeNull()
    expect(screen.getByText(T.approved)).toBeTruthy()
  })
})

describe('PurchaseOrderDetailPage realization table (AK-3b; SAT-D436 TK6, TK8)', () => {
  const currency = { currencyId: 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee', currencyCode: 'TRY', scale: 2 }
  const price = { unitPrice: '250', priceUnitId: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', discountPercent: null, discountAmount: null, netUnitPrice: '250', lineAmount: '10000.00' }
  // Golden K02 (SENTETIK): 40 pieces, 10 000,00 invoiced; 500,16 kg weighed vs 493,8 kg theoretical.
  const k02 = { invoicedQuantity: '40', invoicedAmount: '10000.00', weighedKg: '500.16', theoreticalKg: '493.8', differenceKg: '6.36',
    deviationPercent: '1.29', realKgPrice: '19.99', realUnavailable: null } as const
  const k02KgPrice = { theoreticalKgPrice: '20.25', theoreticalUnavailable: null, realKgPrice: '19.99', realUnavailable: null } as const
  const notInvoiced = { invoicedQuantity: '0', invoicedAmount: '0.00', weighedKg: null, theoreticalKg: null, differenceKg: null,
    deviationPercent: null, realKgPrice: null, realUnavailable: 'NotInvoiced' } as const
  const cells = (testId: string) => within(screen.getByTestId(testId)).getAllByRole('cell').map((cell) => cell.textContent)

  it('draws the K02 line and document rows with the server’s figures, the order currency and the finalised-invoice hint', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [{ ...serverLine(), cancelled: '0', price, kgPrice: k02KgPrice, realization: k02 }]
    scenario.pricing = { priceDisclosure: 'Visible', currency, pricePending: false, kgPrice: k02KgPrice, realization: { ...k02, invoicedQuantity: null } }
    renderDetail()
    const block = screen.getByTestId('purchase-order-realization')
    expect(block.textContent).toContain(T.realizationHint)
    expect(T.realizationHint).toBe('Yalnız kesinleşmiş faturalar sayılır.')
    openTab(TAB.satirlar)
    const table = within(block).getByRole('table', { name: T.realizationCaption })
    expect(within(table).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([T.realizationRow, T.invoicedQuantity,
      T.invoicedAmount, T.weighedKg, T.theoreticalKg, T.realizationDifferenceKg, T.deviationPercent, T.realKgPrice, T.theoreticalKgPrice])
    expect(cells('purchase-order-realization-line-7'))
      .toEqual(['7', '40', '10000.00 TRY', '500.16 kg', '493.8 kg', '+6.36 kg', '+%1.29', '19.99 TRY/kg', '20.25 TRY/kg'])
    expect(cells('purchase-order-realization-document'))
      .toEqual([T.realizationDocumentRow, T.realizationPerLine, '10000.00 TRY', '500.16 kg', '493.8 kg', '+6.36 kg', '+%1.29', '19.99 TRY/kg', '20.25 TRY/kg'])
  })

  it('names "Henüz faturalanmadı" for every figure nothing-invoiced leaves empty, keeping the true zeros', () => {
    const kgPrice = { ...k02KgPrice, realKgPrice: null, realUnavailable: 'NotInvoiced' } as const
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [{ ...serverLine(), cancelled: '0', price, kgPrice, realization: notInvoiced }]
    scenario.pricing = { priceDisclosure: 'Visible', currency, pricePending: false, kgPrice, realization: { ...notInvoiced, invoicedQuantity: null } }
    renderDetail()
    const none = T.kgPriceUnavailable.NotInvoiced
    expect(none).toBe('Henüz faturalanmadı')
    openTab(TAB.satirlar)
    expect(cells('purchase-order-realization-line-7')).toEqual(['7', '0', '0.00 TRY', none, none, none, none, none, '20.25 TRY/kg'])
    expect(cells('purchase-order-realization-document').slice(1)).toEqual([T.realizationPerLine, '0.00 TRY', none, none, none, none, none, '20.25 TRY/kg'])
    // The lines table shows the same reason for the real kg price.
    expect(within(screen.getByTestId('purchase-order-line-7')).getAllByRole('cell').slice(-1)[0].textContent).toBe(none)
  })

  it('shows each missing figure’s own reason and a negative difference as sent', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [
      { ...serverLine(), cancelled: '0', price, kgPrice: { ...k02KgPrice, realKgPrice: null, realUnavailable: 'WeighedKgUnavailable' },
        realization: { ...k02, weighedKg: null, differenceKg: null, deviationPercent: null, realKgPrice: null, realUnavailable: 'WeighedKgUnavailable' } },
      { ...serverLine(), lineId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd', lineNo: 8, cancelled: '0', price,
        kgPrice: { theoreticalKgPrice: null, theoreticalUnavailable: 'TheoreticalKgUnavailable', realKgPrice: '21.32', realUnavailable: null },
        realization: { ...k02, invoicedAmount: null, weighedKg: '469.11', theoreticalKg: null, differenceKg: '-24.69', deviationPercent: '-5.00', realKgPrice: '21.32' } },
    ]
    scenario.pricing = { priceDisclosure: 'Visible', currency, pricePending: false,
      realization: { ...k02, invoicedQuantity: null, realKgPrice: null, realUnavailable: 'NotAllLinesHaveKg' } }
    renderDetail()
    openTab(TAB.satirlar)
    expect(cells('purchase-order-realization-line-7')).toEqual(['7', '40', '10000.00 TRY', T.kgPriceUnavailable.WeighedKgUnavailable, '493.8 kg',
      T.noDiscount, T.noDiscount, T.kgPriceUnavailable.WeighedKgUnavailable, '20.25 TRY/kg'])
    expect(cells('purchase-order-realization-line-8')).toEqual(['8', '40', T.kgPriceUnavailable.AmountUnavailable, '469.11 kg',
      T.kgPriceUnavailable.TheoreticalKgUnavailable, '-24.69 kg', '-%5.00', '21.32 TRY/kg', T.kgPriceUnavailable.TheoreticalKgUnavailable])
    // The document row has no kg price indicator in this answer: a dash, never a figure.
    expect(cells('purchase-order-realization-document').slice(-2)).toEqual([T.kgPriceUnavailable.NotAllLinesHaveKg, T.noDiscount])
    expect([T.kgPriceUnavailable.WeighedKgUnavailable, T.kgPriceUnavailable.NotAllLinesHaveKg, T.kgPriceUnavailable.RealizationNotAvailable,
      T.kgPriceUnavailable.AmountUnavailable, T.kgPriceUnavailable.ZeroKg, T.kgPriceUnavailable.TheoreticalKgUnavailable])
      .toEqual(['Tartı kaydı yok', 'Belge düzeyi gösterilemiyor', 'Gerçekleşme okunamadı', 'Tutar bilinmiyor', 'Kg sıfır', 'Teorik kg yok'])
  })

  it('renders nothing for an absent realization — no heading, no hint, no empty table', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [{ ...serverLine(), cancelled: '0', price, kgPrice: k02KgPrice }]
    scenario.pricing = { priceDisclosure: 'Visible', currency, pricePending: false, kgPrice: k02KgPrice }
    renderDetail()
    expect(screen.queryByTestId('purchase-order-realization')).toBeNull()
    inEveryTab(() => expect(screen.queryByRole('table', { name: T.realizationCaption })).toBeNull())
    expect(screen.queryByText(T.realizationHint)).toBeNull()
  })

  it('draws only the rows the server sent: a technical slice has none', () => {
    scenario.status = 'Approved'
    scenario.cancellation = null
    scenario.lines = [
      { ...serverLine(), cancelled: '0', price, realization: k02 },
      { ...serverLine(), lineId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd', lineNo: 8, kind: 'Technical', parentLineId: LINE, cancelled: '0', price: null },
    ]
    scenario.pricing = { priceDisclosure: 'Visible', currency, pricePending: false }
    renderDetail()
    expect(screen.getByTestId('purchase-order-realization-line-7')).toBeTruthy()
    expect(screen.queryByTestId('purchase-order-realization-line-8')).toBeNull()
    expect(screen.queryByTestId('purchase-order-realization-document')).toBeNull()
  })
})


describe('PurchaseOrderDetailPage mixed price native owner mount', () => {
  it.each([true, false])('passes only the actual current order, context and existing revise control: %s', allowed => {
    scenario.status = 'Approved'; scenario.routeEntryGeneration = 7
    scenario.capabilities = allowed ? ['purchasing.orders.supplier-revise'] : []
    renderDetail()
    expect(scenario.pricePanelMounts).toEqual([expect.objectContaining({
      fenceKey: 'fixture::7', companyId: COMPANY, actorId: ACTOR, sessionEpoch: 1,
      order: expect.objectContaining({ id: ORDER, companyId: COMPANY, version: '3', status: 'Approved' }),
      canEdit: allowed, onSettled: expect.any(Function),
    })])
  })
  it.each(['company', 'order'])('does not mount a price editor from a foreign cached %s detail', fault => {
    scenario.capabilities = ['purchasing.orders.supplier-revise']
    if (fault === 'company') scenario.detailCompanyId = OTHER_COMPANY
    else scenario.detailOrderId = OTHER_ORDER
    renderDetail()
    expect(scenario.pricePanelMounts).toEqual([])
  })
})

describe('PurchaseOrderDetailPage joint closure mount (ALS-D167)', () => {
  it('passes the approved order, its version and its supplier', () => {
    scenario.status = 'Approved'; scenario.routeEntryGeneration = 7
    renderDetail()
    expect(scenario.jointMounts).toEqual([expect.objectContaining({ fenceKey: 'fixture::7', company: COMPANY, orderId: ORDER, orderVersion: '3',
      firms: expect.objectContaining({ supplierPartyId: expect.any(String) }) })])
  })
  it.each(['draft', 'company', 'order'])('is not mounted for %s', (fault) => {
    scenario.status = fault === 'draft' ? 'Draft' : 'Approved'
    if (fault === 'company') scenario.detailCompanyId = OTHER_COMPANY
    if (fault === 'order') scenario.detailOrderId = OTHER_ORDER
    renderDetail()
    expect(scenario.jointMounts).toEqual([])
  })
})

describe('PurchaseOrderDetailPage rejected draft (KLN-D130; Sinan #1189 7698644929)', () => {
  const rejection = { rejectedBy: 'SENTETIK-onayci', rejectedAtUtc: '2026-12-14T09:00:00Z', reason: 'SENTETIK teslim tarihi yanlış' }

  it('shows the last rejection as "Reddedildi" and holds the approval until the preparer changes or resubmits', () => {
    scenario.cancellation = null
    scenario.pricing = { rejection }
    renderDetail()
    const card = screen.getByTestId('purchase-order-rejection')
    expect(within(card).getByText(ORDER_REJECTION_TEXT.status)).toBeTruthy()
    const facts = screen.getByTestId('purchase-order-rejection-facts')
    expect(facts.textContent).toContain('SENTETIK-onayci')
    expect(facts.textContent).toContain('SENTETIK teslim tarihi yanlış')
    expect(facts.querySelector('time')?.getAttribute('datetime')).toBe('2026-12-14T09:00:00Z')
    inEveryTab(() => expect(screen.queryByRole('button', { name: T.approve })).toBeNull())
    // Without purchasing.orders.create the banner stays, the command does not.
    inEveryTab(() => expect(screen.queryByRole('button', { name: ORDER_REJECTION_TEXT.resubmit })).toBeNull())
  })

  it('offers "Yeniden gönder" behind the order create capability', () => {
    scenario.cancellation = null
    scenario.pricing = { rejection }
    scenario.capabilities = ['purchasing.orders.create']
    renderDetail()
    expect(screen.getByRole('button', { name: ORDER_REJECTION_TEXT.resubmit })).toBeTruthy()
  })

  it('draws no rejection banner and keeps the approval for an unmarked draft', () => {
    scenario.cancellation = null
    scenario.capabilities = ['purchasing.orders.create']
    renderDetail()
    expect(screen.queryByTestId('purchase-order-rejection')).toBeNull()
    inEveryTab(() => expect(screen.queryByRole('button', { name: ORDER_REJECTION_TEXT.resubmit })).toBeNull())
    openTab(TAB.islemler)
    expect(screen.getByRole('button', { name: T.approve })).toBeTruthy()
  })
})

describe('PurchaseOrderDetailPage order revision mount (ALS-D9)', () => {
  it.each([['Approved', '3'], ['Cancelled', '4']] as const)('passes the %s order and its version', (status, orderVersion) => {
    scenario.status = status; scenario.routeEntryGeneration = 7
    renderDetail()
    expect(scenario.revisionMounts).toEqual([expect.objectContaining({ fenceKey: 'fixture::7', company: COMPANY, orderId: ORDER, orderVersion, receipts: scenario.acceptances })])
    expect(scenario.shareMounts).toEqual([expect.objectContaining({ fenceKey: 'fixture::7', company: COMPANY, orderId: ORDER, orderVersion })])
  })
  it.each(['draft', 'company', 'order'])('is not mounted for %s', (fault) => {
    scenario.status = fault === 'draft' ? 'Draft' : 'Approved'
    if (fault === 'company') scenario.detailCompanyId = OTHER_COMPANY
    if (fault === 'order') scenario.detailOrderId = OTHER_ORDER
    renderDetail()
    expect(scenario.revisionMounts).toEqual([])
    expect(scenario.shareMounts).toEqual([])
  })
})

describe('PurchaseOrderDetailPage tabs (AG-045)', () => {
  function SearchProbe() {
    return <span data-testid="search-probe">{useLocation().search}</span>
  }
  function renderAt(search: string) {
    return render(<MemoryRouter initialEntries={[`/satinalma/siparisler/${ORDER}${search}`]}>
      <Routes>
        <Route path="/satinalma/siparisler/:orderId" element={<><PurchaseOrderDetailPage /><SearchProbe /></>} />
      </Routes>
    </MemoryRouter>)
  }
  const selected = () => screen.getAllByRole('tab').filter((tab) => tab.getAttribute('aria-selected') === 'true').map((tab) => tab.textContent)

  it('opens the tab named in the address and keeps the chosen tab there; the first tab leaves the address plain', () => {
    renderAt('?sekme=kabul')
    expect(selected()).toEqual([TAB.kabul])
    expect(screen.getByRole('region', { name: T.acceptanceHistoryHeading })).toBeTruthy()
    openTab(TAB.islemler)
    expect(screen.getByTestId('search-probe').textContent).toBe('?sekme=islemler')
    expect(screen.getByRole('button', { name: T.approve })).toBeTruthy()
    openTab(TAB.ozet)
    expect(screen.getByTestId('search-probe').textContent).toBe('')
  })

  it('opens the first tab for an unknown tab name instead of guessing one', () => {
    renderAt('?sekme=Kabul')
    expect(selected()).toEqual([TAB.ozet])
    expect(screen.getByTestId('purchase-order-summary')).toBeTruthy()
  })

  it('links a waiting draft to its own Onaylarım decision behind the decision capability', () => {
    scenario.capabilities = ['purchasing.order.work-decision']
    renderDetail()
    const link = within(screen.getByTestId('purchase-order-decision-link')).getByRole('link', { name: T.decisionLink })
    expect(link.getAttribute('href')).toBe(`/onaylarim/purchasing.order.v1/${ORDER}`)
    expect(screen.getByTestId('purchase-order-tabpanel-ozet').contains(link)).toBe(true)
  })

  it.each([
    { name: 'without the decision capability', capabilities: [] as string[], status: 'Draft', pricing: undefined },
    { name: 'for an approved order', capabilities: ['purchasing.order.work-decision'], status: 'Approved', pricing: undefined },
    { name: 'for a rejected draft waiting for its preparer', capabilities: ['purchasing.order.work-decision'], status: 'Draft',
      pricing: { rejection: { rejectedBy: 'SENTETIK-onayci', rejectedAtUtc: '2026-12-14T09:00:00Z', reason: 'SENTETIK' } } },
  ])('offers no Onaylarım link $name', ({ capabilities, status, pricing }) => {
    scenario.capabilities = capabilities
    scenario.status = status as typeof scenario.status
    scenario.cancellation = null
    scenario.pricing = pricing
    renderDetail()
    expect(screen.queryByTestId('purchase-order-decision-link')).toBeNull()
    inEveryTab(() => expect(screen.queryByRole('link', { name: T.decisionLink })).toBeNull())
  })

  it('shows the actions tab and focuses the approval heading when a line asks for the order approval', () => {
    scenario.canApprove = true
    renderDetail()
    const goToApproval = scenario.lineApprovalMounts.at(-1)?.onGoToApproval as (() => void) | null
    expect(goToApproval).not.toBeNull()
    act(() => goToApproval?.())
    expect(selected()).toEqual([TAB.islemler])
    expect(document.activeElement).toBe(screen.getByRole('heading', { name: T.approvalHeading }))
  })
})
