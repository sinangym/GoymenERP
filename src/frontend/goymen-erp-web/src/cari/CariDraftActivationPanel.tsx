/**
 * KIM-D63 / YOL-D178: the card shows whether the cari is a draft and what an official document still needs. A draft may
 * be used on an order; only a complete card can be activated, and only under the closed cari.parties.activate control.
 */
import { useEffect, useState, type FormEvent } from 'react'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import type { ContractContext } from './clientContract'
import { activateDraft, fetchCompleteness, type Completeness } from './draftActivation'
import { DRAFT_TEXT } from './draftText'


export function CariDraftActivationPanel({ partyId, companyId, canActivate, contractContext }: {
  readonly partyId: string; readonly companyId: string; readonly canActivate: boolean; readonly contractContext: ContractContext | null
}) {
  const boundary = useAuthBoundary()
  const [state, setState] = useState<Completeness | 'loading' | 'unavailable'>('loading')
  const [reason, setReason] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  const [sending, setSending] = useState(false)
  const [reload, setReload] = useState(0)
  // inceleme: after an unclear answer the SAME request (same key, same reason) is sent again; a definite answer frees it.
  const [pending, setPending] = useState<{ readonly key: string; readonly reason: string; readonly version: string } | null>(null)
  useEffect(() => {
    const controller = new AbortController()
    const security = boundary.capture()
    void fetchCompleteness(companyId, partyId, controller.signal).then((result) => {
      if (controller.signal.aborted) return
      if (result.type === 'http') boundary.report(result.status, security)
      setState(result.type === 'ok' ? result.data : 'unavailable')
    })
    return () => controller.abort()
  }, [boundary, companyId, partyId, reload])
  if (state === 'loading') return null
  if (state === 'unavailable') return <p role="status">{DRAFT_TEXT.unavailable}</p>
  async function submit(event: FormEvent) {
    event.preventDefault()
    if (sending || state === 'loading' || state === 'unavailable' || contractContext === null) return
    const request = pending ?? { key: `draft-activate-${crypto.randomUUID()}`, reason: reason.trim(), version: state.partyVersion }
    if (request.reason === '') { setMessage(DRAFT_TEXT.reasonRequired); return }
    setPending(request)
    setSending(true)
    const security = boundary.capture()
    const outcome = await activateDraft({ companyId, idempotencyKey: request.key, contract: contractContext },
      partyId, request.version, request.reason)
    setSending(false)
    const unclear = outcome.type === 'network-error' || outcome.type === 'offline' || outcome.type === 'malformed'
      || outcome.type === 'unacknowledged' || outcome.type === 'aborted' || (outcome.type === 'http' && outcome.status >= 500)
    if (unclear) { setMessage(DRAFT_TEXT.unclear); return }
    setPending(null)
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    setMessage(outcome.type === 'created' ? DRAFT_TEXT.done
      : outcome.type === 'http' && outcome.status === 422 ? DRAFT_TEXT.refused
      : outcome.type === 'http' && outcome.status === 409 ? DRAFT_TEXT.conflict
      : outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403) ? DRAFT_TEXT.forbidden
      : DRAFT_TEXT.notSent)
    setReload((value) => value + 1)
  }
  const missing = state.missing
  return <section aria-label={DRAFT_TEXT.heading}>
    <h3>{DRAFT_TEXT.heading}</h3>
    {/* incelemec: an active card that lost a required field (e.g. its address) is never called usable. */}
    <p>{state.state === 1 ? DRAFT_TEXT.draft : state.state === 3 ? DRAFT_TEXT.inactive
      : missing.length === 0 ? DRAFT_TEXT.active : DRAFT_TEXT.activeIncomplete}</p>
    {missing.length > 0 ? <><p>{DRAFT_TEXT.missing}</p><ul>{missing.map((field) => <li key={field}>{DRAFT_TEXT.field[field]}</li>)}</ul></> : null}
    {message !== null ? <p role="status">{message}</p> : null}
    {state.state === 1 && canActivate && missing.every((field) => field === 'activation') ? <form onSubmit={(event) => void submit(event)}>
      <label>{DRAFT_TEXT.reason} <input value={pending?.reason ?? reason} maxLength={500} disabled={pending !== null}
        onChange={(event) => setReason(event.currentTarget.value)} /></label>
      <button type="submit" disabled={sending}>{sending ? DRAFT_TEXT.sending : pending !== null ? DRAFT_TEXT.retry : DRAFT_TEXT.activate}</button>
    </form> : null}
  </section>
}
