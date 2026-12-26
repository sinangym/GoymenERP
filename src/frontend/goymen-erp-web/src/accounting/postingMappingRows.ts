import type { PostingMappingRow } from './postingMappingApi'
import type { WaitingSourceDocument } from './sourceVoucherApi'
import { POSTING_MAPPING_TEXT as T } from './postingMappingText'

/** One mapping row as it is sent: selectors decide which document line it answers, the account is always the user's own choice. */
export type MappingDraftRow = Omit<PostingMappingRow, 'accountCode'>
/** What the user changed on top of the active version: an account per row, or null for a row left out of the new version. */
export type MappingEdits = ReadonlyMap<string, MappingDraftRow | null>
export type MappingOperation = 'sale' | 'sales-return' | 'purchase'

/** The values Accounting's consumers send; a selector that can never match its line is not offered (no silent dead row). */
export const SALES_RETURN = 'sales-return'
export const ITEM_TYPES = ['Steel', 'Service', 'Scrap'] as const
export const OPERATION_KEYS: Record<MappingOperation, readonly string[]> = {
  sale: ['receivable', 'revenue', 'vat-output', 'withholding-receivable'],
  'sales-return': ['receivable', 'revenue', 'vat-output', 'withholding-receivable'],
  purchase: ['payable', 'inventory', 'expense', 'vat-input', 'withholding-payable'],
}
const PURCHASE_PURPOSES: Record<string, readonly string[]> = { inventory: ['production-input', 'resale'], expense: ['service', 'expense'] }
export const selectorsOf = (operation: MappingOperation, key: string) => ({
  itemType: key === 'revenue' || key === 'inventory' || key === 'expense',
  isExport: operation !== 'purchase' && key === 'revenue',
  vatRate: key === 'vat-output' || key === 'vat-input',
  purposes: operation === 'purchase' ? PURCHASE_PURPOSES[key] ?? [] : [],
})
/** The exact text the invoice events carry: no trailing zero, no comma. */
export const isVatRate = (value: string) => /^(0|[1-9][0-9]?|100)$|^(0|[1-9][0-9]?)\.[0-9]*[1-9]$/.test(value)

export const rowKey = (row: Omit<MappingDraftRow, 'accountId'>) =>
  JSON.stringify([row.purpose, row.mappingKey, row.itemType, row.linePurpose, row.isExport, row.vatRateCode,
    row.treasuryAccountId ?? null, row.expenseItemId ?? null, row.costCenterDepartmentId ?? null, row.productFamilyId ?? null])
export const cogsRow = (mappingKey: string, accountId: string): MappingDraftRow => ({ purpose: 'cost-of-goods-sold', mappingKey, accountId,
  itemType: null, linePurpose: null, isExport: null, vatRateCode: null })

/** The next version: every active row in its order with the user's changes, then the rows the user added. */
export function applyEdits(active: readonly PostingMappingRow[], edits: MappingEdits): readonly MappingDraftRow[] {
  const base = active.map(({ accountCode: _code, ...row }) => row)
  const known = new Set(base.map(rowKey))
  return [...base.map(row => edits.has(rowKey(row)) ? edits.get(rowKey(row)) ?? null : row),
    ...[...edits].filter(([key]) => !known.has(key)).map(([, row]) => row)].filter(row => row !== null)
}

const orRaw = (labels: Record<string, string>, value: string) => Object.hasOwn(labels, value) ? labels[value] : value
export const operationLabel = (row: Pick<MappingDraftRow, 'purpose' | 'linePurpose'>) =>
  row.purpose === 'sales-invoice' && row.linePurpose === SALES_RETURN ? T.operations['sales-return'] : orRaw(T.purposes, row.purpose)
export const purposeLabel = (row: Omit<MappingDraftRow, 'accountId'>) => row.treasuryAccountId !== undefined ? T.treasuryRef(row.treasuryAccountId.slice(0, 8))
  : row.expenseItemId !== undefined ? T.expenseItemRef(row.expenseItemId.slice(0, 8), row.costCenterDepartmentId?.slice(0, 8))
  : row.productFamilyId !== undefined ? T.familyRef(row.productFamilyId.slice(0, 8))
  : row.linePurpose === null || row.purpose === 'sales-invoice' && row.linePurpose === SALES_RETURN ? T.all : orRaw(T.linePurposes, row.linePurpose)
export const itemTypeLabel = (value: string | null) => value === null ? T.all : orRaw(T.itemTypes, value)
export const exportLabel = (value: boolean | null) => value === null ? T.all : value ? T.exportYes : T.exportNo

type PlanAccounts = readonly { readonly accountId: string; readonly code: string }[]
const parentCodes = new WeakMap<PlanAccounts, ReadonlySet<string>>()
/**
 * The codes of the plan that have a sub-account in it: another code continues them after a separator. The plan does not name its
 * separator, so any character that is neither a letter nor a digit counts; "12" is not the parent of "120".
 */
function parentsOf(accounts: PlanAccounts): ReadonlySet<string> {
  const known = parentCodes.get(accounts)
  if (known) return known
  const codes = new Set(accounts.map(account => account.code)); const parents = new Set<string>()
  for (const code of codes) for (const { index } of code.matchAll(/[^\p{L}\p{N}]/gu)) if (codes.has(code.slice(0, index))) parents.add(code.slice(0, index))
  parentCodes.set(accounts, parents)
  return parents
}
/** A warning, never a refusal: the accountant may book on a parent account knowingly. */
export function parentAccountWarnings(rows: readonly Pick<MappingDraftRow, 'accountId'>[], accounts: PlanAccounts): readonly string[] {
  const parents = parentsOf(accounts); const chosen = new Set(rows.map(row => row.accountId.toLowerCase()))
  return accounts.filter(account => parents.has(account.code) && chosen.has(account.accountId.toLowerCase())).map(account => T.parentAccount(account.code))
}

/** What must be settled outside this screen before the row may be activated. */
export function rowWarnings(rows: readonly Pick<MappingDraftRow, 'purpose' | 'mappingKey' | 'linePurpose' | 'isExport'>[]): readonly string[] {
  const sales = rows.filter(row => row.purpose === 'sales-invoice')
  return [...sales.some(row => row.isExport !== null) ? [T.exportWarning] : [],
    ...sales.some(row => row.mappingKey === 'withholding-receivable' && row.linePurpose === SALES_RETURN) ? [T.returnWithholdingWarning] : []]
}

const OPERATION_OF_KIND: Record<string, MappingOperation> = { 'sales-invoice': 'sale', 'sales-return-invoice': 'sales-return', 'purchase-invoice': 'purchase' }
/** Which mapping row the waiting documents ask for. The admission names only its reason, so nothing more exact is claimed. */
export function missingMappings(waiting: readonly WaitingSourceDocument[], active: readonly PostingMappingRow[]): readonly { readonly text: string; readonly count: number }[] {
  const counts = new Map<string, number>()
  for (const document of waiting) {
    if (!Object.hasOwn(OPERATION_OF_KIND, document.documentKind)) continue
    const operation = OPERATION_OF_KIND[document.documentKind]
    const detail = document.reasonCode === 'withholding_counter_pending' ? rowsOf(operation, active).some(row => row.mappingKey === 'withholding-receivable') ? T.missingRetry : T.missingRow(T.keys['withholding-receivable'])
      : document.reasonCode === 'mapping_ambiguous' ? T.missingAmbiguous
        : document.reasonCode === 'export_unknown_pending' ? T.missingExport
          : document.reasonCode === 'mapping_pending' ? pending(operation, active) : null
    if (detail === null) continue
    const text = `${T.operations[operation]}: ${detail}`
    counts.set(text, (counts.get(text) ?? 0) + 1)
  }
  return [...counts].map(([text, count]) => ({ text, count }))
}
const rowsOf = (operation: MappingOperation, active: readonly PostingMappingRow[]) => active.filter(row => operation === 'purchase'
  ? row.purpose === 'purchase-invoice' : row.purpose === 'sales-invoice' && (row.linePurpose === SALES_RETURN) === (operation === 'sales-return'))
function pending(operation: MappingOperation, active: readonly PostingMappingRow[]): string {
  const rows = rowsOf(operation, active)
  const absent = OPERATION_KEYS[operation].filter(key => !key.startsWith('withholding-') && !rows.some(row => row.mappingKey === key))
  return absent.length === 0 ? T.missingSelector : T.missingRow(absent.map(key => T.keys[key]).join(', '))
}
