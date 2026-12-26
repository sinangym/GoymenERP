/**
 * `OrderViewV1` decoding and the fact body. Unit tests on synthetic JSON: a claim about
 * this decoder, not about the real API.
 */

import { describe, expect, it } from 'vitest'
import {
  DEFAULT_OUTPUT_CLASS,
  DEFAULT_REMNANT_CLASSIFICATION,
  REMNANT_CLASSIFICATIONS,
  closeBody,
  decodeCutToLengthSpec,
  decodeMassBalance,
  decodeManufacturingOutputLocationCandidates,
  decodeManufacturingOutputProductCandidates,
  decodeOrder,
  decodeOrderList,
  decodePlan,
  factBody,
  isKilogramText,
  type FactSnapshot,
} from './contract'
import {
  APPROVER,
  CUT_LINE_1,
  CUT_LINE_2,
  ORDER,
  PLAN,
  ROLL_1,
  massBalance,
  order,
  orderList,
  orderSummary,
  cutToLengthSpec,
  plan,
  planCalculation,
  roll,
  rollBalance,
  technicalSnapshot,
  unavailable,
} from './testHarness'

describe('decodeOrder', () => {
  it('keeps exact plan output line choices and rejects malformed or duplicate references', () => {
    const line = { kind: 'SlitLine', slitLineSequence: 2, cutLineId: null }
    expect(decodeOrder(order({ outputLines: [line] }))?.outputLines).toEqual([line])
    expect(decodeOrder(order({ outputLines: [line, line] }))).toBeNull()
    expect(decodeOrder(order({ outputLines: [{ ...line, cutLineId: ORDER }] }))).toBeNull()
    expect(decodeOrder(order({ outputLines: [{ kind: 'ClassLine', slitLineSequence: null, cutLineId: null }] })))
      .not.toBeNull()
  })

  it('accepts retained cancellation metadata and rejects an incomplete cancellation', () => {
    const cancelled = order({ status: 'Cancelled', cancellationReason: 'SENTETIK iptal',
      cancelledByUserId: APPROVER, cancelledAtUtc: '2026-11-16T10:00:00Z' })
    expect(decodeOrder(cancelled)?.status).toBe('Cancelled')
    expect(decodeOrder({ ...cancelled, cancelledAtUtc: null })).toBeNull()
    expect(decodeOrder({ ...cancelled, status: 'Open' })).toBeNull()
    expect(decodeOrderList(orderList([orderSummary({ status: 'Cancelled' })]))?.orders[0].status)
      .toBe('Cancelled')
  })

  it('keeps every kilogram as the server wrote it, the signed difference included', () => {
    const decoded = decodeOrder(
      order({ rolls: [roll(ROLL_1, { issuedKg: '1000.125', unexplainedKg: '-2.5', isFullyAccounted: false })] }),
    )
    expect(decoded?.rolls[0]).toMatchObject({ issuedKg: '1000.125', unexplainedKg: '-2.5', isFullyAccounted: false })
    expect(decoded?.costStatus).toBe('NotCalculated')
    expect(decoded?.remainingTarget.basis).toBeNull()
  })

  it.each([
    ['a number where text is required', order({ rolls: [roll(ROLL_1, { issuedKg: 10 })] })],
    ['a negative issued mass', order({ rolls: [roll(ROLL_1, { issuedKg: '-1' })] })],
    ['a padded mass', order({ rolls: [roll(ROLL_1, { issuedKg: '10.50' })] })],
    ['a missing output class', order({ rolls: [roll(ROLL_1, { outputsKg: { GoodProduct: '0' } })] })],
    [
      'an unknown output class',
      order({
        rolls: [
          roll(ROLL_1, {
            outputsKg: { GoodProduct: '0', SecondQuality: '0', UsableRemnant: '0', Scrap: '0', ProcessLoss: '0', Fire: '0' },
          }),
        ],
      }),
    ],
    ['a cost amount instead of a status', order({ costStatus: '0' })],
    ['an unknown status', order({ status: 'Draft' })],
    ['a zero version', order({ version: 0 })],
    ['a fractional version', order({ version: 1.5 })],
    ['a half-filled unavailable target', order({ remainingTarget: { basis: null, targetKg: '0', achievedKg: null, remainingKg: null } })],
    ['a non-guid order id', order({ orderId: 'x' })],
  ])('fails closed on %s', (_, body) => {
    expect(decodeOrder(body)).toBeNull()
  })

  it('reads a declared target and a remaining that went past it', () => {
    const decoded = decodeOrder(
      order({
        target: { basis: 'GoodOutputMass', kg: '900' },
        remainingTarget: { basis: 'GoodOutputMass', targetKg: '900', achievedKg: '950', remainingKg: '-50' },
      }),
    )
    expect(decoded?.target).toEqual({ basis: 'GoodOutputMass', kg: '900' })
    expect(decoded?.remainingTarget.remainingKg).toBe('-50')
  })
})

describe('decodeMassBalance (GDC-BAL/1)', () => {
  it("keeps BAL-003's signed difference as text and the engine's Unavailable with its input names", () => {
    const decoded = decodeMassBalance(
      massBalance({
        rolls: [
          rollBalance(ROLL_1, {
            difference: { actualInputKg: '1000.125', accountedKg: '1002.625', differenceKg: '-2.5', isFullyAccounted: false },
          }),
        ],
      }),
    )
    expect(decoded?.rolls[0].difference).toEqual({
      actualInputKg: '1000.125',
      accountedKg: '1002.625',
      differenceKg: '-2.5',
      isFullyAccounted: false,
    })
    expect(decoded?.rolls[0].scrapPercent).toEqual({
      outcome: 'Unavailable',
      value: null,
      missingParameters: ['fireKg', 'rawMaterialKg'],
      refusalCode: null,
      refusedParameter: null,
    })
    expect(decoded?.formulaVersion).toBe('GDC-BAL/1 (master v3 §28.9)')
  })

  it.each([
    ['a number where text is expected', { scrapPercent: { ...unavailable('fireKg'), value: 4 } }],
    ['a computed answer without its value', { scrapPercent: { outcome: 'Computed', value: null, missingParameters: [], refusalCode: null, refusedParameter: null } }],
    ['an unavailable answer that names no input', { actualUnitKg: unavailable() }],
    ['an unknown outcome', { actualUnitKg: { ...unavailable('actualCount'), outcome: 'Estimated' } }],
    ['a refused answer without its code', { scrapPercent: { outcome: 'Refused', value: null, missingParameters: [], refusalCode: null, refusedParameter: null } }],
    ['a padded difference', { difference: { actualInputKg: '10', accountedKg: '0', differenceKg: '10.50', isFullyAccounted: false } }],
    ['a difference without its flag', { difference: { actualInputKg: '10', accountedKg: '0', differenceKg: '10' } }],
  ])('fails closed on %s', (_label, overrides) => {
    expect(decodeMassBalance(massBalance({ rolls: [rollBalance(ROLL_1, overrides)] }))).toBeNull()
  })

  it('fails closed on a missing formula version or version', () => {
    expect(decodeMassBalance(massBalance({ formulaVersion: '' }))).toBeNull()
    expect(decodeMassBalance(massBalance({ version: 0 }))).toBeNull()
  })
})

describe('isKilogramText (the server grammar, not the scale)', () => {
  it.each(['0', '10', '10.5', '1000.125', '0.0001'])('accepts %s', (text) => {
    expect(isKilogramText(text)).toBe(true)
  })

  it.each(['', ' 10', '10 ', '+10', '-1', '1e3', '1,5', '10.', '.5', '0010'])('refuses %j', (text) => {
    expect(isKilogramText(text)).toBe(false)
  })
})

describe('factBody', () => {
  const base: FactSnapshot = {
    kind: 'input-issues',
    factId: 'f0000000-0000-4000-8000-000000000001',
    movementId: 'f0000000-0000-4000-8000-000000000002',
    expectedParentLabelVersion: null,
    idempotencyKey: 'k',
    expectedVersion: 3,
    parentRollId: ROLL_1,
    kg: '10.5',
    occurredAtUtc: '2026-09-18T09:00:00.000Z',
  }

  it('names exactly the strict issue fields: no company, no key, kilograms as text', () => {
    expect(factBody(base)).toEqual({
      issueId: base.factId,
      expectedVersion: 3,
      parentRollId: ROLL_1,
      movementId: base.movementId,
      kg: '10.5',
      occurredAtUtc: '2026-09-18T09:00:00.000Z',
    })
  })

  it('freezes the fresh parent-label version only into a strict return', () => {
    expect(factBody({
      ...base,
      kind: 'input-returns',
      expectedParentLabelVersion: '8',
    })).toEqual({
      returnId: base.factId,
      expectedVersion: 3,
      parentRollId: ROLL_1,
      expectedParentLabelVersion: '8',
      movementId: base.movementId,
      kg: '10.5',
      occurredAtUtc: '2026-09-18T09:00:00.000Z',
    })
  })

  it('preserves counted input and return quantities while leaving legacy counts absent', () => {
    expect(factBody({ ...base, pieceCount: null })).not.toHaveProperty('pieceCount')
    expect(factBody({ ...base, pieceCount: 4 })).toHaveProperty('pieceCount', 4)
    const returned: FactSnapshot = { ...base, kind: 'input-returns', expectedParentLabelVersion: '8',
      sourceIssueMovementId: ORDER, pieceCount: 1 }
    expect(factBody(returned)).toMatchObject({ pieceCount: 1, sourceIssueMovementId: ORDER })
    expect(factBody({ ...returned, pieceCount: 0 })).toHaveProperty('pieceCount', 0)
  })

  it('keeps a legacy null return source absent and freezes an explicit source movement without substituting the fact id', () => {
    const snapshot: FactSnapshot = { ...base, kind: 'input-returns', expectedParentLabelVersion: '8' }
    expect(factBody(snapshot)).not.toHaveProperty('sourceIssueMovementId')
    expect(factBody({ ...snapshot, sourceIssueMovementId: null })).not.toHaveProperty('sourceIssueMovementId')
    expect(factBody({ ...snapshot, sourceIssueMovementId: ORDER })).toHaveProperty('sourceIssueMovementId', ORDER)
  })

  it('keeps WIP on RecordFactRequestV1 without an Inventory movement', () => {
    expect(factBody({
      ...base,
      kind: 'wip-measurements',
      movementId: null,
      expectedParentLabelVersion: null,
    })).toEqual({
      factId: base.factId,
      expectedVersion: 3,
      parentRollId: ROLL_1,
      kg: '10.5',
      occurredAtUtc: '2026-09-18T09:00:00.000Z',
    })
  })

  it('keeps process loss on RecordFactRequestV1 without an Inventory identity or movement', () => {
    expect(factBody({
      ...base,
      kind: 'process-losses',
      movementId: null,
      expectedParentLabelVersion: null,
    })).toEqual({
      factId: base.factId,
      expectedVersion: 3,
      parentRollId: ROLL_1,
      kg: '10.5',
      occurredAtUtc: '2026-09-18T09:00:00.000Z',
    })
  })

  it('freezes every explicit company-output identity and version into the strict output body', () => {
    expect(factBody({
      ...base,
      kind: 'outputs',
      expectedParentLabelVersion: '8',
      outputClass: 'GoodProduct',
      outputLine: { kind: 'ClassLine', slitLineSequence: null, cutLineId: null },
      remnantClassification: null,
      productId: 'a0000000-0000-4000-8000-000000000001',
      expectedProductVersion: '12',
      lotId: 'a0000000-0000-4000-8000-000000000002',
      labelId: 'a0000000-0000-4000-8000-000000000003',
      labelCode: 'OUT-1',
      heatNumber: null,
      coilNumber: 'C-1',
      requiredDocuments: ['CERT-1'],
      ownerKind: 'Company',
      ownerId: 'a0000000-0000-4000-8000-000000000004',
      custodianKind: 'Company',
      custodianId: 'a0000000-0000-4000-8000-000000000004',
      locationId: 'a0000000-0000-4000-8000-000000000005',
      initialBlock: 'Blocked',
    })).toEqual({
      outputId: base.factId,
      expectedVersion: 3,
      parentRollId: ROLL_1,
      expectedParentLabelVersion: '8',
      outputClass: 'GoodProduct',
      outputLine: { kind: 'ClassLine', slitLineSequence: null, cutLineId: null },
      productId: 'a0000000-0000-4000-8000-000000000001',
      expectedProductVersion: '12',
      lotId: 'a0000000-0000-4000-8000-000000000002',
      labelId: 'a0000000-0000-4000-8000-000000000003',
      labelCode: 'OUT-1',
      heatNumber: null,
      coilNumber: 'C-1',
      requiredDocuments: ['CERT-1'],
      ownerKind: 'Company',
      ownerId: 'a0000000-0000-4000-8000-000000000004',
      custodianKind: 'Company',
      custodianId: 'a0000000-0000-4000-8000-000000000004',
      locationId: 'a0000000-0000-4000-8000-000000000005',
      initialBlock: 'Blocked',
      movementId: base.movementId,
      kg: '10.5',
      occurredAtUtc: '2026-09-18T09:00:00.000Z',
    })
  })

  it('sends the remnant label classification only with a usable remnant (URT-S16, BS-14)', () => {
    const output: FactSnapshot = {
      ...base,
      kind: 'outputs',
      expectedParentLabelVersion: '8',
      outputClass: 'UsableRemnant',
      remnantClassification: 'Standard',
      productId: 'a0000000-0000-4000-8000-000000000001',
      expectedProductVersion: '12',
      lotId: 'a0000000-0000-4000-8000-000000000002',
      labelId: 'a0000000-0000-4000-8000-000000000003',
      labelCode: 'REM-1',
      heatNumber: null,
      coilNumber: null,
      requiredDocuments: [],
      ownerKind: 'Company',
      ownerId: 'a0000000-0000-4000-8000-000000000004',
      custodianKind: 'Company',
      custodianId: 'a0000000-0000-4000-8000-000000000004',
      locationId: 'a0000000-0000-4000-8000-000000000005',
      initialBlock: 'Free',
    }
    expect(factBody(output)).toMatchObject({ outputClass: 'UsableRemnant', remnantClassification: 'Standard' })
    expect(factBody({ ...output, remnantClassification: 'SecondQuality' }))
      .toMatchObject({ remnantClassification: 'SecondQuality' })
    // A missing choice or any other class sends no member: the server applies its own fixed mapping.
    expect(factBody({ ...output, remnantClassification: null })).not.toHaveProperty('remnantClassification')
    expect(factBody({ ...output, accountClass: 'FinishedProduced' })).toMatchObject({ accountClass: 'FinishedProduced' })
    expect(factBody({ ...output, accountClass: 'FinishedProduced', outputClass: 'Scrap' })).not.toHaveProperty('accountClass')
    expect(factBody({ ...output, accountClass: 'FinishedProduced', ownerKind: 'Counterparty' })).not.toHaveProperty('accountClass')
    expect(factBody(output)).not.toHaveProperty('accountClass')
    for (const outputClass of ['GoodProduct', 'SecondQuality', 'Scrap'] as const) {
      expect(factBody({ ...output, outputClass }), outputClass).not.toHaveProperty('remnantClassification')
    }
    expect(DEFAULT_REMNANT_CLASSIFICATION).toBe('SecondQuality')
    expect(DEFAULT_OUTPUT_CLASS).toBe('GoodProduct')
    expect([...REMNANT_CLASSIFICATIONS]).toEqual(['Standard', 'SecondQuality'])
  })
})

describe('output selector contracts', () => {
  const product = {
    productId: 'a0000000-0000-4000-8000-000000000001',
    productVersion: '12',
    code: 'PRD-12',
    name: 'Galvaniz bant',
    stockUnitCode: 'kg',
    pieceCounting: 'NotCounted',
  }
  const location = {
    locationId: 'a0000000-0000-4000-8000-000000000002',
    locationCode: 'HOL-1',
    locationName: 'Üretim holü',
    siteId: 'a0000000-0000-4000-8000-000000000003',
    siteCode: 'OSM',
    siteName: 'Osmangazi',
  }

  it('accepts only exact bounded Product and Organization projections', () => {
    expect(decodeManufacturingOutputProductCandidates({ items: [product], searchWindowFull: false }))
      .toEqual({ items: [product], searchWindowFull: false })
    expect(decodeManufacturingOutputLocationCandidates({ items: [location], searchWindowFull: true }))
      .toEqual({ items: [location], searchWindowFull: true })
  })

  it.each(['Counted', 'NotCounted', 'SourceMissing', 'Unavailable'])('reads the piece counting %s as sent', (pieceCounting) => {
    expect(decodeManufacturingOutputProductCandidates({ items: [{ ...product, pieceCounting }], searchWindowFull: false })
      ?.items[0].pieceCounting).toBe(pieceCounting)
  })

  it.each([
    ['another word', 'Maybe'], ['a differently cased word', 'counted'], ['null', null], ['a flag', true], ['a number', 1],
    ['an empty text', ''],
  ])('fails the whole list closed on a piece counting that is %s', (_name, pieceCounting) => {
    expect(decodeManufacturingOutputProductCandidates({ items: [{ ...product, pieceCounting }], searchWindowFull: false }))
      .toBeNull()
  })

  it('fails closed when the piece counting is missing', () => {
    const { pieceCounting: _omitted, ...withoutCounting } = product
    expect(decodeManufacturingOutputProductCandidates({ items: [withoutCounting], searchWindowFull: false })).toBeNull()
  })

  it('fails closed on duplicate ids, noncanonical versions and extra owner fields', () => {
    expect(decodeManufacturingOutputProductCandidates({ items: [product, product], searchWindowFull: false })).toBeNull()
    expect(decodeManufacturingOutputProductCandidates({
      items: [{ ...product, productVersion: '01' }], searchWindowFull: false,
    })).toBeNull()
    expect(decodeManufacturingOutputLocationCandidates({
      items: [{ ...location, companyId: 'a0000000-0000-4000-8000-000000000004' }], searchWindowFull: false,
    })).toBeNull()
  })
})

describe('decodeOrderList', () => {
  it('keeps the summary the server wrote, kilograms as text and the cursor opaque', () => {
    const decoded = decodeOrderList(
      orderList([orderSummary({ plannedInputKg: '1000.125', target: { basis: 'InputMass', kg: '900' } })], 'CURSOR-1'),
    )
    expect(decoded?.nextCursor).toBe('CURSOR-1')
    expect(decoded?.orders[0]).toMatchObject({
      orderId: ORDER,
      status: 'Open',
      plannedRollCount: 2,
      plannedInputKg: '1000.125',
      target: { basis: 'InputMass', kg: '900' },
      closedAtUtc: null,
    })
  })

  it('reads an empty page as an empty page, not as a missing answer', () => {
    expect(decodeOrderList(orderList([], null))).toEqual({ orders: [], nextCursor: null })
  })

  it.each([
    ['no orders array', { nextCursor: null }],
    ['a cursor that is neither text nor null', orderList([orderSummary()], 7 as unknown as string)],
    ['an empty cursor', orderList([orderSummary()], '')],
    ['an id that is not a guid', orderList([orderSummary({ orderId: 'nope' })])],
    ['a status the contract does not have', orderList([orderSummary({ status: 'UnknownStatus' })])],
    ['a kilogram that is not the server’s text', orderList([orderSummary({ plannedInputKg: '1,5' })])],
    ['a negative roll count', orderList([orderSummary({ plannedRollCount: -1 })])],
    ['a version of zero', orderList([orderSummary({ version: 0 })])],
    ['a closed order without its close time', orderList([orderSummary({ status: 'Closed' })])],
    ['an open order with a close time', orderList([orderSummary({ closedAtUtc: '2026-09-19T10:00:00.000Z' })])],
    ['a half-filled target', orderList([orderSummary({ target: { basis: 'InputMass' } })])],
  ])('fails closed on %s', (_case, body) => {
    expect(decodeOrderList(body)).toBeNull()
  })
})

describe('closeBody', () => {
  it('sends the version the screen read with an explicit absent exception reason', () => {
    expect(closeBody({ idempotencyKey: 'k', expectedVersion: 4 })).toEqual({
      expectedVersion: 4,
      exceptionReason: null,
    })
  })

  it('freezes the reason only for the dedicated exception attempt', () => {
    expect(closeBody({ idempotencyKey: 'k2', expectedVersion: 4, exceptionReason: 'Teknik inceleme tamamlandı.' }))
      .toEqual({ expectedVersion: 4, exceptionReason: 'Teknik inceleme tamamlandı.' })
  })
})

describe('decodePlan', () => {
  it('keeps the plan as the server wrote it: kilograms as text, the version as read', () => {
    const decoded = decodePlan(plan({ target: { basis: 'GoodOutputMass', kg: '900' } }))
    expect(decoded).toMatchObject({ planId: PLAN, status: 'Draft', version: 1 })
    expect(decoded?.inputs.map((input) => input.plannedKg)).toEqual(['1000.125', '500.5'])
    expect(decoded?.target).toEqual({ basis: 'GoodOutputMass', kg: '900' })
    expect(decoded?.approvedByUserId).toBeNull()
  })

  it('normalizes a legacy response that omits both additive technical projections', () => {
    const current = plan()
    const {
      calculation: _calculation,
      slittingSpec: _slittingSpec,
      cutToLengthSpec: _cutToLengthSpec,
      ...legacyPlan
    } = current
    const legacyInputs = current.inputs.map((input) => {
      const { technicalSnapshot: _technicalSnapshot, ...legacyInput } = input
      return legacyInput
    })

    const decoded = decodePlan({ ...legacyPlan, inputs: legacyInputs })

    expect(decoded?.calculation).toBeNull()
    expect(decoded?.slittingSpec).toBeNull()
    expect(decoded?.cutToLengthSpec).toBeNull()
    expect(decoded?.inputs.every((input) => input.technicalSnapshot === null)).toBe(true)
  })

  it('reads the current explicit null cut spec as the same absence as the legacy omission', () => {
    expect(plan()).toHaveProperty('cutToLengthSpec', null)
    expect(decodePlan(plan())?.cutToLengthSpec).toBeNull()
  })

  it('keeps stored cut lines losslessly: order, line id, signed sequence, canonical length and count', () => {
    const decoded = decodePlan(plan({ process: 'CutToLength', cutToLengthSpec: cutToLengthSpec() }))

    expect(decoded?.cutToLengthSpec).toEqual({
      lines: [
        { lineId: CUT_LINE_2, sequence: 20, lengthMm: '1250.5', count: 3 },
        { lineId: CUT_LINE_1, sequence: -1, lengthMm: '0.001', count: 2147483647 },
      ],
    })
    expect(decodeCutToLengthSpec(cutToLengthSpec({
      lines: [{ lineId: CUT_LINE_1, sequence: -2147483648, lengthMm: '7', count: 1 }],
    }))).toEqual({ lines: [{ lineId: CUT_LINE_1, sequence: -2147483648, lengthMm: '7', count: 1 }] })
  })

  const cutLine = (overrides: Record<string, unknown>) => ({
    lines: [{ lineId: CUT_LINE_1, sequence: 1, lengthMm: '1000', count: 2, ...overrides }],
  })

  it.each([
    ['a non-object spec', []],
    ['an extra spec member', { ...cutToLengthSpec(), windingTargetKg: null }],
    ['a missing line list', {}],
    ['a null line list', { lines: null }],
    ['an empty line list', { lines: [] }],
    ['a null line', { lines: [null] }],
    ['an extra line member', cutLine({ widthMm: '1000' })],
    ['a missing line member', { lines: [{ lineId: CUT_LINE_1, sequence: 1, lengthMm: '1000' }] }],
    ['a nil line id', cutLine({ lineId: '00000000-0000-0000-0000-000000000000' })],
    ['a malformed line id', cutLine({ lineId: 'line-1' })],
    ['a duplicate line id', { lines: [
      { lineId: CUT_LINE_1, sequence: 1, lengthMm: '1000', count: 2 },
      { lineId: CUT_LINE_1.toUpperCase(), sequence: 2, lengthMm: '900', count: 1 },
    ] }],
    ['a string sequence', cutLine({ sequence: '1' })],
    ['a fractional sequence', cutLine({ sequence: 1.5 })],
    ['an int32 overflow sequence', cutLine({ sequence: 2147483648 })],
    ['an int32 underflow sequence', cutLine({ sequence: -2147483649 })],
    ['a numeric length', cutLine({ lengthMm: 1000 })],
    ['a zero length', cutLine({ lengthMm: '0' })],
    ['a negative length', cutLine({ lengthMm: '-1' })],
    ['a fourth length decimal', cutLine({ lengthMm: '1000.0001' })],
    ['a non-canonical trailing zero length', cutLine({ lengthMm: '1000.50' })],
    ['a string count', cutLine({ count: '2' })],
    ['a zero count', cutLine({ count: 0 })],
    ['a negative count', cutLine({ count: -1 })],
    ['a fractional count', cutLine({ count: 1.5 })],
    ['an int32 overflow count', cutLine({ count: 2147483648 })],
  ])('fails closed on cut spec with %s', (_case, spec) => {
    expect(decodePlan(plan({ process: 'CutToLength', cutToLengthSpec: spec }))).toBeNull()
  })

  it('keeps the stored slitting lines in their exact order and accepts an optional winding target', () => {
    const decoded = decodePlan(plan({
      slittingSpec: {
        lines: [{ bandWidthMm: '0.001', count: 2147483647 }, { bandWidthMm: '240.5', count: 3 }],
        windingTargetKg: '2000',
      },
    }))

    expect(decoded?.slittingSpec).toEqual({
      lines: [{ bandWidthMm: '0.001', count: 2147483647 }, { bandWidthMm: '240.5', count: 3 }],
      windingTargetKg: '2000',
      netUsableWidthMm: null,
    })
  })

  // Üretim U2-a: the plan-entered net usable width and line speed, the one order, rejections and cancellation.
  it('reads the U2-a plan lifecycle members and binds them to the status', () => {
    const approved = {
      status: 'Approved',
      version: 2,
      approvedByUserId: '99999999-9999-9999-9999-999999999999',
      approvedAtUtc: '2026-11-02T09:00:00.000Z',
    }
    const decoded = decodePlan(plan({
      ...approved,
      lineSpeedMetresPerMinute: '30.5',
      orderId: '88888888-8888-4888-8888-888888888888',
      slittingSpec: { lines: [{ bandWidthMm: '490', count: 2 }], windingTargetKg: null, netUsableWidthMm: '980' },
      rejections: [{
        number: 1, reason: 'Hat hızı yüksek', rejectedByUserId: '99999999-9999-9999-9999-999999999999',
        rejectedAtUtc: '2026-11-02T08:00:00.000Z', planVersion: 2,
      }],
    }))
    expect(decoded?.lineSpeedMetresPerMinute).toBe('30.5')
    expect(decoded?.orderId).toBe('88888888-8888-4888-8888-888888888888')
    expect(decoded?.slittingSpec?.netUsableWidthMm).toBe('980')
    expect(decoded?.rejections).toHaveLength(1)

    const cancellation = {
      reason: 'Sipariş iptal edildi', cancelledByUserId: '99999999-9999-9999-9999-999999999999',
      cancelledAtUtc: '2026-11-02T10:00:00.000Z',
    }
    expect(decodePlan(plan({ status: 'Cancelled', version: 2, cancellation }))?.cancellation).toEqual(cancellation)
    expect(decodePlan(plan({ ...approved, status: 'Cancelled', version: 3, cancellation }))?.status).toBe('Cancelled')
    // A Cancelled plan without its cancellation, a cancellation on a Draft, an order on a Draft are not this contract.
    expect(decodePlan(plan({ status: 'Cancelled', version: 2 }))).toBeNull()
    expect(decodePlan(plan({ cancellation }))).toBeNull()
    expect(decodePlan(plan({ orderId: '88888888-8888-4888-8888-888888888888' }))).toBeNull()
    expect(decodePlan(plan({ lineSpeedMetresPerMinute: '-1' }))).toBeNull()
    expect(decodePlan(plan({ rejections: [{ number: 2, reason: 'x', rejectedByUserId: approved.approvedByUserId,
      rejectedAtUtc: approved.approvedAtUtc, planVersion: 2 }] }))).toBeNull()
  })

  // Üretim U2-b1: the plan-entered process values (API-12).
  it('reads the U2-b1 process spec and refuses any other shape', () => {
    const paint = {
      packageCount: 10, piecesPerPackage: 25, pieceLengthMm: '6000', unitKg: null, perimeterMm: '160.5',
      targetThicknessMm: null, paintDescription: 'Polyester RAL / Akzo', paintColorCode: 'RAL 9016',
    }
    expect(decodePlan(plan({ process: 'Paint', processSpec: paint }))?.processSpec).toEqual(paint)
    // The legacy omission and the server's null are none.
    expect(decodePlan(plan())?.processSpec).toBeNull()
    const { processSpec: _omitted, ...legacy } = plan() as Record<string, unknown>
    expect(decodePlan(legacy)?.processSpec).toBeNull()
    for (const broken of [
      { ...paint, packageCount: 0 },
      { ...paint, piecesPerPackage: 1.5 },
      { ...paint, pieceLengthMm: '-1' },
      { ...paint, perimeterMm: 160 },
      { ...paint, paintDescription: ' padded ' },
      { ...paint, paintColorCode: 'x'.repeat(33) },
      { ...paint, extra: true },
      { packageCount: null, piecesPerPackage: null, pieceLengthMm: null, unitKg: null, perimeterMm: null,
        targetThicknessMm: null, paintDescription: null, paintColorCode: null },
    ]) {
      expect(decodePlan(plan({ processSpec: broken }))).toBeNull()
    }
  })

  it('reads the U2-d preparer as an actor id and refuses any other shape', () => {
    const preparer = '40000000-0000-0000-0000-00000000d001'
    expect(decodePlan(plan({ preparedBy: preparer }))?.preparedBy).toBe(preparer)
    // The legacy omission and the server's null (a plan stored before U2-d) are none.
    expect(decodePlan(plan())?.preparedBy).toBeNull()
    expect(decodePlan(plan({ preparedBy: null }))?.preparedBy).toBeNull()
    for (const broken of ['', ' padded ', 'a\tb', 'x'.repeat(129), 42, {}]) {
      expect(decodePlan(plan({ preparedBy: broken }))).toBeNull()
    }
  })

  it('reads the U2-b sales order link with its revision and refuses any other shape', () => {
    const link = {
      salesOrderId: '50000000-0000-0000-0000-00000000a001',
      salesOrderLineId: '50000000-0000-0000-0000-00000000a002',
      customerPartyId: '50000000-0000-0000-0000-00000000a003',
      customerAccountId: '50000000-0000-0000-0000-00000000a004',
      productId: '50000000-0000-0000-0000-00000000a005',
      lineRevision: 2,
      linkedBy: '40000000-0000-0000-0000-00000000d001',
      linkedAtUtc: '2026-11-11T09:30:00+00:00',
    }
    const linked = decodePlan(plan({ salesOrderLink: link, salesOrderLinkRevision: 1 }))
    expect(linked?.salesOrderLink).toEqual(link)
    expect(linked?.salesOrderLinkRevision).toBe(1)
    // Legacy JSON without the members, and an unlinked plan after a removal, are no link.
    const legacy: Record<string, unknown> = plan()
    delete legacy.salesOrderLink
    delete legacy.salesOrderLinkRevision
    expect(decodePlan(legacy)).toMatchObject({ salesOrderLink: null, salesOrderLinkRevision: 0 })
    expect(decodePlan(plan({ salesOrderLink: null, salesOrderLinkRevision: 2 }))?.salesOrderLinkRevision).toBe(2)
    // A link is never shown with revision 0 (the server's check constraint), nor a broken revision.
    expect(decodePlan(plan({ salesOrderLink: link, salesOrderLinkRevision: 0 }))).toBeNull()
    for (const revision of [-1, 1.5, '1', null]) {
      expect(decodePlan(plan({ salesOrderLinkRevision: revision }))).toBeNull()
    }
    const missing = Object.fromEntries(Object.entries(link).filter(([key]) => key !== 'linkedBy'))
    for (const broken of [
      missing,
      { ...link, extra: true },
      { ...link, salesOrderLineId: 'not-a-guid' },
      { ...link, lineRevision: -1 },
      { ...link, lineRevision: 1.5 },
      { ...link, linkedBy: ' padded ' },
      { ...link, linkedBy: null },
      { ...link, linkedAtUtc: null },
      { ...link, linkedAtUtc: 'yesterday' },
      42,
    ]) {
      expect(decodePlan(plan({ salesOrderLink: broken, salesOrderLinkRevision: 1 }))).toBeNull()
    }
  })

  it('reads the F-010a hand-entered termin as a calendar day with its revision and refuses any other shape', () => {
    const dated = decodePlan(plan({ requestedDueDate: '2026-12-31', dueDateRevision: 1 }))
    expect(dated).toMatchObject({ requestedDueDate: '2026-12-31', dueDateRevision: 1 })
    // Legacy JSON without the members is no termin; a removed termin keeps its revision.
    const legacy: Record<string, unknown> = plan()
    delete legacy.requestedDueDate
    delete legacy.dueDateRevision
    expect(decodePlan(legacy)).toMatchObject({ requestedDueDate: null, dueDateRevision: 0 })
    expect(decodePlan(plan({ requestedDueDate: null, dueDateRevision: 3 }))).toMatchObject({
      requestedDueDate: null,
      dueDateRevision: 3,
    })
    // A termin never comes with revision 0 (CK_Plans_DueDateRevision), nor a broken revision.
    expect(decodePlan(plan({ requestedDueDate: '2026-12-31', dueDateRevision: 0 }))).toBeNull()
    for (const revision of [-1, 1.5, '1', null]) {
      expect(decodePlan(plan({ dueDateRevision: revision }))).toBeNull()
    }
    // Only a real calendar day without a time: never a timestamp, an impossible day or the default day.
    for (const day of ['2026-12-31T00:00:00', '2026-02-29', '2026-13-01', '31.12.2026', '0001-01-01', '', 20261231]) {
      expect(decodePlan(plan({ requestedDueDate: day, dueDateRevision: 1 }))).toBeNull()
    }
    expect(decodePlan(plan({ requestedDueDate: '2028-02-29', dueDateRevision: 1 }))?.requestedDueDate).toBe('2028-02-29')
  })

  it.each([
    ['an empty line list', { lines: [], windingTargetKg: null }],
    ['a zero width', { lines: [{ bandWidthMm: '0', count: 1 }], windingTargetKg: null }],
    ['a numeric width', { lines: [{ bandWidthMm: 150, count: 1 }], windingTargetKg: null }],
    ['a fourth width decimal', { lines: [{ bandWidthMm: '150.0001', count: 1 }], windingTargetKg: null }],
    ['a zero count', { lines: [{ bandWidthMm: '150', count: 0 }], windingTargetKg: null }],
    ['a fractional count', { lines: [{ bandWidthMm: '150', count: 1.5 }], windingTargetKg: null }],
    ['an int32 overflow count', { lines: [{ bandWidthMm: '150', count: 2147483648 }], windingTargetKg: null }],
    ['a zero winding target', { lines: [{ bandWidthMm: '150', count: 1 }], windingTargetKg: '0' }],
  ])('fails closed on slitting spec with %s', (_case, slittingSpec) => {
    expect(decodePlan(plan({ slittingSpec }))).toBeNull()
  })

  it('keeps the captured source and the matching backend calculation on a reopened plan', () => {
    const body = plan({
      inputs: [
        { parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: technicalSnapshot() },
        { parentRollId: 'e0000000-0000-4000-8000-000000000002', plannedKg: '500.5', technicalSnapshot: null },
      ],
      calculation: planCalculation(),
    })

    const decoded = decodePlan(body)

    expect(decoded?.inputs[0].technicalSnapshot).toMatchObject({
      productVersion: '2', thicknessMm: '2', widthMm: '1500', effectiveOn: '2026-09-30',
    })
    expect(decoded?.inputs[1].technicalSnapshot).toBeNull()
    expect(decoded?.calculation?.calculatorVersion).toBe('GDC-PLAN-CALC/1')
  })

  it('accepts snapshot precision and provenance exactly at their domain boundaries', () => {
    const source = technicalSnapshot()
    const snapshot = technicalSnapshot({
      productVersion: 'p'.repeat(128),
      family: { ...source.family, familyCode: 'f'.repeat(64), sourceRevision: 'r'.repeat(64) },
      thicknessMm: '2.001',
      effectiveOn: '2024-02-29',
    })

    expect(decodePlan(plan({
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: snapshot }],
    }))?.inputs[0].technicalSnapshot).toMatchObject({ thicknessMm: '2.001', effectiveOn: '2024-02-29' })
  })

  it('keeps the captured nominal length as the exact server text and an explicit null as absence', () => {
    const decode = (lengthMm: unknown) => decodePlan(plan({
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: technicalSnapshot({ lengthMm }) }],
    }))?.inputs[0].technicalSnapshot

    expect(decode('2500.125')?.lengthMm).toBe('2500.125')
    expect(decode('6000')?.lengthMm).toBe('6000')
    expect(decode('0.001')?.lengthMm).toBe('0.001')
    // Null stays null: not 0, not a cut-line length, not the current Product card.
    expect(decode(null)?.lengthMm).toBeNull()
    expect(decode(null)).toMatchObject({ thicknessMm: '2', widthMm: '1500', lengthMm: null })
  })

  it('does not take the nominal length from the cut lines of the same plan', () => {
    const decoded = decodePlan(plan({
      process: 'CutToLength',
      cutToLengthSpec: cutToLengthSpec(),
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: technicalSnapshot() }],
    }))

    expect(decoded?.cutToLengthSpec?.lines[0].lengthMm).toBe(cutToLengthSpec().lines[0].lengthMm)
    expect(decoded?.inputs[0].technicalSnapshot?.lengthMm).toBeNull()
  })

  it('fails closed on a snapshot without the required lengthMm key', () => {
    const { lengthMm: _omitted, ...withoutLength } = technicalSnapshot()
    expect(decodePlan(plan({
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: withoutLength }],
    }))).toBeNull()
  })

  it.each([
    ['a JSON number', 2500.125],
    ['a boolean', true],
    ['an object', { value: '2500.125' }],
    ['an empty text', ''],
    ['a decimal comma', '2500,125'],
    ['a fourth fraction digit', '2500.1255'],
    ['a trailing fraction zero', '2500.120'],
    ['a leading zero', '02500'],
    ['a sign', '-2500'],
    ['a plus sign', '+2500'],
    ['zero', '0'],
    ['surrounding whitespace', ' 2500 '],
    ['a unit suffix', '2500 mm'],
    ['an exponent', '2.5e3'],
  ])('fails closed on a nominal length that is %s', (_, lengthMm) => {
    expect(decodePlan(plan({
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: technicalSnapshot({ lengthMm }) }],
    }))).toBeNull()
  })

  it('fails closed on an extra snapshot key next to lengthMm', () => {
    expect(decodePlan(plan({
      inputs: [{
        parentRollId: ROLL_1,
        plannedKg: '1000.125',
        technicalSnapshot: { ...technicalSnapshot({ lengthMm: '2500.125' }), nominalLengthMm: '2500.125' },
      }],
    }))).toBeNull()
  })

  it.each([
    ['a real fourth decimal', technicalSnapshot({ thicknessMm: '2.0001' })],
    ['a real fourth decimal in width', technicalSnapshot({ widthMm: '1500.0001' })],
    ['an impossible calendar date', technicalSnapshot({ effectiveOn: '2026-99-99' })],
    ['the domain default calendar date', technicalSnapshot({ effectiveOn: '0001-01-01' })],
    ['an oversized product version', technicalSnapshot({ productVersion: 'p'.repeat(129) })],
    ['an oversized domain code', technicalSnapshot({
      family: { ...technicalSnapshot().family, familyCode: 'f'.repeat(65) },
    })],
    ['a control character in provenance', technicalSnapshot({
      template: { ...technicalSnapshot().template, sourceRevision: 'template\u0001r3' },
    })],
  ])('fails closed on snapshot %s', (_, snapshot) => {
    expect(decodePlan(plan({
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: snapshot }],
    }))).toBeNull()
  })

  it('binds a stored calculation to the enclosing target and exact decimal input sum', () => {
    const target = { basis: 'GoodOutputMass', kg: '900' }
    const calculationTarget = {
      ...target,
      outcome: 'Unavailable',
      targetMinusPlannedInputKg: null,
      missingParameters: ['actualGoodOutputKg'],
    }
    expect(decodePlan(plan({ target, calculation: planCalculation({ target: calculationTarget }) }))).not.toBeNull()

    const exactInputs = [
      { parentRollId: ROLL_1, plannedKg: '0.1', technicalSnapshot: null },
      { parentRollId: 'e0000000-0000-4000-8000-000000000002', plannedKg: '0.2', technicalSnapshot: null },
    ]
    expect(decodePlan(plan({
      inputs: exactInputs,
      calculation: planCalculation({
        plannedInputKg: '0.3',
        rolls: exactInputs.map(({ parentRollId, plannedKg }) => ({ parentRollId, plannedKg, answers: [] })),
      }),
    }))).not.toBeNull()

    expect(decodePlan(plan({ calculation: planCalculation({ target: calculationTarget }) }))).toBeNull()
    expect(decodePlan(plan({ target, calculation: planCalculation({ target: null }) }))).toBeNull()
    expect(decodePlan(plan({
      target,
      calculation: planCalculation({ target: { ...calculationTarget, basis: 'InputMass' } }),
    }))).toBeNull()
    expect(decodePlan(plan({
      target,
      calculation: planCalculation({ target: { ...calculationTarget, kg: '901' } }),
    }))).toBeNull()
    expect(decodePlan(plan({ calculation: planCalculation({ plannedInputKg: '1500.624' }) }))).toBeNull()
  })

  it('fails closed when snapshot company or calculation roll identity drifts from the plan', () => {
    const foreignSnapshot = technicalSnapshot({
      unitKg: { ...technicalSnapshot().unitKg, companyId: 'bbbbbbbb-0000-0000-0000-000000000002' },
    })
    expect(decodePlan(plan({
      inputs: [{ parentRollId: ROLL_1, plannedKg: '1000.125', technicalSnapshot: foreignSnapshot }],
    }))).toBeNull()
    expect(decodePlan(plan({
      calculation: planCalculation({
        rolls: [
          { parentRollId: 'e0000000-0000-4000-8000-000000000099', plannedKg: '1000.125', answers: [] },
          { parentRollId: 'e0000000-0000-4000-8000-000000000002', plannedKg: '500.5', answers: [] },
        ],
      }),
    }))).toBeNull()
  })

  it('reads an approved plan as approved, with both halves of the approval', () => {
    const decoded = decodePlan(
      plan({
        status: 'Approved',
        version: 2,
        approvedByUserId: APPROVER,
        approvedAtUtc: '2026-09-18T09:00:00.000Z',
      }),
    )
    expect(decoded).toMatchObject({
      status: 'Approved',
      version: 2,
      approvedByUserId: APPROVER,
      approvedAtUtc: '2026-09-18T09:00:00.000Z',
    })
  })

  it('accepts a plan with no planned input: an empty list is a shape, not a failure', () => {
    // Fails-closed decoding must not turn "nothing planned yet" into "unreadable".
    expect(decodePlan(plan({ inputs: [] }))?.inputs).toEqual([])
  })

  it.each([
    ['a body that is not an object', 'nope'],
    ['a plan id that is not a guid', plan({ planId: 'nope' })],
    ['a company that is not a guid', plan({ companyId: 42 })],
    ['a status the contract does not have', plan({ status: 'Cancelled' })],
    ['a status of the ORDER contract, which is a different vocabulary', plan({ status: 'Open' })],
    ['a version of zero', plan({ version: 0 })],
    ['a fractional version', plan({ version: 1.5 })],
    ['inputs that are not a list', plan({ inputs: {} })],
    ['a planned kilogram as a number', plan({ inputs: [{ parentRollId: ROLL_1, plannedKg: 10 }] })],
    ['a planned kilogram in the local grammar', plan({ inputs: [{ parentRollId: ROLL_1, plannedKg: '1,5' }] })],
    ['a negative planned kilogram', plan({ inputs: [{ parentRollId: ROLL_1, plannedKg: '-1' }] })],
    ['a planned roll that is not a guid', plan({ inputs: [{ parentRollId: 'nope', plannedKg: '1' }] })],
    ['a half-filled target', plan({ target: { basis: 'GoodOutputMass' } })],
    // Status and both halves of the approval move together on the server (CK_Plans_Approval); any
    // cross-combination would display a contradictory approval state.
    ['an approved status with no approval pair', plan({ status: 'Approved', version: 2 })],
    [
      'a draft status with a complete approval pair',
      plan({ approvedByUserId: APPROVER, approvedAtUtc: '2026-09-18T09:00:00.000Z' }),
    ],
    ['an approver with no instant', plan({ status: 'Approved', approvedByUserId: APPROVER })],
    ['an instant with no approver', plan({ status: 'Approved', approvedAtUtc: '2026-09-18T09:00:00.000Z' })],
    ['an instant that is not a time', plan({ status: 'Approved', approvedByUserId: APPROVER, approvedAtUtc: 'dün' })],
  ])('fails closed on %s', (_case, body) => {
    expect(decodePlan(body)).toBeNull()
  })
})


describe('plan reapproval history', () => {
  it('keeps the first approval and decodes pending reapproval and append-only approval history', () => {
    const body = plan({ status: 'Approved', version: 5, orderId: null, requiresReapproval: true,
      approvedByUserId: APPROVER, approvedAtUtc: '2026-11-01T08:00:00Z',
      reapprovals: [{ number: 1, reapprovedByUserId: APPROVER, reapprovedAtUtc: '2026-11-05T08:00:00Z', planVersion: 4 }] })
    const decoded = decodePlan(body)
    expect(decoded?.requiresReapproval).toBe(true)
    expect(decoded?.approvedAtUtc).toBe('2026-11-01T08:00:00Z')
    expect(decoded?.reapprovals?.[0].planVersion).toBe(4)
    expect(decodePlan({ ...body, status: 'Draft' })).toBeNull()
    expect(decodePlan({ ...body, reapprovals: [{ number: 1, reapprovedByUserId: APPROVER,
      reapprovedAtUtc: '2026-11-05T08:00:00Z', planVersion: 6 }] })).toBeNull()
  })
})
