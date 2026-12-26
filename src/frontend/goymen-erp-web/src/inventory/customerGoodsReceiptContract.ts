import { isDateOnly, isPositiveDecimalString, isReferenceId, isVersionString } from '../sales/wirePrimitives'

/**
 * URT-D38 (AG-042): the wire contract of a customer goods receipt. Everything is `unknown` until decoded; a missing,
 * extra or mistyped member makes the whole answer null, never a partial value.
 */
export interface CustomerReceiptLineRequest {
  readonly labelCode: string
  readonly productId: string
  readonly productVersion: string
  readonly quantityKg: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly pieceCount: number | null
}

export interface CustomerReceiptRequest {
  readonly receiptId: string
  readonly ownerPartyId: string
  readonly ownerCompanyAccountId: string
  readonly locationId: string
  readonly receivedOn: string
  readonly documentNumber: string | null
  readonly documentDate: string | null
  readonly weighingTicketNumber: string | null
  readonly note: string | null
  /** The waiting record this receipt completes, or null. */
  readonly arrivalId: string | null
  readonly lines: readonly CustomerReceiptLineRequest[]
}

export interface CustomerArrivalRequest {
  readonly arrivalId: string
  readonly ownerPartyId: string
  readonly ownerCompanyAccountId: string
  readonly locationId: string
  readonly arrivedAtUtc: string
  readonly temporaryReference: string
  readonly documentMissing: boolean
  readonly weighingMissing: boolean
  readonly responsiblePerson: string
  readonly declaredKg: string | null
  readonly note: string | null
}

/** Goods waiting for their papers: not stock. `receiptId` is the one receipt that completed them. */
export interface CustomerArrival extends CustomerArrivalRequest {
  readonly companyId: string
  readonly ownerCode: string | null
  readonly ownerName: string | null
  readonly locationCode: string | null
  readonly locationName: string | null
  readonly recordedAtUtc: string
  readonly receiptId: string | null
}

export interface CustomerArrivalList {
  readonly companyId: string
  readonly items: readonly CustomerArrival[]
  readonly windowFull: boolean
}

export interface CustomerReceiptReversal {
  readonly movementId: string
  readonly reason: string
  readonly reversedAtUtc: string
}

export interface CustomerReceiptLine {
  readonly lineId: string
  readonly labelId: string
  readonly labelCode: string
  readonly labelVersion: string
  readonly productId: string
  readonly productCode: string
  readonly productName: string
  readonly heatNumber: string | null
  readonly coilNumber: string | null
  readonly quantityKg: string
  readonly pieceCount: number | null
  readonly reversal: CustomerReceiptReversal | null
}

export interface CustomerReceipt {
  readonly receiptId: string
  readonly companyId: string
  readonly ownerPartyId: string
  readonly ownerCompanyAccountId: string
  readonly ownerCode: string | null
  readonly ownerName: string | null
  readonly locationId: string
  readonly locationCode: string | null
  readonly locationName: string | null
  readonly receivedOn: string
  readonly documentNumber: string
  readonly documentDate: string
  readonly weighingTicketNumber: string
  readonly note: string | null
  readonly recordedAtUtc: string
  readonly totalKg: string
  readonly lines: readonly CustomerReceiptLine[]
}

export interface CustomerReceiptSummary {
  readonly receiptId: string
  readonly ownerPartyId: string
  readonly ownerCode: string | null
  readonly ownerName: string | null
  readonly receivedOn: string
  readonly documentNumber: string
  readonly lineCount: number
  readonly reversedLineCount: number
  readonly totalKg: string
  readonly recordedAtUtc: string
}

export interface CustomerReceiptList {
  readonly companyId: string
  readonly items: readonly CustomerReceiptSummary[]
  readonly windowFull: boolean
}

type Json = Readonly<Record<string, unknown>>
type Check = (value: unknown) => boolean

const text: Check = (value) => typeof value === 'string' && value.trim().length > 0
const count: Check = (value) => Number.isInteger(value) && (value as number) >= 0
const pieces: Check = (value) => Number.isInteger(value) && (value as number) > 0
const instant: Check = (value) => typeof value === 'string' && value.length <= 64
  && /^\d{4}-\d{2}-\d{2}T.*(?:Z|[+-]\d{2}:\d{2})$/.test(value) && !Number.isNaN(Date.parse(value))
const optional = (check: Check): Check => (value) => value === null || check(value)

function shaped(value: unknown, shape: Readonly<Record<string, Check>>): Json | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const source = value as Json
  const names = Object.keys(shape)
  return Object.keys(source).length === names.length
    && names.every((name) => Object.hasOwn(source, name) && shape[name]!(source[name])) ? source : null
}

const REVERSAL = { movementId: isReferenceId, reason: text, reversedAtUtc: instant }
const LINE = {
  lineId: isReferenceId, labelId: isReferenceId, labelCode: text, labelVersion: isVersionString,
  productId: isReferenceId, productCode: text, productName: text, heatNumber: optional(text), coilNumber: optional(text),
  quantityKg: isPositiveDecimalString, pieceCount: optional(pieces),
  reversal: optional((value) => shaped(value, REVERSAL) !== null),
}
const RECEIPT = {
  receiptId: isReferenceId, companyId: isReferenceId, ownerPartyId: isReferenceId, ownerCompanyAccountId: isReferenceId,
  ownerCode: optional(text), ownerName: optional(text), locationId: isReferenceId, locationCode: optional(text),
  locationName: optional(text), receivedOn: isDateOnly, documentNumber: text, documentDate: isDateOnly,
  weighingTicketNumber: text, note: optional(text), recordedAtUtc: instant, totalKg: isPositiveDecimalString,
  lines: (value: unknown) => Array.isArray(value) && value.length > 0 && value.every((line) => shaped(line, LINE) !== null)
    && new Set(value.map((line: { lineId: string }) => line.lineId)).size === value.length,
}
const SUMMARY = {
  receiptId: isReferenceId, ownerPartyId: isReferenceId, ownerCode: optional(text), ownerName: optional(text),
  receivedOn: isDateOnly, documentNumber: text, lineCount: pieces, reversedLineCount: count,
  totalKg: isPositiveDecimalString, recordedAtUtc: instant,
}
const LIST = {
  companyId: isReferenceId, windowFull: (value: unknown) => typeof value === 'boolean',
  items: (value: unknown) => Array.isArray(value) && value.every((item) => {
    const row = shaped(item, SUMMARY)
    return row !== null && (row.reversedLineCount as number) <= (row.lineCount as number)
  }),
}
const REQUEST_LINE = {
  labelCode: text, productId: isReferenceId, productVersion: text, quantityKg: isPositiveDecimalString,
  heatNumber: optional(text), coilNumber: optional(text), pieceCount: optional(pieces),
}
const REQUEST = {
  receiptId: isReferenceId, ownerPartyId: isReferenceId, ownerCompanyAccountId: isReferenceId, locationId: isReferenceId,
  receivedOn: isDateOnly, documentNumber: optional(text), documentDate: optional(isDateOnly),
  weighingTicketNumber: optional(text), note: optional(text), arrivalId: optional(isReferenceId),
  lines: (value: unknown) => Array.isArray(value) && value.length > 0 && value.every((line) => shaped(line, REQUEST_LINE) !== null),
}

const flag: Check = (value) => typeof value === 'boolean'
const ARRIVAL_REQUEST = {
  arrivalId: isReferenceId, ownerPartyId: isReferenceId, ownerCompanyAccountId: isReferenceId, locationId: isReferenceId,
  arrivedAtUtc: instant, temporaryReference: text, documentMissing: flag, weighingMissing: flag, responsiblePerson: text,
  declaredKg: optional(isPositiveDecimalString), note: optional(text),
}
const ARRIVAL = {
  ...ARRIVAL_REQUEST, companyId: isReferenceId, ownerCode: optional(text), ownerName: optional(text), locationCode: optional(text),
  locationName: optional(text), recordedAtUtc: instant, receiptId: optional(isReferenceId),
}

/** A record that misses no paper would not be waiting: malformed. */
function arrivalLike(value: unknown, shape: Readonly<Record<string, Check>>): boolean {
  const row = shaped(value, shape)
  return row !== null && (row.documentMissing === true || row.weighingMissing === true)
}

export function decodeCustomerArrival(value: unknown): CustomerArrival | null {
  return arrivalLike(value, ARRIVAL) ? value as CustomerArrival : null
}

/** The waiting list holds only goods that still wait. */
export function decodeCustomerArrivalList(value: unknown): CustomerArrivalList | null {
  return shaped(value, { companyId: isReferenceId, windowFull: flag, items: (items) => Array.isArray(items)
    && items.every((item: unknown) => decodeCustomerArrival(item)?.receiptId === null) }) as unknown as CustomerArrivalList | null
}

export function isCustomerArrivalRequest(value: unknown): value is CustomerArrivalRequest {
  return arrivalLike(value, ARRIVAL_REQUEST)
}

export function decodeCustomerReceipt(value: unknown): CustomerReceipt | null {
  return shaped(value, RECEIPT) as unknown as CustomerReceipt | null
}

export function decodeCustomerReceiptList(value: unknown): CustomerReceiptList | null {
  return shaped(value, LIST) as unknown as CustomerReceiptList | null
}

/** A stored attempt is resent only when it is exactly a request this form builds. */
export function isCustomerReceiptRequest(value: unknown): value is CustomerReceiptRequest {
  return shaped(value, REQUEST) !== null
}
