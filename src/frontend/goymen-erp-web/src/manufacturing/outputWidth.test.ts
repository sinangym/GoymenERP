/** URT-D124: the operation name and the widths of slit rolls — decoders, request bodies, the typed width and the refusal text. */
import { describe, expect, it } from 'vitest'
import { decodeOrder, decodeOrderList, decodeOutputWidths, factBody, type FactSnapshot } from './contract'
import { failureText } from './manufacturingText'
import { OUTPUT_WIDTH_RULE_TEXT, OUTPUT_WIDTH_TEXT, operationName } from './outputWidthText'
import { parseMeasuredWidth } from './outputWidthValue'
import { decodePlanList } from './planListContract'
import { ROLL_1, order } from './testHarness'

const OUTPUT = 'e0000000-0000-4000-8000-0000000000d4'
const view = (overrides: Record<string, unknown> = {}) => ({
  outputId: OUTPUT, parentRollId: ROLL_1, outputClass: 'GoodProduct', netKg: '9700', parentWidthMm: '1250', plannedWidthMm: '1230',
  measuredWidthMm: '1229.5', differenceMm: '-0.5', ...overrides,
})

describe('edge trim and measured width (URT-D124)', () => {
  it('reads the name and the widths as they came, and an answer without them as an ordinary order', () => {
    const trimmed = decodeOrder(order({ operation: 'EdgeTrim', outputWidths: [view()] }))!
    expect(trimmed.outputWidths).toEqual([view()])
    expect(operationName(trimmed)).toBe('Kenar dilme')
    const plain = decodeOrder(order())!
    expect([plain.operation, plain.outputWidths, operationName(plain)]).toEqual([null, [], plain.process])
    expect(decodeOutputWidths([view({ measuredWidthMm: null, differenceMm: null })])).toHaveLength(1)
    expect(decodeOutputWidths([view({ parentWidthMm: null, plannedWidthMm: null, differenceMm: null })])).toHaveLength(1)
    expect(decodeOrder(order({ operation: 'Baska' }))).toBeNull()
  })

  it('reads the name in the plan list and refuses one it does not know', () => {
    const plan = { planId: OUTPUT, workCenterId: ROLL_1, process: 'Slitting', status: 'Draft', version: 1, plannedRollCount: 1,
      plannedInputKg: '10000', target: null, createdAtUtc: '2026-12-26T06:00:00Z', approvedAtUtc: null, cancelledAtUtc: null }
    const page = (row: Record<string, unknown>) => decodePlanList({ plans: [row], nextCursor: null })
    expect(page({ ...plan, operation: 'EdgeTrim' })!.plans[0].operation).toBe('EdgeTrim')
    expect(page(plan)!.plans[0].operation).toBeNull()
    expect(page({ ...plan, operation: 'Baska' })).toBeNull()
    expect(page({ ...plan, baska: 1 })).toBeNull()
  })

  it('reads the name in the order list', () => {
    const row = { orderId: OUTPUT, planId: ROLL_1, workCenterId: ROLL_1, process: 'Slitting', status: 'Open', version: 1,
      plannedRollCount: 1, plannedInputKg: '10000', target: null, createdAtUtc: '2026-12-26T06:00:00Z', closedAtUtc: null }
    expect(operationName(decodeOrderList({ orders: [{ ...row, operation: 'EdgeTrim' }], nextCursor: null })!.orders[0])).toBe('Kenar dilme')
    expect(operationName(decodeOrderList({ orders: [row], nextCursor: null })!.orders[0])).toBe('Slitting')
  })

  it.each([
    ['an extra member', { extra: 1 }],
    ['scrap', { outputClass: 'Scrap' }],
    ['a process loss', { outputClass: 'ProcessLoss' }],
    ['a zero width', { measuredWidthMm: '0' }],
    ['a formatted width', { measuredWidthMm: '1229,5' }],
    ['a difference nobody could compute', { measuredWidthMm: null }],
    ['a missing difference', { differenceMm: null }],
  ])('refuses %s (fail-closed)', (_name, overrides) => {
    expect(decodeOutputWidths([view(overrides)])).toBeNull()
  })

  it('takes a comma or a point for the decimal and never guesses', () => {
    expect(parseMeasuredWidth('')).toEqual({ ok: true, value: null })
    expect(parseMeasuredWidth('1229,5')).toEqual({ ok: true, value: '1229.5' })
    expect(parseMeasuredWidth('1.250')).toEqual({ ok: false, error: OUTPUT_WIDTH_TEXT.widthAmbiguous })
    for (const wrong of ['0', '-5', 'en', '1229,5555']) expect(parseMeasuredWidth(wrong)).toEqual({ ok: false, error: OUTPUT_WIDTH_TEXT.widthFormat })
  })

  it('sends a width only when there is one', () => {
    const snapshot = { kind: 'outputs', factId: OUTPUT, requiredDocuments: [], outputClass: 'GoodProduct' } as unknown as FactSnapshot
    expect(factBody({ ...snapshot, widthMm: '1229.5' } as FactSnapshot).widthMm).toBe('1229.5')
    expect('widthMm' in factBody(snapshot)).toBe(false)
  })

  it.each(Object.keys(OUTPUT_WIDTH_RULE_TEXT))('tells %s in Turkish', (code) => {
    expect(failureText({ kind: 'rule', code } as Parameters<typeof failureText>[0])).not.toContain(code)
  })
})
