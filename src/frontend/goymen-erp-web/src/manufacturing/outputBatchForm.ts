/**
 * The form of a list of outputs and the one place that turns it into the command. The roll, time, place and stock state are the
 * list's; class, plan line, product, label code, kilograms and pieces are the row's. Nothing is converted: pieces never come
 * from kilograms.
 */
import { parseQuantityInput, type QuantityInputError } from '../sales/wirePrimitives'
import { newCommandId } from './commandId'
import {
  DEFAULT_OUTPUT_CLASS,
  DEFAULT_REMNANT_CLASSIFICATION,
  countsPieces,
  outputLineKey,
  parsePieceCount,
  type InventoryOutputClass,
  type ManufacturingOutputLineReference,
  type ManufacturingOutputProductCandidate,
  type OutputAccountClass,
  type OutputBatchRowSnapshot,
  type RemnantClassification,
} from './contract'
import type { OutputOwnershipSnapshot } from './issuedOwnership'
import { OUTPUT_BATCH_TEXT as T } from './outputBatchText'
import { cleanOptional, documentLines } from './outputFormValues'
import { parseMeasuredWidth } from './outputWidthValue'

export interface OutputBatchRow {
  /** Only the screen's row identity; never sent. */
  readonly key: string
  readonly outputClass: InventoryOutputClass
  readonly outputLine: string
  readonly product: ManufacturingOutputProductCandidate | null
  readonly labelCode: string
  readonly coilNumber: string
  readonly kg: string
  readonly pieceCount: string
  /** URT-D124: the measured width of a slit roll; empty sends none. */
  readonly widthMm: string
}

export interface OutputBatchForm {
  readonly parentRollId: string
  /** `datetime-local` value, read as the browser's local time and sent as UTC. */
  readonly occurredAt: string
  readonly locationId: string
  readonly initialBlock: '' | 'Free' | 'Blocked'
  readonly accountClass: '' | OutputAccountClass
  readonly remnantClassification: RemnantClassification
  readonly heatNumber: string
  readonly requiredDocuments: string
  readonly rows: readonly OutputBatchRow[]
}

/** A new row starts with the product of the row before it: a slit order often gives the same product several times. */
export function newOutputBatchRow(previous?: OutputBatchRow): OutputBatchRow {
  return {
    key: newCommandId(), outputClass: DEFAULT_OUTPUT_CLASS, outputLine: '', product: previous?.product ?? null,
    labelCode: '', coilNumber: '', kg: '', pieceCount: '', widthMm: '',
  }
}

export function emptyOutputBatchForm(): OutputBatchForm {
  return {
    parentRollId: '', occurredAt: '', locationId: '', initialBlock: '', accountClass: '',
    remnantClassification: DEFAULT_REMNANT_CLASSIFICATION, heatNumber: '', requiredDocuments: '',
    rows: [newOutputBatchRow()],
  }
}

/** The plan lines a row of this class can be declared on, as on the single output form. */
export function selectableOutputLines(
  lines: readonly ManufacturingOutputLineReference[],
  outputClass: InventoryOutputClass,
): readonly ManufacturingOutputLineReference[] {
  const detailed = lines.some((line) => line.kind !== 'ClassLine')
  return lines.filter((line) => outputClass === 'GoodProduct' && detailed ? line.kind !== 'ClassLine' : line.kind === 'ClassLine')
}

const KG_ERROR: Record<QuantityInputError, string> = {
  required: T.kgRequired,
  invalid: T.kgInvalid,
  'ambiguous-separator': T.kgAmbiguous,
  'not-positive': T.kgNotPositive,
}

/** The rows as the command carries them, or every row's own errors by row number. */
export function readOutputBatchRows(
  form: OutputBatchForm,
  lines: readonly ManufacturingOutputLineReference[],
  context: { readonly occurredAtUtc: string; readonly labelVersion: string; readonly ownership: OutputOwnershipSnapshot; readonly slitting?: boolean },
): { readonly rows: readonly OutputBatchRowSnapshot[]; readonly errors: readonly string[] } {
  const errors: string[] = []
  const codes = new Map<string, number>()
  const rows: OutputBatchRowSnapshot[] = []
  form.rows.forEach((row, index) => {
    const number = index + 1
    const refuse = (message: string) => errors.push(T.rowError(number, message))
    const selectable = selectableOutputLines(lines, row.outputClass)
    const outputLine = selectable.find((line) => outputLineKey(line) === row.outputLine)
    if (selectable.length > 0 && outputLine === undefined) refuse(T.outputLineRequired)
    if (row.product === null) refuse(T.productRequired)
    const kg = parseQuantityInput(row.kg)
    if (!kg.ok) refuse(KG_ERROR[kg.error])
    const counted = countsPieces(row.product?.pieceCounting)
    const pieceCount = counted ? parsePieceCount(row.pieceCount, 1) : null
    if (pieceCount === undefined) refuse(T.pieceCountInvalid)
    else if (counted && pieceCount === null) refuse(T.pieceCountRequired)
    const width = parseMeasuredWidth(context.slitting === true && row.outputClass !== 'Scrap' ? row.widthMm : '')
    if (!width.ok) refuse(width.error)
    const labelCode = cleanOptional(row.labelCode)
    if (labelCode !== null) {
      const first = codes.get(labelCode)
      if (first !== undefined) refuse(T.labelCodeRepeated(first))
      else codes.set(labelCode, number)
    }
    if (!kg.ok || !width.ok || row.product === null) return
    rows.push({
      kind: 'outputs',
      factId: newCommandId(),
      movementId: newCommandId(),
      lotId: newCommandId(),
      labelId: newCommandId(),
      parentRollId: form.parentRollId,
      expectedParentLabelVersion: context.labelVersion,
      occurredAtUtc: context.occurredAtUtc,
      kg: kg.value,
      outputClass: row.outputClass,
      ...(outputLine === undefined ? {} : { outputLine }),
      remnantClassification: row.outputClass === 'UsableRemnant' ? form.remnantClassification : null,
      ...(form.accountClass === '' || row.outputClass === 'Scrap' || context.ownership.ownerKind !== 'Company'
        ? {} : { accountClass: form.accountClass }),
      productId: row.product.productId,
      expectedProductVersion: row.product.productVersion,
      labelCode,
      heatNumber: cleanOptional(form.heatNumber),
      coilNumber: cleanOptional(row.coilNumber),
      requiredDocuments: documentLines(form.requiredDocuments),
      ...context.ownership,
      locationId: form.locationId,
      initialBlock: form.initialBlock as 'Free' | 'Blocked',
      ...(pieceCount == null ? {} : { pieceCount }),
      ...(width.value === null ? {} : { widthMm: width.value }),
    })
  })
  return { rows, errors }
}
