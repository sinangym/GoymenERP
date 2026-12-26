/**
 * L-03 in the real shell: the customer and the lines come only from the price-free approved-order-lines
 * read, the picker shows no money word, the quantity goes out as canonical TEXT, one key per snapshot with the
 * same key on a retry after a lost reply, a replay shown as a replay, the 409 notices, and a closed
 * route without the grant. Component evidence, NOT_ENV.
 */

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { LOGISTICS_CAPABILITY } from './capabilities'
import { resetPendingInstructionAttempts } from './pendingInstructionAttempts'
import { requestExcessText } from './contract'
import { INSTRUCTION_CREATE_TEXT as T, PROBLEM_CODE_TEXT } from './logisticsText'
import {
  ALL_LOGISTICS,
  DRAFT,
  DRAFT_LINE,
  FORBIDDEN_MONEY_WORDS,
  KG,
  PARTY,
  ACCOUNT,
  approvedOrderLine,
  deferred,
  installFetch,
  instructionDetail,
  instructionLine,
  json,
  mutation,
  PRODUCT,
  renderLogisticsApp,
  type RecordedCall,
} from './testHarness'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const salesReads = {
  onApprovedLines: () => json({ items: [approvedOrderLine()], nextCursor: null }),
}

/** The create answer that describes the request the harness recorded (line id and quantity text as sent). */
function answering(call: RecordedCall, isReplay = false): Response {
  const body = JSON.parse(call.body ?? '{}') as { lines: { lineId: string; quantity: string }[]; effectiveOn: string }
  const line = instructionLine({ lineId: body.lines[0].lineId, instructed: body.lines[0].quantity, remainingToLoad: body.lines[0].quantity })
  return json(mutation(instructionDetail({ effectiveOn: body.effectiveOn }, [line]), isReplay), 201, {
    Location: '/api/v1/logistics/loading-instructions/cccccccc-cccc-cccc-cccc-cccccccccccc',
    ...(isReplay ? { 'Idempotency-Replayed': 'true' } : {}),
  })
}

async function pickTheLine() {
  const select = await screen.findByLabelText(T.field.customer)
  await within(select).findByRole('option', { name: /Yükleme müşterisi/ })
  await userEvent.selectOptions(select, `${PARTY}|${ACCOUNT}`)
  const picker = await screen.findByTestId('logistics-line-picker')
  const row = within(picker).getByTestId('logistics-pick-SO-2026-0001-1')
  await userEvent.click(within(row).getByRole('checkbox'))
  return within(row).getByRole('textbox')
}

describe('L-03 Yeni Yükleme Talimatı', () => {
  it('offers the customer BY NAME and the line from the approved order lines, shows no money word, and sends the canonical quantity text', async () => {
    const harness = installFetch({ ...salesReads, onCreate: (_, call) => answering(call) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const select = await screen.findByLabelText(T.field.customer)
    expect(await within(select).findByRole('option', { name: 'SENTETIK browser-suite:l04 Yükleme müşterisi' })).toBeTruthy()
    expect(within(select).queryByRole('option', { name: /SO-2026-0001/ })).toBeNull()
    const quantity = await pickTheLine()
    expect(screen.getByTestId('logistics-lines-heading').textContent).toContain('SENTETIK browser-suite:l04 Yükleme müşterisi')
    for (const word of FORBIDDEN_MONEY_WORDS) expect(document.body.textContent).not.toContain(word)
    expect(screen.getByText('Sentetik bant')).toBeTruthy()
    await userEvent.type(quantity, '4,500')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await screen.findByTestId('logistics-created')
    const create = harness.logisticsCalls().find((call) => call.method === 'POST')
    expect(create).toBeDefined()
    const body = JSON.parse(create!.body ?? '{}')
    expect(body.customerPartyId).toBe(PARTY)
    expect(body.lines[0]).toMatchObject({ sourceOrderId: DRAFT, sourceOrderLineId: DRAFT_LINE, unitId: KG, quantity: '4.5' })
    expect(body.lines[0].productId).toBeUndefined()
    expect(create!.idempotencyKey).toMatch(/^[0-9a-f]{32}$/)
    expect(create!.body).not.toMatch(/price|unitPrice|currency/)
  })

  it('opened from a stock label row, lists only the approved lines of the label product and can lift the narrowing (KLN-D117)', async () => {
    const OTHER_PRODUCT = '99999999-9999-4999-8999-999999999999'
    const OTHER_PARTY = '88888888-8888-4888-8888-888888888888'
    installFetch({
      onApprovedLines: () => json({
        items: [
          approvedOrderLine(),
          approvedOrderLine({
            orderId: '77777777-7777-4777-8777-777777777777', documentNo: 'SO-2026-0002',
            lineId: '66666666-6666-4666-8666-666666666666', customerPartyId: OTHER_PARTY,
            customerName: 'SENTETIK başka ürün müşterisi', productId: OTHER_PRODUCT,
          }),
        ],
        nextCursor: null,
      }),
    })
    renderLogisticsApp(`/lojistik/yukleme-talimatlari/yeni?etiket=ETK-001&urun=${PRODUCT}`)
    const select = await screen.findByLabelText(T.field.customer)
    await within(select).findByRole('option', { name: /Yükleme müşterisi/ })
    expect(within(select).queryByRole('option', { name: /başka ürün müşterisi/ })).toBeNull()
    const context = screen.getByTestId('logistics-label-context')
    expect(context.textContent).toContain(T.labelContext('ETK-001'))

    await userEvent.click(within(context).getByRole('link', { name: T.labelContextClear }))
    await within(await screen.findByLabelText(T.field.customer)).findByRole('option', { name: /başka ürün müşterisi/ })
    expect(screen.queryByTestId('logistics-label-context')).toBeNull()
  })

  it('a label narrowing with no match in the lines read so far does not claim the company has no approved lines (KLN-D117)', async () => {
    const OTHER_PRODUCT = '99999999-9999-4999-8999-999999999999'
    let reads = 0
    installFetch({
      onApprovedLines: () => {
        reads += 1
        return json(reads === 1
          ? { items: [approvedOrderLine({ productId: OTHER_PRODUCT })], nextCursor: 'next-page' }
          : { items: [approvedOrderLine({ productId: OTHER_PRODUCT, lineId: '66666666-6666-4666-8666-666666666666' })], nextCursor: null })
      },
    })
    renderLogisticsApp(`/lojistik/yukleme-talimatlari/yeni?etiket=ETK-001&urun=${PRODUCT}`)
    const notice = await screen.findByTestId('logistics-no-label-lines')
    expect(notice.textContent).toBe(T.noLabelProductLinesLoaded)
    expect(screen.queryByTestId('logistics-no-approved')).toBeNull()

    await userEvent.click(screen.getByTestId('logistics-more-lines'))
    await waitFor(() => expect(screen.getByTestId('logistics-no-label-lines').textContent).toBe(T.noLabelProductLines))
    expect(screen.queryByTestId('logistics-more-lines')).toBeNull()
    expect(screen.queryByTestId('logistics-no-approved')).toBeNull()
  })

  it('a lost reply keeps the key: the retry resends the same snapshot under the same key and a replay is shown as a replay', async () => {
    const first = deferred<Response>()
    const harness = installFetch({
      ...salesReads,
      onCreate: (attempt, call) => (attempt === 1 ? first.promise : answering(call, true)),
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const quantity = await pickTheLine()
    await userEvent.type(quantity, '4.5')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await screen.findByText(T.attempt.submitting)
    first.reject(new TypeError('Failed to fetch'))
    await screen.findByText(T.attempt.unknown)
    await userEvent.click(screen.getByRole('button', { name: T.attempt.retry }))
    await screen.findByTestId('logistics-created-replay')
    const posts = harness.logisticsCalls().filter((call) => call.method === 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[0].idempotencyKey).toBe(posts[1].idempotencyKey)
    expect(posts[0].body).toBe(posts[1].body)
  })

  it.each([
    ['account_state', 409, `${T.attempt.conflict} ${PROBLEM_CODE_TEXT.account_state}`],
    ['order_line_state', 409, `${T.attempt.conflict} ${PROBLEM_CODE_TEXT.order_line_state}`],
    ['unsupported_unit', 422, `${T.attempt.validation} ${PROBLEM_CODE_TEXT.unsupported_unit}`],
  ])('a %s refusal is shown with its reason and nothing is created', async (code, status, message) => {
    installFetch({ ...salesReads, onCreate: () => json({ status, title: 'x', code, correlationId: 'c', errors: [] }, status) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const quantity = await pickTheLine()
    await userEvent.type(quantity, '4.5')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await waitFor(() => expect(screen.getByTestId('logistics-create-notice').textContent).toBe(message))
    expect(screen.queryByTestId('logistics-created')).toBeNull()
  })

  it('a code-less 403 and a 503 are shown honestly: refused, or unknown with the key kept', async () => {
    installFetch({ ...salesReads, onCreate: () => json({ status: 403, title: 'Forbidden' }, 403) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await userEvent.type(await pickTheLine(), '1')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    // A code-less 403 on the command is reported to the shell boundary (the Sales create page's rule, deny-first): the
    // capability is stripped and the create route closes; nothing is shown as created and no second send leaves.
    await waitFor(() => expect(document.querySelector('[data-state="not-found"]')).not.toBeNull())
    expect(screen.queryByTestId('logistics-created')).toBeNull()
    cleanup()
    vi.unstubAllGlobals()
    installFetch({ ...salesReads, onCreate: () => json({ status: 503, title: 'Service Unavailable', code: 'service_unavailable' }, 503) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await userEvent.type(await pickTheLine(), '1')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await screen.findByText(T.attempt.unknown)
    expect(screen.getByRole('button', { name: T.attempt.retry })).toBeTruthy()
  })

  it('no approved draft means no customer to pick and no send; an ambiguous quantity is refused before any send', async () => {
    const harness = installFetch({ onApprovedLines: () => json({ items: [], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await screen.findByTestId('logistics-no-approved')
    expect((screen.getByTestId('logistics-create-button') as HTMLButtonElement).disabled).toBe(true)
    cleanup()
    vi.unstubAllGlobals()
    const second = installFetch({ ...salesReads })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await userEvent.type(await pickTheLine(), '1.000')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    // The refusal is shown twice on purpose: at the field and in the summary the focus moves to.
    expect((await screen.findAllByText(T.validation.quantityAmbiguous)).length).toBeGreaterThan(0)
    expect(second.logisticsCalls().filter((call) => call.method === 'POST')).toHaveLength(0)
    expect(harness.logisticsCalls().filter((call) => call.method === 'POST')).toHaveLength(0)
  })

  it('the route is closed without the create grant, and the approved-lines read is not even attempted', async () => {
    const harness = installFetch({ capabilities: ALL_LOGISTICS.filter((id) => id !== LOGISTICS_CAPABILITY.instructionsCreate) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await waitFor(() => expect(harness.calls.some((call) => call.url.includes('/shell/capabilities'))).toBe(true))
    await waitFor(() => expect(screen.queryByRole('heading', { name: T.heading })).toBeNull())
    expect(harness.calls.filter((call) => call.url.includes('/approved-order-lines'))).toHaveLength(0)
    expect(harness.calls.filter((call) => call.url.includes('/sales/'))).toHaveLength(0)
  })

  it('two customers sharing a name are told apart by their document numbers; distinct names carry none', async () => {
    const other = approvedOrderLine({ orderId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2', documentNo: 'SO-2026-0002', lineId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2', customerPartyId: '11111111-1111-1111-1111-111111111112', companyAccountId: '55555555-5555-5555-5555-555555555552' })
    installFetch({ onApprovedLines: () => json({ items: [approvedOrderLine(), other], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const select = await screen.findByLabelText(T.field.customer)
    expect(await within(select).findByRole('option', { name: 'SENTETIK browser-suite:l04 Yükleme müşterisi (SO-2026-0001)' })).toBeTruthy()
    expect(within(select).getByRole('option', { name: 'SENTETIK browser-suite:l04 Yükleme müşterisi (SO-2026-0002)' })).toBeTruthy()
  })

  it('a customer the Cari owner did not name is offered under its labelled reference, never dropped (#358 P1)', async () => {
    // The server's fallback shape (the Finance #356/#357 reference): non-empty text the decoder accepts, read as a reference.
    installFetch({ onApprovedLines: () => json({ items: [approvedOrderLine({ customerName: 'ref. …11111111' })], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const select = await screen.findByLabelText(T.field.customer)
    expect(await within(select).findByRole('option', { name: 'ref. …11111111' })).toBeTruthy()
    expect(screen.queryByTestId('logistics-no-approved')).toBeNull()
    expect(document.body.textContent).not.toContain(PARTY)
  })

  it('a body carrying a price member is refused as malformed: no customer is offered and nothing can be sent', async () => {
    const harness = installFetch({ onApprovedLines: () => json({ items: [approvedOrderLine({ unitPrice: '12.50' })], nextCursor: null }) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await screen.findByTestId('logistics-sources-failed')
    expect((screen.getByTestId('logistics-create-button') as HTMLButtonElement).disabled).toBe(true)
    expect(document.body.textContent).not.toContain('12.50')
    expect(harness.logisticsCalls().filter((call) => call.method === 'POST')).toHaveLength(0)
  })
})

describe('S29 sevk talebi seçimi (kayıtlı talep–sevk bağı)', () => {
  // An earlier test leaves an unknown-outcome attempt remembered for the same binding; every S29 case starts clean.
  beforeEach(() => resetPendingInstructionAttempts())
  const REQUEST = 'a5290000-0000-4000-8000-00000000000a'
  const withRequests = {
    onApprovedLines: () => json({
      items: [approvedOrderLine({ openShipmentRequests: [
        { requestId: REQUEST, revision: 2, openQuantity: '6', requestedDate: '2026-12-23', deliveryAddress: 'SENTETIK depo' },
      ] })],
      nextCursor: null,
    }),
  }

  it('a line with an open request is not sent until a request or the independent shipment is chosen, then sends the choice', async () => {
    const harness = installFetch({ ...withRequests, onCreate: (_, call) => answering(call) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const quantity = await pickTheLine()
    await userEvent.type(quantity, '4')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    expect((await screen.findAllByText(T.validation.requestChoiceRequired)).length).toBeGreaterThan(0)
    expect(harness.logisticsCalls().some((call) => call.method === 'POST')).toBe(false)

    const choice = screen.getByLabelText(T.picker.shipmentRequest) as HTMLSelectElement
    expect(within(choice).getByRole('option', { name: /açık 6 kg/ })).toBeTruthy()
    await userEvent.selectOptions(choice, REQUEST)
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await screen.findByTestId('logistics-created')
    const body = JSON.parse(harness.logisticsCalls().find((call) => call.method === 'POST')!.body ?? '{}')
    expect(body.lines[0].salesShipmentRequestId).toBe(REQUEST)
    expect(body.lines[0].independentShipment).toBeUndefined()
  })

  it('says in one sentence that a quantity above the request remainder serves the request only up to it (10 open, 12 → 2 independent)', async () => {
    installFetch({ ...withRequests, onCreate: (_, call) => answering(call) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    const quantity = await pickTheLine()
    await userEvent.selectOptions(screen.getByLabelText(T.picker.shipmentRequest), REQUEST)
    await userEvent.type(quantity, '6')
    expect(screen.queryByText(/fazlası bağımsız sevk sayılır/)).toBeNull()
    await userEvent.clear(quantity)
    await userEvent.type(quantity, '8,25')
    expect(screen.getByText(T.picker.requestExcess('6', '2.25', 'kg'))).toBeTruthy()
    expect(requestExcessText('12', '10')).toBe('2')
    expect(requestExcessText('10', '10')).toBeNull()
    expect(requestExcessText('10.5', '10.125')).toBe('0.375')
  })

  it('the independent shipment is sent as the explicit declaration, never as a request', async () => {
    const harness = installFetch({ ...withRequests, onCreate: (_, call) => answering(call) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await userEvent.type(await pickTheLine(), '4')
    await userEvent.selectOptions(screen.getByLabelText(T.picker.shipmentRequest), 'independent')
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await screen.findByTestId('logistics-created')
    const body = JSON.parse(harness.logisticsCalls().find((call) => call.method === 'POST')!.body ?? '{}')
    expect(body.lines[0]).toMatchObject({ independentShipment: true })
    expect(body.lines[0].salesShipmentRequestId).toBeUndefined()
  })

  it('a line without open requests shows no choice and sends neither field', async () => {
    const harness = installFetch({ ...salesReads, onCreate: (_, call) => answering(call) })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await userEvent.type(await pickTheLine(), '4')
    expect(screen.queryByLabelText(T.picker.shipmentRequest)).toBeNull()
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    await screen.findByTestId('logistics-created')
    const body = JSON.parse(harness.logisticsCalls().find((call) => call.method === 'POST')!.body ?? '{}')
    expect(body.lines[0].salesShipmentRequestId).toBeUndefined()
    expect(body.lines[0].independentShipment).toBeUndefined()
  })

  it('places the server refusal of the request link on the choice in Turkish', async () => {
    installFetch({
      ...withRequests,
      onCreate: () => json({ status: 409, title: 'x', code: 'order_line_state', correlationId: 'c',
        errors: [{ field: 'lines[0].salesShipmentRequestId', code: 'shipment_request_mismatch' }] }, 409),
    })
    renderLogisticsApp('/lojistik/yukleme-talimatlari/yeni')
    await userEvent.type(await pickTheLine(), '4')
    await userEvent.selectOptions(screen.getByLabelText(T.picker.shipmentRequest), REQUEST)
    await userEvent.click(screen.getByTestId('logistics-create-button'))
    expect((await screen.findAllByText(T.requestLinkCode.shipment_request_mismatch, { exact: false })).length).toBeGreaterThan(0)
  })
})
