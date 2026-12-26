/**
 * Q-19 Şekil B — strict decoders of the opening journal state and an opening draft's difference report.
 *
 * OpenAPI: AccountingOpeningJournalStatusV1 / CurrencyViewV1 / SourceViewV1 / PostedViewV1 / PendingDraftViewV1 and
 * AccountingOpeningJournalCheckV1 / AccountingOpeningStockMovementAnswerV1 / AccountingOpeningJournalGapV1 and the approval
 * 409's optional `openingJournal` member (AccountingOpeningJournalRefusalV1). Every key set is exact; a foreign company, a
 * foreign draft or a mistyped field is `null` (malformed). Figures stay the server's text: the screen never computes a
 * difference and never decides whether the journal may be approved.
 */

import { isDateOnly } from '../finance/dateOnly'
import { exactKeys } from './exactKeys'
import { decodeReconciliationLine, isReconciliationGuid, type ReconciliationLine, type SubledgerKind } from './reconciliationContract'

export const OPENING_PURPOSE = 'accounting.opening-balance'

export type OpeningState = 'Open' | 'Posted' | 'Closed'
export type OpeningStockStatus = 'None' | 'Exists' | 'Unavailable'
export type OpeningGapStatus = 'ControlAccountMissing' | 'Unavailable'
/** A refusal item is a compared line that is not Equal or a gap. */
export type OpeningRefusalItemStatus = 'Difference' | 'Unavailable' | 'ControlAccountMissing'

export interface OpeningSource { readonly sourceId: string; readonly sourceVersion: string; readonly postingRuleVersion: string }
export interface OpeningPosted { readonly journalId: string; readonly sourceId: string; readonly accountingDate: string }
export interface OpeningPendingDraft {
  readonly draftId: string
  readonly sourceId: string
  readonly version: number
  readonly accountingDate: string
  readonly preparedByUserId: string
}
/** P2-2 (OPEN-ACL3): this currency's balance that a pending draft of another currency leaves out — a warning, not a stop. */
export interface OpeningNotEntered {
  readonly draftId: string
  readonly draftCurrencyId: string
  readonly subledgerKind: SubledgerKind
  readonly scopeId: string | null
  readonly scopeName: string | null
  readonly amount: string | null
}
export interface OpeningCurrency {
  readonly currencyId: string
  readonly state: OpeningState
  readonly closedReason: string | null
  readonly sources: readonly OpeningSource[]
  readonly posted: OpeningPosted | null
  readonly pendingDrafts: readonly OpeningPendingDraft[]
  readonly notEntered: readonly OpeningNotEntered[]
  /** The scopes that differ from the ledger after the opening was posted; null when nothing is posted or the figures are not shown. */
  readonly afterPosting: readonly ReconciliationLine[] | null
}
/** Q-19 küçük paket (a): a date compared with the approved opening cutoff date that differs, or a source not read. */
export interface OpeningCutoffRow {
  readonly source: 'OpeningDraft' | 'OpeningJournal' | 'InventoryOpeningCount' | 'FinanceOpeningBatch'
  readonly sourceId: string | null
  readonly currencyId: string | null
  readonly date: string | null
  readonly status: 'Mismatch' | 'Unavailable'
}
/** Q-19 küçük paket (a): the approved cutoff date, a waiting change and the date check (read model only). */
export interface OpeningCutoffPanel {
  readonly cutoffDate: string | null
  readonly pendingCutoffDate: string | null
  readonly rows: readonly OpeningCutoffRow[]
}
export interface OpeningStatus {
  readonly companyId: string
  readonly state: 'Open' | 'Closed'
  readonly closedReason: string | null
  readonly currencies: readonly OpeningCurrency[]
  /** Absent from a server before küçük paket (a): null. */
  readonly openingCutoff: OpeningCutoffPanel | null
}
export interface OpeningStockMovement {
  readonly status: OpeningStockStatus
  readonly movementCount: number
  readonly firstOccurredAtUtc: string | null
  readonly firstSourceKind: string | null
}
/** A kind/scope outside the compared lines that stops the approval (v2: no control account, unreadable). */
export interface OpeningGap {
  readonly subledgerKind: SubledgerKind
  readonly scopeId: string | null
  readonly scopeName: string | null
  readonly currencyId: string | null
  readonly subledger: string | null
  readonly status: OpeningGapStatus
  readonly unavailableReason: string | null
  readonly unavailableProductId: string | null
  readonly unavailableLocationId: string | null
}
/** v2.1 (ACL-3, müşavir bekliyor): a balance in another currency than the draft's — shown, not compared, not stopping. */
export interface OpeningNotCompared {
  readonly subledgerKind: SubledgerKind
  readonly scopeId: string | null
  readonly scopeName: string | null
  readonly currencyId: string
  readonly subledger: string | null
  readonly status: 'NotCompared'
}
export type OpeningStockAccountStatus = 'Equal' | 'Difference' | 'NotCompared' | 'NotInTrialBalance' | 'Unlisted' | 'Removed'
  | 'RemovedInUse'
/**
 * YOL-D151: one stock account per row — its trial balance (ledger + draft), the Mikro codes the active mapping sends to it
 * (expected), the difference and its status; a row taken out of the list names who asked, who approved and when.
 */
export interface OpeningStockAccount {
  readonly accountId: string
  readonly accountCode: string
  readonly trialBalance: string
  readonly expected: string | null
  readonly difference: string | null
  readonly status: OpeningStockAccountStatus
  readonly removedByUserId: string | null
  readonly removalApprovedByUserId: string | null
  readonly removedAtUtc: string | null
  /** The quantity behind `expected`: shown, compared with nothing; null when no code maps to the account. */
  readonly quantityKg: string | null
  readonly otherUnitPositions: number | null
}
/** A position that holds a quantity at a value of zero (it stops the opening). */
export interface OpeningUnvaluedStock {
  readonly locationId: string
  readonly productId: string
  readonly quantity: string
  readonly isKilogram: boolean
}
export type OpeningStockCodeStatus = 'Assigned' | 'PurposeMissing' | 'AccountUnresolved'
/** YOL-D151: one Mikro stock code of the split: its value, purpose, the account its purpose maps to and its status. */
export interface OpeningStockCode {
  readonly mikroCode: string
  readonly amount: string
  readonly purpose: string | null
  readonly accountId: string | null
  readonly accountCode: string | null
  readonly status: OpeningStockCodeStatus
  readonly reason: string | null
  readonly quantityKg: string | null
  readonly otherUnitPositions: number
  readonly unvalued: readonly OpeningUnvaluedStock[]
}
/** Own on-hand stock no opening line places under a Mikro code (named, it stops). */
export interface OpeningStockUnattributed { readonly locationId: string; readonly productId: string }
/** What stopped an approval, on its 409; without the reconciliation read name only kind and status are given. */
export interface OpeningRefusalItem {
  readonly subledgerKind: SubledgerKind
  readonly status: OpeningRefusalItemStatus
  readonly scopeId: string | null
  readonly scopeName: string | null
  readonly currencyId: string | null
  readonly trialBalance: string | null
  readonly subledger: string | null
  readonly difference: string | null
  readonly unavailableProductId: string | null
  readonly unavailableLocationId: string | null
}
export interface OpeningRefusal {
  readonly refusals: readonly string[]
  readonly figuresVisible: boolean
  readonly items: readonly OpeningRefusalItem[]
}
export interface OpeningCheck {
  readonly draftId: string
  readonly draftVersion: number
  readonly sourceId: string
  readonly currencyId: string
  readonly accountingDate: string
  readonly canApprove: boolean
  readonly refusals: readonly string[]
  readonly postedOpeningJournalId: string | null
  readonly stockMovement: OpeningStockMovement
  readonly lines: readonly ReconciliationLine[]
  readonly gaps: readonly OpeningGap[]
  readonly stockAccounts: readonly OpeningStockAccount[]
  readonly notCompared: readonly OpeningNotCompared[]
  readonly checkedAtUtc: string
  readonly stockCodes: readonly OpeningStockCode[]
  readonly stockUnattributed: readonly OpeningStockUnattributed[]
  readonly stockPurposeChooserIds: readonly string[]
  /** Absent when the company has no foreign open item and the draft no foreign line. */
  readonly foreignItems?: readonly OpeningForeignItemCheck[]
  /** A warning only: the party accounts' two sides differ from Finance's. Absent when they are equal or not known. */
  readonly partySides?: OpeningPartySides
  /** Absent when no opening batch has an unfinished line. */
  readonly pendingBatchLines?: readonly OpeningPendingLine[]
}

export interface OpeningPartySides {
  readonly receivable: string; readonly draftReceivable: string; readonly receivableDifference: string
  readonly payable: string; readonly draftPayable: string; readonly payableDifference: string
}

export interface OpeningPendingLine {
  readonly batchKind: string; readonly batchId: string; readonly lineNumber: number; readonly documentNumber: string
  readonly amount: string; readonly currencyId: string; readonly reasonCode: string
}

/** One currency, rate and side: Finance's open items and the draft's lines, in the currency and in TL. */
export interface OpeningForeignItemCheck {
  readonly currencyId: string; readonly exchangeRate: string; readonly side: 'Debit' | 'Credit'
  readonly amount: string; readonly draftAmount: string; readonly localAmount: string; readonly draftLocalAmount: string
}

const NOT_NEGATIVE = /^[0-9]+(?:\.[0-9]+)?$/
const isPendingLine = (value: unknown): value is OpeningPendingLine => record(value)
  && exactKeys(value, ['batchKind', 'batchId', 'lineNumber', 'documentNumber', 'amount', 'currencyId', 'reasonCode'])
  && isReconciliationGuid(value.batchId) && isReconciliationGuid(value.currencyId) && count(value.lineNumber, 1)
  && [value.batchKind, value.documentNumber, value.reasonCode].every(text => typeof text === 'string' && text !== '')
  && typeof value.amount === 'string' && NOT_NEGATIVE.test(value.amount)
const isPartySides = (value: unknown): value is OpeningPartySides => record(value)
  && exactKeys(value, ['receivable', 'draftReceivable', 'receivableDifference', 'payable', 'draftPayable', 'payableDifference'])
  && [value.receivable, value.draftReceivable, value.payable, value.draftPayable].every(text => typeof text === 'string' && NOT_NEGATIVE.test(text))
  && [value.receivableDifference, value.payableDifference].every(text => typeof text === 'string' && /^-?[0-9]+(?:\.[0-9]+)?$/.test(text))
const isForeignItemCheck = (value: unknown): value is OpeningForeignItemCheck => record(value)
  && exactKeys(value, ['currencyId', 'exchangeRate', 'side', 'amount', 'draftAmount', 'localAmount', 'draftLocalAmount'])
  && isReconciliationGuid(value.currencyId) && (value.side === 'Debit' || value.side === 'Credit')
  && [value.exchangeRate, value.amount, value.draftAmount, value.localAmount, value.draftLocalAmount]
    .every(text => typeof text === 'string' && NOT_NEGATIVE.test(text)) && /[1-9]/.test(value.exchangeRate as string)

type Json = Record<string, unknown>
const record = (value: unknown): value is Json => typeof value === 'object' && value !== null && !Array.isArray(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== '' && value === value.trim()
const nullableText = (value: unknown) => value === null || text(value)
const same = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()
const count = (value: unknown, min: number): value is number => typeof value === 'number' && Number.isSafeInteger(value) && value >= min
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/
const instant = (value: unknown): value is string => typeof value === 'string' && INSTANT.test(value) && Number.isFinite(Date.parse(value))
const CODE = /^accounting_opening_journal_[a-z_]+$/
const date = (value: unknown): value is string => typeof value === 'string' && isDateOnly(value)
const KINDS: readonly string[] = ['Party', 'Bank', 'Cash', 'Stock']
const kind = (value: unknown): value is SubledgerKind => typeof value === 'string' && KINDS.includes(value)
const scoped = (value: SubledgerKind) => value === 'Bank' || value === 'Cash'
const AMOUNT = /^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/
const amount = (value: unknown) => value === null || (typeof value === 'string' && AMOUNT.test(value))
const QUANTITY = /^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/
const quantity = (value: unknown) => value === null || (typeof value === 'string' && QUANTITY.test(value))
const nullableGuid = (value: unknown) => value === null || isReconciliationGuid(value)
const REASON = /^[a-z_]+$/
const GAP_STATUSES: readonly string[] = ['ControlAccountMissing', 'Unavailable']
const ITEM_STATUSES: readonly string[] = ['Difference', 'Unavailable', 'ControlAccountMissing']
const GAP_KEYS = ['subledgerKind', 'scopeId', 'scopeName', 'currencyId', 'subledger', 'status', 'unavailableReason',
  'unavailableProductId', 'unavailableLocationId']
const codes = (value: unknown): value is string[] => Array.isArray(value)
  && value.every(code => typeof code === 'string' && CODE.test(code)) && new Set(value).size === value.length

function decodeSource(value: unknown): OpeningSource | null {
  if (!record(value) || !exactKeys(value, ['sourceId', 'sourceVersion', 'postingRuleVersion'])
    || !isReconciliationGuid(value.sourceId) || !text(value.sourceVersion) || !text(value.postingRuleVersion)) return null
  return value as unknown as OpeningSource
}

function decodePosted(value: unknown): OpeningPosted | null {
  if (!record(value) || !exactKeys(value, ['journalId', 'sourceId', 'accountingDate']) || !isReconciliationGuid(value.journalId)
    || !isReconciliationGuid(value.sourceId) || !date(value.accountingDate)) return null
  return value as unknown as OpeningPosted
}

function decodePending(value: unknown): OpeningPendingDraft | null {
  if (!record(value) || !exactKeys(value, ['draftId', 'sourceId', 'version', 'accountingDate', 'preparedByUserId'])
    || !isReconciliationGuid(value.draftId) || !isReconciliationGuid(value.sourceId) || !count(value.version, 1)
    || !date(value.accountingDate) || !isReconciliationGuid(value.preparedByUserId)) return null
  return value as unknown as OpeningPendingDraft
}

function decodeNotEntered(value: unknown, currencyId: string): OpeningNotEntered | null {
  if (!record(value) || !exactKeys(value, ['draftId', 'draftCurrencyId', 'subledgerKind', 'scopeId', 'scopeName', 'amount'])
    || !isReconciliationGuid(value.draftId) || !isReconciliationGuid(value.draftCurrencyId) || same(value.draftCurrencyId, currencyId)
    || !kind(value.subledgerKind) || !nullableGuid(value.scopeId) || !nullableText(value.scopeName) || !amount(value.amount)) return null
  if ((value.scopeId !== null && !scoped(value.subledgerKind)) || (value.scopeName !== null && value.scopeId === null)) return null
  return value as unknown as OpeningNotEntered
}

function decodeCurrency(value: unknown): OpeningCurrency | null {
  if (!record(value) || !exactKeys(value, ['currencyId', 'state', 'closedReason', 'sources', 'posted', 'pendingDrafts', 'notEntered', 'afterPosting'])
    || !isReconciliationGuid(value.currencyId) || !Array.isArray(value.sources) || !Array.isArray(value.pendingDrafts)
    || !Array.isArray(value.notEntered) || (value.afterPosting !== null && !Array.isArray(value.afterPosting))) return null
  const currencyId = value.currencyId
  const sources = value.sources.map(decodeSource)
  const pending = value.pendingDrafts.map(decodePending)
  const notEntered = value.notEntered.map(item => decodeNotEntered(item, currencyId))
  const posted = value.posted === null ? null : decodePosted(value.posted)
  const after = value.afterPosting === null ? null : value.afterPosting.map(decodeReconciliationLine)
  if (after !== null && (posted === null || after.some(line => line === null || line.status === 'Equal'))) return null
  if (sources.some(item => item === null) || pending.some(item => item === null) || notEntered.some(item => item === null)
    || (value.posted !== null && posted === null)) return null
  // The state is the server's: Posted names its journal, Closed its reason and no source, Open a source and nothing else.
  const shape = value.state === 'Posted' ? posted !== null && value.closedReason === null
    : value.state === 'Closed' ? posted === null && sources.length === 0 && text(value.closedReason) && CODE.test(value.closedReason)
      : value.state === 'Open' && posted === null && sources.length > 0 && value.closedReason === null
  if (!shape) return null
  return { ...(value as unknown as OpeningCurrency), sources: sources as OpeningSource[], posted,
    pendingDrafts: pending as OpeningPendingDraft[], notEntered: notEntered as OpeningNotEntered[],
    afterPosting: after as ReconciliationLine[] | null }
}

const CUTOFF_SOURCES: readonly string[] = ['OpeningDraft', 'OpeningJournal', 'InventoryOpeningCount', 'FinanceOpeningBatch']

function decodeCutoffRow(value: unknown): OpeningCutoffRow | null {
  if (!record(value) || !exactKeys(value, ['source', 'sourceId', 'currencyId', 'date', 'status'])
    || typeof value.source !== 'string' || !CUTOFF_SOURCES.includes(value.source) || !nullableGuid(value.sourceId)
    || !nullableGuid(value.currencyId) || !(value.date === null || date(value.date))) return null
  // A mismatch names its record and date; an unreadable source names neither.
  const shape = value.status === 'Mismatch' ? value.sourceId !== null && value.date !== null
    : value.status === 'Unavailable' && value.sourceId === null && value.date === null && value.currencyId === null
  return shape ? value as unknown as OpeningCutoffRow : null
}

function decodeCutoff(value: unknown): OpeningCutoffPanel | null {
  if (!record(value) || !exactKeys(value, ['cutoffDate', 'pendingCutoffDate', 'rows'])
    || !(value.cutoffDate === null || date(value.cutoffDate)) || !(value.pendingCutoffDate === null || date(value.pendingCutoffDate))
    || !Array.isArray(value.rows) || (value.cutoffDate === null && value.rows.length !== 0)) return null
  const rows = value.rows.map(decodeCutoffRow)
  if (rows.some(row => row === null)) return null
  return { ...(value as unknown as OpeningCutoffPanel), rows: rows as OpeningCutoffRow[] }
}

export function decodeOpeningStatus(value: unknown, companyId: string): OpeningStatus | null {
  if (!record(value) || !exactKeys(value, ['companyId', 'state', 'closedReason', 'currencies'], ['openingCutoff'])
    || !isReconciliationGuid(value.companyId) || !same(value.companyId, companyId) || !Array.isArray(value.currencies)) return null
  const openingCutoff = value.openingCutoff === undefined ? null : decodeCutoff(value.openingCutoff)
  if (value.openingCutoff !== undefined && openingCutoff === null) return null
  if (value.state === 'Open' ? value.closedReason !== null
    : value.state !== 'Closed' || !text(value.closedReason) || !CODE.test(value.closedReason)) return null
  const currencies = value.currencies.map(decodeCurrency)
  if (currencies.some(item => item === null)
    || new Set(currencies.map(item => item!.currencyId.toLowerCase())).size !== currencies.length) return null
  return { ...(value as unknown as OpeningStatus), currencies: currencies as OpeningCurrency[], openingCutoff }
}

function decodeStock(value: unknown): OpeningStockMovement | null {
  if (!record(value) || !exactKeys(value, ['status', 'movementCount', 'firstOccurredAtUtc', 'firstSourceKind'])
    || !count(value.movementCount, 0) || !nullableText(value.firstSourceKind)
    || !(value.firstOccurredAtUtc === null || instant(value.firstOccurredAtUtc))) return null
  if (value.status === 'Exists' ? value.movementCount < 1
    : (value.status !== 'None' && value.status !== 'Unavailable') || value.movementCount !== 0) return null
  return value as unknown as OpeningStockMovement
}

function decodeGap(value: unknown): OpeningGap | null {
  if (!record(value) || !exactKeys(value, GAP_KEYS) || !kind(value.subledgerKind) || typeof value.status !== 'string'
    || !GAP_STATUSES.includes(value.status) || !nullableGuid(value.scopeId) || !nullableText(value.scopeName)
    || !nullableGuid(value.currencyId) || !amount(value.subledger) || !nullableGuid(value.unavailableProductId)
    || !nullableGuid(value.unavailableLocationId)) return null
  // A scope only on a bank or cash gap; a name only with a scope; an unavailable gap names its reason and no figure (a
  // product/location only on stock), a missing control account names its currency and the owner's figure.
  if ((value.scopeId !== null && !scoped(value.subledgerKind)) || (value.scopeName !== null && value.scopeId === null)) return null
  const located = value.unavailableProductId !== null || value.unavailableLocationId !== null
  const shape = value.status === 'Unavailable'
    ? typeof value.unavailableReason === 'string' && REASON.test(value.unavailableReason) && value.subledger === null
      && (!located || value.subledgerKind === 'Stock')
    : value.unavailableReason === null && value.currencyId !== null && value.subledger !== null && !located
  return shape ? value as unknown as OpeningGap : null
}

function decodeNotCompared(value: unknown): OpeningNotCompared | null {
  if (!record(value) || !exactKeys(value, GAP_KEYS) || !kind(value.subledgerKind) || value.status !== 'NotCompared'
    || !nullableGuid(value.scopeId) || !nullableText(value.scopeName) || !isReconciliationGuid(value.currencyId)
    || !amount(value.subledger) || value.unavailableReason !== null || value.unavailableProductId !== null
    || value.unavailableLocationId !== null) return null
  if ((value.scopeId !== null && !scoped(value.subledgerKind)) || (value.scopeName !== null && value.scopeId === null)) return null
  return { subledgerKind: value.subledgerKind, scopeId: value.scopeId as string | null, scopeName: value.scopeName as string | null,
    currencyId: value.currencyId, subledger: value.subledger as string | null, status: 'NotCompared' }
}

const ACCOUNT_STATUSES: readonly string[] = ['Equal', 'Difference', 'NotCompared', 'NotInTrialBalance', 'Unlisted', 'Removed',
  'RemovedInUse']
const CODE_STATUSES: readonly string[] = ['Assigned', 'PurposeMissing', 'AccountUnresolved']
const REMOVED: readonly string[] = ['Removed', 'RemovedInUse']

function decodeStockAccount(value: unknown): OpeningStockAccount | null {
  if (!record(value) || !exactKeys(value, ['accountId', 'accountCode', 'trialBalance', 'expected', 'difference', 'status'],
    ['removedByUserId', 'removalApprovedByUserId', 'removedAtUtc', 'quantityKg', 'otherUnitPositions'])
    || !isReconciliationGuid(value.accountId) || typeof value.accountCode !== 'string'
    || typeof value.trialBalance !== 'string' || !amount(value.trialBalance) || !amount(value.expected) || !amount(value.difference)
    || typeof value.status !== 'string' || !ACCOUNT_STATUSES.includes(value.status)) return null
  const removedBy = value.removedByUserId ?? null
  const approvedBy = value.removalApprovedByUserId ?? null
  const removedAt = value.removedAtUtc ?? null
  const quantityKg = value.quantityKg ?? null
  const otherUnits = value.otherUnitPositions ?? null
  if (!quantity(quantityKg) || !(otherUnits === null || count(otherUnits, 0))) return null
  if (!nullableGuid(removedBy) || !nullableGuid(approvedBy) || !(removedAt === null || instant(removedAt))) return null
  // Not compared or unlisted rows carry no expected figure; only removed rows name a removal.
  const compared = value.status !== 'NotCompared' && value.status !== 'Unlisted'
  if (compared !== (value.expected !== null && value.difference !== null)) return null
  if (!REMOVED.includes(value.status) && (removedBy !== null || approvedBy !== null || removedAt !== null)) return null
  return {
    accountId: value.accountId, accountCode: value.accountCode, trialBalance: value.trialBalance,
    expected: value.expected as string | null, difference: value.difference as string | null,
    status: value.status as OpeningStockAccountStatus, removedByUserId: removedBy as string | null,
    removalApprovedByUserId: approvedBy as string | null, removedAtUtc: removedAt as string | null,
    quantityKg: quantityKg as string | null, otherUnitPositions: otherUnits as number | null,
  }
}

function decodeUnvalued(value: unknown): OpeningUnvaluedStock | null {
  if (!record(value) || !exactKeys(value, ['locationId', 'productId', 'quantity', 'isKilogram']) || !isReconciliationGuid(value.locationId)
    || !isReconciliationGuid(value.productId) || typeof value.quantity !== 'string' || !quantity(value.quantity) || Number(value.quantity) === 0
    || typeof value.isKilogram !== 'boolean') return null
  return value as unknown as OpeningUnvaluedStock
}

function decodeStockCode(value: unknown): OpeningStockCode | null {
  if (!record(value) || !exactKeys(value, ['mikroCode', 'amount', 'purpose', 'accountId', 'accountCode', 'status', 'reason',
    'quantityKg', 'otherUnitPositions', 'unvalued'])
    || !quantity(value.quantityKg) || !count(value.otherUnitPositions, 0) || !Array.isArray(value.unvalued)
    || value.unvalued.some(item => decodeUnvalued(item) === null)
    || !text(value.mikroCode) || typeof value.amount !== 'string' || !amount(value.amount) || !nullableText(value.purpose)
    || !nullableGuid(value.accountId) || !(value.accountCode === null || typeof value.accountCode === 'string')
    || typeof value.status !== 'string' || !CODE_STATUSES.includes(value.status) || !nullableText(value.reason)) return null
  const assigned = value.status === 'Assigned'
  if (assigned !== (value.accountId !== null) || (value.status === 'PurposeMissing') !== (value.purpose === null)) return null
  return value as unknown as OpeningStockCode
}

function decodeUnattributed(value: unknown): OpeningStockUnattributed | null {
  if (!record(value) || !exactKeys(value, ['locationId', 'productId']) || !isReconciliationGuid(value.locationId)
    || !isReconciliationGuid(value.productId)) return null
  return value as unknown as OpeningStockUnattributed
}

function decodeRefusalItem(value: unknown, figures: boolean): OpeningRefusalItem | null {
  if (!record(value) || !exactKeys(value, ['subledgerKind', 'status', 'scopeId', 'scopeName', 'currencyId', 'trialBalance',
    'subledger', 'difference', 'unavailableProductId', 'unavailableLocationId']) || !kind(value.subledgerKind)
    || typeof value.status !== 'string' || !ITEM_STATUSES.includes(value.status) || !nullableGuid(value.scopeId)
    || !nullableText(value.scopeName) || !nullableGuid(value.currencyId) || !amount(value.trialBalance) || !amount(value.subledger)
    || !amount(value.difference) || !nullableGuid(value.unavailableProductId) || !nullableGuid(value.unavailableLocationId)) return null
  // Without the figures the server gives only the kind and the status: anything more is not this contract.
  if (!figures && [value.scopeId, value.scopeName, value.currencyId, value.trialBalance, value.subledger, value.difference,
    value.unavailableProductId, value.unavailableLocationId].some(member => member !== null)) return null
  return value as unknown as OpeningRefusalItem
}

/** The approval 409's optional `openingJournal` member; absent is `null`, a malformed one is `null` too (never guessed). */
export function decodeOpeningRefusal(value: unknown): OpeningRefusal | null {
  if (!record(value) || !exactKeys(value, ['refusals', 'figuresVisible', 'items']) || typeof value.figuresVisible !== 'boolean'
    || !codes(value.refusals) || value.refusals.length === 0 || !Array.isArray(value.items)) return null
  const figures = value.figuresVisible
  const items = value.items.map(item => decodeRefusalItem(item, figures))
  if (items.some(item => item === null)) return null
  return { refusals: value.refusals, figuresVisible: figures, items: items as OpeningRefusalItem[] }
}

export function decodeOpeningCheck(value: unknown, draftId: string): OpeningCheck | null {
  if (!record(value) || !exactKeys(value, ['draftId', 'draftVersion', 'sourceId', 'currencyId', 'accountingDate', 'canApprove',
    'refusals', 'postedOpeningJournalId', 'stockMovement', 'lines', 'gaps', 'stockAccounts', 'notCompared', 'checkedAtUtc',
    'stockCodes', 'stockUnattributed', 'stockPurposeChooserIds', ...('foreignItems' in value ? ['foreignItems'] : []),
    ...('partySides' in value ? ['partySides'] : []), ...('pendingBatchLines' in value ? ['pendingBatchLines'] : [])])
    || 'partySides' in value && !isPartySides(value.partySides)
    || 'pendingBatchLines' in value && (!Array.isArray(value.pendingBatchLines) || !value.pendingBatchLines.every(isPendingLine))
    || 'foreignItems' in value && (!Array.isArray(value.foreignItems) || !value.foreignItems.every(isForeignItemCheck))) return null
  if (!isReconciliationGuid(value.draftId) || !same(value.draftId, draftId) || !count(value.draftVersion, 1)
    || !isReconciliationGuid(value.sourceId) || !isReconciliationGuid(value.currencyId) || !date(value.accountingDate)
    || typeof value.canApprove !== 'boolean' || !Array.isArray(value.refusals) || !Array.isArray(value.lines) || !Array.isArray(value.gaps)
    || !Array.isArray(value.stockAccounts) || !Array.isArray(value.notCompared) || !Array.isArray(value.stockCodes)
    || !Array.isArray(value.stockUnattributed) || !Array.isArray(value.stockPurposeChooserIds)
    || !value.stockPurposeChooserIds.every(isReconciliationGuid)
    || !(value.postedOpeningJournalId === null || isReconciliationGuid(value.postedOpeningJournalId))
    || !instant(value.checkedAtUtc)) return null
  if (!value.refusals.every(code => typeof code === 'string' && CODE.test(code))
    || new Set(value.refusals).size !== value.refusals.length || value.canApprove !== (value.refusals.length === 0)) return null
  const stock = decodeStock(value.stockMovement)
  const lines = value.lines.map(decodeReconciliationLine)
  const gaps = value.gaps.map(decodeGap)
  const accounts = value.stockAccounts.map(decodeStockAccount)
  const others = value.notCompared.map(decodeNotCompared)
  const stockCodes = value.stockCodes.map(decodeStockCode)
  const unattributed = value.stockUnattributed.map(decodeUnattributed)
  if (stock === null || lines.some(line => line === null) || gaps.some(gap => gap === null)
    || accounts.some(account => account === null) || others.some(other => other === null)
    || stockCodes.some(code => code === null) || unattributed.some(position => position === null)
    || new Set(stockCodes.map(code => code!.mikroCode)).size !== stockCodes.length) return null
  return { ...(value as unknown as OpeningCheck), stockMovement: stock, lines: lines as ReconciliationLine[], gaps: gaps as OpeningGap[],
    stockAccounts: accounts as OpeningStockAccount[], notCompared: others as OpeningNotCompared[],
    stockCodes: stockCodes as OpeningStockCode[], stockUnattributed: unattributed as OpeningStockUnattributed[],
    stockPurposeChooserIds: value.stockPurposeChooserIds as string[] }
}

/**
 * Q-19 inceleme: the "{para birimi} para biriminde {tutar} bu fişe girmedi" warning names only a real balance; a zero
 * figure left out of the draft is no warning (the server's state read filters it the same way). The not-compared table still lists every row.
 */
export function notEnteredWarnings<T extends { readonly subledger: string | null }>(rows: readonly T[]): readonly T[] {
  return rows.filter(row => row.subledger === null || !/^-?0+(\.0+)?$/.test(row.subledger))
}
