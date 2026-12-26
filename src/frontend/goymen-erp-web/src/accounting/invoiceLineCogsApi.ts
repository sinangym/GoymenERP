import type { ViewOutcome } from '../shell/uiState'
import { isDateOnly } from '../finance/dateOnly'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { exactKeys } from './exactKeys'
import { postedManufacturingCostShare, type PostedManufacturingCostShare, type CostProofWireValidation } from './postedManufacturingCostProof'
import { postedPurchaseCostShare, type PostedPurchaseCostShare } from './postedPurchaseCostProof'

export interface CogsAttributedEvidence<TVersion = number> { readonly source: PostedManufacturingCostShare<TVersion>; readonly currentJournalId: string
  readonly currentCogsAccountId: string; readonly counterAccountId: string; readonly currentJournalTotal: string }
export interface CogsPurchaseAttributedEvidence<TVersion = number> { readonly source: PostedPurchaseCostShare<TVersion>; readonly currentJournalId: string | null
  readonly currentCogsAccountId: string; readonly counterAccountId: string; readonly currentJournalTotal: string }
export interface CogsAttributedCorrection { readonly attributionFingerprint: string; readonly sourceJournalId: string
  readonly reversingCorrectionJournalId: string; readonly replacementCorrectionJournalId: string }

export interface CogsAccount { readonly accountId: string; readonly code: string; readonly name: string }
export interface CogsAccountPlan<TVersion = number> { readonly packageId: string; readonly packageVersion: TVersion; readonly catalogVersion: TVersion | null
  readonly sourceVersion: string; readonly sourceSha256: string; readonly account: CogsAccount }
export interface CogsEvidence<TVersion = number> { readonly companyId: string; readonly invoiceId: string; readonly invoiceLineId: string
  readonly finalizedVersion: TVersion; readonly journalId: string; readonly cogsJournalLineNumber: number; readonly counterJournalLineNumber: number
  readonly cogsAccountId: string; readonly counterAccountId: string; readonly currencyId: string; readonly amount: string; readonly sourceFingerprint: string }
export interface CogsProposal<TVersion = number> { readonly proposalId: string; readonly companyId: string; readonly invoiceId: string; readonly invoiceLineId: string
  readonly finalizedVersion: TVersion; readonly version: TVersion; readonly expectedLineVersion: TVersion; readonly status: 'Prepared' | 'Approved'
  readonly classification: 1 | 2; readonly accountPlan: CogsAccountPlan<TVersion>; readonly periodId: string; readonly transactionDate: string
  readonly accountingDate: string; readonly valueDate: string | null; readonly preparedBy: string; readonly preparedAtUtc: string
  readonly approvedBy: string | null; readonly approvedAtUtc: string | null; readonly reason: string; readonly postedEvidence: CogsEvidence<TVersion> | null
  readonly reversingCorrectionJournalId: string | null; readonly replacementCorrectionJournalId: string | null
  readonly attributedEvidence?: readonly CogsAttributedEvidence<TVersion>[]; readonly attributedCorrections?: readonly CogsAttributedCorrection[]
  readonly purchaseAttributedEvidence?: readonly CogsPurchaseAttributedEvidence<TVersion>[] }
export interface CogsRevision { readonly version: number; readonly proposalId: string; readonly classification: 1 | 2
  readonly accountPlan: CogsAccountPlan; readonly preparedBy: string; readonly approvedBy: string; readonly approvedAtUtc: string
  readonly periodId: string; readonly transactionDate: string; readonly accountingDate: string; readonly reason: string
  readonly reversingCorrectionJournalId: string | null; readonly replacementCorrectionJournalId: string | null
  readonly attributedCorrections?: readonly CogsAttributedCorrection[] }
export interface CogsHistory { readonly companyId: string; readonly invoiceId: string; readonly invoiceLineId: string
  readonly source: { readonly companyId: string; readonly invoiceId: string; readonly invoiceLineId: string; readonly finalizedVersion: number
    readonly finalizationAdmissionId: string; readonly productId: string; readonly shipmentId: string; readonly dispatchNoteId: string
    readonly dispatchNoteLineNo: number; readonly invoiceLineNo: number; readonly invoiceDate: string; readonly officialInvoiceNumber: string; readonly ettn: string
    readonly fingerprint: string }
  readonly lineVersion: number; readonly current: CogsRevision | null; readonly revisions: readonly CogsRevision[]
  readonly proposals: readonly CogsProposal[]; readonly postingEvidenceState: 'NoPostedCogs' | 'PostedCogs' | 'Unreadable' | 'AttributedPostedCogs' | 'MixedPostedCogs'
  readonly attributedEvidence?: readonly CogsAttributedEvidence[]
  readonly purchaseAttributedEvidence?: readonly CogsPurchaseAttributedEvidence[]
  readonly postedEvidence: CogsEvidence | null; readonly productReference: { readonly companyId: string; readonly productId: string
    readonly outcome: 'Available' | 'NotSet' | 'NotFound' | 'Unavailable'; readonly classification: 1 | 2 | null
    readonly productVersion: string | null; readonly classificationVersion: string | null } }
export interface CogsOptions { readonly companyId: string; readonly accounts: readonly CogsAccount[]
  readonly openPeriods: readonly { readonly periodId: string; readonly startsOn: string; readonly endsOn: string }[] }
export interface CogsSourceSelection { readonly companyId: string; readonly invoiceId: string; readonly officialInvoiceNumber: string
  readonly ettn: string; readonly lines: readonly CogsHistory['source'][] }
export interface CogsPreparation { readonly proposalId: string; readonly expectedFinalizedVersion: number; readonly expectedLineVersion: number
  readonly classification: 1 | 2; readonly cogsAccountId: string; readonly periodId: string; readonly transactionDate: string
  readonly accountingDate: string; readonly reason: string; readonly valueDate: string | null }
export type CogsAttempt = { readonly key: string; readonly invoiceId: string; readonly lineId: string; readonly proposalId: string
  readonly operation: 'prepare'; readonly request: CogsPreparation } | { readonly key: string; readonly invoiceId: string; readonly lineId: string
    readonly proposalId: string; readonly operation: 'approve'; readonly request: { readonly expectedVersion: number } }
export type CogsCommandOutcome = { readonly type: 'applied'; readonly value: CogsProposal }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null } | { readonly type: 'unknown' }

const record = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const guid = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(v)
const same = (a: unknown, b: string) => guid(a) && a.toLowerCase() === b.toLowerCase()
const integer = (v: unknown, minimum = 1): v is number => typeof v === 'number' && Number.isSafeInteger(v) && v >= minimum
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() !== ''
const hash = (v: unknown) => typeof v === 'string' && /^[0-9a-f]{64}$/i.test(v)
const date = (v: unknown) => typeof v === 'string' && isDateOnly(v)
const instant = (v: unknown) => typeof v === 'string' && /^\d{4}-\d{2}-\d{2}T/.test(v) && Number.isFinite(Date.parse(v))
const nullableGuid = (v: unknown) => v === null || guid(v)
const classification = (v: unknown) => v === 1 || v === 2
// OpenAPI: InvoiceLineCogsAccountV1, InvoiceLineCogsAccountPlanV1, InvoiceLineCogsAttributedEvidenceV1,
// InvoiceLineCogsPurchaseAttributedEvidenceV1, InvoiceLineCogsAttributedCorrectionV1, InvoiceLineCogsPostedEvidenceV1,
// InvoiceLineCogsCorrectionViewV1, InvoiceLineCogsRevisionViewV1, FinalizedInvoiceLineReferenceV1, FinalizedInvoiceCogsSelectionV1,
// InvoiceLineCogsHistoryV1, InvoiceLineCogsProductReferenceV1, InvoiceLineCogsOptionsV1, InvoiceLineCogsPeriodOptionV1.
// *_OPTIONAL_KEYS are the properties that are not in the schema's `required`.
export interface CogsProposalWireValidation extends CostProofWireValidation {
  readonly exactVersion?: (value: unknown, expected: number) => boolean
  readonly instant?: (value: unknown) => boolean
  readonly manufacturingShare?: (value: unknown, company: string) => boolean
  readonly purchaseShare?: (value: unknown, company: string, product: string) => boolean
}
const nativeLong = (value: unknown, minimum: number) => integer(value, minimum)
const nativeDate = (value: unknown) => date(value)
const ACCOUNT_KEYS = ['accountId', 'code', 'name'] as const
const PLAN_KEYS = ['packageId', 'packageVersion', 'catalogVersion', 'sourceVersion', 'sourceSha256', 'account'] as const
const ATTRIBUTED_EVIDENCE_KEYS = ['source', 'currentJournalId', 'currentCogsAccountId', 'counterAccountId', 'currentJournalTotal'] as const
const ATTRIBUTED_CORRECTION_KEYS = ['attributionFingerprint', 'sourceJournalId', 'reversingCorrectionJournalId', 'replacementCorrectionJournalId'] as const
const POSTED_EVIDENCE_KEYS = ['companyId', 'invoiceId', 'invoiceLineId', 'finalizedVersion', 'journalId', 'cogsJournalLineNumber',
  'counterJournalLineNumber', 'cogsAccountId', 'counterAccountId', 'currencyId', 'amount', 'sourceFingerprint'] as const
const PROPOSAL_KEYS = ['proposalId', 'companyId', 'invoiceId', 'invoiceLineId', 'finalizedVersion', 'version', 'expectedLineVersion', 'status',
  'classification', 'accountPlan', 'periodId', 'transactionDate', 'accountingDate', 'valueDate', 'preparedBy', 'preparedAtUtc', 'approvedBy',
  'approvedAtUtc', 'reason', 'postedEvidence', 'reversingCorrectionJournalId', 'replacementCorrectionJournalId'] as const
const PROPOSAL_OPTIONAL_KEYS = ['attributedEvidence', 'attributedCorrections', 'purchaseAttributedEvidence'] as const
const REVISION_KEYS = ['version', 'proposalId', 'classification', 'accountPlan', 'preparedBy', 'approvedBy', 'approvedAtUtc', 'periodId',
  'transactionDate', 'accountingDate', 'reversingCorrectionJournalId', 'replacementCorrectionJournalId', 'reason'] as const
const REVISION_OPTIONAL_KEYS = ['attributedCorrections'] as const
const SOURCE_KEYS = ['companyId', 'invoiceId', 'invoiceLineId', 'finalizationAdmissionId', 'finalizedVersion', 'productId', 'shipmentId',
  'dispatchNoteId', 'dispatchNoteLineNo', 'invoiceLineNo', 'invoiceDate', 'officialInvoiceNumber', 'ettn', 'fingerprint'] as const
const SELECTION_KEYS = ['companyId', 'invoiceId', 'officialInvoiceNumber', 'ettn', 'lines'] as const
const HISTORY_KEYS = ['companyId', 'invoiceId', 'invoiceLineId', 'source', 'lineVersion', 'current', 'revisions', 'proposals',
  'postingEvidenceState', 'postedEvidence'] as const
const HISTORY_OPTIONAL_KEYS = ['productReference', 'attributedEvidence', 'purchaseAttributedEvidence'] as const
const PRODUCT_REFERENCE_KEYS = ['companyId', 'productId', 'outcome', 'classification', 'productVersion', 'classificationVersion'] as const
const OPTIONS_KEYS = ['companyId', 'accounts', 'openPeriods'] as const
const PERIOD_OPTION_KEYS = ['periodId', 'startsOn', 'endsOn'] as const
const nullableString = (v: unknown) => v === null || typeof v === 'string'
const account = (v: unknown) => record(v) && exactKeys(v, ACCOUNT_KEYS) && guid(v.accountId) && text(v.code) && text(v.name)
const plan = (v: unknown, long: NonNullable<CostProofWireValidation['long']> = nativeLong) => record(v) && exactKeys(v, PLAN_KEYS) && guid(v.packageId) && long(v.packageVersion, 1) && (v.catalogVersion === null || long(v.catalogVersion, 1))
  && text(v.sourceVersion) && hash(v.sourceSha256) && account(v.account)
const pair = (v: Record<string, unknown>) => nullableGuid(v.reversingCorrectionJournalId) && nullableGuid(v.replacementCorrectionJournalId)
  && (v.reversingCorrectionJournalId === null) === (v.replacementCorrectionJournalId === null)
function attributedEvidence(v: unknown, company: string, share: (value: unknown, company: string) => boolean = postedManufacturingCostShare): boolean {
  return v === undefined || Array.isArray(v) && v.length > 0 && v.every(item => record(item) && exactKeys(item, ATTRIBUTED_EVIDENCE_KEYS)
    && record(item.source) && share(item.source, company) && guid(item.currentJournalId) && guid(item.currentCogsAccountId)
    && guid(item.counterAccountId) && !same(item.currentCogsAccountId, item.counterAccountId)
    && same(item.counterAccountId, item.source.counterAccountId as string) && typeof item.currentJournalTotal === 'string'
    && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(item.currentJournalTotal) && /[1-9]/.test(item.currentJournalTotal))
    && new Set(v.map(item => record(item) && record(item.source) ? item.source.fingerprint : null)).size === v.length
}
function attributedCorrections(v: unknown): boolean {
  return v === undefined || Array.isArray(v) && v.every(item => record(item) && exactKeys(item, ATTRIBUTED_CORRECTION_KEYS) && hash(item.attributionFingerprint)
    && guid(item.sourceJournalId) && guid(item.reversingCorrectionJournalId) && guid(item.replacementCorrectionJournalId)
    && !same(item.reversingCorrectionJournalId, item.replacementCorrectionJournalId)
    && !same(item.sourceJournalId, item.reversingCorrectionJournalId) && !same(item.sourceJournalId, item.replacementCorrectionJournalId))
    && new Set(v.map(item => (item as CogsAttributedCorrection).attributionFingerprint)).size === v.length
}
function purchaseAttributedEvidence(v: unknown, company: string, share: (value: unknown, company: string, product: string) => boolean = postedPurchaseCostShare): boolean {
  return v === undefined || Array.isArray(v) && v.length > 0 && v.every(item => record(item) && exactKeys(item, ATTRIBUTED_EVIDENCE_KEYS)
    && record(item.source) && guid(item.source.productId) && share(item.source, company, item.source.productId) && record(item.source.approval)
    && nullableGuid(item.currentJournalId) && guid(item.currentCogsAccountId)
    && guid(item.counterAccountId) && !same(item.currentCogsAccountId, item.counterAccountId)
    && same(item.counterAccountId, item.source.approval.counterAccountId as string) && typeof item.currentJournalTotal === 'string'
    && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(item.currentJournalTotal)
    && (item.source.approval.status === 'RoundedNoCost'
      ? item.currentJournalId === null && item.currentJournalTotal === '0' && item.source.signedAmount === '0'
      : guid(item.currentJournalId) && /[1-9]/.test(item.currentJournalTotal)))
    && new Set(v.map(item => record(item) && record(item.source) ? item.source.fingerprint : null)).size === v.length
}
function evidence(v: unknown, company: string, invoice: string, line: string, long: NonNullable<CostProofWireValidation['long']> = nativeLong): boolean {
  return v === null || record(v) && exactKeys(v, POSTED_EVIDENCE_KEYS) && same(v.companyId, company) && same(v.invoiceId, invoice) && same(v.invoiceLineId, line)
    && long(v.finalizedVersion, 1) && guid(v.journalId) && v.cogsJournalLineNumber === 1 && v.counterJournalLineNumber === 2
    && guid(v.cogsAccountId) && guid(v.counterAccountId) && v.cogsAccountId !== v.counterAccountId && guid(v.currencyId)
    && typeof v.amount === 'string' && /^(0|[1-9][0-9]*)(\.[0-9]+)?$/.test(v.amount) && /[1-9]/.test(v.amount) && hash(v.sourceFingerprint)
}
export function decodeCogsProposal(v: unknown, company: string, invoice: string, line: string): CogsProposal | null {
  return validCogsProposalWire(v, company, invoice, line) ? v as unknown as CogsProposal : null
}
// Boolean validation only: a Work string representation is never asserted to be native numeric data.
export function validCogsProposalWire(v: unknown, company: string, invoice: string, line: string, wire: CogsProposalWireValidation = {}): boolean {
  const long = wire.long ?? nativeLong, exactVersion = wire.exactVersion ?? ((value: unknown, expected: number) => value === expected)
  const validDate = wire.date ?? nativeDate, validInstant = wire.instant ?? instant
  if (!record(v) || !exactKeys(v, PROPOSAL_KEYS, PROPOSAL_OPTIONAL_KEYS) || !guid(v.proposalId) || !same(v.companyId, company) || !same(v.invoiceId, invoice) || !same(v.invoiceLineId, line)
    || !long(v.finalizedVersion, 1) || !long(v.expectedLineVersion, 0) || !classification(v.classification) || !plan(v.accountPlan, long)
    || !guid(v.periodId) || !validDate(v.transactionDate) || !validDate(v.accountingDate) || v.valueDate !== null && !validDate(v.valueDate)
    || !guid(v.preparedBy) || !validInstant(v.preparedAtUtc) || !text(v.reason) || !pair(v) || !evidence(v.postedEvidence, company, invoice, line, long)
    || !attributedEvidence(v.attributedEvidence, company, wire.manufacturingShare) || !purchaseAttributedEvidence(v.purchaseAttributedEvidence, company, wire.purchaseShare)
    || !attributedCorrections(v.attributedCorrections)
    || v.postedEvidence === null && v.reversingCorrectionJournalId !== null) return false
  if (v.status === 'Prepared' ? !exactVersion(v.version, 1) || v.approvedBy !== null || v.approvedAtUtc !== null || v.reversingCorrectionJournalId !== null
    : v.status !== 'Approved' || !exactVersion(v.version, 2) || !guid(v.approvedBy) || !validInstant(v.approvedAtUtc)
      || v.preparedBy.toLowerCase() === v.approvedBy.toLowerCase()) return false
  if (v.status === 'Prepared' && v.attributedCorrections !== undefined || Array.isArray(v.attributedCorrections)
    && v.attributedCorrections.some(c => !record(c) || ![...(Array.isArray(v.attributedEvidence) ? v.attributedEvidence : []),
      ...(Array.isArray(v.purchaseAttributedEvidence) ? v.purchaseAttributedEvidence : [])]
      .some(e => record(e) && record(e.source) && e.source.fingerprint === c.attributionFingerprint
        && e.currentJournalId !== null && same(c.sourceJournalId, e.currentJournalId as string)))) return false
  return true
}
function revision(v: unknown): v is CogsRevision {
  return record(v) && exactKeys(v, REVISION_KEYS, REVISION_OPTIONAL_KEYS) && integer(v.version) && guid(v.proposalId) && classification(v.classification) && plan(v.accountPlan)
    && guid(v.preparedBy) && guid(v.approvedBy) && v.preparedBy.toLowerCase() !== v.approvedBy.toLowerCase()
    && instant(v.approvedAtUtc) && guid(v.periodId) && date(v.transactionDate) && date(v.accountingDate) && text(v.reason) && pair(v)
    && attributedCorrections(v.attributedCorrections)
}
export function validCogsSourceReference(v: unknown, company: string, invoice: string, line: string, wire: CostProofWireValidation = {}): boolean {
  const long = wire.long ?? nativeLong, validDate = wire.date ?? nativeDate
  return record(v) && same(v.companyId, company) && same(v.invoiceId, invoice) && same(v.invoiceLineId, line)
    && long(v.finalizedVersion, 1) && ['finalizationAdmissionId', 'productId', 'shipmentId', 'dispatchNoteId', 'ettn'].every(k => guid(v[k]))
    && integer(v.dispatchNoteLineNo) && integer(v.invoiceLineNo) && validDate(v.invoiceDate) && text(v.officialInvoiceNumber)
    && hash(v.fingerprint) && exactKeys(v, SOURCE_KEYS)
}
export function decodeCogsSourceSelection(v: unknown, company: string): CogsSourceSelection | null {
  if (!record(v) || !exactKeys(v, SELECTION_KEYS) || !same(v.companyId, company) || !guid(v.invoiceId) || !guid(v.ettn) || !text(v.officialInvoiceNumber)
    || !Array.isArray(v.lines) || v.lines.length === 0 || v.lines.some(line => !record(line) || !guid(line.invoiceLineId)
      || !validCogsSourceReference(line, company, v.invoiceId as string, line.invoiceLineId) || line.ettn !== v.ettn)
    || new Set(v.lines.map(line => (line as CogsHistory['source']).invoiceLineId.toLowerCase())).size !== v.lines.length) return null
  return v as unknown as CogsSourceSelection
}
function attributedSourceMatches(value: unknown, source: unknown): boolean {
  if (value === undefined) return true
  if (!Array.isArray(value) || !record(source) || !guid(source.productId) || !guid(source.shipmentId)) return false
  const product = source.productId; const shipment = source.shipmentId
  return value.every(entry => record(entry) && record(entry.source) && record(entry.source.shipment)
    && same(entry.source.shipment.productId, product) && same(entry.source.shipment.shipmentId, shipment))
}
function purchaseAttributedSourceMatches(value: unknown, source: unknown): boolean {
  if (value === undefined) return true
  if (!Array.isArray(value) || !record(source) || !guid(source.productId) || !guid(source.shipmentId)) return false
  const product = source.productId; const shipment = source.shipmentId
  return value.every(entry => record(entry) && record(entry.source) && same(entry.source.productId, product) && same(entry.source.shipmentId, shipment))
}
export function validCogsCorrelatedEvidence(proposal: unknown, source: unknown): boolean {
  return record(proposal) && attributedSourceMatches(proposal.attributedEvidence, source) && purchaseAttributedSourceMatches(proposal.purchaseAttributedEvidence, source)
}
export function decodeCogsHistory(v: unknown, company: string, invoice: string, line: string): CogsHistory | null {
  if (!record(v) || !exactKeys(v, HISTORY_KEYS, HISTORY_OPTIONAL_KEYS) || !same(v.companyId, company) || !same(v.invoiceId, invoice) || !same(v.invoiceLineId, line) || !integer(v.lineVersion, 0)
    || !record(v.source) || !validCogsSourceReference(v.source, company, invoice, line) || !Array.isArray(v.proposals) || !Array.isArray(v.revisions)
    || !v.revisions.every(revision) || v.revisions.length !== v.lineVersion || v.revisions.some((r, i) => r.version !== i + 1)
    || v.proposals.some(p => decodeCogsProposal(p, company, invoice, line) === null)
    || new Set(v.proposals.map(p => (p as CogsProposal).proposalId.toLowerCase())).size !== v.proposals.length
    || (v.lineVersion === 0 ? v.current !== null : !revision(v.current) || JSON.stringify(v.current) !== JSON.stringify(v.revisions.at(-1)))
    || !['NoPostedCogs', 'PostedCogs', 'Unreadable', 'AttributedPostedCogs', 'MixedPostedCogs'].includes(v.postingEvidenceState as string)
    || !evidence(v.postedEvidence, company, invoice, line) || ['PostedCogs', 'MixedPostedCogs'].includes(v.postingEvidenceState as string) !== (v.postedEvidence !== null)
    || !attributedEvidence(v.attributedEvidence, company) || !purchaseAttributedEvidence(v.purchaseAttributedEvidence, company)
    || ['AttributedPostedCogs', 'MixedPostedCogs'].includes(v.postingEvidenceState as string) !== (v.attributedEvidence !== undefined || v.purchaseAttributedEvidence !== undefined)
    || !attributedSourceMatches(v.attributedEvidence, v.source)
    || !purchaseAttributedSourceMatches(v.purchaseAttributedEvidence, v.source)
    || !record(v.productReference) || !exactKeys(v.productReference, PRODUCT_REFERENCE_KEYS)
    || !nullableString(v.productReference.productVersion) || !nullableString(v.productReference.classificationVersion)
    || !same(v.productReference.companyId, company) || !same(v.productReference.productId, v.source.productId as string)
    || !['Available', 'NotSet', 'NotFound', 'Unavailable'].includes(v.productReference.outcome as string)
    || (v.productReference.outcome === 'Available' ? !classification(v.productReference.classification) || !text(v.productReference.productVersion)
      || !text(v.productReference.classificationVersion) : v.productReference.classification !== null)) return null
  return v as unknown as CogsHistory
}
export function decodeCogsOptions(v: unknown, company: string): CogsOptions | null {
  if (!record(v) || !exactKeys(v, OPTIONS_KEYS) || !same(v.companyId, company) || !Array.isArray(v.accounts) || !v.accounts.every(account)
    || !Array.isArray(v.openPeriods) || v.openPeriods.some(p => !record(p) || !exactKeys(p, PERIOD_OPTION_KEYS) || !guid(p.periodId) || !date(p.startsOn) || !date(p.endsOn)
      || (p.endsOn as string) < (p.startsOn as string))) return null
  return v as unknown as CogsOptions
}
const base = `${ACCOUNTING_BASE}/invoice-line-cogs`
const linePath = (invoice: string, line: string) => `${base}/${encodeURIComponent(invoice)}/lines/${encodeURIComponent(line)}`
async function read<T>(url: string, company: string, decode: (v: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  try {
    const response = await fetch(url, { headers: { ...devHeaders(), 'X-Company-Id': company }, signal })
    const body: unknown = await response.json().catch(() => null)
    if (response.status !== 200) return { type: 'http', status: response.status, body }
    const value = decode(body)
    return value === null ? { type: 'malformed' } : { type: 'ok-single', data: value }
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
}
export const fetchCogsHistory = (company: string, invoice: string, line: string, signal?: AbortSignal) =>
  read(linePath(invoice, line), company, body => decodeCogsHistory(body, company, invoice, line), signal)
export const fetchCogsOptions = (company: string, signal?: AbortSignal) => read(`${base}/options`, company, body => decodeCogsOptions(body, company), signal)
export const findCogsSource = (company: string, officialInvoiceNumber: string, signal?: AbortSignal) =>
  read(`${base}/source?${new URLSearchParams({ officialInvoiceNumber }).toString()}`, company, body => decodeCogsSourceSelection(body, company), signal)
const refusalCodes = new Set(['idempotency_conflict', 'accounting_version_conflict', 'accounting_concurrent_change',
  'accounting_cost_voucher_owner_not_erp', 'accounting_journal_tl_equivalent_missing',
  'accounting_invoice_line_cogs_correction_source_changed', 'accounting_invoice_line_cogs_correction_version_conflict',
  'accounting_invoice_line_cogs_correction_not_prepared', 'accounting_invoice_line_cogs_correction_request_invalid',
  'accounting_invoice_line_cogs_correction_open_period_required', 'accounting_invoice_line_cogs_correction_account_not_in_active_plan',
  'accounting_invoice_line_cogs_correction_account_closed',
  'accounting_invoice_line_cogs_correction_posting_evidence_invalid', 'accounting_cost_correction_general_manager_pending'])
export async function sendCogsCorrection(company: string, attempt: CogsAttempt): Promise<CogsCommandOutcome> {
  try {
    const path = attempt.operation === 'prepare' ? '/preparation' : `/proposals/${encodeURIComponent(attempt.proposalId)}/approval`
    const response = await fetch(linePath(attempt.invoiceId, attempt.lineId) + path, { method: 'POST', headers: { ...devHeaders(),
      'X-Company-Id': company, 'Content-Type': 'application/json', 'Idempotency-Key': attempt.key }, body: JSON.stringify(attempt.request) })
    const body: unknown = await response.json().catch(() => null)
    if (response.status === 200) {
      const value = decodeCogsProposal(body, company, attempt.invoiceId, attempt.lineId)
      return value !== null && value.proposalId.toLowerCase() === attempt.proposalId.toLowerCase()
        && value.status === (attempt.operation === 'prepare' ? 'Prepared' : 'Approved') ? { type: 'applied', value } : { type: 'unknown' }
    }
    const code = record(body) && typeof body.code === 'string' ? body.code : null
    return [400, 401, 403, 404, 415].includes(response.status) || [409, 422].includes(response.status) && code !== null && refusalCodes.has(code)
      ? { type: 'refused', status: response.status, code } : { type: 'unknown' }
  } catch { return { type: 'unknown' } }
}
