/**
 * FS1 — prepare (save) a manual incoming bank receipt DRAFT.
 *
 * A `Succeeded` DraftSave is draft persistence only (#258 README), so every success text
 * here says "para etkisi yok". Recording money is a different command on the detail
 * screen with its own key.
 *
 * Where each value comes from:
 *  - bank accounts: the FS0 reader; only active, receipt-usable accounts are offered;
 *  - party + company account: the entry context (no Finance party picker exists);
 *  - currency, effective money profile (reference + approved scale) and the Cari label: the
 *    published draft read context (#261) for EXACTLY the chosen bank, party, account and
 *    transaction date. Changing the bank or the date is a new context; until its own answer
 *    arrives nothing can be saved, so a profile read for another date is never sent.
 *
 * Without a ready context the form stays closed and says why — it never invents a profile,
 * a currency code or a scale.
 *
 * DEC-FIN-014: "Tahsilat şekli" switches the same draft to a customer POS collection. The amount
 * becomes the GROSS card amount; commission and bearer are asked for; the bank net is previewed
 * (exact, never rounded) and derived again by the server. No journal is claimed: the posting waits
 * for the chart of accounts, and the screen says so on the detail.
 *
 * E-35 (FNS-D206, FNS-D207): "Hesap türü" picks Banka or Kasa for a NEW draft. Kasa offers the approved, active cash
 * accounts of the existing cash-account list, reads the draft context with `treasuryKind=Cash`, and asks no bank reference
 * and no POS. A saved draft keeps its book.
 */

import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { StateBlock } from '../shell/StateBlock'
import { useShellDispatch } from '../shell/shellContext'
import { decodeBankAccountPage, type SourceDetail } from './contract'
import { draftContextRequestFor, partyLabelText } from './draftContext'
import { useDraftContext, useFinanceRead, useReceiptCommand } from './financePort'
import {
  BANK_ACCOUNTS_SUBJECT,
  BANK_ACCOUNT_PLACEHOLDER,
  DRAFT_CONTEXT_RETRY,
  DRAFT_CONTEXT_TEXT,
  DRAFT_SAVED,
  FIELD_ERROR,
  FIELD_HINT,
  FIELD_LABEL,
  COLLECTION_CHANNEL_LABEL,
  NO_USABLE_BANK_ACCOUNT,
  PARTY_LABEL,
  PARTY_LABEL_PENDING,
  POS_BANK_NET_PENDING,
  POS_BANK_NET_PREVIEW,
  POS_BEARER_LABEL,
  POS_BEARER_PLACEHOLDER,
  POS_CUSTOMER_BEARER_PENDING,
  POS_GROSS_HINT,
  POS_GROSS_LABEL,
  RECEIPT_ADVANCE,
  RECEIPT_PURPOSE_LABEL,
  SAVE_DRAFT,
  amountLabelFor,
  scaleHintFor,
  PASSIVE_EXCESS_RECEIPT,
  PASSIVE_UNKNOWN_RECEIPT,
} from './financeText'
import { formatDecimalTextTr } from './decimalText'
import {
  bankNetPreview,
  buildDraftSaveRequest,
  emptyManualReceiptFields,
  fieldsFromDraft,
  type FieldErrors,
  type ManualReceiptFields,
  type ReceiptParty,
} from './manualReceiptForm'
import { hasPassiveExcess, hasPassiveUnknown, isFrozen } from './receiptCommand'
import { CommandAttemptPanel } from './CommandAttemptPanel'
import {
  CASH_ACCOUNTS_SUBJECT,
  CASH_ACCOUNT_FIELD,
  CASH_ACCOUNT_PLACEHOLDER,
  CASH_OCCURRED_ON_FIELD,
  CASH_RECEIPT_APPROVAL_NOTICE,
  NO_USABLE_CASH_ACCOUNT,
  TREASURY_KIND_LABEL,
} from './cashTreasuryText'
import { ReceiptOpenAdvancesFields } from './ReceiptOpenAdvancesFields'
import { useCashTreasuryAccounts } from './useCashTreasuryAccounts'
import styles from './Finance.module.css'

const FIELD_ORDER: readonly (keyof ManualReceiptFields)[] = [
  'treasuryKind',
  'treasuryAccountId',
  'collectionChannel',
  'amount',
  'commissionAmount',
  'commissionBearer',
  'occurredOn',
  'valueOn',
  'bankReference',
  'description',
  'purpose',
  'refundsAdvanceId',
  'refundsReturnId',
  'confirmedOpenAdvance',
]

export const FINANCE_DRAFT_DIRTY_SCOPE = 'finance.manual-receipt.draft'

const RETRYABLE_CONTEXT = new Set(['unavailable', 'network-error', 'malformed'])

export function ManualReceiptDraftForm({
  party,
  draft,
  onSaved,
}: {
  readonly party: ReceiptParty
  readonly draft?: SourceDetail
  readonly onSaved?: (detail: SourceDetail) => void
}) {
  const banks = useFinanceRead('bank-accounts', [], (port, scope, signal) => port.listBankAccounts(scope, signal), decodeBankAccountPage)
  const command = useReceiptCommand('draft-save', draft?.source.id ?? 'new')
  const [initialFields] = useState<ManualReceiptFields>(() => (draft ? fieldsFromDraft(draft) : emptyManualReceiptFields()))
  const [fields, setFields] = useState<ManualReceiptFields>(initialFields)
  const [errors, setErrors] = useState<FieldErrors>({})
  const refs = useRef<Partial<Record<keyof ManualReceiptFields, HTMLElement | null>>>({})

  const cash = fields.treasuryKind === 'Cash'
  const cashAccounts = useCashTreasuryAccounts(cash)
  const contextRequest = draftContextRequestFor(fields.treasuryAccountId, party, fields.occurredOn, fields.treasuryKind)
  const draftContext = useDraftContext(contextRequest)
  const context = draftContext.state.kind === 'ready' ? draftContext.state.context : null

  const frozen = isFrozen(command.state)
  // A saved CREATE is done: submitting the same form again would be a second draft.
  const closedAfterCreate = draft === undefined && command.state.phase === 'succeeded'

  useEffect(() => {
    if (command.state.phase === 'succeeded') onSaved?.(command.state.resource)
  }, [command.state, onSaved])

  // Unsaved edits and an unresolved key are dirty work: a company switch must ask first
  // (ERP-000K §13.1), through the shared shell gate — not a local flag.
  const edited = command.state.phase !== 'succeeded' && FIELD_ORDER.some((name) => fields[name] !== initialFields[name])
  const dirty = frozen || edited
  const shellDispatch = useShellDispatch()
  useEffect(() => {
    shellDispatch({ type: dirty ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: FINANCE_DRAFT_DIRTY_SCOPE })
  }, [dirty, shellDispatch])
  useEffect(() => () => shellDispatch({ type: 'DIRTY_CLEAR', scope: FINANCE_DRAFT_DIRTY_SCOPE }), [shellDispatch])

  // A bank draft needs the bank list as before; a cash draft (or the choice of one) needs the cash list instead. The list's
  // own state is shown in place of the account choice, so Banka / Kasa can still be switched.
  const accountsState = cash ? cashAccounts.state : banks.state
  const usable: readonly { readonly id: string; readonly displayName: string }[] = cash
    ? (cashAccounts.state.kind === 'ready' ? cashAccounts.state.data : [])
    : banks.state.kind === 'ready' ? banks.state.data.items.filter((account) => account.isActive && account.isUsableForReceipt) : []

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    // The context must belong to the CURRENT selection; the query key guarantees that a ready
    // context is for these exact values, and a changed selection has no ready context yet.
    if (context === null || frozen || closedAfterCreate) return
    const built = buildDraftSaveRequest(fields, {
      party,
      identity: draft ? { draftId: draft.source.id, expectedVersion: draft.source.version } : { draftId: null, expectedVersion: null },
      profile: context.currency.profile.reference,
      // The context's own bank view is authoritative for currency and eligibility.
      bankAccounts: [context.bankAccount],
      scale: context.currency.profile.scale,
    })
    if (!built.ok) {
      setErrors(built.errors)
      const first = FIELD_ORDER.find((name) => built.errors[name] !== undefined)
      if (first !== undefined) refs.current[first]?.focus()
      return
    }
    setErrors({})
    command.submit({ operation: 'draft-save', body: built.request })
  }

  const pos = !cash && fields.collectionChannel === 'pos'
  const hintFor = (name: keyof ManualReceiptFields): string | null => {
    const base = name === 'amount' && pos ? `${POS_GROSS_HINT} ${FIELD_HINT.amount ?? ''}`.trim() : (FIELD_HINT[name] ?? null)
    if ((name === 'amount' || (name === 'commissionAmount' && pos)) && context !== null) {
      return `${base ?? ''} ${scaleHintFor(context.currency.profile.scale)}`.trim()
    }
    return base
  }
  const currencyCode = context?.currency.displayCode ?? null
  const amountLabel = pos
    ? currencyCode === null ? POS_GROSS_LABEL : `${POS_GROSS_LABEL} (${currencyCode})`
    : amountLabelFor(currencyCode)
  const netPreview = bankNetPreview(fields)

  const bind = (name: keyof ManualReceiptFields) => ({
    id: `finance-${name}`,
    ref: (element: HTMLElement | null) => {
      refs.current[name] = element
    },
    value: fields[name],
    disabled: frozen,
    'aria-invalid': errors[name] !== undefined,
    'aria-describedby': [hintFor(name) ? `finance-${name}-hint` : null, errors[name] ? `finance-${name}-error` : null]
      .filter(Boolean)
      .join(' ') || undefined,
    onChange: (event: { target: { value: string } }) => setFields((current) => ({ ...current, [name]: event.target.value })),
  })

  const chooseKind = (kind: string) => setFields((current) => kind === current.treasuryKind || (kind !== 'Bank' && kind !== 'Cash')
    ? current
    // Another book is another account list: the chosen account, the channel and the bank reference start over.
    : { ...current, treasuryKind: kind, treasuryAccountId: '', collectionChannel: 'bank-transfer', commissionAmount: '', commissionBearer: '', bankReference: '', refundsAdvanceId: '', refundsReturnId: '', confirmedOpenAdvance: '' })

  const row = (name: keyof ManualReceiptFields, control: ReactNode, label: string = FIELD_LABEL[name]) => {
    const hint = hintFor(name)
    return (
      <div className={styles.field} key={name}>
        <label htmlFor={`finance-${name}`}>{label}</label>
        {control}
        {hint ? (
          <p id={`finance-${name}-hint`} className={styles.hint}>
            {hint}
          </p>
        ) : null}
        {errors[name] ? (
          <p id={`finance-${name}-error`} className={styles.error}>
            {FIELD_ERROR[errors[name]]}
          </p>
        ) : null}
      </div>
    )
  }

  const contextKind = draftContext.state.kind
  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate aria-busy={command.state.phase === 'submitting'}>
      {row(
        'treasuryKind',
        <select {...bind('treasuryKind')} disabled={frozen || draft !== undefined} onChange={(event) => chooseKind(event.target.value)}>
          <option value="Bank">{TREASURY_KIND_LABEL.Bank}</option>
          <option value="Cash">{TREASURY_KIND_LABEL.Cash}</option>
        </select>,
      )}
      {accountsState.kind !== 'ready' ? (
        <StateBlock
          state={accountsState}
          subject={cash ? CASH_ACCOUNTS_SUBJECT : BANK_ACCOUNTS_SUBJECT}
          onRetry={cash ? cashAccounts.refetch : banks.refetch}
        />
      ) : usable.length === 0 ? (
        <p className={styles.notice} role="status">
          {cash ? NO_USABLE_CASH_ACCOUNT : NO_USABLE_BANK_ACCOUNT}
        </p>
      ) : null}
      {cash ? (
        <p className={styles.notice} role="note" data-treasury-kind="cash">
          {CASH_RECEIPT_APPROVAL_NOTICE}
        </p>
      ) : null}

      <div className={styles.field}>
        <span className={styles.term} id="finance-party-label">
          {PARTY_LABEL}
        </span>
        <p aria-labelledby="finance-party-label" data-party-label={context === null ? 'pending' : 'ready'}>
          {context === null ? PARTY_LABEL_PENDING : partyLabelText(context.party)}
        </p>
      </div>

      {accountsState.kind !== 'ready' ? null : row(
        'treasuryAccountId',
        <select {...bind('treasuryAccountId')}
          // Another account may be another currency: its advances are other advances.
          onChange={(event) => { const treasuryAccountId = event.target.value; setFields((current) => ({ ...current, treasuryAccountId, refundsAdvanceId: '', refundsReturnId: '', confirmedOpenAdvance: '' })) }}>
          <option value="">{cash ? CASH_ACCOUNT_PLACEHOLDER : BANK_ACCOUNT_PLACEHOLDER}</option>
          {usable.map((account) => (
            <option key={account.id} value={account.id}>
              {account.displayName}
            </option>
          ))}
        </select>,
        cash ? CASH_ACCOUNT_FIELD : FIELD_LABEL.treasuryAccountId,
      )}
      {row('occurredOn', <input {...bind('occurredOn')} type="date" />, cash ? CASH_OCCURRED_ON_FIELD : FIELD_LABEL.occurredOn)}
      {cash
        ? null
        : row(
            'collectionChannel',
            <select {...bind('collectionChannel')}>
              <option value="bank-transfer">{COLLECTION_CHANNEL_LABEL['bank-transfer']}</option>
              <option value="pos">{COLLECTION_CHANNEL_LABEL.pos}</option>
            </select>,
          )}
      {row('amount', <input {...bind('amount')} inputMode="decimal" autoComplete="off" />, amountLabel)}
      {pos ? (
        <fieldset className={styles.form} data-collection-channel="pos">
          <legend>{COLLECTION_CHANNEL_LABEL.pos}</legend>
          {row('commissionAmount', <input {...bind('commissionAmount')} inputMode="decimal" autoComplete="off" />)}
          {row(
            'commissionBearer',
            <select {...bind('commissionBearer')}>
              <option value="">{POS_BEARER_PLACEHOLDER}</option>
              <option value="Company">{POS_BEARER_LABEL.Company}</option>
              <option value="Customer">{POS_BEARER_LABEL.Customer}</option>
            </select>,
          )}
          <div className={styles.field}>
            <span className={styles.term} id="finance-bank-net-preview-label">
              {POS_BANK_NET_PREVIEW}
            </span>
            <p aria-labelledby="finance-bank-net-preview-label" data-bank-net-preview={netPreview === null ? 'pending' : 'ready'}>
              {netPreview === null
                ? POS_BANK_NET_PENDING
                : `${formatDecimalTextTr(netPreview) ?? POS_BANK_NET_PENDING}${currencyCode === null ? '' : ` ${currencyCode}`}`}
            </p>
          </div>
          {fields.commissionBearer === 'Customer' ? (
            <p className={styles.hint} role="note">
              {POS_CUSTOMER_BEARER_PENDING}
            </p>
          ) : null}
        </fieldset>
      ) : null}
      {row('valueOn', <input {...bind('valueOn')} type="date" />)}
      {cash ? null : row('bankReference', <input {...bind('bankReference')} autoComplete="off" />)}
      {row('description', <textarea {...bind('description')} rows={3} />)}
      {row(
        'purpose',
        <select {...bind('purpose')}
          onChange={(event) => { const purpose = event.target.value as ManualReceiptFields['purpose']; setFields((current) => ({ ...current, purpose, refundsAdvanceId: '', refundsReturnId: '', confirmedOpenAdvance: '' })) }}>
          <option value="">{RECEIPT_ADVANCE.notChosen}</option>
          <option value="CustomerReceipt">{RECEIPT_PURPOSE_LABEL.CustomerReceipt}</option>
          {pos && fields.purpose !== 'SupplierAdvanceRefund' ? null
            : <option value="SupplierAdvanceRefund">{RECEIPT_PURPOSE_LABEL.SupplierAdvanceRefund}</option>}
          {pos && fields.purpose !== 'SupplierReturnRefund' ? null
            : <option value="SupplierReturnRefund">{RECEIPT_PURPOSE_LABEL.SupplierReturnRefund}</option>}
        </select>,
      )}
      {context === null ? null : (
        <ReceiptOpenAdvancesFields partyId={party.partyId} companyAccountId={party.companyAccountId} currencyId={context.currency.currencyId}
          currencyCode={context.currency.displayCode} fields={fields} frozen={frozen}
          onConfirm={(confirmedOpenAdvance) => setFields((current) => ({ ...current, confirmedOpenAdvance }))}
          renderChoice={(field, options) => row(field, (
            <select {...bind(field)}>
              <option value="">{field === 'refundsReturnId' ? RECEIPT_ADVANCE.chooseReturn : RECEIPT_ADVANCE.chooseAdvance}</option>
              {options.map((option) => <option key={option.id} value={option.id}>{option.label}</option>)}
            </select>
          ))} />
      )}

      {contextKind === 'ready' ? null : (
        <div className={styles.notice} role="status" data-draft-context={contextKind}>
          <p>{DRAFT_CONTEXT_TEXT[contextKind]}</p>
          {RETRYABLE_CONTEXT.has(contextKind) ? (
            <button type="button" onClick={draftContext.refetch}>
              {DRAFT_CONTEXT_RETRY}
            </button>
          ) : null}
        </div>
      )}

      <CommandAttemptPanel command={command} />
      {command.state.phase === 'succeeded' ? (
        <p className={styles.notice} role="status">
          {DRAFT_SAVED}
        </p>
      ) : null}
      {hasPassiveExcess(command.state) ? <p className={styles.notice} role="alert">{PASSIVE_EXCESS_RECEIPT}</p> : null}
      {hasPassiveUnknown(command.state) ? <p className={styles.notice} role="alert">{PASSIVE_UNKNOWN_RECEIPT}</p> : null}

      <div className={styles.actions}>
        <button type="submit" disabled={context === null || frozen || closedAfterCreate || !command.available}>
          {SAVE_DRAFT}
        </button>
      </div>
    </form>
  )
}
