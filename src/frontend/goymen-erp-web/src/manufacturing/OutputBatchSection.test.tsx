/** The list of outputs on the order screen: DOM tests through the real shell over SENTETIK fixtures; not real-API evidence. */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { INVENTORY_STOCK_POSITIONS_CAPABILITY } from '../inventory/capabilities'
import { OUTPUT_BATCH_TEXT as T } from './outputBatchText'
import { ROLL_OWNER_TEXT } from './rollOwnerText'
import {
  COMPANY_A, ORDER, RECORDER_CAPABILITIES, ROLL_1, ROLL_2, installFetch, json, massBalance, order, problem, renderAt, requestsFor,
  type RecordedRequest,
} from './testHarness'

const PATH = `/uretim/emir/${ORDER}`
const STRIP = 'e0000000-0000-4000-8000-000000000010'
const SHEET = 'e0000000-0000-4000-8000-000000000014'
const LOT = 'e0000000-0000-4000-8000-000000000011'
const LOCATION = 'e0000000-0000-4000-8000-000000000012'
const CUSTOMER = 'e0000000-0000-4000-8000-000000000021'

function label(rollId: string, version = '7', ownerKind: 'Company' | 'Counterparty' = 'Company', ownerId = COMPANY_A) {
  const position = { ownerKind, ownerId, custodianKind: 'Company', custodianId: COMPANY_A, locationId: LOCATION, productId: STRIP,
    block: 'Free', quantityKg: '1000' }
  return {
    labelVersion: version,
    identity: { labelId: rollId, companyId: COMPANY_A, code: 'SYN-ROLL', productId: STRIP, lotId: LOT, heatNumber: null, coilNumber: null,
      classification: null, documentStatus: 'Complete', requiredDocuments: [], documents: [], prints: [],
      lot: { id: LOT, heatNumber: null, coilNumber: null } },
    balances: { labelId: rollId, physicalKg: '1000', freeKg: '1000', blockedKg: '0', positions: [position] },
    genealogy: { labelId: rollId, labelCode: 'SYN-ROLL', edges: [], windowFull: false },
    movementTimeline: { labelId: rollId, windowFull: false, entries: [{
      movementId: 'e0000000-0000-4000-8000-000000000016', kind: 'Issue', occurredAtUtc: '2026-09-25T05:00:00Z',
      sourceKind: 'manufacturing.input-issue', sourceId: ORDER, sourceLineId: 'e0000000-0000-4000-8000-000000000015', sourceGrain: 'Line',
      lines: [{ sequence: 1, direction: 'Out', ...position }] }] },
  }
}

const product = (productId: string, code: string, pieceCounting: string) =>
  ({ productId, productVersion: '12', code, name: 'Sentetik ürün', stockUnitCode: 'kg', pieceCounting })

function stub(options: {
  command?: Array<() => Response | Promise<Response>>
  read?: () => Response
  secondOwner?: 'Counterparty'
  capabilities?: readonly string[]
} = {}): RecordedRequest[] {
  const commands = options.command ?? [() => json(order({ version: 3 }))]
  let sent = 0
  return installFetch({
    capabilities: options.capabilities ?? [...RECORDER_CAPABILITIES, INVENTORY_STOCK_POSITIONS_CAPABILITY],
    respond: (url, init) => {
      if (url.includes('/references/output-products')) return json({ searchWindowFull: false,
        items: [product(STRIP, 'SERIT-1', 'NotCounted'), product(SHEET, 'LEVHA-1', 'Counted')] })
      if (url.includes('/references/output-locations')) return json({ searchWindowFull: false, items: [{ locationId: LOCATION,
        locationCode: 'HOL-1', locationName: 'Üretim holü', siteId: 'e0000000-0000-4000-8000-000000000013', siteCode: 'OSM', siteName: 'Osmangazi' }] })
      if (url.includes(`/labels/${ROLL_1}/detail`)) return json(label(ROLL_1))
      if (url.includes(`/labels/${ROLL_2}/detail`)) return json(options.secondOwner === undefined
        ? label(ROLL_2) : label(ROLL_2, '7', 'Counterparty', CUSTOMER))
      if (!url.includes(`/manufacturing/orders/${ORDER}`)) return undefined
      if (url.endsWith('/mass-balance')) return json(massBalance())
      if ((init?.method ?? 'GET') === 'POST') return commands[Math.min(sent++, commands.length - 1)]()
      return new URL(url, 'http://localhost').pathname === `/api/v1/manufacturing/orders/${ORDER}`
        ? (options.read ?? (() => json(order())))() : undefined
    },
  })
}

const posts = (recorded: RecordedRequest[]) => requestsFor(recorded, '/outputs/batch', 'POST')
const cell = (row: number, column: string) => screen.getByLabelText(T.cell(row, column))
const batch = () => within(screen.getByTestId('output-batch'))

async function open(user: ReturnType<typeof userEvent.setup>) {
  renderAt(PATH)
  await user.click(await screen.findByRole('button', { name: T.open }))
}

/** Two rows of the same roll: 1.250,5 kg of strip and 480 kg of a counted sheet in 48 pieces. */
async function fillTwoRows(user: ReturnType<typeof userEvent.setup>, roll = ROLL_1) {
  await user.selectOptions(batch().getByLabelText('Ana rulo'), roll)
  await user.type(batch().getByLabelText('Zaman'), '2026-09-25T00:30')
  await batch().findByRole('option', { name: /HOL-1/ })
  await user.selectOptions(batch().getByLabelText('Lokasyon'), LOCATION)
  await user.selectOptions(batch().getByLabelText('İlk stok durumu'), 'Free')
  await batch().findByRole('option', { name: /SERIT-1/ })
  await user.selectOptions(cell(1, T.product), STRIP)
  await user.type(cell(1, T.kg), '1250,5')
  await user.type(cell(1, T.labelCode), 'SYN-A')
  await user.click(screen.getByRole('button', { name: T.addRow }))
  await user.selectOptions(cell(2, T.product), SHEET)
  await user.type(cell(2, T.kg), '480')
  await user.type(cell(2, T.pieceCount), '48')
  await batch().findByTestId('output-batch-ownership')
}

afterEach(() => vi.unstubAllGlobals())

describe('list of outputs', () => {
  it('carries the measured width of each slit roll and asks none for scrap', async () => {
    const user = userEvent.setup()
    const recorded = stub()
    await open(user)
    await fillTwoRows(user)
    await user.type(cell(1, T.width), '1229,5')
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    await screen.findByText(T.appliedTitle(2))
    const outputs = (posts(recorded)[0].body as { outputs: Array<Record<string, unknown>> }).outputs
    expect(outputs.map((row) => row.widthMm)).toEqual(['1229.5', undefined])
    await user.selectOptions(cell(1, T.outputClass), 'Scrap')
    expect(batch().getByText(T.noWidth)).toBeTruthy()
    expect(screen.queryByLabelText(T.cell(1, T.width))).toBeNull()
  })

  it('sends every row in one request under one key, kilograms and pieces as typed, and starts empty after it', async () => {
    const user = userEvent.setup()
    const recorded = stub()
    await open(user)
    await fillTwoRows(user)
    expect(batch().getByRole('columnheader', { name: 'Kütle (kg)' })).toBeTruthy()
    expect(batch().getByRole('columnheader', { name: 'Adet' })).toBeTruthy()
    expect(batch().getByText(T.notCounted)).toBeTruthy()
    await user.click(screen.getByRole('button', { name: T.save(2) }))

    await screen.findByText(T.appliedTitle(2))
    expect(posts(recorded)).toHaveLength(1)
    const body = posts(recorded)[0].body as { expectedVersion: number; outputs: Array<Record<string, unknown>> }
    expect(body.expectedVersion).toBe(1)
    expect(body.outputs).toHaveLength(2)
    expect(body.outputs[0]).toMatchObject({ kg: '1250.5', labelCode: 'SYN-A', productId: STRIP, parentRollId: ROLL_1,
      expectedParentLabelVersion: '7', ownerKind: 'Company', ownerId: COMPANY_A, locationId: LOCATION, initialBlock: 'Free' })
    expect(body.outputs[1]).toMatchObject({ kg: '480', labelCode: null, productId: SHEET, pieceCount: 48 })
    expect(body.outputs[0]).not.toHaveProperty('pieceCount')
    expect(body.outputs[0]).not.toHaveProperty('expectedVersion')
    const ids = body.outputs.flatMap((row) => [row.outputId, row.movementId, row.lotId, row.labelId])
    expect(new Set(ids).size).toBe(8)
    expect(screen.queryByLabelText(T.cell(2, T.kg))).toBeNull()
    expect((cell(1, T.kg) as HTMLInputElement).value).toBe('')
  })

  it('sends nothing and names each wrong row by its number', async () => {
    const user = userEvent.setup()
    const recorded = stub()
    await open(user)
    await fillTwoRows(user)
    await user.clear(cell(1, T.kg))
    await user.type(cell(1, T.kg), '12.500')
    await user.clear(cell(2, T.pieceCount))
    await user.type(cell(2, T.labelCode), 'SYN-A')
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    const alert = await screen.findByText(T.invalidTitle)
    const errors = within(alert.parentElement as HTMLElement).getAllByRole('listitem').map((item) => item.textContent)
    expect(errors).toEqual([
      `1. satır: ${T.kgAmbiguous}`,
      `2. satır: ${T.pieceCountRequired}`,
      `2. satır: ${T.labelCodeRepeated(1)}`,
    ])
    expect(posts(recorded)).toHaveLength(0)
  })

  it.each([
    [problem(409, { code: 'manufacturing_output_label_code_conflict', field: 'outputs[1].labelCode' }), /^2\. satır: Bu çıktı etiket kodu şirkette zaten kullanılıyor/],
    [problem(422, { code: 'manufacturing_roll_not_issued', field: 'outputs[0]' }), /^1\. satır: Bu ana rulodan henüz girdi çıkışı yapılmadı/],
    [problem(400, { code: 'manufacturing_request_invalid', field: 'outputs[1].labelCode' }), /^2\. satır: Etiket kodu geçersiz ya da bulunamadı/],
    [problem(409, { code: 'manufacturing_version_conflict', field: 'expectedVersion', expectedVersion: '1', currentVersion: '2' }), /^Emir siz formu doldururken değişti/],
  ])('says that no row was recorded, names the refused row and keeps the typed list (%#)', async (refusal, message) => {
    const user = userEvent.setup()
    stub({ command: [() => refusal] })
    await open(user)
    await fillTwoRows(user)
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    expect(await screen.findByText(T.failedTitle)).toBeTruthy()
    expect(screen.getByText(message)).toBeTruthy()
    expect((cell(1, T.kg) as HTMLInputElement).value).toBe('1250,5')
    expect((cell(2, T.pieceCount) as HTMLInputElement).value).toBe('48')
  })

  it('a double press is one request', async () => {
    const user = userEvent.setup()
    let answer: (response: Response) => void = () => undefined
    const recorded = stub({ command: [() => new Promise<Response>((resolve) => { answer = resolve })] })
    await open(user)
    await fillTwoRows(user)
    await user.dblClick(screen.getByRole('button', { name: T.save(2) }))
    await waitFor(() => expect(posts(recorded)).toHaveLength(1))
    answer(json(order({ version: 3 })))
    await screen.findByText(T.appliedTitle(2))
    expect(posts(recorded)).toHaveLength(1)
  })

  it('an unknown outcome freezes the list, survives leaving the screen and re-sends exactly the same request', async () => {
    const user = userEvent.setup()
    const recorded = stub({ command: [() => problem(503), () => problem(404),
      () => json(order({ version: 3 }), 200, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' })] })
    const { router } = renderAt(PATH)
    await user.click(await screen.findByRole('button', { name: T.open }))
    await fillTwoRows(user)
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    await screen.findByText(T.unknownTitle)
    expect((cell(1, T.kg) as HTMLInputElement).disabled).toBe(true)
    expect(screen.queryByRole('button', { name: T.save(2) })).toBeNull()

    // A 404 is answered before the recorded answer is looked up and says nothing about the first send, so the list stays frozen.
    await user.click(screen.getByRole('button', { name: T.resend }))
    await waitFor(() => expect(posts(recorded)).toHaveLength(2))
    await screen.findByText(T.unknownTitle)

    await act(() => router.navigate('/uretim/emirler'))
    await waitFor(() => expect(screen.queryByTestId('output-batch')).toBeNull())
    await act(() => router.navigate(PATH))
    expect(((await screen.findByLabelText(T.cell(1, T.kg))) as HTMLInputElement).value).toBe('1250,5')
    await user.click(await screen.findByRole('button', { name: T.resend }))
    await screen.findByText(T.replayedTitle)
    expect(posts(recorded)).toHaveLength(3)
    for (const request of posts(recorded)) {
      expect(request.body).toEqual(posts(recorded)[0].body)
      expect(request.headers['Idempotency-Key']).toBe(posts(recorded)[0].headers['Idempotency-Key'])
    }
  })

  it('asks once whose material it is in an order with rolls of different owners', async () => {
    const user = userEvent.setup()
    const recorded = stub({ secondOwner: 'Counterparty' })
    await open(user)
    await fillTwoRows(user, ROLL_2)
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    const question = await batch().findByRole('group', { name: ROLL_OWNER_TEXT.confirmQuestion })
    expect(posts(recorded)).toHaveLength(0)
    await user.click(within(question).getByRole('button', { name: ROLL_OWNER_TEXT.confirm }))
    await screen.findByText(T.appliedTitle(2))
    const { outputs } = posts(recorded)[0].body as { outputs: Array<Record<string, unknown>> }
    expect(outputs.map((row) => [row.ownerKind, row.ownerId])).toEqual([['Counterparty', CUSTOMER], ['Counterparty', CUSTOMER]])
  })

  it('offers only the plan lines of the row\'s class and requires one', async () => {
    const user = userEvent.setup()
    const recorded = stub({ read: () => json(order({ outputLines: [
      { kind: 'SlitLine', slitLineSequence: 1, cutLineId: null }, { kind: 'SlitLine', slitLineSequence: 2, cutLineId: null },
      { kind: 'ClassLine', slitLineSequence: null, cutLineId: null }] })) })
    await open(user)
    await fillTwoRows(user)
    await user.selectOptions(cell(1, T.outputLine), within(cell(1, T.outputLine)).getByRole('option', { name: 'Dilme satırı 2' }))
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    await screen.findByText(`2. satır: ${T.outputLineRequired}`)
    await user.selectOptions(cell(2, T.outputClass), 'Scrap')
    expect(within(cell(2, T.outputLine)).getAllByRole('option')).toHaveLength(2)
    await user.selectOptions(cell(2, T.outputLine), within(cell(2, T.outputLine)).getByRole('option', { name: 'Çıktı sınıfı satırı' }))
    await user.click(screen.getByRole('button', { name: T.save(2) }))
    await screen.findByText(T.appliedTitle(2))
    const { outputs } = posts(recorded)[0].body as { outputs: Array<Record<string, unknown>> }
    expect(outputs.map((row) => row.outputLine)).toEqual([
      { kind: 'SlitLine', slitLineSequence: 2, cutLineId: null }, { kind: 'ClassLine', slitLineSequence: null, cutLineId: null }])
  })

  it('asks before typed rows are thrown away', async () => {
    const user = userEvent.setup()
    stub()
    await open(user)
    await user.type(cell(1, T.kg), '5')
    await user.click(screen.getByRole('button', { name: T.close }))
    await user.click(screen.getByRole('button', { name: T.keep }))
    expect((cell(1, T.kg) as HTMLInputElement).value).toBe('5')
    await user.click(screen.getByRole('button', { name: T.close }))
    await user.click(screen.getByRole('button', { name: T.discard }))
    expect(screen.getByRole('button', { name: T.open })).toBeTruthy()
  })

  it.each([
    ['without the label read', { capabilities: RECORDER_CAPABILITIES }],
    ['on a closed order', { read: () => json(order({ status: 'Closed', closedByUserId: CUSTOMER, closedAtUtc: '2026-09-25T05:00:00Z' })) }],
  ])('is not drawn %s', async (_, options) => {
    stub(options)
    renderAt(PATH)
    await screen.findByRole('heading', { name: 'Gerçekleşme kaydı' })
    expect(screen.queryByTestId('output-batch')).toBeNull()
  })
})
