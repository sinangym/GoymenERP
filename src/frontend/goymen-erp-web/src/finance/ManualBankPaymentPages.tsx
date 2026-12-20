import { FinanceDocumentNumberFacts } from './FinanceDocumentNumberFacts'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useShellState } from '../shell/shellContext'
import { isDateOnly } from './dateOnly'
import { amountInputFromWire, parseAmountInput } from './decimalText'
import { decodeBankAccountPage, decodeReadResult, type ProfileReference } from './contract'
import { useFinancePort, useFinanceRead } from './financePort'
import { formatDecimalTextTr } from './decimalText'
import { WithCurrencyCodes, currencyShown } from './currencyCodes'
import { BANK_NAME_UNAVAILABLE } from './financeText'
import { MANUAL_BANK_PAYMENT_LIST_TEXT as LIST, MANUAL_BANK_PAYMENT_STATUS_LABEL,
  MANUAL_BANK_PAYMENT_SUBMISSION_TEXT, MANUAL_PAYMENT_RESULT_CONFIRMATION } from './manualBankPaymentText'
import { issueText, MANUAL_BANK_PAYMENT_PURPOSE_TEXT, MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT } from './financeText'
import {
  decodeManualBankPaymentCommandResult,
  decodeManualBankPaymentPage,
  decodeManualBankPaymentView,
  type ApproveManualBankPaymentRequest,
  type SubmitManualBankPaymentRequest,
  type ManualBankPaymentCommandResult,
  type RecordManualBankPaymentRequest,
  type ManualBankPaymentDraftSaveRequest,
  type ManualBankPaymentPurpose,
  type ManualBankPaymentStatus,
  type ManualBankPaymentView,
  MANUAL_BANK_PAYMENT_PURPOSES,
} from './manualBankPaymentContract'
import { PaymentReversalPanel } from './PaymentReversalPanel'
import { PaymentAllocationPanel } from './PaymentAllocationPanel'
import { RecordNotesSection } from '../work/RecordNotesSection'
import { CASH_PAYMENT_TITLE } from './cashTreasuryText'
import { fetchCashAccountMaster } from './cashAccountHttp'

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
 * attempt (the command may or may not have been admitted), so it is an unknown outcome, never a decided refusal.
 */
function isCodeLessUnavailable(result: ManualBankPaymentCommandResult): boolean {
  return result.outcome === 'Unavailable' && result.issues.length === 0
}

/** A draft, sent or not, is edited by its preparer side; an edit takes a sent draft back to draft (the server decides). */
function isEditable(payment: ManualBankPaymentView): boolean {
  return payment.status === 'Draft' || payment.status === 'Submitted'
}

/** The status a successful command answers with; anything else is an unknown outcome and keeps the key. */
const SETTLED_STATUS = { submit: 'Submitted', approve: 'Approved', record: 'Recorded' } as const

function permittedFor(
  operation: 'submit' | 'approve' | 'record',
  grants: { readonly canEdit: boolean; readonly canApprove: boolean; readonly canRecord: boolean },
): boolean {
  return operation === 'submit' ? grants.canEdit : operation === 'approve' ? grants.canApprove : grants.canRecord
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
      <dt>{MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.submittedBy}</dt>
      <dd>{payment.submittedBy ?? MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.notSubmitted}</dd>
      <dt>Onaylayan</dt><dd>{payment.approvedBy ?? 'Bekliyor'}</dd>
      <dt>Kesin kaydeden</dt><dd>{payment.recordedBy ?? 'Bekliyor'}</dd>
    </dl>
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
      setMessage(decoded.ok && decoded.value.outcome === 'Denied' ? 'Bu işlem için yetkiniz yok.' : 'Taslak kaydedilemedi.')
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
  const [mine, setMine] = useState(false)
  const [status, setStatus] = useState<ManualBankPaymentStatus | ''>('')
  const [items, setItems] = useState<readonly ManualBankPaymentView[] | null>(null)
  const [next, setNext] = useState<string | null>(null)
  const [message, setMessage] = useState('Yükleniyor')
  const [moreBusy, setMoreBusy] = useState(false)
  const [moreFailed, setMoreFailed] = useState(false)
  // SINAN-CEVAP R21 (AG-058-54): one generation per filter; a late page of an older filter or company is dropped.
  const generation = useRef(0)
  const filterActive = mine || status !== ''

  const readPage = (cursor: string | null, signal: AbortSignal) => port === null
    ? Promise.resolve(null)
    : port.listManualBankPayments({ companyId }, { cursor, mine, status: status === '' ? null : status }, signal)
      .then((reply) => {
        if (reply.kind === 'no-reply') return null
        const decoded = decodeReadResult(reply.body, (resource) => decodeManualBankPaymentPage(resource, companyId))
        return decoded.ok && decoded.value.outcome === 'Found' ? decoded.value.resource : null
      })
      .catch(() => null)

  useEffect(() => {
    const controller = new AbortController()
    const mark = ++generation.current
    setItems(null)
    setNext(null)
    setMoreFailed(false)
    // A continuation of the previous filter or company may still be in flight; its answer is dropped, so it frees the button.
    setMoreBusy(false)
    setMessage('Yükleniyor')
    if (port === null) {
      setMessage('Hizmet kullanılamıyor.')
      return () => controller.abort()
    }
    void readPage(null, controller.signal).then((page) => {
      if (controller.signal.aborted || mark !== generation.current) return
      if (page === null) {
        setMessage('Giden ödemeler okunamadı.')
        return
      }
      setItems(page.items)
      setNext(page.nextCursor)
      setMessage(page.items.length === 0 ? (filterActive ? LIST.emptyFiltered : 'Kayıt yok.') : '')
    })
    return () => controller.abort()
  }, [companyId, port, mine, status])

  const loadMore = async () => {
    if (next === null || moreBusy || items === null) return
    const mark = generation.current
    setMoreBusy(true)
    const page = await readPage(next, new AbortController().signal)
    if (mark !== generation.current) return
    setMoreBusy(false)
    if (page === null) {
      setMoreFailed(true)
      return
    }
    setMoreFailed(false)
    const seen = new Set(items.map((item) => item.id))
    setItems([...items, ...page.items.filter((item) => !seen.has(item.id))])
    setNext(page.nextCursor)
  }

  return (
    <section>
      <h1>Giden banka ödemeleri</h1>
      {onCreate === undefined ? null : <button type="button" onClick={onCreate}>Yeni</button>}
      <fieldset>
        <label><input type="checkbox" checked={mine} onChange={(event) => setMine(event.target.checked)} />
          {LIST.filter.mine}</label>
        <label>{LIST.filter.status}
          <select aria-label={LIST.filter.status} value={status}
            onChange={(event) => setStatus(event.target.value as ManualBankPaymentStatus | '')}>
            <option value="">{LIST.filter.any}</option>
            {MANUAL_BANK_PAYMENT_STATUSES.map((value) => <option key={value} value={value}>
              {MANUAL_BANK_PAYMENT_STATUS_LABEL[value]}</option>)}
          </select></label>
      </fieldset>
      {items === null || items.length === 0 ? <p role="status">{message}</p> : (
        <ManualBankPaymentTable companyId={companyId} items={items} onOpen={onOpen} />
      )}
      {items !== null && next !== null
        ? <button type="button" disabled={moreBusy} onClick={() => void loadMore()}>
          {moreBusy ? LIST.moreBusy : LIST.more}</button> : null}
      {moreFailed ? <p role="status">{LIST.moreFailed}</p> : null}
    </section>
  )
}

/** The statuses a user can narrow the list to, in lifecycle order. */
const MANUAL_BANK_PAYMENT_STATUSES: readonly ManualBankPaymentStatus[] = ['Draft', 'Submitted', 'Approved', 'Recorded']

/**
 * The list's rows: only the record's own fields. The bank account is named from the bank-account read (a failed read
 * says the name is unavailable, the row stays); the currency by its code from a real read or its labelled reference;
 * the Cari account by reference, because the payment carries no Cari name. The amount is the record's, only formatted.
 */
function ManualBankPaymentTable({ companyId, items, onOpen }: {
  readonly companyId: string
  readonly items: readonly ManualBankPaymentView[]
  readonly onOpen: (paymentId: string) => void
}) {
  const banks = useFinanceRead('bank-accounts', [], (port, scope, signal) => port.listBankAccounts(scope, signal),
    decodeBankAccountPage)
  // SINAN-CEVAP R21: a cash payment row names its cash account from the cash account read, never from the bank list.
  const hasCash = items.some((payment) => payment.preparation.treasuryKind === 'Cash')
  const [cashAccounts, setCashAccounts] = useState<readonly { readonly id: string; readonly displayName: string }[] | null>(null)
  useEffect(() => {
    if (!hasCash) return undefined
    const controller = new AbortController()
    void fetchCashAccountMaster(companyId, controller.signal).then((outcome) => {
      if (controller.signal.aborted) return
      setCashAccounts(outcome.type === 'ok-single' ? outcome.data.items.map((item) => item.account) : null)
    })
    return () => controller.abort()
  }, [companyId, hasCash])
  const accountName = (payment: ManualBankPaymentView) => {
    const id = payment.preparation.treasuryAccountId
    if (payment.preparation.treasuryKind === 'Cash') {
      return LIST.cashAccountPrefix
        + (cashAccounts?.find((account) => account.id === id)?.displayName ?? BANK_NAME_UNAVAILABLE)
    }
    return banks.state.kind === 'ready'
      ? banks.state.data.items.find((account) => account.id === id)?.displayName ?? BANK_NAME_UNAVAILABLE
      : BANK_NAME_UNAVAILABLE
  }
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
              <td>{accountName(payment)}</td>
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
  | { readonly operation: 'submit'; readonly key: string; readonly request: SubmitManualBankPaymentRequest }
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
  // The result confirmation is never carried to another payment or version; an unknown attempt keeps its own frozen body.
  const confirmedFor = `${payment?.id ?? ''}:${payment?.version ?? ''}`
  const [confirmedSeen, setConfirmedSeen] = useState(confirmedFor)
  if (confirmedSeen !== confirmedFor) {
    setConfirmedSeen(confirmedFor)
    setConfirmed(false)
  }
  const liveSettlement = useRef({ port, canEdit, canApprove, canRecord })
  liveSettlement.current = { port, canEdit, canApprove, canRecord }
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
    if (payment === null || !isEditable(payment) || !canEdit || busy || settlementAttempt.current !== null) return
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
    if (port === null || payment === null || !isEditable(payment) || !canEdit || busy || settlementAttempt.current !== null) return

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
        : 'Taslak güncellenemedi.')
      return
    }
    setPayment(decoded.value.resource)
    setEditing(false)
    setMessage('Giden ödeme taslağı güncellendi.')
  }

  const settle = async (operation: PaymentSettlementAttempt['operation']) => {
    if (port === null || payment === null || busy || settlementInFlight.current
      || !permittedFor(operation, { canEdit, canApprove, canRecord })) return
    let attempt = settlementAttempt.current
    if (attempt !== null && attempt.operation !== operation) return
    if (attempt === null) {
      if (operation === 'submit' && (payment.status !== 'Draft' || payment.preparedBy !== actorId)
        || operation === 'approve' && payment.status !== 'Submitted'
        || operation === 'record' && (payment.status !== 'Approved' || !confirmed)) return
      const expected = { paymentId, expectedVersion: payment.version }
      attempt = operation === 'record'
        ? { operation, key: key(), request: { ...expected, bankResultConfirmed: confirmed } }
        : operation === 'submit' ? { operation, key: key(), request: expected } : { operation, key: key(), request: expected }
      settlementAttempt.current = attempt
    }
    settlementInFlight.current = true
    setBusy(true)
    const sent: PaymentSettlementAttempt = attempt
    const reply = await (sent.operation === 'submit'
      ? port.submitManualBankPayment({ companyId }, sent.key, sent.request)
      : sent.operation === 'approve'
        ? port.approveManualBankPayment({ companyId }, sent.key, sent.request)
        : port.recordManualBankPayment({ companyId }, sent.key, sent.request))
      .catch(() => ({ kind: 'no-reply' } as const))
    if (!mounted.current) return
    settlementInFlight.current = false
    setBusy(false)
    const live = liveSettlement.current
    const permitted = permittedFor(operation, live)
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
        || decoded.value.resource.status !== SETTLED_STATUS[operation])) {
      setUnknownSettlement(true)
      setMessage(MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.unknown)
      return
    }
    settlementAttempt.current = null
    setUnknownSettlement(false)
    if (decoded.value.outcome !== 'Succeeded') {
      const balanceIssue = decoded.value.issues.find((issue) =>
        issue.code === 'finance_treasury_balance_unavailable' || issue.code === 'finance_treasury_balance_insufficient')
      const notPreparer = decoded.value.issues.some((issue) => issue.code === 'payment_submitter_not_preparer')
      setMessage(notPreparer
        ? MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.notPreparer
        : balanceIssue === undefined ? 'İşlem tamamlanamadı.' : issueText(balanceIssue.code))
      return
    }
    setPayment(decoded.value.resource)
    setMessage(operation === 'submit'
      ? MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.done
      : operation === 'approve' ? 'Ödeme onaylandı.' : 'Giden ödeme kesin kaydedildi.')
  }

  const pendingSettlement = settlementAttempt.current
  if (payment === null) return <section><h1>Giden banka ödemesi</h1><p role="status">{message}</p></section>
  return (
    <section>
      <h1>Giden banka ödemesi</h1>
      <PaymentFacts payment={payment} />
      <RecordNotesSection recordType="finance-manual-bank-payment" recordId={payment.id} />
      {editing && isEditable(payment) && canEdit ? <form onSubmit={saveEdit}>
        {payment.status === 'Submitted' ? <p>{MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.editReturnsToDraft}</p> : null}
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
      {!editing && canEdit && isEditable(payment)
        ? <button type="button" disabled={busy || pendingSettlement !== null} onClick={beginEdit}>Düzenle</button> : null}
      {!editing && !unknownSettlement && canEdit && payment.status === 'Draft' && payment.preparedBy === actorId
        ? <button type="button" disabled={busy || pendingSettlement !== null} onClick={() => void settle('submit')}>
          {busy ? MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.busy : MANUAL_BANK_PAYMENT_SUBMISSION_TEXT.action}
        </button> : null}
      {!editing && !unknownSettlement && canApprove && payment.status === 'Submitted'
        && payment.preparedBy !== actorId && payment.submittedBy !== actorId
        ? <button type="button" disabled={busy} onClick={() => void settle('approve')}>Onayla</button> : null}
      {!unknownSettlement && canRecord && payment.status === 'Approved' ? <>
        <label><input type="checkbox" checked={confirmed} disabled={busy || pendingSettlement !== null} onChange={(event) => setConfirmed(event.target.checked)} />{MANUAL_PAYMENT_RESULT_CONFIRMATION[payment.preparation.treasuryKind === 'Cash' ? 'Cash' : 'Bank']}</label>
        <button type="button" disabled={busy || !confirmed} onClick={() => void settle('record')}>Kesin kaydet</button>
      </> : null}
      {unknownSettlement && pendingSettlement !== null
        && permittedFor(pendingSettlement.operation, { canEdit, canApprove, canRecord })
        ? <button type="button" disabled={busy} onClick={() => void settle(pendingSettlement.operation)}>
          {busy ? MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.busy : MANUAL_BANK_PAYMENT_SETTLEMENT_TEXT.retry}
        </button> : null}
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
