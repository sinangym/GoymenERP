import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { PartyPicker, type PartyPickerChoice } from '../cari/PartyPicker'
import { createRequestFence } from '../purchasing/requestFence'
import { parseQuantityInput } from '../sales/wirePrimitives'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { CUSTOMER_RECEIPT_RECORD_CAPABILITY, CUSTOMER_RECEIPT_ROUTE } from './capabilities'
import type { OrganizationLocationCandidate } from './contract'
import { fetchReceiptLocations, recordCustomerArrival } from './customerGoodsReceiptApi'
import type { CustomerArrivalRequest } from './customerGoodsReceiptContract'
import { arrivalPendingKey, dropAttempt, keepAttempt, recallArrival, type PendingAttempt } from './customerGoodsReceiptPending'
import { CUSTOMER_RECEIPT_TEXT as T, customerReceiptRefusal } from './customerGoodsReceiptText'
import styles from './inventory.module.css'

type Places = { readonly type: 'idle' | 'loading' | 'failed' } | { readonly type: 'ready'; readonly items: readonly OrganizationLocationCandidate[] }

/** AG-042, Q-20261222-11 = A: customer goods that came without their document or weighing are written down as waiting, not as stock. */
export function CustomerGoodsArrivalPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const context = shell.activeContext
  if (key === null || context?.scopeMode !== 'single' || context.companyId === null || !context.userId) {
    return <div className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.arrivalSubject} /></div>
  }
  if (!hasCapability(shell, CUSTOMER_RECEIPT_RECORD_CAPABILITY)) {
    return <div className={styles.page}><StateBlock state={{ kind: 'forbidden' }} subject={T.arrivalSubject} /></div>
  }
  return <ArrivalForm key={`${contextKeyString(key)}::${shell.routeEntryGeneration}`} companyId={context.companyId}
    pendingKey={arrivalPendingKey(shell.sessionEpoch, context.userId, context.companyId)} />
}

function ArrivalForm({ companyId, pendingKey }: { readonly companyId: string; readonly pendingKey: string }) {
  const boundary = useAuthBoundary()
  const navigate = useNavigate()
  const [pending, setPending] = useState<PendingAttempt<CustomerArrivalRequest> | null>(() => recallArrival(pendingKey))
  const [unknown, setUnknown] = useState(pending !== null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [owner, setOwner] = useState<PartyPickerChoice | null>(null)
  const [arrivedAt, setArrivedAt] = useState('')
  const [reference, setReference] = useState('')
  const [documentMissing, setDocumentMissing] = useState(false)
  const [weighingMissing, setWeighingMissing] = useState(false)
  const [responsible, setResponsible] = useState('')
  const [declaredKg, setDeclaredKg] = useState('')
  const [note, setNote] = useState('')
  const [placeTerm, setPlaceTerm] = useState('')
  const [places, setPlaces] = useState<Places>({ type: 'idle' })
  const [locationId, setLocationId] = useState('')
  const fence = useRef(createRequestFence())
  const mounted = useRef(true)
  const inFlight = useRef(false)

  useEffect(() => {
    mounted.current = true
    const current = fence.current
    return () => { mounted.current = false; current.invalidate() }
  }, [])

  async function findPlaces() {
    const token = fence.current.capture()
    const security = boundary.capture()
    setLocationId(''); setPlaces({ type: 'loading' })
    const outcome = await fetchReceiptLocations(companyId, placeTerm, token.signal)
    if (!fence.current.isCurrent(token)) return
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    setPlaces(outcome.type === 'ok-single' ? { type: 'ready', items: outcome.data.items } : { type: 'failed' })
  }

  async function send(attempt: PendingAttempt<CustomerArrivalRequest>, resent: boolean) {
    if (inFlight.current) return
    inFlight.current = true
    keepAttempt(pendingKey, attempt)
    setPending(attempt); setBusy(true); setError(null); setUnknown(false)
    const security = boundary.capture()
    const outcome = await recordCustomerArrival(attempt.payload, companyId, attempt.idempotencyKey)
    inFlight.current = false
    if (outcome.type === 'applied') dropAttempt(pendingKey)
    if (!mounted.current) return
    setBusy(false)
    if (outcome.type === 'applied') { void navigate(CUSTOMER_RECEIPT_ROUTE.list, { state: { customerArrival: 'recorded' } }); return }
    if (outcome.type === 'unknown') { setUnknown(true); return }
    const refused = outcome.status === 401 || outcome.status === 403
    if (refused) boundary.report(outcome.status, security)
    setError(customerReceiptRefusal(outcome.status, outcome.code))
    // After a lost answer an authority refusal does not say what happened to the first send; the attempt stays.
    if (resent && refused) { setUnknown(true); return }
    dropAttempt(pendingKey); setPending(null)
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    if (pending !== null || busy) return
    const moment = new Date(arrivedAt)
    if (owner === null || arrivedAt === '' || Number.isNaN(moment.getTime()) || reference.trim() === '' || responsible.trim() === ''
      || locationId === '' || (!documentMissing && !weighingMissing)) { setError(T.arrivalRequired); return }
    if (moment.getTime() > Date.now()) { setError(T.arrivalFuture); return }
    const declared = declaredKg.trim() === '' ? null : parseQuantityInput(declaredKg)
    if (declared !== null && !declared.ok) { setError(T.arrivalDeclared); return }
    void send({ idempotencyKey: globalThis.crypto.randomUUID(), payload: { arrivalId: globalThis.crypto.randomUUID(), ownerPartyId: owner.partyId,
      ownerCompanyAccountId: owner.companyAccountId, locationId, arrivedAtUtc: moment.toISOString(), temporaryReference: reference.trim(),
      documentMissing, weighingMissing, responsiblePerson: responsible.trim(), declaredKg: declared === null ? null : declared.value,
      note: note.trim() === '' ? null : note.trim() } }, false)
  }

  const frozen = pending !== null || busy
  return <div className={styles.page}>
    <header className={styles.header}><div><h1>{T.arrivalTitle}</h1><p>{T.arrivalIntro}</p></div>
      <Link to={CUSTOMER_RECEIPT_ROUTE.list}>{T.back}</Link></header>
    {error === null ? null : <p role="alert" className={styles.error}>{error}</p>}
    {unknown && pending !== null ? <section className={styles.warningCard} role="alert"><p>{T.unknownResult}</p>
      <div className={styles.actions}><Button type="button" variant="primary" onClick={() => void send(pending, true)}>{T.resend}</Button>
        <Link to={CUSTOMER_RECEIPT_ROUTE.list}>{T.close}</Link></div></section> : null}
    <form className={styles.form} onSubmit={submit} noValidate>
      <fieldset disabled={frozen}><legend>{T.source}</legend>
        <PartyPicker companyId={companyId} value={owner} onChange={setOwner} label={T.owner} disabled={frozen} knownLabel={owner?.label} />
        <Field label={T.arrivedAt}>{(control) => <input {...control} type="datetime-local" value={arrivedAt} onChange={(event) => setArrivedAt(event.target.value)} />}</Field>
        <Field label={T.temporaryReference} help={T.temporaryReferenceHelp}>{(control) => <input {...control} value={reference} maxLength={64} onChange={(event) => setReference(event.target.value)} />}</Field>
        <fieldset><legend>{T.missing}</legend>
          <label><input type="checkbox" checked={documentMissing} onChange={(event) => setDocumentMissing(event.target.checked)} /> {T.documentMissing}</label>
          <label><input type="checkbox" checked={weighingMissing} onChange={(event) => setWeighingMissing(event.target.checked)} /> {T.weighingMissing}</label>
        </fieldset>
        <Field label={T.responsible}>{(control) => <input {...control} value={responsible} maxLength={128} onChange={(event) => setResponsible(event.target.value)} />}</Field>
        <Field label={T.locationSearch}>{(control) => <div className={styles.searchRow}>
          <input {...control} value={placeTerm} maxLength={200} onChange={(event) => setPlaceTerm(event.target.value)} />
          <Button type="button" onClick={() => void findPlaces()}>{T.locationFetch}</Button></div>}</Field>
        {places.type === 'loading' ? <p role="status">{T.sourceLoading}</p> : places.type === 'failed' ? <p role="alert">{T.sourceFailed}</p>
          : places.type === 'ready' && places.items.length === 0 ? <p role="status">{T.sourceEmpty}</p> : null}
        <Field label={T.waitingPlace}>{(control) => <select {...control} value={locationId} onChange={(event) => setLocationId(event.target.value)}>
          <option value="">{T.choose}</option>
          {places.type === 'ready' ? places.items.map((item) => <option key={item.locationId} value={item.locationId}>{item.siteCode} / {item.locationCode} - {item.locationName}</option>) : null}
        </select>}</Field>
        <Field label={T.declaredKg}>{(control) => <input {...control} inputMode="decimal" value={declaredKg} onChange={(event) => setDeclaredKg(event.target.value)} />}</Field>
        <Field label={T.note}>{(control) => <textarea {...control} value={note} maxLength={1000} onChange={(event) => setNote(event.target.value)} />}</Field>
      </fieldset>
      <div className={styles.actions}><Button type="submit" variant="primary" disabled={frozen}>{busy ? T.saving : T.saveArrival}</Button></div>
    </form>
  </div>
}
