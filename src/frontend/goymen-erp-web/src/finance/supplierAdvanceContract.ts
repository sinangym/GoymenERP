/**
 * AG-043 (FNS-D144/D157): strict decoders for the supplier advance endpoints — `GET …/supplier-advances/offsets/pending`
 * and the command result of link / approve / reject. Exact key sets from the C# contract (FinanceSupplierAdvanceV1.cs);
 * any extra, missing or mistyped field is `null`. Amounts stay the server's canonical text: the proposed amount and the
 * approved amount are the server's, never computed here.
 */
import { isBoundUuid, isInstant, isOpaqueVersion } from './contract'
import { isPositiveDecimalText } from './decimalText'
import { hasExactKeys } from './wireShape'

export type SupplierAdvanceOffsetStatus = 'Pending' | 'Approved' | 'Rejected'

export interface SupplierAdvanceOffset {
  readonly id: string; readonly companyId: string; readonly paymentId: string; readonly openItemId: string
  readonly invoiceId: string; readonly purchaseOrderId: string; readonly partyId: string; readonly companyAccountId: string
  readonly currencyId: string; readonly proposedAmount: string; readonly status: SupplierAdvanceOffsetStatus
  readonly approvedAmount: string | null; readonly allocationId: string | null; readonly proposedBy: string
  readonly proposedAtUtc: string; readonly decidedBy: string | null; readonly decidedAtUtc: string | null
  readonly decisionReason: string | null; readonly version: string
}
export interface SupplierAdvanceLink {
  readonly companyId: string; readonly paymentId: string; readonly purchaseOrderId: string; readonly purchaseOrderVersion: string
  readonly proformaDocumentId: string | null; readonly partyId: string; readonly companyAccountId: string
  readonly currencyId: string; readonly linkedBy: string; readonly linkedAtUtc: string; readonly version: string
}
export interface SupplierAdvanceCommandResult {
  readonly outcome: string; readonly link: SupplierAdvanceLink | null; readonly offset: SupplierAdvanceOffset | null
  readonly code: string | null; readonly replayed: boolean; readonly correlationId: string | null
}

const OFFSET_FIELDS = ['id', 'companyId', 'paymentId', 'openItemId', 'invoiceId', 'purchaseOrderId', 'partyId',
  'companyAccountId', 'currencyId', 'proposedAmount', 'status', 'approvedAmount', 'allocationId', 'proposedBy',
  'proposedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionReason', 'version'] as const
const LINK_FIELDS = ['companyId', 'paymentId', 'purchaseOrderId', 'purchaseOrderVersion', 'proformaDocumentId', 'partyId',
  'companyAccountId', 'currencyId', 'linkedBy', 'linkedAtUtc', 'version'] as const
const PAGE_FIELDS = ['items'] as const
const RESULT_FIELDS = ['outcome', 'link', 'offset', 'code', 'replayed', 'correlationId'] as const
const STATUSES = ['Pending', 'Approved', 'Rejected'] as const

type Wire = Record<string, unknown>
const record = (value: unknown): value is Wire => typeof value === 'object' && value !== null && !Array.isArray(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const nullable = (value: unknown, valid: (item: unknown) => boolean) => value === null || valid(value)
const sameCompany = (value: unknown, company: string) => isBoundUuid(value) && (value as string).toLowerCase() === company.toLowerCase()
const oneOf = <T extends string>(value: unknown, values: readonly T[]): value is T => typeof value === 'string' && values.includes(value as T)

export function decodeSupplierAdvanceOffset(value: unknown, company: string): SupplierAdvanceOffset | null {
  if (!record(value) || !hasExactKeys(value, OFFSET_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.paymentId) || !isBoundUuid(value.openItemId) || !isBoundUuid(value.invoiceId)
    || !isBoundUuid(value.purchaseOrderId) || !isBoundUuid(value.partyId) || !isBoundUuid(value.companyAccountId)
    || !isBoundUuid(value.currencyId) || !isPositiveDecimalText(value.proposedAmount) || !oneOf(value.status, STATUSES)
    || !nullable(value.approvedAmount, isPositiveDecimalText) || (value.status === 'Approved') !== (value.approvedAmount !== null)
    || !nullable(value.allocationId, isBoundUuid) || (value.status === 'Approved') !== (value.allocationId !== null)
    || !text(value.proposedBy) || !isInstant(value.proposedAtUtc) || !nullable(value.decidedBy, text)
    || !nullable(value.decidedAtUtc, isInstant) || (value.status === 'Pending') !== (value.decidedAtUtc === null)
    || (value.decidedBy === null) !== (value.decidedAtUtc === null) || !nullable(value.decisionReason, text)
    || value.status === 'Rejected' && value.decisionReason === null || !isOpaqueVersion(value.version)) return null
  return value as unknown as SupplierAdvanceOffset
}

export function decodeSupplierAdvanceLink(value: unknown, company: string): SupplierAdvanceLink | null {
  if (!record(value) || !hasExactKeys(value, LINK_FIELDS) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.paymentId) || !isBoundUuid(value.purchaseOrderId) || !text(value.purchaseOrderVersion)
    || !nullable(value.proformaDocumentId, isBoundUuid) || !isBoundUuid(value.partyId) || !isBoundUuid(value.companyAccountId)
    || !isBoundUuid(value.currencyId) || !text(value.linkedBy) || !isInstant(value.linkedAtUtc)
    || !isOpaqueVersion(value.version)) return null
  return value as unknown as SupplierAdvanceLink
}

/** The pending page: every item pending, of this company, ids unique. */
export function decodeSupplierAdvancePendingPage(value: unknown, company: string): readonly SupplierAdvanceOffset[] | null {
  if (!record(value) || !hasExactKeys(value, PAGE_FIELDS) || !Array.isArray(value.items)) return null
  const items = value.items.map(item => decodeSupplierAdvanceOffset(item, company))
  if (items.some(item => item === null || item.status !== 'Pending')) return null
  const decoded = items as SupplierAdvanceOffset[]
  return new Set(decoded.map(item => item.id.toLowerCase())).size === decoded.length ? decoded : null
}

export function decodeSupplierAdvanceCommandResult(value: unknown, company: string): SupplierAdvanceCommandResult | null {
  if (!record(value) || !hasExactKeys(value, RESULT_FIELDS) || !text(value.outcome) || !nullable(value.code, text)
    || typeof value.replayed !== 'boolean' || !nullable(value.correlationId, text)) return null
  const link = value.link === null ? null : decodeSupplierAdvanceLink(value.link, company)
  const offset = value.offset === null ? null : decodeSupplierAdvanceOffset(value.offset, company)
  if (value.link !== null && link === null || value.offset !== null && offset === null) return null
  return { outcome: value.outcome, link, offset, code: value.code as string | null, replayed: value.replayed,
    correlationId: value.correlationId as string | null }
}
