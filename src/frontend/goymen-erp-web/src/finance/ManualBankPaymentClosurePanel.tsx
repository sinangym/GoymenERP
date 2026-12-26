import { useEffect, useRef, useState } from 'react'
import { useFinancePort } from './financePort'
import { issueText } from './financeText'
import { MANUAL_BANK_PAYMENT_CLOSURE_TEXT as TEXT } from './manualBankPaymentText'
import {
  decodeManualBankPaymentCommandResult,
  type CancelManualBankPaymentRequest,
  type ManualBankPaymentView,
  type RejectManualBankPaymentRequest,
} from './manualBankPaymentContract'

/**
 * Para iadesi iptal / ret dilimi (S10 treni): the preparer cancels a customer refund request (Draft, or Approved with a
 * reason and a warning: the bank may already have been instructed); an approver who did not prepare it rejects a Draft with
 * a reason. One idempotency key per attempt: an unknown outcome (no reply, code-less 503, undecodable) keeps the key and
 * offers the same request again. The server decides; the screen only offers what the decoded status allows.
 */
type Operation = 'cancel' | 'reject'
type Attempt =
  | { readonly operation: 'cancel'; readonly key: string; readonly request: CancelManualBankPaymentRequest }
  | { readonly operation: 'reject'; readonly key: string; readonly request: RejectManualBankPaymentRequest }

export function ManualBankPaymentClosurePanel({ companyId, actorId, payment, canCancel, canReject, onClosed }: {
  readonly companyId: string
  readonly actorId: string
  readonly payment: ManualBankPaymentView
  readonly canCancel: boolean
  readonly canReject: boolean
  onClosed(view: ManualBankPaymentView): void
}) {
  const port = useFinancePort()
  const [operation, setOperation] = useState<Operation | null>(null)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [unknown, setUnknown] = useState(false)
  const [message, setMessage] = useState('')
  const [pending, setPending] = useState(false)
  const attempt = useRef<Attempt | null>(null)
  const mounted = useRef(true)
  useEffect(() => () => { mounted.current = false }, [])

  const refund = payment.preparation.purpose === 'CustomerAdvanceRefund'
  const preparer = payment.preparedBy === actorId
  const cancellable = refund && canCancel && preparer && port?.cancelManualBankPayment !== undefined
    && (payment.status === 'Draft' || payment.status === 'Approved')
  const rejectable = refund && canReject && !preparer && port?.rejectManualBankPayment !== undefined
    && payment.status === 'Draft'
  if (!cancellable && !rejectable && !pending) return message === '' ? null : <p role="status">{message}</p>

  const reasonRequired = operation === 'reject' || payment.status === 'Approved'
  const submit = async () => {
    if (port === null || operation === null || busy) return
    const trimmed = reason.trim()
    let current = attempt.current
    if (current === null) {
      if (reasonRequired && trimmed.length === 0) {
        setMessage(TEXT.reasonRequired)
        return
      }
      current = operation === 'cancel'
        ? { operation, key: globalThis.crypto.randomUUID(),
          request: { paymentId: payment.id, expectedVersion: payment.version, reason: trimmed.length === 0 ? null : trimmed } }
        : { operation, key: globalThis.crypto.randomUUID(),
          request: { paymentId: payment.id, expectedVersion: payment.version, reason: trimmed } }
      attempt.current = current
      setPending(true)
    }
    setBusy(true)
    const send = current.operation === 'cancel'
      ? port.cancelManualBankPayment?.({ companyId }, current.key, current.request)
      : port.rejectManualBankPayment?.({ companyId }, current.key, current.request)
    const reply = await (send ?? Promise.resolve({ kind: 'no-reply' } as const)).catch(() => ({ kind: 'no-reply' } as const))
    if (!mounted.current) return
    setBusy(false)
    const decoded = reply.kind === 'body' ? decodeManualBankPaymentCommandResult(reply.body, companyId) : null
    if (decoded === null || !decoded.ok || (decoded.value.outcome === 'Unavailable' && decoded.value.issues.length === 0)
      || (decoded.value.outcome === 'Succeeded' && (decoded.value.resource.id !== payment.id
        || decoded.value.resource.status !== (current.operation === 'cancel' ? 'Cancelled' : 'Rejected')))) {
      setUnknown(true)
      setMessage(TEXT.unknown)
      return
    }
    attempt.current = null
    setPending(false)
    setUnknown(false)
    if (decoded.value.outcome === 'Succeeded') {
      setOperation(null)
      setReason('')
      setMessage(current.operation === 'cancel' ? TEXT.cancelled : TEXT.rejected)
      onClosed(decoded.value.resource)
      return
    }
    const issue = decoded.value.issues[0]
    setMessage(decoded.value.outcome === 'Denied' ? TEXT.denied : issue === undefined ? TEXT.refused : issueText(issue.code))
  }

  return (
    <section aria-label={TEXT.cancel}>
      {operation === null && !unknown ? <>
        {cancellable ? <button type="button" disabled={busy} onClick={() => { setOperation('cancel'); setMessage('') }}>
          {TEXT.cancel}</button> : null}
        {rejectable ? <button type="button" disabled={busy} onClick={() => { setOperation('reject'); setMessage('') }}>
          {TEXT.reject}</button> : null}
      </> : null}
      {operation !== null ? <div role="dialog" aria-label={operation === 'cancel' ? TEXT.cancel : TEXT.reject}>
        {operation === 'cancel' && payment.status === 'Approved' ? <p role="alert">{TEXT.approvedWarning}</p> : null}
        <label>{reasonRequired ? TEXT.reasonLabel : TEXT.reasonOptional}
          <textarea aria-label={TEXT.reasonLabel} aria-required={reasonRequired} disabled={busy || unknown} value={reason}
            maxLength={500} onChange={(event) => setReason(event.target.value)} /></label>
        <button type="button" disabled={busy} onClick={() => void submit()}>
          {busy ? TEXT.busy : unknown ? TEXT.retry : operation === 'cancel' ? TEXT.confirmCancel : TEXT.confirmReject}</button>
        {unknown ? null : <button type="button" disabled={busy} onClick={() => {
          attempt.current = null
          setPending(false)
          setOperation(null)
          setReason('')
          setMessage('')
        }}>{TEXT.back}</button>}
      </div> : null}
      {message === '' ? null : <p role="status">{message}</p>}
    </section>
  )
}
