/**
 * KK-2 (FNS-D201, E-42): strict decoders for `GET /api/v1/finance/company-cards`, `GET …/company-cards/{cardId}` and the card
 * command result. Exact key sets from contracts/openapi/goymen-erp-v1.json; any extra, missing or mistyped field is `null`.
 * Limit, usage, statement totals and open amounts stay the server's canonical text; the screen never computes them.
 */
import { isBoundUuid, isInstant, isOpaqueVersion } from './contract'
import { isDateOnly } from './dateOnly'
import { isNonNegativeDecimalText, isPositiveDecimalText } from './decimalText'
import { hasExactKeys } from './wireShape'

export type CardStatus = 'Active' | 'Closed'
export type CardProposalKind = 'Open' | 'ChangeLimit' | 'Close'
export type CardProposalStatus = 'Proposed' | 'Approved' | 'Rejected'
export type CardSpendStatus = 'Recorded' | 'Cancelled'

export interface CompanyCard {
  readonly id: string; readonly companyId: string; readonly bankPartyId: string; readonly bankCompanyAccountId: string
  readonly paymentBankAccountId: string; readonly label: string; readonly lastFour: string; readonly currencyId: string
  readonly limitAmount: string; readonly usedAmount: string; readonly remainingAmount: string; readonly exceedsLimit: boolean
  readonly status: CardStatus; readonly version: string
}
export interface CardProposal {
  readonly id: string; readonly companyId: string; readonly cardId: string; readonly kind: CardProposalKind
  readonly bankPartyId: string; readonly bankCompanyAccountId: string; readonly paymentBankAccountId: string
  readonly label: string; readonly lastFour: string; readonly currencyId: string; readonly limitAmount: string | null
  readonly cardExpectedVersion: string | null; readonly reason: string; readonly status: CardProposalStatus
  readonly isOwnProposal: boolean; readonly proposedAtUtc: string; readonly decidedAtUtc: string | null
  readonly decisionReason: string | null; readonly version: string
}
export interface CardSpend {
  readonly id: string; readonly companyId: string; readonly cardId: string; readonly spentOn: string; readonly amount: string
  readonly documentReference: string; readonly spenderUserId: string; readonly expenseItemId: string | null
  readonly payableOpenItemId: string | null; readonly description: string | null; readonly statementId: string | null
  readonly status: CardSpendStatus; readonly cancelReason: string | null; readonly version: string
}
export interface CardStatementPayment { readonly expensePaymentId: string; readonly amount: string; readonly effective: boolean; readonly linkedAtUtc: string }
export interface CardStatement {
  readonly id: string; readonly companyId: string; readonly cardId: string; readonly statementDate: string; readonly dueDate: string
  readonly reference: string | null; readonly totalAmount: string; readonly paidAmount: string; readonly openAmount: string
  readonly isPaid: boolean; readonly payments: readonly CardStatementPayment[]; readonly version: string
}
export interface CardCurrency { readonly currencyId: string; readonly code: string; readonly displayLabel: string }
export interface CardPaymentAccount { readonly bankAccountId: string; readonly currencyId: string; readonly displayName: string }
export interface CardPartyDisplay { readonly partyId: string; readonly code: string; readonly legalName: string; readonly tradeName: string | null }
export interface CardExpenseItem { readonly expenseItemId: string; readonly code: string; readonly displayName: string | null; readonly isCardStatementPayment: boolean }
export interface CardPayableItem {
  readonly openItemId: string; readonly partyId: string; readonly companyAccountId: string; readonly outstandingAmount: string
  readonly economicDate: string; readonly dueOn: string | null; readonly version: string
}
export interface CardStatementPaymentCandidate {
  readonly expensePaymentId: string; readonly amount: string; readonly occurredOn: string; readonly recordedAtUtc: string; readonly reference: string | null
}
export interface CardWorkspace {
  readonly cards: readonly CompanyCard[]; readonly pendingProposals: readonly CardProposal[]; readonly currencies: readonly CardCurrency[]
  readonly paymentAccounts: readonly CardPaymentAccount[]; readonly partyDisplays: readonly CardPartyDisplay[]
}
export interface CardDetail {
  readonly card: CompanyCard; readonly spends: readonly CardSpend[]; readonly statements: readonly CardStatement[]
  readonly proposals: readonly CardProposal[]; readonly expenseItems: readonly CardExpenseItem[]; readonly payableItems: readonly CardPayableItem[]
  readonly statementPayments: readonly CardStatementPaymentCandidate[]; readonly candidatesTruncated: boolean
  readonly partyDisplays: readonly CardPartyDisplay[]
}
export interface CardCommandResult {
  readonly outcome: string; readonly code: string | null; readonly proposal: CardProposal | null; readonly card: CompanyCard | null
  readonly spend: CardSpend | null; readonly statement: CardStatement | null; readonly replayed: boolean; readonly originalCorrelationId: string | null
}

const CARD_FIELDS = ['id', 'companyId', 'bankPartyId', 'bankCompanyAccountId', 'paymentBankAccountId', 'label', 'lastFour', 'currencyId',
  'limitAmount', 'usedAmount', 'remainingAmount', 'exceedsLimit', 'status', 'version'] as const
const PROPOSAL_FIELDS = ['id', 'companyId', 'cardId', 'kind', 'bankPartyId', 'bankCompanyAccountId', 'paymentBankAccountId', 'label',
  'lastFour', 'currencyId', 'limitAmount', 'cardExpectedVersion', 'reason', 'status', 'isOwnProposal', 'proposedAtUtc', 'decidedAtUtc',
  'decisionReason', 'version'] as const
const SPEND_FIELDS = ['id', 'companyId', 'cardId', 'spentOn', 'amount', 'documentReference', 'spenderUserId', 'expenseItemId',
  'payableOpenItemId', 'description', 'statementId', 'status', 'cancelReason', 'version'] as const
const PAYMENT_FIELDS = ['expensePaymentId', 'amount', 'effective', 'linkedAtUtc'] as const
const STATEMENT_FIELDS = ['id', 'companyId', 'cardId', 'statementDate', 'dueDate', 'reference', 'totalAmount', 'paidAmount', 'openAmount',
  'isPaid', 'payments', 'version'] as const
const CURRENCY_FIELDS = ['currencyId', 'code', 'displayLabel'] as const
const ACCOUNT_FIELDS = ['bankAccountId', 'currencyId', 'displayName'] as const
const PARTY_FIELDS = ['partyId', 'code', 'legalName', 'tradeName'] as const
const ITEM_FIELDS = ['expenseItemId', 'code', 'displayName', 'isCardStatementPayment'] as const
const PAYABLE_FIELDS = ['openItemId', 'partyId', 'companyAccountId', 'outstandingAmount', 'economicDate', 'dueOn', 'version'] as const
const CANDIDATE_FIELDS = ['expensePaymentId', 'amount', 'occurredOn', 'recordedAtUtc', 'reference'] as const
const WORKSPACE_FIELDS = ['cards', 'pendingProposals', 'currencies', 'paymentAccounts', 'partyDisplays'] as const
const DETAIL_FIELDS = ['card', 'spends', 'statements', 'proposals', 'expenseItems', 'payableItems', 'statementPayments',
  'candidatesTruncated', 'partyDisplays'] as const
const RESULT_FIELDS = ['outcome', 'code', 'proposal', 'card', 'spend', 'statement', 'replayed', 'originalCorrelationId'] as const

type Wire = Record<string, unknown>
const record = (value: unknown): value is Wire => typeof value === 'object' && value !== null && !Array.isArray(value)
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const date = (value: unknown): boolean => typeof value === 'string' && isDateOnly(value)
const nullable = (value: unknown, valid: (item: unknown) => boolean) => value === null || valid(value)
const signedDecimal = (value: unknown) => typeof value === 'string' && /^-?(0|[1-9]\d*)(\.\d+)?$/.test(value)
const sameCompany = (value: unknown, company: string) => isBoundUuid(value) && (value as string).toLowerCase() === company.toLowerCase()
const oneOf = <T extends string>(value: unknown, values: readonly T[]): value is T => typeof value === 'string' && values.includes(value as T)
const lastFour = (value: unknown) => typeof value === 'string' && /^\d{4}$/.test(value)

function list<T>(value: unknown, decode: (item: unknown) => T | null, key: (item: T) => string): readonly T[] | null {
  if (!Array.isArray(value)) return null
  const items = value.map(decode)
  if (items.some(item => item === null)) return null
  const decoded = items as T[]
  return new Set(decoded.map(key)).size === decoded.length ? decoded : null
}

export function decodeCompanyCard(value: unknown, company: string): CompanyCard | null {
  if (!record(value) || !hasExactKeys(value, CARD_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.bankPartyId) || !isBoundUuid(value.bankCompanyAccountId) || !isBoundUuid(value.paymentBankAccountId)
    || !text(value.label) || !lastFour(value.lastFour) || !isBoundUuid(value.currencyId) || !isPositiveDecimalText(value.limitAmount)
    || !isNonNegativeDecimalText(value.usedAmount) || !signedDecimal(value.remainingAmount) || typeof value.exceedsLimit !== 'boolean'
    || !oneOf(value.status, ['Active', 'Closed'] as const) || !isOpaqueVersion(value.version)) return null
  return value as unknown as CompanyCard
}

export function decodeCardProposal(value: unknown, company: string): CardProposal | null {
  if (!record(value) || !hasExactKeys(value, PROPOSAL_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.cardId) || !oneOf(value.kind, ['Open', 'ChangeLimit', 'Close'] as const)
    || !isBoundUuid(value.bankPartyId) || !isBoundUuid(value.bankCompanyAccountId) || !isBoundUuid(value.paymentBankAccountId)
    || !text(value.label) || !lastFour(value.lastFour) || !isBoundUuid(value.currencyId)
    || !nullable(value.limitAmount, isPositiveDecimalText) || (value.kind === 'Close') !== (value.limitAmount === null)
    || !nullable(value.cardExpectedVersion, isOpaqueVersion) || (value.kind === 'Open') !== (value.cardExpectedVersion === null)
    || !text(value.reason) || !oneOf(value.status, ['Proposed', 'Approved', 'Rejected'] as const) || typeof value.isOwnProposal !== 'boolean'
    || !isInstant(value.proposedAtUtc) || !nullable(value.decidedAtUtc, isInstant) || !nullable(value.decisionReason, text)
    || (value.status === 'Proposed') !== (value.decidedAtUtc === null) || !isOpaqueVersion(value.version)) return null
  return value as unknown as CardProposal
}

export function decodeCardSpend(value: unknown, company: string): CardSpend | null {
  if (!record(value) || !hasExactKeys(value, SPEND_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.cardId) || !date(value.spentOn) || !isPositiveDecimalText(value.amount) || !text(value.documentReference)
    || !text(value.spenderUserId) || !nullable(value.expenseItemId, isBoundUuid) || !nullable(value.payableOpenItemId, isBoundUuid)
    || (value.expenseItemId === null) === (value.payableOpenItemId === null) || !nullable(value.description, text)
    || !nullable(value.statementId, isBoundUuid) || !oneOf(value.status, ['Recorded', 'Cancelled'] as const)
    || !nullable(value.cancelReason, text) || (value.status === 'Cancelled') !== (value.cancelReason !== null)
    || !isOpaqueVersion(value.version)) return null
  return value as unknown as CardSpend
}

const statementPayment = (value: unknown): CardStatementPayment | null => record(value) && hasExactKeys(value, PAYMENT_FIELDS)
  && isBoundUuid(value.expensePaymentId) && isPositiveDecimalText(value.amount) && typeof value.effective === 'boolean'
  && isInstant(value.linkedAtUtc) ? value as unknown as CardStatementPayment : null

export function decodeCardStatement(value: unknown, company: string): CardStatement | null {
  if (!record(value) || !hasExactKeys(value, STATEMENT_FIELDS) || !isBoundUuid(value.id) || !sameCompany(value.companyId, company)
    || !isBoundUuid(value.cardId) || !date(value.statementDate) || !date(value.dueDate) || !nullable(value.reference, text)
    || !isNonNegativeDecimalText(value.totalAmount) || !isNonNegativeDecimalText(value.paidAmount) || !signedDecimal(value.openAmount)
    || typeof value.isPaid !== 'boolean' || !isOpaqueVersion(value.version)) return null
  const payments = list(value.payments, statementPayment, entry => entry.expensePaymentId)
  return payments === null ? null : { ...(value as unknown as CardStatement), payments }
}

const currency = (value: unknown): CardCurrency | null => record(value) && hasExactKeys(value, CURRENCY_FIELDS)
  && isBoundUuid(value.currencyId) && text(value.code) && text(value.displayLabel) ? value as unknown as CardCurrency : null
const account = (value: unknown): CardPaymentAccount | null => record(value) && hasExactKeys(value, ACCOUNT_FIELDS)
  && isBoundUuid(value.bankAccountId) && isBoundUuid(value.currencyId) && text(value.displayName) ? value as unknown as CardPaymentAccount : null
const party = (value: unknown): CardPartyDisplay | null => record(value) && hasExactKeys(value, PARTY_FIELDS)
  && isBoundUuid(value.partyId) && text(value.code) && text(value.legalName) && (value.tradeName === null || typeof value.tradeName === 'string')
  ? value as unknown as CardPartyDisplay : null
const expenseItem = (value: unknown): CardExpenseItem | null => record(value) && hasExactKeys(value, ITEM_FIELDS)
  && isBoundUuid(value.expenseItemId) && text(value.code) && nullable(value.displayName, text)
  && typeof value.isCardStatementPayment === 'boolean' ? value as unknown as CardExpenseItem : null
const payable = (value: unknown): CardPayableItem | null => record(value) && hasExactKeys(value, PAYABLE_FIELDS)
  && isBoundUuid(value.openItemId) && isBoundUuid(value.partyId) && isBoundUuid(value.companyAccountId)
  && isPositiveDecimalText(value.outstandingAmount) && date(value.economicDate) && nullable(value.dueOn, date)
  && isOpaqueVersion(value.version) ? value as unknown as CardPayableItem : null
const candidate = (value: unknown): CardStatementPaymentCandidate | null => record(value) && hasExactKeys(value, CANDIDATE_FIELDS)
  && isBoundUuid(value.expensePaymentId) && isPositiveDecimalText(value.amount) && date(value.occurredOn)
  && isInstant(value.recordedAtUtc) && nullable(value.reference, text) ? value as unknown as CardStatementPaymentCandidate : null

export function decodeCardWorkspace(value: unknown, company: string): CardWorkspace | null {
  if (!record(value) || !hasExactKeys(value, WORKSPACE_FIELDS)) return null
  const cards = list(value.cards, entry => decodeCompanyCard(entry, company), entry => entry.id)
  const pendingProposals = list(value.pendingProposals, entry => decodeCardProposal(entry, company), entry => entry.id)
  const currencies = list(value.currencies, currency, entry => entry.currencyId)
  const paymentAccounts = list(value.paymentAccounts, account, entry => entry.bankAccountId)
  const partyDisplays = list(value.partyDisplays, party, entry => entry.partyId)
  if (cards === null || pendingProposals === null || currencies === null || paymentAccounts === null || partyDisplays === null
    || pendingProposals.some(entry => entry.status !== 'Proposed')) return null
  return { cards, pendingProposals, currencies, paymentAccounts, partyDisplays }
}

export function decodeCardDetail(value: unknown, company: string, cardId: string): CardDetail | null {
  if (!record(value) || !hasExactKeys(value, DETAIL_FIELDS) || typeof value.candidatesTruncated !== 'boolean') return null
  const card = decodeCompanyCard(value.card, company)
  if (card === null || card.id.toLowerCase() !== cardId.toLowerCase()) return null
  const spends = list(value.spends, entry => decodeCardSpend(entry, company), entry => entry.id)
  const statements = list(value.statements, entry => decodeCardStatement(entry, company), entry => entry.id)
  const proposals = list(value.proposals, entry => decodeCardProposal(entry, company), entry => entry.id)
  const expenseItems = list(value.expenseItems, expenseItem, entry => entry.expenseItemId)
  const payableItems = list(value.payableItems, payable, entry => entry.openItemId)
  const statementPayments = list(value.statementPayments, candidate, entry => entry.expensePaymentId)
  const partyDisplays = list(value.partyDisplays, party, entry => entry.partyId)
  if (spends === null || statements === null || proposals === null || expenseItems === null || payableItems === null
    || statementPayments === null || partyDisplays === null
    || spends.some(entry => entry.cardId !== card.id) || statements.some(entry => entry.cardId !== card.id)
    || proposals.some(entry => entry.cardId !== card.id)) return null
  return { card, spends, statements, proposals, expenseItems, payableItems, statementPayments,
    candidatesTruncated: value.candidatesTruncated, partyDisplays }
}

export function decodeCardCommandResult(value: unknown, company: string): CardCommandResult | null {
  if (!record(value) || !hasExactKeys(value, RESULT_FIELDS) || !text(value.outcome) || !nullable(value.code, text)
    || typeof value.replayed !== 'boolean' || !nullable(value.originalCorrelationId, text)) return null
  const proposal = value.proposal === null ? null : decodeCardProposal(value.proposal, company)
  const card = value.card === null ? null : decodeCompanyCard(value.card, company)
  const spend = value.spend === null ? null : decodeCardSpend(value.spend, company)
  const statement = value.statement === null ? null : decodeCardStatement(value.statement, company)
  if (value.proposal !== null && proposal === null || value.card !== null && card === null
    || value.spend !== null && spend === null || value.statement !== null && statement === null) return null
  return { outcome: value.outcome, code: value.code as string | null, proposal, card, spend, statement, replayed: value.replayed,
    originalCorrelationId: value.originalCorrelationId as string | null }
}
