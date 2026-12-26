import { parseDecimalInput } from '../sales/wirePrimitives'
import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'

export const INVOICE_WEIGHT_STATES = ['NotAsked', 'AnswerMissing', 'WeightMissing', 'ApprovalPending', 'Decided'] as const
export const INVOICE_WEIGHT_BASES = ['WholeReceipt', 'EqualWeight', 'DocumentedWeight', 'RemainingWeight', 'Waiting'] as const
export const INVOICE_WEIGHT_SOURCES = ['Document', 'Scale', 'Label'] as const
const KINDS = ['Answer', 'Approve', 'Reject'] as const
export type InvoiceWeightSource = typeof INVOICE_WEIGHT_SOURCES[number]

export interface InvoiceWeightStep {
  readonly stepNo: number; readonly decisionNo: number; readonly kind: typeof KINDS[number]; readonly sameWeight: boolean | null
  readonly documentKg: string | null; readonly scaleKg: string | null; readonly labelKg: string | null; readonly source: InvoiceWeightSource | null
  readonly hasDifference: boolean; readonly reason: string | null; readonly recordedAtUtc: string
}
/** ALS-D162: the weight of an invoice's share of one weighed receipt. All kilograms are the server's text; nothing is computed here. */
export interface InvoiceWeightShare {
  readonly invoiceLineId: string; readonly goodsAcceptanceId: string; readonly goodsAcceptanceLineId: string | null; readonly version: string
  readonly state: typeof INVOICE_WEIGHT_STATES[number]; readonly basis: typeof INVOICE_WEIGHT_BASES[number]
  readonly quantity: string; readonly acceptedQuantity: string; readonly receiptKg: string | null; readonly shareKg: string | null
  readonly equalShareKg: string | null; readonly suggestDifferent: boolean; readonly canDecide: boolean
  /** Why the pending weight cannot be approved now, or why the answer has to be given again. */
  readonly blockedCode: string | null; readonly steps: readonly InvoiceWeightStep[]
  /** Goods that left the receipt before the invoice without a recorded weight. */
  readonly returns: readonly InvoiceReturnWeight[]
}
/** ALS-D159: one such return; `returnedKg` is the approved weight in use. */
export interface InvoiceReturnWeight { readonly adjustmentId: string; readonly version: string; readonly state: 'AnswerMissing' | 'ApprovalPending' | 'Decided'
  readonly quantity: string; readonly returnedKg: string | null; readonly canDecide: boolean; readonly blockedCode: string | null; readonly steps: readonly InvoiceWeightStep[] }
export interface InvoiceWeights { readonly invoiceId: string; readonly invoiceVersion: string; readonly shares: readonly InvoiceWeightShare[] }
export interface InvoiceWeightCommandResponse { readonly weights: InvoiceWeights; readonly isReplay: boolean; readonly originalCorrelationId: string }
export type InvoiceWeightCommand = { readonly action: 'answer'; readonly request: { readonly expectedVersion: string; readonly invoiceLineId: string
  readonly goodsAcceptanceId: string; readonly goodsAcceptanceLineId: string | null; readonly sameWeight: boolean; readonly documentKg: string | null; readonly scaleKg: string | null
  readonly labelKg: string | null; readonly source: InvoiceWeightSource | null; readonly reason: string | null; readonly adjustmentId?: string } }
  | { readonly action: 'decision'; readonly request: { readonly expectedVersion: string; readonly invoiceLineId: string
    readonly goodsAcceptanceId: string; readonly goodsAcceptanceLineId: string | null; readonly approve: boolean; readonly reason: string | null; readonly adjustmentId?: string } }

const STEP = ['stepNo', 'decisionNo', 'kind', 'sameWeight', 'documentKg', 'scaleKg', 'labelKg', 'source', 'hasDifference', 'reason', 'recordedAtUtc'] as const
const SHARE = ['invoiceLineId', 'goodsAcceptanceId', 'goodsAcceptanceLineId', 'version', 'state', 'basis', 'quantity', 'acceptedQuantity', 'receiptKg', 'shareKg', 'equalShareKg',
  'suggestDifferent', 'canDecide', 'blockedCode', 'steps', 'returns'] as const
const RETURN = ['adjustmentId', 'version', 'state', 'quantity', 'returnedKg', 'canDecide', 'blockedCode', 'steps'] as const
function exact<K extends string>(value: unknown, keys: readonly K[]): value is Record<K, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
    && Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
}
const amount = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d{0,14})(?:\.\d{0,5}[1-9])?$/u.test(value)
const amountOrNull = (value: unknown): value is string | null => value === null || amount(value)
const codeOrNull = (value: unknown): value is string | null => value === null || typeof value === 'string' && value !== ''
const among = <T extends string>(value: unknown, names: readonly T[]): value is T => names.some((name) => name === value)
const count = (value: unknown): value is number => typeof value === 'number' && Number.isSafeInteger(value) && value >= 1
const instant = (value: unknown): value is string => typeof value === 'string' && value.length <= 64
  && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/u.test(value) && !Number.isNaN(Date.parse(value))

function step(value: unknown, index: number): value is InvoiceWeightStep {
  if (!exact(value, STEP) || value.stepNo !== index + 1 || !count(value.decisionNo) || !among(value.kind, KINDS)
    || ![value.documentKg, value.scaleKg, value.labelKg].every(amountOrNull) || !(value.source === null || among(value.source, INVOICE_WEIGHT_SOURCES))
    || typeof value.hasDifference !== 'boolean' || !(value.reason === null || typeof value.reason === 'string') || !instant(value.recordedAtUtc)) return false
  return value.kind === 'Answer' ? typeof value.sameWeight === 'boolean' : value.sameWeight === null
}
function share(value: unknown): value is InvoiceWeightShare {
  return exact(value, SHARE) && guid(value.invoiceLineId) && guid(value.goodsAcceptanceId)
    && (value.goodsAcceptanceLineId === null || guid(value.goodsAcceptanceLineId)) && Array.isArray(value.steps) && value.steps.every(step)
    && value.version === String(value.steps.length) && among(value.state, INVOICE_WEIGHT_STATES) && among(value.basis, INVOICE_WEIGHT_BASES)
    && amount(value.quantity) && amount(value.acceptedQuantity) && [value.receiptKg, value.shareKg, value.equalShareKg].every(amountOrNull)
    && typeof value.suggestDifferent === 'boolean' && typeof value.canDecide === 'boolean' && (!value.canDecide || value.state === 'ApprovalPending')
    && codeOrNull(value.blockedCode) && (value.blockedCode === null || value.state === 'ApprovalPending' || value.state === 'AnswerMissing')
    && Array.isArray(value.returns) && value.returns.every(returned) && new Set(value.returns.map((item) => item.adjustmentId)).size === value.returns.length
}
function returned(value: unknown): value is InvoiceReturnWeight {
  return exact(value, RETURN) && guid(value.adjustmentId) && Array.isArray(value.steps) && value.steps.every(step) && value.version === String(value.steps.length)
    && among(value.state, ['AnswerMissing', 'ApprovalPending', 'Decided'] as const) && amount(value.quantity) && amountOrNull(value.returnedKg)
    && (value.state !== 'Decided' || value.returnedKg !== null) && typeof value.canDecide === 'boolean' && codeOrNull(value.blockedCode)
    && (!value.canDecide && value.blockedCode === null || value.state === 'ApprovalPending')
}
/** A receipt without an order is named by its own line too. */
export const invoiceWeightShareKey = (item: InvoiceWeightShare): string => `${item.invoiceLineId}:${item.goodsAcceptanceId}:${item.goodsAcceptanceLineId ?? ''}`
export function decodeInvoiceWeights(value: unknown, invoiceId: string): InvoiceWeights | null {
  return exact(value, ['invoiceId', 'invoiceVersion', 'shares']) && guid(value.invoiceId) && value.invoiceId.toLowerCase() === invoiceId.toLowerCase()
    && version(value.invoiceVersion) && Array.isArray(value.shares) && value.shares.every(share)
    && new Set(value.shares.map(invoiceWeightShareKey)).size === value.shares.length
    ? { invoiceId: value.invoiceId, invoiceVersion: value.invoiceVersion, shares: value.shares } : null
}
export function decodeInvoiceWeightCommand(value: unknown, invoiceId: string, replay: boolean): InvoiceWeightCommandResponse | null {
  if (!exact(value, ['weights', 'isReplay', 'originalCorrelationId']) || value.isReplay !== replay
    || typeof value.originalCorrelationId !== 'string' || value.originalCorrelationId === '') return null
  const weights = decodeInvoiceWeights(value.weights, invoiceId)
  return weights === null ? null : { weights, isReplay: replay, originalCorrelationId: value.originalCorrelationId }
}
export interface PendingInvoiceWeight { readonly invoiceId: string; readonly officialNumber: string; readonly invoiceLineId: string; readonly lineNo: number
  readonly goodsAcceptanceId: string; readonly goodsAcceptanceLineId: string | null; readonly adjustmentId: string | null; readonly enteredAtUtc: string; readonly ownEntry: boolean; readonly blockedCode: string | null }
export interface PendingInvoiceWeights { readonly truncated: boolean; readonly items: readonly PendingInvoiceWeight[] }
const PENDING = ['invoiceId', 'officialNumber', 'invoiceLineId', 'lineNo', 'goodsAcceptanceId', 'goodsAcceptanceLineId', 'adjustmentId', 'enteredAtUtc', 'ownEntry', 'blockedCode'] as const
function pendingWeight(value: unknown): value is PendingInvoiceWeight {
  return exact(value, PENDING) && guid(value.invoiceId) && typeof value.officialNumber === 'string' && value.officialNumber !== '' && guid(value.invoiceLineId)
    && count(value.lineNo) && guid(value.goodsAcceptanceId) && (value.goodsAcceptanceLineId === null || guid(value.goodsAcceptanceLineId))
    && (value.adjustmentId === null || guid(value.adjustmentId)) && instant(value.enteredAtUtc) && typeof value.ownEntry === 'boolean' && codeOrNull(value.blockedCode)
}
export function decodePendingInvoiceWeights(value: unknown): PendingInvoiceWeights | null {
  return exact(value, ['truncated', 'items']) && typeof value.truncated === 'boolean' && Array.isArray(value.items) && value.items.every(pendingWeight)
    && new Set(value.items.map(pendingWeightKey)).size === value.items.length ? { truncated: value.truncated, items: value.items } : null
}
export const pendingWeightKey = (item: PendingInvoiceWeight): string => [item.invoiceId, item.invoiceLineId, item.goodsAcceptanceId, item.goodsAcceptanceLineId ?? '', item.adjustmentId ?? ''].join(':')
/** Canonical kilogram text of what was typed (at most three decimals), null when empty and undefined when it is not a weight. */
export function weightText(typed: string): string | null | undefined {
  if (typed.trim() === '') return null
  // "12.500" may be meant as 12500 or 12,5: refused, never guessed.
  const read = parseDecimalInput(typed)
  if (!read.ok) return undefined
  const text = read.value
  if (!/^(?:0|[1-9]\d{0,11})(?:\.\d{1,3})?$/u.test(text)) return undefined
  return text === '0' ? undefined : text
}
