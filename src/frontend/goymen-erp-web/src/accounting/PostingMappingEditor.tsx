import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { isDateOnly } from '../finance/dateOnly'
import { fetchSourceVouchers } from './sourceVoucherApi'
import { POSTING_MAPPING_TEXT as T } from './postingMappingText'
import type { PostingMappingAttempt, PostingMappingRow, PostingMappingWorkspace } from './postingMappingApi'
import { applyEdits, cogsRow, exportLabel, isVatRate, ITEM_TYPES, itemTypeLabel, missingMappings, OPERATION_KEYS, operationLabel, parentAccountWarnings, purposeLabel,
  rowKey, rowWarnings, SALES_RETURN, selectorsOf, type MappingDraftRow, type MappingEdits, type MappingOperation } from './postingMappingRows'
import { AddFinanceRow, MappingPurposeCell } from './FinanceMappingRows'
import styles from './Accounting.module.css'

type Accounts = PostingMappingWorkspace['accounts']

export function MappingRowCells({ row }: { readonly row: MappingDraftRow }) {
  return <><td>{operationLabel(row)}</td><td>{T.keys[row.mappingKey]}</td><MappingPurposeCell row={row} /><td>{itemTypeLabel(row.itemType)}</td>
    <td>{row.vatRateCode ?? T.all}</td><td>{exportLabel(row.isExport)}</td></>
}
export const MappingRowHeads = () => <>{[T.purpose, T.key, T.linePurpose, T.itemType, T.vatRate, T.isExport, T.account]
  .map(label => <th key={label} scope="col">{label}</th>)}</>
export const MappingWarnings = ({ rows, accounts }: { readonly rows: readonly MappingDraftRow[]; readonly accounts: Accounts }) =>
  [...rowWarnings(rows), ...parentAccountWarnings(rows, accounts)].map(text => <p key={text} role="note" className={styles.noticeWarn}>{text}</p>)

/** The mapping rows the waiting documents ask for, from the same list the voucher page shows. */
export function MissingMappings({ company, scope, active }: { readonly company: string; readonly scope: string; readonly active: readonly PostingMappingRow[] }) {
  const query = useQuery({ queryKey: [scope, 'accounting-mapping-waiting-documents'], queryFn: ({ signal }) => fetchSourceVouchers(company, signal) })
  const missing = query.data?.type === 'ok-single' ? missingMappings(query.data.data.waiting, active) : null
  return <section aria-labelledby="mapping-missing-title"><h2 id="mapping-missing-title">{T.missingTitle}</h2>
    {query.isPending ? <p>{T.missingLoading}</p> : missing === null ? <p role="alert">{T.missingUnavailable}</p>
      : missing.length === 0 ? <p>{T.missingNone}</p>
        : <ul>{missing.map(item => <li key={item.text}>{item.text} ({T.missingCount(item.count)})</li>)}</ul>}
  </section>
}

export function PrepareMapping({ workspace, disabled, edits, onEdits, date, onDate, send }: { readonly workspace: PostingMappingWorkspace
  readonly disabled: boolean; readonly edits: MappingEdits; readonly onEdits: (next: MappingEdits) => void; readonly date: string
  readonly onDate: (next: string) => void; readonly send: (attempt: PostingMappingAttempt) => Promise<void> }) {
  const active = workspace.active?.rows ?? []; const rows = applyEdits(active, edits)
  const invoiceRows = rows.filter(row => row.purpose !== 'cost-of-goods-sold')
  const exists = (id: string) => workspace.accounts.some(account => account.accountId === id)
  const set = (row: MappingDraftRow, value: MappingDraftRow | null) => onEdits(new Map(edits).set(rowKey(row), value))
  const cogs = (key: string) => rows.find(row => row.purpose === 'cost-of-goods-sold' && row.mappingKey === key)?.accountId ?? ''
  const setCogs = (key: string, id: string) => set(cogsRow(key, id), id === '' ? null : cogsRow(key, id))
  const applyDefaults = () => onEdits(workspace.cogsDefaults.reduce<MappingEdits>((next, item) => cogs(item.mappingKey) !== '' || item.accountId === null
    ? next : new Map(next).set(rowKey(cogsRow(item.mappingKey, item.accountId)), cogsRow(item.mappingKey, item.accountId)), edits))
  const hadCogs = active.some(row => row.purpose === 'cost-of-goods-sold')
  const cogsReady = (cogs('trade-goods') === '') === (cogs('manufactured') === '') && !(hadCogs && cogs('trade-goods') === '')
  const changed = edits.size > 0
  const ready = changed && rows.length > 0 && cogsReady && isDateOnly(date) && rows.every(row => exists(row.accountId))
  return <form onSubmit={event => { event.preventDefault()
    if (disabled || !ready) return
    void send({ kind: 'prepare', key: crypto.randomUUID(), request: { expectedLatestMappingVersion: workspace.latestMappingVersion, effectiveFrom: date, rows } })
  }}><fieldset disabled={disabled || workspace.accountPlanState !== 'Available'}><legend>{T.prepare}</legend>
    <p>{T.retained}</p><p>{T.accountRule}</p>
    <h3>{T.invoiceRows}</h3>
    {invoiceRows.length === 0 ? <p>{T.invoiceEmpty}</p> : <div className={styles.tableWrap}><table aria-label={T.invoiceRows} className={styles.table}>
      <thead><tr><MappingRowHeads /><th scope="col">{T.remove}</th></tr></thead>
      <tbody>{invoiceRows.map(row => <tr key={rowKey(row)}><MappingRowCells row={row} />
        <td><AccountSelect label={T.accountOf(rowName(row))} accounts={workspace.accounts} value={exists(row.accountId) ? row.accountId : ''}
          onChange={id => { if (id !== '') set(row, { ...row, accountId: id }) }} />
          {exists(row.accountId) ? null : <p className={styles.error}>{T.accountOutside}</p>}</td>
        <td><button type="button" aria-label={T.removeOf(rowName(row))} onClick={() => set(row, null)}>{T.remove}</button></td></tr>)}</tbody></table></div>}
    <MappingWarnings rows={rows} accounts={workspace.accounts} />
    <AddRow accounts={workspace.accounts} taken={new Set(rows.map(rowKey))} onAdd={row => set(row, row)} />
    <AddFinanceRow accounts={workspace.accounts} taken={new Set(rows.map(rowKey))} onAdd={row => set(row, row)} />
    <h3>{T.cogsRows}</h3><p>{T.missingDefault}</p><button type="button" onClick={applyDefaults}>{T.defaults}</button>
    <div className={styles.form}>
      <label className={styles.control}>{T.trade}<AccountSelect accounts={workspace.accounts} value={exists(cogs('trade-goods')) ? cogs('trade-goods') : ''} onChange={id => setCogs('trade-goods', id)} /></label>
      <label className={styles.control}>{T.manufactured}<AccountSelect accounts={workspace.accounts} value={exists(cogs('manufactured')) ? cogs('manufactured') : ''} onChange={id => setCogs('manufactured', id)} /></label>
      <label className={styles.control}>{T.effective}<input type="date" value={date} onChange={event => onDate(event.target.value)} required /></label>
    </div>
    {cogsReady ? null : <p className={styles.error}>{T.cogsIncomplete}</p>}
    <button type="submit" disabled={!ready}>{T.prepare}</button>
    {changed ? <button type="button" onClick={() => onEdits(new Map())}>{T.discard}</button> : null}
  </fieldset></form>
}
const rowName = (row: MappingDraftRow) => [operationLabel(row), T.keys[row.mappingKey], ...purposeLabel(row) !== T.all ? [purposeLabel(row)] : [],
  ...row.itemType !== null ? [itemTypeLabel(row.itemType)] : [], ...row.vatRateCode !== null ? [`${T.vatRate} ${row.vatRateCode}`] : [],
  ...row.isExport !== null ? [`${T.isExport} ${exportLabel(row.isExport)}`] : []].join(' · ')

function AccountSelect({ accounts, value, onChange, label }: { readonly accounts: Accounts; readonly value: string
  readonly onChange: (id: string) => void; readonly label?: string }) {
  return <select aria-label={label} value={value} onChange={event => onChange(event.target.value)}><option value="">{T.choose}</option>
    {accounts.map(account => <option key={account.accountId} value={account.accountId}>{account.code} · {account.name}</option>)}</select>
}

function AddRow({ accounts, taken, onAdd }: { readonly accounts: Accounts; readonly taken: ReadonlySet<string>; readonly onAdd: (row: MappingDraftRow) => void }) {
  const [operation, setOperation] = useState<MappingOperation>('sale'); const [key, setKey] = useState(''); const [purpose, setPurpose] = useState('')
  const [itemType, setItemType] = useState(''); const [isExport, setIsExport] = useState(''); const [vatRate, setVatRate] = useState('')
  const [accountId, setAccountId] = useState('')
  const allowed = selectorsOf(operation, key); const rate = vatRate.trim()
  const clear = () => { setPurpose(''); setItemType(''); setIsExport(''); setVatRate(''); setAccountId('') }
  const row: MappingDraftRow = { purpose: operation === 'purchase' ? 'purchase-invoice' : 'sales-invoice', mappingKey: key, accountId,
    itemType: itemType || null, linePurpose: operation === 'sales-return' ? SALES_RETURN : purpose || null,
    isExport: isExport === '' ? null : isExport === 'yes', vatRateCode: rate || null }
  const rateBad = rate !== '' && !isVatRate(rate); const duplicate = key !== '' && taken.has(rowKey(row))
  return <fieldset><legend>{T.add}</legend><div className={styles.form}>
    <label className={styles.control}>{T.purpose}<select value={operation} onChange={event => { setOperation(event.target.value as MappingOperation); setKey(''); clear() }}>
      {(Object.keys(OPERATION_KEYS) as MappingOperation[]).map(value => <option key={value} value={value}>{T.operations[value]}</option>)}</select></label>
    <label className={styles.control}>{T.key}<select value={key} onChange={event => { setKey(event.target.value); clear() }}><option value="">{T.chooseKey}</option>
      {OPERATION_KEYS[operation].map(value => <option key={value} value={value}>{T.keys[value]}</option>)}</select></label>
    {allowed.purposes.length > 0 ? <label className={styles.control}>{T.linePurpose}<select value={purpose} onChange={event => setPurpose(event.target.value)}>
      <option value="">{T.all}</option>{allowed.purposes.map(value => <option key={value} value={value}>{T.linePurposes[value]}</option>)}</select></label> : null}
    {allowed.itemType ? <label className={styles.control}>{T.itemType}<select value={itemType} onChange={event => setItemType(event.target.value)}>
      <option value="">{T.all}</option>{ITEM_TYPES.map(value => <option key={value} value={value}>{T.itemTypes[value]}</option>)}</select></label> : null}
    {allowed.vatRate ? <label className={styles.control}>{T.vatRateInput}<input inputMode="decimal" value={vatRate} onChange={event => setVatRate(event.target.value)} /></label> : null}
    {allowed.isExport ? <label className={styles.control}>{T.isExport}<select value={isExport} onChange={event => setIsExport(event.target.value)}>
      <option value="">{T.all}</option><option value="yes">{T.exportYes}</option><option value="no">{T.exportNo}</option></select></label> : null}
    <label className={styles.control}>{T.account}<AccountSelect accounts={accounts} value={accountId} onChange={setAccountId} /></label></div>
    {rateBad ? <p className={styles.error}>{T.vatRateBad}</p> : null}{duplicate ? <p role="alert" className={styles.error}>{T.duplicate}</p> : null}
    <MappingWarnings rows={key === '' ? [] : [row]} accounts={accounts} />
    <button type="button" disabled={key === '' || accountId === '' || rateBad || duplicate} onClick={() => { onAdd(row); setKey(''); clear() }}>{T.addButton}</button>
  </fieldset>
}
