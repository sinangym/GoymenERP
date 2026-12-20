/**
 * İP-17 K1c — Mikro aktarım wire decoders (`AccountingEndpoints.MikroExport.cs`, `AccountingMikroExportV1.cs`).
 *
 * Every response is `unknown` until decoded; a decoder answers the typed value or `null` (fail closed): exact key sets,
 * canonical versions, real dates, enums by explicit check. Amounts stay strings; the screen computes nothing.
 */

import { exactKeys } from './exactKeys'
import { receiptDetailPath } from '../finance/capabilities'

export const MIKRO_ROW_STATUSES = ['Ready', 'Queued', 'InFile', 'InMikro', 'Rejected'] as const
export type MikroRowStatus = (typeof MIKRO_ROW_STATUSES)[number]

export const MIKRO_QUEUE_REASONS = [
  'source_kind_unclassified',
  'owner_undefined',
  'owner_is_mikro',
  'owner_not_effective',
  'account_plan_missing',
  'account_unmapped',
  'counterparty_code_missing',
  'counterparty_unresolved',
  'original_not_in_mikro',
  'counterparty_role_undetermined',
] as const
export type MikroQueueReason = (typeof MIKRO_QUEUE_REASONS)[number]

export const MIKRO_RESOLUTIONS = ['counterparty-code', 'account-plan', 'owner-table', 'kept-in-mikro', 'wait-original', 'none'] as const
export type MikroResolution = (typeof MIKRO_RESOLUTIONS)[number]

export interface MikroRow {
  readonly journalId: string
  readonly sourceKind: string
  readonly journalKind: 'Original' | 'Reversal' | 'Correction'
  readonly linkedJournalId: string | null
  readonly accountingDate: string
  readonly status: MikroRowStatus
  readonly queueReason: MikroQueueReason | null
  readonly batchId: string | null
  readonly mikroVoucherNo: string | null
  readonly rejectionReason: string | null
  readonly version: string
  readonly updatedAtUtc: string
}

export interface MikroSourceRef {
  readonly postingPurpose: string
  readonly sourceId: string
  readonly documentKind: string | null
  readonly documentNo: string | null
  /** İP-17 K1d (Sinan S7): the kind the active package names for a non-invoice source; null when it names none. */
  readonly sourceKind: string | null
}

export interface MikroPartyRef {
  readonly partyId: string
  readonly role: 'sales' | 'purchase' | null
}

export interface MikroAccountRef {
  readonly accountId: string
  readonly code: string | null
  readonly name: string | null
}

export interface MikroRowDetail {
  readonly row: MikroRow
  readonly resolution: MikroResolution | null
  readonly source: MikroSourceRef
  readonly partyVisible: boolean
  readonly party: MikroPartyRef | null
  readonly accountsVisible: boolean
  readonly accounts: readonly MikroAccountRef[]
}

export interface MikroRowDetailPage {
  readonly items: readonly MikroRowDetail[]
  readonly nextOffset: number | null
}

export interface MikroPrepareResult {
  readonly created: number
  readonly ready: number
  readonly queued: number
  readonly reevaluated: number
  readonly hasMore: boolean
  readonly nextAfterJournalId: string | null
}

export interface MikroCanonicalLine {
  readonly lineNumber: number
  readonly accountCode: string
  readonly debit: string
  readonly credit: string
  readonly counterpartyMikroCode: string | null
  readonly description: string
}

export interface MikroCanonicalEntry {
  readonly journalId: string
  readonly voucherKind: string
  readonly accountingDate: string
  readonly sourceKind: string
  readonly sourceDocumentNo: string | null
  readonly lines: readonly MikroCanonicalLine[]
}

export interface MikroBatch {
  readonly batchId: string
  readonly contractVersion: string
  readonly canonicalSha256: string
  readonly entryCount: number
  readonly createdBy: string
  readonly createdAtUtc: string
  readonly entries: readonly MikroCanonicalEntry[]
}

const ROW_KEYS = ['journalId', 'sourceKind', 'journalKind', 'linkedJournalId', 'accountingDate', 'status', 'queueReason', 'batchId',
  'mikroVoucherNo', 'rejectionReason', 'version', 'updatedAtUtc'] as const
const DETAIL_KEYS = ['row', 'resolution', 'source', 'partyVisible', 'party', 'accountsVisible', 'accounts'] as const
const SOURCE_KEYS = ['postingPurpose', 'sourceId', 'documentKind', 'documentNo', 'sourceKind'] as const
const PARTY_KEYS = ['partyId', 'role'] as const
const ACCOUNT_KEYS = ['accountId', 'code', 'name'] as const
const PAGE_KEYS = ['items', 'nextOffset'] as const
const PREPARE_KEYS = ['created', 'ready', 'queued', 'reevaluated', 'hasMore', 'nextAfterJournalId'] as const
const BATCH_KEYS = ['batchId', 'contractVersion', 'canonicalSha256', 'entryCount', 'createdBy', 'createdAtUtc', 'document'] as const
const DOCUMENT_KEYS = ['contractVersion', 'companyId', 'batchId', 'entries'] as const
const ENTRY_KEYS = ['journalId', 'voucherKind', 'linkedJournalId', 'sourceKind', 'transactionDate', 'accountingDate', 'description',
  'sourceDocumentNo', 'functionalCurrencyId', 'documentCurrencyId', 'exchangeRate', 'lines'] as const
const LINE_KEYS = ['lineNumber', 'accountCode', 'debit', 'credit', 'counterpartyMikroCode', 'description'] as const

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const VERSION = /^[1-9]\d{0,18}$/
const DATE = /^(\d{4})-(\d{2})-(\d{2})$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
const AMOUNT = /^-?\d+(\.\d+)?$/
const SHA = /^[0-9a-f]{64}$/

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as Record<string, unknown>) : null

const guid = (value: unknown): value is string =>
  typeof value === 'string' && GUID.test(value) && value !== '00000000-0000-0000-0000-000000000000'
const nullableGuid = (value: unknown): value is string | null => value === null || guid(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.length > 0
const nullableText = (value: unknown): value is string | null => value === null || text(value)
const canonicalVersion = (value: unknown): value is string =>
  typeof value === 'string' && VERSION.test(value) && BigInt(value) <= 9223372036854775807n
const count = (value: unknown): value is number => typeof value === 'number' && Number.isSafeInteger(value) && value >= 0
const instant = (value: unknown): value is string => typeof value === 'string' && value.length <= 64 && INSTANT.test(value)

function dateOnly(value: unknown): value is string {
  if (typeof value !== 'string') return false
  const match = DATE.exec(value)
  if (match === null) return false
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])]
  const date = new Date(Date.UTC(year, month - 1, day))
  return date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day
}

const oneOf = <T extends string>(values: readonly T[], value: unknown): value is T =>
  typeof value === 'string' && (values as readonly string[]).includes(value)

function list<T>(value: unknown, decode: (item: unknown) => T | null): readonly T[] | null {
  if (!Array.isArray(value)) return null
  const out: T[] = []
  for (const item of value) {
    const decoded = decode(item)
    if (decoded === null) return null
    out.push(decoded)
  }
  return out
}

export function decodeMikroRow(value: unknown): MikroRow | null {
  const row = record(value)
  if (row === null || !exactKeys(row, ROW_KEYS)) return null
  if (!guid(row.journalId) || typeof row.sourceKind !== 'string' || !oneOf(['Original', 'Reversal', 'Correction'] as const, row.journalKind)
    || !nullableGuid(row.linkedJournalId) || !dateOnly(row.accountingDate) || !oneOf(MIKRO_ROW_STATUSES, row.status)
    || !(row.queueReason === null || oneOf(MIKRO_QUEUE_REASONS, row.queueReason)) || !nullableGuid(row.batchId)
    || !nullableText(row.mikroVoucherNo) || !nullableText(row.rejectionReason) || !canonicalVersion(row.version)
    || !instant(row.updatedAtUtc)) return null
  // A queued row carries exactly one reason, any other none.
  if ((row.status === 'Queued') !== (row.queueReason !== null)) return null
  return {
    journalId: row.journalId, sourceKind: row.sourceKind, journalKind: row.journalKind, linkedJournalId: row.linkedJournalId,
    accountingDate: row.accountingDate, status: row.status, queueReason: row.queueReason, batchId: row.batchId,
    mikroVoucherNo: row.mikroVoucherNo, rejectionReason: row.rejectionReason, version: row.version, updatedAtUtc: row.updatedAtUtc,
  }
}

function decodeAccount(value: unknown): MikroAccountRef | null {
  const account = record(value)
  if (account === null || !exactKeys(account, ACCOUNT_KEYS) || !guid(account.accountId) || !nullableText(account.code)
    || !nullableText(account.name)) return null
  return { accountId: account.accountId, code: account.code, name: account.name }
}

export function decodeMikroRowDetail(value: unknown): MikroRowDetail | null {
  const detail = record(value)
  if (detail === null || !exactKeys(detail, DETAIL_KEYS)) return null
  const row = decodeMikroRow(detail.row)
  const source = record(detail.source)
  if (row === null || source === null || !exactKeys(source, SOURCE_KEYS) || !text(source.postingPurpose) || !guid(source.sourceId)
    || !nullableText(source.documentKind) || !nullableText(source.documentNo) || !nullableText(source.sourceKind)) return null
  if (!(detail.resolution === null || oneOf(MIKRO_RESOLUTIONS, detail.resolution))) return null
  // The resolution is the queued reason's: present exactly for a queued row.
  if ((row.status === 'Queued') !== (detail.resolution !== null)) return null
  if (typeof detail.partyVisible !== 'boolean' || typeof detail.accountsVisible !== 'boolean') return null
  let party: MikroPartyRef | null = null
  if (detail.party !== null) {
    const raw = record(detail.party)
    if (!detail.partyVisible || raw === null || !exactKeys(raw, PARTY_KEYS) || !guid(raw.partyId)
      || !(raw.role === null || oneOf(['sales', 'purchase'] as const, raw.role))) return null
    party = { partyId: raw.partyId, role: raw.role }
  }
  const accounts = list(detail.accounts, decodeAccount)
  if (accounts === null || (!detail.accountsVisible && accounts.length > 0)) return null
  return {
    row, resolution: detail.resolution, partyVisible: detail.partyVisible, party, accountsVisible: detail.accountsVisible, accounts,
    source: { postingPurpose: source.postingPurpose, sourceId: source.sourceId, documentKind: source.documentKind, documentNo: source.documentNo,
      sourceKind: source.sourceKind },
  }
}

/** A page of one status: every row must carry that status (a foreign status is not this answer). */
export function decodeMikroRowDetailPage(value: unknown, status: MikroRowStatus): MikroRowDetailPage | null {
  const page = record(value)
  if (page === null || !exactKeys(page, PAGE_KEYS)) return null
  const items = list(page.items, decodeMikroRowDetail)
  if (items === null || items.some(item => item.row.status !== status)) return null
  if (!(page.nextOffset === null || (count(page.nextOffset) && page.nextOffset > 0))) return null
  const ids = new Set(items.map(item => item.row.journalId))
  if (ids.size !== items.length) return null
  return { items, nextOffset: page.nextOffset }
}

/** One row by its journal: the answer must be that journal. */
export function decodeMikroRowDetailFor(value: unknown, journalId: string): MikroRowDetail | null {
  const detail = decodeMikroRowDetail(value)
  return detail !== null && detail.row.journalId.toLowerCase() === journalId.toLowerCase() ? detail : null
}

/** The re-evaluated row: the same journal, still open (Ready or Queued). */
export function decodeReevaluatedRow(value: unknown, journalId: string): MikroRow | null {
  const row = decodeMikroRow(value)
  return row !== null && row.journalId.toLowerCase() === journalId.toLowerCase() && (row.status === 'Ready' || row.status === 'Queued')
    ? row
    : null
}

export function decodeMikroPrepareResult(value: unknown): MikroPrepareResult | null {
  const result = record(value)
  if (result === null || !exactKeys(result, PREPARE_KEYS) || !count(result.created) || !count(result.ready) || !count(result.queued)
    || !count(result.reevaluated) || typeof result.hasMore !== 'boolean' || !nullableGuid(result.nextAfterJournalId)) return null
  return {
    created: result.created, ready: result.ready, queued: result.queued, reevaluated: result.reevaluated, hasMore: result.hasMore,
    nextAfterJournalId: result.nextAfterJournalId,
  }
}

function decodeLine(value: unknown): MikroCanonicalLine | null {
  const line = record(value)
  if (line === null || !exactKeys(line, LINE_KEYS) || !count(line.lineNumber) || !text(line.accountCode)
    || typeof line.debit !== 'string' || !AMOUNT.test(line.debit) || typeof line.credit !== 'string' || !AMOUNT.test(line.credit)
    || !nullableText(line.counterpartyMikroCode) || typeof line.description !== 'string') return null
  return {
    lineNumber: line.lineNumber, accountCode: line.accountCode, debit: line.debit, credit: line.credit,
    counterpartyMikroCode: line.counterpartyMikroCode, description: line.description,
  }
}

function decodeEntry(value: unknown): MikroCanonicalEntry | null {
  const entry = record(value)
  if (entry === null || !exactKeys(entry, ENTRY_KEYS) || !guid(entry.journalId) || !text(entry.voucherKind)
    || !nullableGuid(entry.linkedJournalId) || !text(entry.sourceKind) || !dateOnly(entry.transactionDate)
    || !dateOnly(entry.accountingDate) || typeof entry.description !== 'string' || !nullableText(entry.sourceDocumentNo)
    || !guid(entry.functionalCurrencyId) || !nullableGuid(entry.documentCurrencyId) || !nullableText(entry.exchangeRate)) return null
  const lines = list(entry.lines, decodeLine)
  if (lines === null || lines.length === 0) return null
  return {
    journalId: entry.journalId, voucherKind: entry.voucherKind, accountingDate: entry.accountingDate, sourceKind: entry.sourceKind,
    sourceDocumentNo: entry.sourceDocumentNo, lines,
  }
}

/** A batch of the active company, by its id. */
export function decodeMikroBatch(value: unknown, companyId: string, batchId: string): MikroBatch | null {
  const batch = record(value)
  if (batch === null || !exactKeys(batch, BATCH_KEYS) || !guid(batch.batchId) || !text(batch.contractVersion)
    || typeof batch.canonicalSha256 !== 'string' || !SHA.test(batch.canonicalSha256) || !count(batch.entryCount)
    || !guid(batch.createdBy) || !instant(batch.createdAtUtc)) return null
  const document = record(batch.document)
  if (document === null || !exactKeys(document, DOCUMENT_KEYS) || document.contractVersion !== batch.contractVersion
    || !guid(document.companyId) || document.companyId.toLowerCase() !== companyId.toLowerCase()
    || document.batchId !== batch.batchId || batch.batchId.toLowerCase() !== batchId.toLowerCase()) return null
  const entries = list(document.entries, decodeEntry)
  if (entries === null || entries.length !== batch.entryCount) return null
  return {
    batchId: batch.batchId, contractVersion: batch.contractVersion, canonicalSha256: batch.canonicalSha256, entryCount: batch.entryCount,
    createdBy: batch.createdBy, createdAtUtc: batch.createdAtUtc, entries,
  }
}

/** The refused row of a batch: `rows[i].journalId` / `rows[i].expectedVersion` → i (null when the field names no row). */
export function refusedRowIndex(field: string | null): number | null {
  if (field === null) return null
  const match = /^rows\[(\d{1,3})\]\./.exec(field)
  return match === null ? null : Number(match[1])
}

/**
 * The completion target the viewer may open, or null (the action is then not shown). Only the Cari card's Mikro code control
 * is an authorized path today; account-plan has no package preparation screen (and the mapping screen is staged in the
 * shell), owner-table and none have no screen.
 */
export function completionTarget(item: MikroRowDetail, canEditCariCode: boolean): string | null {
  if (item.resolution === 'counterparty-code' && canEditCariCode && item.party !== null) {
    return `/cari/${encodeURIComponent(item.party.partyId)}`
  }
  return null
}

/**
 * The source kind of a recorded manual receipt (tahsilat): the only source kind whose contract carries a Cari
 * (`NormalJournalSourceKindsV1.RecordedManualReceipt`, read by `FinanceMikroSourcePartyReaderV1`). Pinned to the backend
 * constant's text by `mikroExportSourceKind.test.ts` (K1d review P3).
 */
export const RECEIPT_SOURCE_KIND = 'finance.manual-receipt.recorded.v1'

export type SourceTarget = { readonly kind: 'link'; readonly path: string } | { readonly kind: 'no-permission' }

/**
 * İP-17 K1d (Sinan S7): "Kaynak belgeyi aç" for an unresolved Cari. Only a row queued `counterparty_unresolved` whose source the
 * package names a manual receipt; a role-undetermined row, a null kind and Cari-less kinds (expense payment, transfer, cash
 * exchange, credit) get nothing. Without the receipt detail capability the reason is shown instead of the link.
 */
export function sourceTarget(item: MikroRowDetail, canOpenReceipt: boolean): SourceTarget | null {
  if (item.row.status !== 'Queued' || item.row.queueReason !== 'counterparty_unresolved') return null
  if (item.source.sourceKind !== RECEIPT_SOURCE_KIND) return null
  return canOpenReceipt
    ? { kind: 'link', path: receiptDetailPath(item.source.sourceId) }
    : { kind: 'no-permission' }
}
