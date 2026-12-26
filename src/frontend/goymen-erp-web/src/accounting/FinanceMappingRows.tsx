import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchBankAccountMaster, fetchCashAccounts, fetchExpenseItems } from '../finance/expensePaymentHttp'
import { fetchStockProductFamilyOptions } from '../inventory/stockDisplayApi'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { purposeLabel, rowKey, type MappingDraftRow } from './postingMappingRows'
import { POSTING_MAPPING_TEXT as T } from './postingMappingText'
import styles from './Accounting.module.css'

type Choice = { readonly id: string; readonly name: string }
type Source = 'cash' | 'bank' | 'expense' | 'family'
/** Only what a published Finance rule asks for; a row nothing reads is not offered. Cards, instruments and offsets wait for their consumer.
 * The weighing difference is offered before its documents arrive: its accounts are the accountant's own choice. */
const FINANCE_ROWS: readonly { readonly purpose: string; readonly key: string; readonly source?: Source }[] = [
  { purpose: 'treasury', key: 'cash', source: 'cash' }, { purpose: 'treasury', key: 'bank', source: 'bank' },
  { purpose: 'expense-item', key: 'expense', source: 'expense' },
  { purpose: 'party-bank-receipt', key: 'party' }, { purpose: 'party-bank-receipt', key: 'pos-commission' },
  { purpose: 'party-cash-receipt', key: 'party' }, { purpose: 'party-payment', key: 'party' },
  ...['customer-advance', 'supplier-advance', 'customer-receivable', 'supplier-payable'].map(key => ({ purpose: 'party-advance', key })),
  { purpose: 'rejected-expense', key: 'rejected-expense-receivable' },
  { purpose: 'cash-exchange', key: 'realized-gain' }, { purpose: 'cash-exchange', key: 'realized-loss' },
  ...['principal', 'interest', 'bsmv', 'kkdf', 'commission', 'fee', 'vat', 'accrued-total'].map(key => ({ purpose: 'credit', key })),
  { purpose: 'employee-advance', key: 'employee-advance' },
  ...['150', '151', '152', '153'].map(key => ({ purpose: 'product-stock', key, source: 'family' as const })),
  ...['material-expense', 'reflection', 'scrap-value', 'scrap-expense'].map(key => ({ purpose: 'production-cost', key })),
  { purpose: 'weighing-difference', key: 'weighing-difference-stock' }, { purpose: 'weighing-difference', key: 'weighing-difference-counter' },
]

/** Names from Finance's own lists. An inactive account keeps its name because an existing row may still carry it; null means unreadable. */
function useChoices(source: Source | undefined) {
  const shell = useShellState(); const context = contextKey(shell); const company = shell.activeContext?.companyId ?? ''
  return useQuery({ queryKey: [context === null ? 'unbound' : contextKeyString(context), shell.routeEntryGeneration, 'accounting-mapping-finance-names', source],
    enabled: source !== undefined && context !== null && company !== '', retry: false,
    queryFn: async ({ signal }): Promise<readonly Choice[] | null> => {
      if (source === 'cash') { const answer = await fetchCashAccounts(company, signal)
        return answer.type === 'ok-single' ? answer.data.items.map(item => ({ id: item.id, name: item.displayName })) : null }
      if (source === 'bank') { const answer = await fetchBankAccountMaster(company, signal)
        return answer.type === 'ok-single' ? answer.data.items.map(item => ({ id: item.account.id, name: item.account.displayName })) : null }
      if (source === 'family') { const answer = await fetchStockProductFamilyOptions(company, signal)
        return answer.type === 'ok-single' ? answer.data.map(item => ({ id: item.familyId, name: item.displayName })) : null }
      const answer = await fetchExpenseItems(company, signal)
      return answer.type === 'ok-single' ? answer.data.items.map(item => ({ id: item.id, name: item.displayName ?? item.code })) : null
    } })
}

/** The line purpose cell; a finance row shows the account or item it is for, by name when the name can be read. */
export function MappingPurposeCell({ row }: { readonly row: MappingDraftRow }) {
  const id = row.treasuryAccountId ?? row.expenseItemId ?? row.productFamilyId
  const names = useChoices(id === undefined ? undefined : row.expenseItemId !== undefined ? 'expense' : row.productFamilyId !== undefined ? 'family' : row.mappingKey === 'cash' ? 'cash' : row.mappingKey === 'bank' ? 'bank' : undefined)
  const name = names.data?.find(item => item.id.toLowerCase() === id?.toLowerCase())?.name
  return <td>{name === undefined ? purposeLabel(row) : `${name}${row.costCenterDepartmentId === undefined ? '' : ` · ${T.department(row.costCenterDepartmentId.slice(0, 8))}`}`}</td>
}

export function AddFinanceRow({ accounts, taken, onAdd }: { readonly accounts: readonly { readonly accountId: string; readonly code: string; readonly name: string }[]
  readonly taken: ReadonlySet<string>; readonly onAdd: (row: MappingDraftRow) => void }) {
  const [index, setIndex] = useState(''); const [target, setTarget] = useState(''); const [accountId, setAccountId] = useState('')
  const kind = index === '' ? undefined : FINANCE_ROWS[Number(index)]; const names = useChoices(kind?.source)
  const row: MappingDraftRow = { purpose: kind?.purpose ?? '', mappingKey: kind?.key ?? '', accountId, itemType: null, linePurpose: null, isExport: null, vatRateCode: null,
    ...kind?.purpose === 'treasury' ? { treasuryAccountId: target } : {}, ...kind?.purpose === 'expense-item' ? { expenseItemId: target } : {},
    ...kind?.source === 'family' && target !== '' ? { productFamilyId: target } : {} }
  const duplicate = taken.has(rowKey(row)); const missing = kind === undefined || accountId === '' || kind.source !== undefined && kind.source !== 'family' && target === ''
  return <fieldset><legend>{T.addFinance}</legend><p>{T.financeRule}</p><div className={styles.form}>
    <label className={styles.control}>{T.financeKind}<select value={index} onChange={event => { setIndex(event.target.value); setTarget(''); setAccountId('') }}>
      <option value="">{T.chooseKey}</option>{FINANCE_ROWS.map((item, position) => <option key={`${item.purpose}:${item.key}`} value={position}>{T.purposes[item.purpose]} · {T.keys[item.key]}</option>)}</select></label>
    {kind?.source === undefined ? null : <label className={styles.control}>{kind.source === 'family' ? T.familyTarget : T.financeTarget}<select value={target} disabled={!names.data} onChange={event => setTarget(event.target.value)}>
      <option value="">{kind.source === 'family' ? T.allFamilies : T.chooseTarget}</option>{names.data?.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>}
    <label className={styles.control}>{T.account}<select value={accountId} onChange={event => setAccountId(event.target.value)}><option value="">{T.choose}</option>
      {accounts.map(account => <option key={account.accountId} value={account.accountId}>{account.code} · {account.name}</option>)}</select></label></div>
    {kind?.source !== undefined && names.isPending ? <p>{T.targetsLoading}</p> : null}
    {kind?.source !== undefined && !names.isPending && !names.data ? <p role="alert" className={styles.error}>{kind.source === 'family' ? T.familiesUnavailable : T.targetsUnavailable}</p> : null}
    {names.data?.length === 0 ? <p>{T.targetsEmpty}</p> : null}
    {duplicate ? <p role="alert" className={styles.error}>{T.duplicate}</p> : null}
    <button type="button" disabled={missing || duplicate} onClick={() => { onAdd(row); setIndex(''); setTarget(''); setAccountId('') }}>{T.addFinanceButton}</button>
  </fieldset>
}
