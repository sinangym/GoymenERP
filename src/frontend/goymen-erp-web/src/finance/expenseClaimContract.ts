/**
 * İP-15 / FNS-D142 wire contract — paths, bodies and strict decoders of the expense claim routes
 * (`FinanceEndpoints.ExpenseClaims.cs`, `ExpenseClaimV1.cs`):
 *
 *   GET  /finance/expense-claims                       -> FinanceExpenseClaimListViewV1
 *   GET  /finance/expense-claims/choices               -> FinanceExpenseClaimChoicesV1
 *   GET  /finance/expense-claims/{claimId}             -> FinanceExpenseClaimViewV1
 *   POST /finance/expense-claims/drafts                -> 200 FinanceExpenseClaimCommandResultV1 (409/422 same shape)
 *   POST /finance/expense-claims/{claimId}/submit      -> idem
 *   POST /finance/expense-claims/{claimId}/withdraw    -> idem
 *
 * Decoders fail CLOSED: exact keys, one bad row or a repeated id invalidates the answer. Amounts are decimal text and are
 * shown as the server wrote them (never parsed to a float).
 */

import { isUuid } from '../settings/discountLimitContract'

export const EXPENSE_CLAIMS_PATH = '/finance/expense-claims'
export const EXPENSE_CLAIM_CHOICES_PATH = `${EXPENSE_CLAIMS_PATH}/choices`
export const EXPENSE_CLAIM_DRAFTS_PATH = `${EXPENSE_CLAIMS_PATH}/drafts`

export function expenseClaimPath(claimId: string): string {
  return `${EXPENSE_CLAIMS_PATH}/${encodeURIComponent(claimId)}`
}

/** The claim's state commands; `return-to-draft` re-opens a waiting claim so it is resubmitted. */
export type ExpenseClaimAction = 'submit' | 'withdraw' | 'return-to-draft'

export function expenseClaimActionPath(claimId: string, action: ExpenseClaimAction): string {
  return `${expenseClaimPath(claimId)}/${action}`
}

export const EXPENSE_CLAIM_PROBLEM = {
  requestInvalid: 'finance_expense_claim_request_invalid',
  employeeInvalid: 'finance_expense_claim_employee_invalid',
  ownEmployeeMissing: 'finance_expense_claim_own_employee_missing',
  expenseItemInvalid: 'finance_expense_claim_expense_item_invalid',
  costCenterInvalid: 'finance_expense_claim_cost_center_invalid',
  moneyProfileUnavailable: 'finance_expense_claim_money_profile_unavailable',
  spentOnFuture: 'finance_expense_claim_spent_on_future',
  spentBeforeOpeningCutoff: 'finance_expense_claim_spent_before_opening_cutoff',
  amountScaleInvalid: 'finance_expense_claim_amount_scale_invalid',
  receiptRequired: 'finance_expense_claim_receipt_required',
  receiptInvalid: 'finance_expense_claim_receipt_invalid',
  receiptReused: 'finance_expense_claim_receipt_reused',
  statusInvalid: 'finance_expense_claim_status_invalid',
  notFound: 'finance_expense_claim_not_found',
  deciderExcluded: 'finance_expense_claim_decider_excluded',
  approverRoleMismatch: 'finance_expense_claim_approver_role_mismatch',
  secondStepUnverifiable: 'finance_expense_claim_second_step_unverifiable',
  unavailable: 'finance_expense_claim_unavailable',
} as const

/** Technical bounds mirrored from `FinanceExpenseClaimLimitsV1` (storage shape, not policy). */
export const EXPENSE_CLAIM_INPUT = {
  maximumLines: 100,
  descriptionMaximumLength: 500,
  lineDescriptionMaximumLength: 500,
  amountMaximumLength: 64,
  reasonMaximumLength: 1000,
} as const

export type ExpenseClaimStatus = 'Draft' | 'Submitted' | 'Withdrawn' | 'FirstApproved' | 'Approved' | 'Rejected'

export interface ExpenseClaimReceipt {
  readonly documentId: string
  readonly versionNo: number
  readonly sha256: string
}

export interface ExpenseClaimLine {
  readonly lineNo: number
  readonly expenseItemId: string
  readonly costCenterId: string
  readonly spentOn: string
  readonly amount: string
  readonly description: string
  readonly receipt: ExpenseClaimReceipt | null
}

export interface ExpenseClaim {
  readonly id: string
  readonly employeeId: string
  readonly employeeCode: string
  readonly employeeName: string
  readonly currencyId: string
  readonly description: string
  readonly status: ExpenseClaimStatus
  readonly total: string
  readonly version: string
  readonly preparedBy: string
  readonly preparedAtUtc: string
  readonly submittedAtUtc: string | null
  readonly lines: readonly ExpenseClaimLine[]
}

export interface ExpenseClaimSummary {
  readonly id: string
  readonly employeeId: string
  readonly employeeCode: string
  readonly employeeName: string
  readonly currencyId: string
  readonly status: ExpenseClaimStatus
  readonly total: string
  readonly version: string
  readonly preparedAtUtc: string
}

export interface ExpenseClaimChoice {
  readonly id: string
  readonly code: string
  readonly name: string
}

export interface ExpenseClaimChoices {
  readonly canManage: boolean
  readonly employees: readonly ExpenseClaimChoice[]
  readonly expenseItems: readonly ExpenseClaimChoice[]
  readonly costCenters: readonly ExpenseClaimChoice[]
  readonly currencies: readonly ExpenseClaimChoice[]
}

export interface ExpenseClaimLineBody {
  readonly expenseItemId: string
  readonly costCenterId: string
  readonly spentOn: string
  readonly amount: string
  readonly description: string
  readonly receipt: ExpenseClaimReceipt | null
}

export interface SaveExpenseClaimBody {
  readonly claimId: string
  readonly expectedVersion: string | null
  readonly employeeId: string | null
  readonly currencyId: string
  readonly description: string
  readonly lines: readonly ExpenseClaimLineBody[]
}

export interface ChangeExpenseClaimBody {
  readonly claimId: string
  readonly expectedVersion: string
  readonly reason: string
}

const STATUSES: readonly ExpenseClaimStatus[] = ['Draft', 'Submitted', 'Withdrawn', 'FirstApproved', 'Approved', 'Rejected']
const POSITIVE_VERSION = /^[1-9][0-9]*$/
const AMOUNT = /^[0-9]+(\.[0-9]+)?$/
const DATE = /^\d{4}-\d{2}-\d{2}$/
const SHA256 = /^[0-9A-Fa-f]{64}$/
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/
// eslint-disable-next-line no-control-regex
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function hasExactKeys(value: Record<string, unknown>, fields: readonly string[]): boolean {
  const keys = Object.keys(value)
  return keys.length === fields.length && fields.every((field) => Object.prototype.hasOwnProperty.call(value, field))
}

function isGuid(value: unknown): value is string {
  return isUuid(value) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(value)
}

function isText(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function isInstant(value: unknown): value is string {
  return typeof value === 'string' && INSTANT.test(value) && !Number.isNaN(Date.parse(value))
}

function isStatus(value: unknown): value is ExpenseClaimStatus {
  return typeof value === 'string' && (STATUSES as readonly string[]).includes(value)
}

/** A positive plain decimal as the server accepts it (no sign, exponent or grouping); `null` otherwise. */
export function normalizeAmount(text: string): string | null {
  const trimmed = text.trim()
  if (trimmed.length === 0 || trimmed.length > EXPENSE_CLAIM_INPUT.amountMaximumLength || !AMOUNT.test(trimmed)) return null
  return /[1-9]/.test(trimmed) ? trimmed : null
}

/** A text field as the server stores it: trimmed; `undefined` when empty, too long or holding control characters. */
export function normalizeClaimText(text: string, maximum: number): string | undefined {
  const trimmed = text.trim()
  return trimmed.length === 0 || trimmed.length > maximum || CONTROL.test(trimmed) ? undefined : trimmed
}

function decodeReceipt(raw: unknown): ExpenseClaimReceipt | null | undefined {
  if (raw === null) return null
  if (!isRecord(raw) || !hasExactKeys(raw, ['documentId', 'versionNo', 'sha256'])) return undefined
  if (!isGuid(raw.documentId) || typeof raw.versionNo !== 'number' || !Number.isInteger(raw.versionNo) || raw.versionNo < 1) return undefined
  if (typeof raw.sha256 !== 'string' || !SHA256.test(raw.sha256)) return undefined
  return { documentId: raw.documentId.toLowerCase(), versionNo: raw.versionNo, sha256: raw.sha256.toUpperCase() }
}

const LINE_FIELDS = ['lineNo', 'expenseItemId', 'costCenterId', 'spentOn', 'amount', 'description', 'receipt'] as const

function decodeLine(raw: unknown): ExpenseClaimLine | null {
  if (!isRecord(raw) || !hasExactKeys(raw, LINE_FIELDS)) return null
  if (typeof raw.lineNo !== 'number' || !Number.isInteger(raw.lineNo) || raw.lineNo < 1) return null
  if (!isGuid(raw.expenseItemId) || !isGuid(raw.costCenterId)) return null
  if (typeof raw.spentOn !== 'string' || !DATE.test(raw.spentOn)) return null
  if (typeof raw.amount !== 'string' || normalizeAmount(raw.amount) === null || !isText(raw.description)) return null
  const receipt = decodeReceipt(raw.receipt)
  if (receipt === undefined) return null
  return {
    lineNo: raw.lineNo,
    expenseItemId: raw.expenseItemId.toLowerCase(),
    costCenterId: raw.costCenterId.toLowerCase(),
    spentOn: raw.spentOn,
    amount: raw.amount,
    description: raw.description,
    receipt,
  }
}

const CLAIM_FIELDS = [
  'id', 'employeeId', 'employeeCode', 'employeeName', 'currencyId', 'description', 'status', 'total', 'version',
  'preparedBy', 'preparedAtUtc', 'submittedAtUtc', 'lines',
] as const

export function decodeExpenseClaim(raw: unknown): ExpenseClaim | null {
  if (!isRecord(raw) || !hasExactKeys(raw, CLAIM_FIELDS)) return null
  if (!isGuid(raw.id) || !isGuid(raw.employeeId) || !isText(raw.employeeCode) || !isText(raw.employeeName)) return null
  if (!isGuid(raw.currencyId) || !isText(raw.description) || !isStatus(raw.status)) return null
  if (typeof raw.total !== 'string' || !AMOUNT.test(raw.total)) return null
  if (typeof raw.version !== 'string' || !POSITIVE_VERSION.test(raw.version) || !isText(raw.preparedBy)) return null
  if (!isInstant(raw.preparedAtUtc) || (raw.submittedAtUtc !== null && !isInstant(raw.submittedAtUtc))) return null
  if (!Array.isArray(raw.lines) || raw.lines.length === 0) return null
  const lines: ExpenseClaimLine[] = []
  for (const item of raw.lines) {
    const line = decodeLine(item)
    if (line === null || line.lineNo !== lines.length + 1) return null
    lines.push(line)
  }
  return {
    id: raw.id.toLowerCase(),
    employeeId: raw.employeeId.toLowerCase(),
    employeeCode: raw.employeeCode,
    employeeName: raw.employeeName,
    currencyId: raw.currencyId.toLowerCase(),
    description: raw.description,
    status: raw.status,
    total: raw.total,
    version: raw.version,
    preparedBy: raw.preparedBy,
    preparedAtUtc: raw.preparedAtUtc,
    submittedAtUtc: raw.submittedAtUtc as string | null,
    lines,
  }
}

const SUMMARY_FIELDS = ['id', 'employeeId', 'employeeCode', 'employeeName', 'currencyId', 'status', 'total', 'version', 'preparedAtUtc'] as const

export function decodeExpenseClaimList(raw: unknown): readonly ExpenseClaimSummary[] | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['claims']) || !Array.isArray(raw.claims)) return null
  const rows: ExpenseClaimSummary[] = []
  const ids = new Set<string>()
  for (const item of raw.claims) {
    if (!isRecord(item) || !hasExactKeys(item, SUMMARY_FIELDS)) return null
    if (!isGuid(item.id) || !isGuid(item.employeeId) || !isText(item.employeeCode) || !isText(item.employeeName)) return null
    if (!isGuid(item.currencyId) || !isStatus(item.status) || typeof item.total !== 'string' || !AMOUNT.test(item.total)) return null
    if (typeof item.version !== 'string' || !POSITIVE_VERSION.test(item.version) || !isInstant(item.preparedAtUtc)) return null
    const id = item.id.toLowerCase()
    if (ids.has(id)) return null
    ids.add(id)
    rows.push({
      id,
      employeeId: item.employeeId.toLowerCase(),
      employeeCode: item.employeeCode,
      employeeName: item.employeeName,
      currencyId: item.currencyId.toLowerCase(),
      status: item.status,
      total: item.total,
      version: item.version,
      preparedAtUtc: item.preparedAtUtc,
    })
  }
  return rows
}

function decodeChoiceList(raw: unknown): readonly ExpenseClaimChoice[] | null {
  if (!Array.isArray(raw)) return null
  const rows: ExpenseClaimChoice[] = []
  const ids = new Set<string>()
  for (const item of raw) {
    if (!isRecord(item) || !hasExactKeys(item, ['id', 'code', 'name']) || !isGuid(item.id) || !isText(item.code) || !isText(item.name)) return null
    const id = item.id.toLowerCase()
    if (ids.has(id)) return null
    ids.add(id)
    rows.push({ id, code: item.code, name: item.name })
  }
  return rows
}

export function decodeExpenseClaimChoices(raw: unknown): ExpenseClaimChoices | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['canManage', 'employees', 'expenseItems', 'costCenters', 'currencies'])) return null
  if (typeof raw.canManage !== 'boolean') return null
  const employees = decodeChoiceList(raw.employees)
  const expenseItems = decodeChoiceList(raw.expenseItems)
  const costCenters = decodeChoiceList(raw.costCenters)
  const currencies = decodeChoiceList(raw.currencies)
  if (employees === null || expenseItems === null || costCenters === null || currencies === null) return null
  return { canManage: raw.canManage, employees, expenseItems, costCenters, currencies }
}

/**
 * kural 15.15: the approver's read-only view of a claim waiting for their decision — the claim and the names
 * of only the expense items and cost centers its lines carry.
 */
export type ExpenseClaimDecisionView = {
  readonly claim: ExpenseClaim
  readonly expenseItems: readonly ExpenseClaimChoice[]
  readonly costCenters: readonly ExpenseClaimChoice[]
}

export function expenseClaimDecisionViewPath(claimId: string): string {
  return `${expenseClaimPath(claimId)}/decision-view`
}

export function decodeExpenseClaimDecisionView(raw: unknown): ExpenseClaimDecisionView | null {
  if (!isRecord(raw) || !hasExactKeys(raw, ['claim', 'expenseItems', 'costCenters'])) return null
  const claim = decodeExpenseClaim(raw.claim)
  const expenseItems = decodeChoiceList(raw.expenseItems)
  const costCenters = decodeChoiceList(raw.costCenters)
  if (claim === null || expenseItems === null || costCenters === null) return null
  if (claim.status !== 'Submitted' && claim.status !== 'FirstApproved') return null
  return { claim, expenseItems, costCenters }
}

/** The 200 command answer: the claim as stored (the replay answers the first attempt's claim). */
export function decodeExpenseClaimCommand(raw: unknown): ExpenseClaim | null {
  if (!isRecord(raw) || raw.outcome !== 'Succeeded') return null
  return decodeExpenseClaim(raw.resource)
}
