import { FinanceDocumentNumberFacts } from './FinanceDocumentNumberFacts'
import { Fragment, useEffect, useRef, useState, type FormEvent } from 'react'
import { useShellState } from '../shell/shellContext'
import { isDateOnly } from './dateOnly'
import { amountInputFromWire, parseAmountInput } from './decimalText'
import { decodeBankAccountPage, decodeReadResult, type ProfileReference } from './contract'
import { useFinancePort, useFinanceRead } from './financePort'
import { formatDecimalTextTr } from './decimalText'
import { WithCurrencyCodes, currencyShown } from './currencyCodes'
import { BANK_NAME_UNAVAILABLE } from './financeText'
import { MANUAL_BANK_PAYMENT_CLOSURE_TEXT as CLOSURE, MANUAL_BANK_PAYMENT_LIST_TEXT as LIST, MANUAL_BANK_PAYMENT_STATUS_LABEL, MANUAL_BANK_PAYMENT_SUPPLIER_RETURN_TEXT as SUPPLIER_RETURN } from './manualBankPaymentText'
import { issueText, MANUAL_BANK_PAYMENT_PURPOSE_TEXT, MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT, SUPPLIER_REFUND_DEBT_TEXT } from './financeText'
import {
  decodeManualBankPaymentCommandResult,
  decodeManualBankPaymentPage,
  decodeManualBankPaymentView,
  type ApproveManualBankPaymentRequest,
  type ManualBankPaymentCommandResult,
  type RecordManualBankPaymentRequest,
  type ManualBankPaymentDraftSaveRequest,
  type ManualBankPaymentPurpose,
  type ManualBankPaymentView,
  CUSTOMER_REFUND_CASH_USE_UNAVAILABLE_CODE,
  type SupplierRefundDebt,
  MANUAL_BANK_PAYMENT_PURPOSES,
} from './manualBankPaymentContract'
import { PaymentReversalPanel } from './PaymentReversalPanel'
import { ManualBankPaymentClosurePanel } from './ManualBankPaymentClosurePanel'
import { ReservedRefundsPanel } from './ReservedRefundsPanel'
import { PaymentAllocationPanel } from './PaymentAllocationPanel'
import { RecordNotesSection } from '../work/RecordNotesSection'
import { CASH_PAYMENT_TITLE } from './cashTreasuryText'

export interface ManualBankPaymentEntryContext {
  readonly partyId: string
  readonly companyAccountId: string
  readonly treasuryAccountId: string
  readonly currencyId: string
  readonly profile: ProfileReference
  /** E-35 / FNS-D206: a cash payment (the start page read a cash context); absent for a bank payment. */
  readonly treasuryKind?: 'Cash'
}

interface CommonProps {
  readonly companyId: string
  onOpen(paymentId: string): void
}

function key(): string {
  return globalThis.crypto.randomUUID()
}

/**
 * The platform's 503 as the HTTP port restates it: `Unavailable` with no issue code. It states nothing about the
 * attempt (the command may or may not have been admitted), so it is an unknown outcome, never a decided refusal. The one
 * coded 503 (`finance_customer_refund_cash_use_unavailable`) arrives with its issue and is a definite refusal.
 */
function isCodeLessUnavailable(result: ManualBankPaymentCommandResult): boolean {
  return result.outcome === 'Unavailable' && result.issues.length === 0
}

/**
 * Refusal codes the payment screens explain in the user's words: the treasury balance at the final record (FNS-D87) and a
 * customer's advance refund refused while the shipped prepayment use cannot be read (FNS-D245, coded 503: nothing written;
 * a new send is a new attempt).
 */
const EXPLAINED_REFUSAL_CODES: ReadonlySet<string> = new Set([
  'finance_treasury_balance_unavailable',
  'finance_treasury_balance_insufficient',
  CUSTOMER_REFUND_CASH_USE_UNAVAILABLE_CODE,
  'supplier_refund_debt_requires_order',
  'supplier_refund_debt_unavailable',
])

function explainedRefusal(result: ManualBankPaymentCommandResult): string | undefined {
  const issue = result.issues.find((candidate) => EXPLAINED_REFUSAL_CODES.has(candidate.code))
  return issue === undefined ? undefined : issueText(issue.code)
}

function PaymentFacts({ payment }: { readonly payment: ManualBankPaymentView }) {
  return (
    <dl>
      <FinanceDocumentNumberFacts number={payment.documentNumber} kind="voucher" recorded={payment.status === 'Recorded'} />
      <dt>Durum</dt><dd data-status={payment.status}>{MANUAL_BANK_PAYMENT_STATUS_LABEL[payment.status]}</dd>
      <dt>Tutar</dt><dd>{payment.preparation.money.amount}</dd>
      <dt>İşlem tarihi</dt><dd>{payment.preparation.occurredOn}</dd>
      <dt>Banka referansı</dt><dd>{payment.preparation.bankReference ?? 'Yok'}</dd>
      <dt>{MANUAL_BANK_PAYMENT_PURPOSE_TEXT.label}</dt>
      <dd>{payment.preparation.purpose ? MANUAL_BANK_PAYMENT_PURPOSE_TEXT[payment.preparation.purpose] : MANUAL_BANK_PAYMENT_PURPOSE_TEXT.none}</dd>
      <dt>Bağlı belge</dt><dd>{payment.linkedDocument?.documentId ?? 'Yok'}</dd>
      <dt>Hazırlayan</dt><dd>{payment.preparedBy}</dd>
      <dt>Onaylayan</dt><dd>{payment.approvedBy ?? 'Bekliyor'}</dd>
      <dt>Kesin kaydeden</dt><dd>{payment.recordedBy ?? 'Bekliyor'}</dd>
      {payment.closure === undefined ? null : <>
        <dt>{CLOSURE.closedBy}</dt><dd>{payment.closure.closedBy}</dd>
        <dt>{CLOSURE.closedAt}</dt><dd>{payment.closure.closedAtUtc}</dd>
        <dt>{CLOSURE.closedReason}</dt><dd>{payment.closure.reason ?? 'Yok'}</dd>
      </>}
    </dl>
  )
}

/** FNS-D253: shown to whoever decides, before the decision. Figures are the server's, per currency, never added up here. */
function SupplierRefundDebtFacts({ debt }: { readonly debt: SupplierRefundDebt | undefined }) {
  if (debt === undefined) return null
  if (!debt.readable) return <p role="alert">{SUPPLIER_REFUND_DEBT_TEXT.unreadable}</p>
  const owes = debt.currencies.some((line) => /[1-9]/.test(line.total))
  return (
    <WithCurrencyCodes>{(codes) => <section aria-label={SUPPLIER_REFUND_DEBT_TEXT.title}>
      <h2>{SUPPLIER_REFUND_DEBT_TEXT.title}</h2>
      {owes && <p role="alert">{SUPPLIER_REFUND_DEBT_TEXT.warning}</p>}
      {debt.currencies.map((line) => (
        <dl key={line.currencyId}>
          {(['total', 'returns', 'cancelledOrders', 'openOrderAdvance', 'closedOrderAdvance'] as const).map((key) => (
            <Fragment key={key}>
              <dt>{SUPPLIER_REFUND_DEBT_TEXT[key]}</dt><dd>{line[key]} {currencyShown(line.currencyId, codes)}</dd>
            </Fragment>
          ))}
        </dl>
      ))}
    </section>}</WithCurrencyCodes>
  )
}

export function ManualBankPaymentCreatePage({
  companyId,
  entry,
  onOpen,
}: CommonProps & { readonly entry: ManualBankPaymentEntryContext }) {
  const port = useFinancePort()
  const [amount, setAmount] = useState('')
  const [occurredOn, setOccurredOn] = useState('')
  const [valueOn, setValueOn] = useState('')
  const [bankReference, setBankReference] = useState('')
  const [description, setDescription] = useState('')
  const [purpose, setPurpose] = useState<ManualBankPaymentPurpose | ''>('')
  const [message, setMessage] = useState<string | null>(null)
  const [saved, setSaved] = useState<ManualBankPaymentView | null>(null)
  const [busy, setBusy] = useState(false)
  const attemptKey = useRef(key())

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (port === null || busy) return
    const parsed = parseAmountInput(amount)
    if (!parsed.ok || !isDateOnly(occurredOn) || (valueOn !== '' && !isDateOnly(valueOn))) {
      setMessage('Tutar ve tarih alanlarını kontrol edin.')
      return
    }
    if (purpose === '') {
      setMessage(MANUAL_BANK_PAYMENT_PURPOSE_TEXT.required)
      return
    }
    // No document is typed: a linked document would come from a document choice the server offers, and it offers none
    // yet, so a new draft links none.
    const request: ManualBankPaymentDraftSaveRequest = {
      paymentId: null,
      expectedVersion: null,
      preparation: {
        partyId: entry.partyId,
        companyAccountId: entry.companyAccountId,
        treasuryAccountId: entry.treasuryAccountId,
        money: { amount: parsed.wire, currencyId: entry.currencyId },
        profile: entry.profile,
        occurredOn,
        valueOn: valueOn === '' ? null : valueOn,
        // E-35: a cash payment has no bank reference (the server refuses one) and names its book.
        bankReference: entry.treasuryKind === 'Cash' || bankReference.trim() === '' ? null : bankReference.trim(),
        description: description.trim() === '' ? null : description.trim(),
        purpose,
        ...(entry.treasuryKind === 'Cash' ? { treasuryKind: 'Cash' as const } : {}),
      },
      linkedDocument: null,
    }
    setBusy(true)
    const reply = await port.saveManualBankPaymentDraft({ companyId }, attemptKey.current, request)
      .catch(() => ({ kind: 'no-reply' } as const))
    setBusy(false)
    if (reply.kind === 'no-reply') {
      setMessage('Sonuç bilinmiyor. Alanları değiştirmeyin, sayfayı yenilemeyin; aynı işlemi yeniden gönderin. Böylece işlem iki kez kaydedilmez.')
      return
    }
    const decoded = decodeManualBankPaymentCommandResult(reply.body, companyId)
    if (!decoded.ok || decoded.value.outcome !== 'Succeeded') {
      // The cash-use refusal is definite (nothing recorded): its key is dropped, a new send is a new attempt.
      if (decoded.ok && decoded.value.issues.some((issue) => issue.code === CUSTOMER_REFUND_CASH_USE_UNAVAILABLE_CODE)) {
        attemptKey.current = key()
      }
      setMessage(decoded.ok && decoded.value.outcome === 'Denied'
        ? 'Bu işlem için yetkiniz yok.'
        : (decoded.ok ? explainedRefusal(decoded.value) : undefined) ?? 'Taslak kaydedilemedi.')
      return
    }
    setSaved(decoded.value.resource)
    setMessage('Giden ödeme taslağı kaydedildi.')
  }

  if (saved !== null) {
    return (
      <section>
        <h1>Giden ödeme taslağı kaydedildi</h1>
        <PaymentFacts payment={saved} />
        <button type="button" onClick={() => onOpen(saved.id)}>Kaydı aç</button>
      </section>
    )
  }

  return (
    <section>
      <h1>{entry.treasuryKind === 'Cash' ? CASH_PAYMENT_TITLE : 'Yeni giden banka ödemesi'}</h1>
      <p>Para etkisi yalnız ayrı onay ve gerçekleşme doğrulamasından sonra oluşur.</p>
      <form onSubmit={submit}>
        <label>Tutar<input aria-label="Tutar" value={amount} onChange={(event) => setAmount(event.target.value)} /></label>
        <label>İşlem tarihi<input aria-label="İşlem tarihi" type="date" value={occurredOn} onChange={(event) => setOccurredOn(event.target.value)} /></label>
        <label>Valör<input aria-label="Valör" type="date" value={valueOn} onChange={(event) => setValueOn(event.target.value)} /></label>
        {entry.treasuryKind === 'Cash' ? null : <label>Banka referansı (opsiyonel)<input aria-label="Banka referansı (opsiyonel)" value={bankReference} onChange={(event) => setBankReference(event.target.value)} /></label>}
        <label>Açıklama<textarea aria-label="Açıklama" value={description} onChange={(event) => setDescription(event.target.value)} /></label>
        <label>{MANUAL_BANK_PAYMENT_PURPOSE_TEXT.label}
          <select aria-label={MANUAL_BANK_PAYMENT_PURPOSE_TEXT.label} aria-required="true" value={purpose}
            onChange={(event) => setPurpose(event.target.value as ManualBankPaymentPurpose | '')}>
            <option value="">{MANUAL_BANK_PAYMENT_PURPOSE_TEXT.choose}</option>
            {MANUAL_BANK_PAYMENT_PURPOSES.map((value) => <option key={value} value={value}>{MANUAL_BANK_PAYMENT_PURPOSE_TEXT[value]}</option>)}
          </select></label>
        <button type="submit" disabled={busy}>{busy ? 'Kaydediliyor' : 'Taslağı kaydet'}</button>
      </form>
      {message === null ? null : <p role="status">{message}</p>}
    </section>
  )
}

export function ManualBankPaymentListPage({
  companyId,
  onOpen,
  onCreate,
}: CommonProps & { readonly onCreate?: () => void }) {
  const port = useFinancePort()
  const [items, setItems] = useState<readonly ManualBankPaymentView[] | null>(null)
  const [message, setMessage] = useState('Yükleniyor')

  useEffect(() => {
    const controller = new AbortController()
    if (port === null) {
      setMessage('Hizmet kullanılamıyor.')
      return () => controller.abort()
    }
    void port.listManualBankPayments({ companyId }, { cursor: null }, controller.signal).then((reply) => {
      if (controller.signal.aborted || reply.kind === 'no-reply') return
      const decoded = decodeReadResult(reply.body, (resource) => decodeManualBankPaymentPage(resource, companyId))
      if (!decoded.ok || decoded.value.outcome !== 'Found') {
        setMessage('Giden ödemeler okunamadı.')
        return
      }
      setItems(decoded.value.resource.items)
      setMessage(decoded.value.resource.items.length === 0 ? 'Kayıt yok.' : '')
    })
    return () => controller.abort()
  }, [companyId, port])

  return (
    <section>
      <h1>Giden banka ödemeleri</h1>
      {onCreate === undefined ? null : <button type="button" onClick={onCreate}>Yeni</button>}
      {items === null || items.length === 0 ? <p role="status">{message}</p> : (
        <ManualBankPaymentTable items={items} onOpen={onOpen} />
      )}
    </section>
  )
}

/**
 * The list's rows: only the record's own fields. The bank account is named from the bank-account read (a failed read
 * says the name is unavailable, the row stays); the currency by its code from a real read or its labelled reference;
 * the Cari account by reference, because the payment carries no Cari name. The amount is the record's, only formatted.
 */
function ManualBankPaymentTable({ items, onOpen }: {
  readonly items: readonly ManualBankPaymentView[]
  readonly onOpen: (paymentId: string) => void
}) {
  const banks = useFinanceRead('bank-accounts', [], (port, scope, signal) => port.listBankAccounts(scope, signal),
    decodeBankAccountPage)
  const bankName = (id: string) => banks.state.kind === 'ready'
    ? banks.state.data.items.find((account) => account.id === id)?.displayName ?? BANK_NAME_UNAVAILABLE
    : BANK_NAME_UNAVAILABLE
  return (
    <WithCurrencyCodes>
      {(codes) => (
        <table>
          <caption>{LIST.caption}</caption>
          <thead><tr>
            <th scope="col">{LIST.column.occurredOn}</th>
            <th scope="col">{LIST.column.party}</th>
            <th scope="col">{LIST.column.bank}</th>
            <th scope="col">{LIST.column.currency}</th>
            <th scope="col">{LIST.column.amount}</th>
            <th scope="col">{LIST.column.status}</th>
            <th scope="col">{LIST.column.action}</th>
          </tr></thead>
          <tbody>
            {items.map((payment) => <tr key={payment.id} data-payment={payment.id}>
              <td>{payment.preparation.occurredOn}</td>
              <td>{LIST.partyReference(payment.preparation.partyId)}</td>
              <td>{bankName(payment.preparation.treasuryAccountId)}</td>
              <td>{currencyShown(payment.preparation.money.currencyId, codes)}</td>
              <td>{formatDecimalTextTr(payment.preparation.money.amount) ?? payment.preparation.money.amount}</td>
              <td data-status={payment.status}>{MANUAL_BANK_PAYMENT_STATUS_LABEL[payment.status]}</td>
              <td><button type="button" onClick={() => onOpen(payment.id)}>Aç</button></td>
            </tr>)}
          </tbody>
        </table>
      )}
    </WithCurrencyCodes>
  )
}

type ManualBankPaymentDetailProps = CommonProps & {
  readonly actorId: string
  readonly paymentId: string
  readonly canEdit: boolean
  readonly canApprove: boolean
  readonly canRecord: boolean
  readonly canReversePropose?: boolean
  readonly canReverseApprove?: boolean
  readonly canReadAllocations?: boolean
  readonly canWriteAllocations?: boolean
}

type PaymentSettlementAttempt =
  | { readonly operation: 'approve'; readonly key: string; readonly request: ApproveManualBankPaymentRequest }
  | { readonly operation: 'record'; readonly key: string; readonly request: RecordManualBankPaymentRequest }

export function ManualBankPaymentDetailPage(props: ManualBankPaymentDetailProps) {
  const sessionEpoch = useShellState().sessionEpoch
  return <ManualBankPaymentDetailContent
    key={JSON.stringify([sessionEpoch, props.companyId, props.actorId, props.paymentId])} {...props} />
}

function ManualBankPaymentDetailContent({
  companyId,
  actorId,
  paymentId,
  canEdit,
  canApprove,
  canRecord,
  canReversePropose = false,
  canReverseApprove = false,
  canReadAllocations = false,
  canWriteAllocations = false,
  onOpen,
}: ManualBankPaymentDetailProps) {
  const port = useFinancePort()
  const [payment, setPayment] = useState<ManualBankPaymentView | null>(null)
  const [message, setMessage] = useState('Yükleniyor')
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [editing, setEditing] = useState(false)
  const [unknownEdit, setUnknownEdit] = useState(false)
  const [unknownSettlement, setUnknownSettlement] = useState(false)
  const settlementAttempt = useRef<PaymentSettlementAttempt | null>(null)
  const settlementInFlight = useRef(false)
  const mounted = useRef(true)
  const liveSettlement = useRef({ port, canApprove, canRecord })
  liveSettlement.current = { port, canApprove, canRecord }
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  const [amount, setAmount] = useState('')
  const [occurredOn, setOccurredOn] = useState('')
  const [valueOn, setValueOn] = useState('')
  const [bankReference, setBankReference] = useState('')
  const [description, setDescription] = useState('')
  const [purpose, setPurpose] = useState<ManualBankPaymentPurpose | ''>('')
  const editAttempt = useRef<{
    readonly key: string
    readonly request: ManualBankPaymentDraftSaveRequest
  } | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    if (port === null) return () => controller.abort()
    void port.manualBankPaymentDetail({ companyId }, paymentId, controller.signal).then((reply) => {
      if (controller.signal.aborted || reply.kind === 'no-reply') return
      const decoded = decodeReadResult(reply.body, (resource) => decodeManualBankPaymentView(resource, companyId))
      if (!decoded.ok || decoded.value.outcome !== 'Found' || decoded.value.resource.id !== paymentId) {
        setMessage('Giden ödeme okunamadı.')
        return
      }
      setPayment(decoded.value.resource)
      setEditing(false)
      setUnknownEdit(false)
      editAttempt.current = null
      if (settlementAttempt.current === null) setMessage('')
    })
    return () => controller.abort()
  }, [companyId, paymentId, port])

  const beginEdit = () => {
    if (payment === null || payment.status !== 'Draft' || !canEdit || busy || settlementAttempt.current !== null) return
    setAmount(amountInputFromWire(payment.preparation.money.amount))
    setOccurredOn(payment.preparation.occurredOn)
    setValueOn(payment.preparation.valueOn ?? '')
    setBankReference(payment.preparation.bankReference ?? '')
    setDescription(payment.preparation.description ?? '')
    setPurpose(payment.preparation.purpose ?? '')
    editAttempt.current = null
    setUnknownEdit(false)
    setEditing(true)
    setMessage('')
  }

  const saveEdit = async (event: FormEvent) => {
    event.preventDefault()
    if (port === null || payment === null || payment.status !== 'Draft' || !canEdit || busy || settlementAttempt.current !== null) return

    let attempt = editAttempt.current
    if (attempt === null) {
      const parsed = parseAmountInput(amount)
      if (!parsed.ok || !isDateOnly(occurredOn) || (valueOn !== '' && !isDateOnly(valueOn))) {
        setMessage('Tutar ve tarih alanlarını kontrol edin.')
        return
      }
      if (purpose === '') {
        setMessage(MANUAL_BANK_PAYMENT_PURPOSE_TEXT.required)
        return
      }
      const request: ManualBankPaymentDraftSaveRequest = {
        paymentId: payment.id,
        expectedVersion: payment.version,
        preparation: {
          partyId: payment.preparation.partyId,
          companyAccountId: payment.preparation.companyAccountId,
          treasuryAccountId: payment.preparation.treasuryAccountId,
          money: { amount: parsed.wire, currencyId: payment.preparation.money.currencyId },
          profile: payment.preparation.profile,
          occurredOn,
          valueOn: valueOn === '' ? null : valueOn,
          // E-35: an edited cash payment stays a cash payment, still without a bank reference.
          bankReference: payment.preparation.treasuryKind === 'Cash' || bankReference.trim() === '' ? null : bankReference.trim(),
          description: description.trim() === '' ? null : description.trim(),
          purpose,
          ...(payment.preparation.treasuryKind === 'Cash' ? { treasuryKind: 'Cash' as const } : {}),
        },
        // The draft keeps the document it already links, as the server read it; nothing is typed.
        linkedDocument: payment.linkedDocument === null
          ? null
          : { documentId: payment.linkedDocument.documentId, expectedVersion: payment.linkedDocument.version },
      }
      attempt = { key: key(), request }
      editAttempt.current = attempt
    }

    setBusy(true)
    const reply = await port.saveManualBankPaymentDraft({ companyId }, attempt.key, attempt.request)
      .catch(() => ({ kind: 'no-reply' } as const))
    setBusy(false)
    const decoded = reply.kind === 'no-reply' ? null : decodeManualBankPaymentCommandResult(reply.body, companyId)
    if (decoded === null || decoded.ok && isCodeLessUnavailable(decoded.value)) {
      setUnknownEdit(true)
      setMessage('Sonuç bilinmiyor. Alanları değiştirmeyin, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.')
      return
    }

    editAttempt.current = null
    setUnknownEdit(false)
    if (!decoded.ok || decoded.value.outcome !== 'Succeeded'
      || decoded.value.resource.id !== payment.id || decoded.value.resource.status !== 'Draft') {
      setMessage(decoded.ok && decoded.value.outcome === 'Denied'
        ? 'Bu işlem için yetkiniz yok.'
        : (decoded.ok ? explainedRefusal(decoded.value) : undefined) ?? 'Taslak güncellenemedi.')
      return
    }
    setPayment(decoded.value.resource)
    setEditing(false)
    setMessage('Giden ödeme taslağı güncellendi.')
  }

  const settle = async (operation: 'approve' | 'record') => {
    if (port === null || payment === null || busy || settlementInFlight.current
      || (operation === 'approve' && !canApprove)
      || (operation === 'record' && !canRecord)) return
    let attempt = settlementAttempt.current
    if (attempt !== null && attempt.operation !== operation) return
    if (attempt === null) {
      if (operation === 'approve' && payment.status !== 'Draft'
        || operation === 'record' && (payment.status !== 'Approved' || !confirmed)) return
      attempt = operation === 'approve'
        ? { operation, key: key(), request: { paymentId, expectedVersion: payment.version } }
        : { operation, key: key(), request: { paymentId, expectedVersion: payment.version, bankResultConfirmed: confirmed } }
      settlementAttempt.current = attempt
    }
    settlementInFlight.current = true
    setBusy(true)
    const reply = await (attempt.operation === 'approve'
      ? port.approveManualBankPayment({ companyId }, attempt.key, attempt.request)
      : port.recordManualBankPayment({ companyId }, attempt.key, attempt.request))
      .catch(() => ({ kind: 'no-reply' } as const))
    if (!mounted.current) return
    settlementInFlight.current = false
    setBusy(false)
    const live = liveSettlement.current
    const permitted = operation === 'approve' ? live.canApprove : live.canRecord
    // A late reply after permission/transport change does not settle the old attempt.
    // Reauthorization of the same identity may retry its exact body and key.
    if (live.port !== port || !permitted || reply.kind === 'no-reply') {
      setUnknownSettlement(true)
      setMessage(MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.unknown)
      return
    }
    const decoded = decodeManualBankPaymentCommandResult(reply.body, companyId)
    // A 503 arrives from the port as a code-less `Unavailable`: the outcome is unknown, so the key is kept.
    if (!decoded.ok || isCodeLessUnavailable(decoded.value) || decoded.value.outcome === 'Succeeded'
      && (decoded.value.resource.id !== paymentId
        || decoded.value.resource.status !== (operation === 'approve' ? 'Approved' : 'Recorded'))) {
      setUnknownSettlement(true)
      setMessage(MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.unknown)
      return
    }
    settlementAttempt.current = null
    setUnknownSettlement(false)
    if (decoded.value.outcome !== 'Succeeded') {
      setMessage(explainedRefusal(decoded.value) ?? 'İşlem tamamlanamadı.')
      return
    }
    // The command's answer carries no refund debt (it is a read of the detail): what the approver saw stays on the page.
    const { resource } = decoded.value
    setPayment(operation === 'approve' && payment.supplierRefundDebt !== undefined
      ? { ...resource, supplierRefundDebt: payment.supplierRefundDebt } : resource)
    setMessage(operation === 'approve' ? 'Ödeme onaylandı.' : 'Giden ödeme kesin kaydedildi.')
  }

  const pendingSettlement = settlementAttempt.current
  if (payment === null) return <section><h1>Giden banka ödemesi</h1><p role="status">{message}</p></section>
  // AG-080: the pending supplier return limit is the server's; the screen only says when it is measured.
  const supplierSide = payment.preparation.purpose !== 'CustomerAdvanceRefund'
  return (
    <section>
      <h1>Giden banka ödemesi</h1>
      <PaymentFacts payment={payment} />
      <SupplierRefundDebtFacts debt={payment.supplierRefundDebt} />
      <RecordNotesSection recordType="finance-manual-bank-payment" recordId={payment.id} />
      {editing && payment.status === 'Draft' && canEdit ? <form onSubmit={saveEdit}>
        <label>Tutar<input aria-label="Tutar" disabled={busy || unknownEdit} value={amount}
          onChange={(event) => setAmount(event.target.value)} /></label>
        <label>İşlem tarihi<input aria-label="İşlem tarihi" type="date" disabled={busy || unknownEdit} value={occurredOn}
          onChange={(event) => setOccurredOn(event.target.value)} /></label>
        <label>Valör<input aria-label="Valör" type="date" disabled={busy || unknownEdit} value={valueOn}
          onChange={(event) => setValueOn(event.target.value)} /></label>
        <label>Banka referansı (opsiyonel)<input aria-label="Banka referansı (opsiyonel)"
          disabled={busy || unknownEdit} value={bankReference}
          onChange={(event) => setBankReference(event.target.value)} /></label>
        <label>Açıklama<textarea aria-label="Açıklama" disabled={busy || unknownEdit} value={description}
          onChange={(event) => setDescription(event.target.value)} /></label>
        <label>{MANUAL_BANK_PAYMENT_PURPOSE_TEXT.label}
          <select aria-label={MANUAL_BANK_PAYMENT_PURPOSE_TEXT.label} aria-required="true" disabled={busy || unknownEdit} value={purpose}
            onChange={(event) => setPurpose(event.target.value as ManualBankPaymentPurpose | '')}>
            <option value="">{MANUAL_BANK_PAYMENT_PURPOSE_TEXT.choose}</option>
            {MANUAL_BANK_PAYMENT_PURPOSES.map((value) => <option key={value} value={value}>{MANUAL_BANK_PAYMENT_PURPOSE_TEXT[value]}</option>)}
          </select></label>
        <button type="submit" disabled={busy}>{busy
          ? 'Kaydediliyor'
          : unknownEdit ? 'Aynı isteği tekrar dene' : 'Değişiklikleri kaydet'}</button>
        <button type="button" disabled={busy || unknownEdit} onClick={() => {
          editAttempt.current = null
          setEditing(false)
          setMessage('')
        }}>Vazgeç</button>
      </form> : null}
      {!editing && canEdit && payment.status === 'Draft'
        ? <button type="button" disabled={busy || pendingSettlement !== null} onClick={beginEdit}>Düzenle</button> : null}
      {!editing && !unknownSettlement && canApprove && payment.status === 'Draft' && payment.preparedBy !== actorId
        ? <>
          {supplierSide ? <p role="note">{SUPPLIER_RETURN.approvalNote}</p> : null}
          <button type="button" disabled={busy} onClick={() => void settle('approve')}>Onayla</button>
        </> : null}
      {!unknownSettlement && canRecord && payment.status === 'Approved' ? <>
        {supplierSide ? <p role="note">{SUPPLIER_RETURN.recordNote}</p> : null}
        <label><input type="checkbox" checked={confirmed} disabled={busy || pendingSettlement !== null} onChange={(event) => setConfirmed(event.target.checked)} />Banka sonucu gerçekleşti</label>
        <button type="button" disabled={busy || !confirmed} onClick={() => void settle('record')}>Kesin kaydet</button>
      </> : null}
      {unknownSettlement && pendingSettlement !== null
        && (pendingSettlement.operation === 'approve' ? canApprove : canRecord)
        ? <button type="button" disabled={busy} onClick={() => void settle(pendingSettlement.operation)}>
          {busy ? MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.busy : MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.retry}
        </button> : null}
      {!editing && !unknownSettlement && pendingSettlement === null
        ? <ManualBankPaymentClosurePanel companyId={companyId} actorId={actorId} payment={payment} canCancel={canEdit}
          canReject={canApprove} onClosed={(view) => setPayment(view)} /> : null}
      {payment.preparation.purpose === 'CustomerAdvanceRefund' && (payment.status === 'Draft' || payment.status === 'Approved')
        ? <ReservedRefundsPanel companyId={companyId} payment={payment} /> : null}
      {payment.status === 'Recorded'
        ? <button type="button" onClick={() => onOpen(payment.id)}>Kesin kaydı yeniden aç</button> : null}
      {payment.status === 'Recorded' && canReadAllocations
        ? <PaymentAllocationPanel paymentId={payment.id} canWrite={canWriteAllocations} /> : null}
      {payment.status === 'Recorded' && (canReversePropose || canReverseApprove)
        ? <PaymentReversalPanel payment={payment} canPropose={canReversePropose}
          canApprove={canReverseApprove} /> : null}
      {message === '' ? null : <p role="status">{message}</p>}
    </section>
  )
}
