import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { PartyPicker, type PartyPickerChoice } from '../cari/PartyPicker'
import { createRequestFence } from '../purchasing/requestFence'
import { isDateOnly, parseQuantityInput } from '../sales/wirePrimitives'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { classifyOutcome, type RemoteViewState, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { CUSTOMER_RECEIPT_RECORD_CAPABILITY, CUSTOMER_RECEIPT_ROUTE, customerReceiptPath } from './capabilities'
import type { OrganizationLocationCandidate, ProductStockCandidate } from './contract'
import { fetchCustomerArrivals, fetchReceiptLocations, fetchReceiptProducts, recordCustomerReceipt } from './customerGoodsReceiptApi'
import type { CustomerArrival, CustomerArrivalList, CustomerReceiptLineRequest, CustomerReceiptRequest } from './customerGoodsReceiptContract'
import { dropAttempt, keepAttempt, receiptPendingKey, recallReceipt, type PendingAttempt } from './customerGoodsReceiptPending'
import { CUSTOMER_RECEIPT_TEXT as T, customerReceiptRefusal } from './customerGoodsReceiptText'
import styles from './inventory.module.css'

type Source<T> = { readonly type: 'idle' | 'loading' | 'failed' } | { readonly type: 'ready'; readonly items: readonly T[] }

interface DraftLine {
  readonly key: string
  readonly product: ProductStockCandidate | null
  readonly labelCode: string
  readonly quantityKg: string
  readonly pieceCount: string
  readonly heatNumber: string
  readonly coilNumber: string
}

const newId = () => globalThis.crypto.randomUUID()
const newLine = (product: ProductStockCandidate | null = null): DraftLine =>
  ({ key: newId(), product, labelCode: '', quantityKg: '', pieceCount: '', heatNumber: '', coilNumber: '' })
const orNull = (value: string) => (value.trim() === '' ? null : value.trim())

export function CustomerGoodsReceiptCreatePage() {
  const shell = useShellState()
  const arrivalId = useSearchParams()[0].get('bekleme')
  const key = contextKey(shell)
  const context = shell.activeContext
  if (key === null || context?.scopeMode !== 'single' || context.companyId === null || !context.userId) {
    return <div className={styles.page}><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} /></div>
  }
  if (!hasCapability(shell, CUSTOMER_RECEIPT_RECORD_CAPABILITY)) {
    return <div className={styles.page}><StateBlock state={{ kind: 'forbidden' }} subject={T.subject} /></div>
  }
  const namespace = contextKeyString(key)
  const form = { companyId: context.companyId, pendingKey: receiptPendingKey(shell.sessionEpoch, context.userId, context.companyId) }
  const formKey = `${namespace}::${shell.routeEntryGeneration}::${arrivalId ?? ''}`
  return arrivalId === null ? <ReceiptForm key={formKey} {...form} arrival={null} />
    : <CompletingForm key={formKey} {...form} namespace={namespace} arrivalId={arrivalId} />
}

interface FormProps { readonly companyId: string; readonly pendingKey: string }

/** The waiting record is read again before its goods are received; one that is no longer waiting offers no form. */
function CompletingForm({ namespace, arrivalId, ...form }: FormProps & { readonly namespace: string; readonly arrivalId: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  // A receipt whose answer was lost took the record off the list: the form stays to resend it.
  const [lost] = useState(() => recallReceipt(form.pendingKey) !== null)
  const query = useQuery({
    queryKey: ['inventory-customer-arrivals', namespace, shell.routeEntryGeneration],
    enabled: !lost,
    retry: false,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCustomerArrivals(form.companyId, signal)
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, snapshot)
      return outcome
    },
  })
  if (lost) return <ReceiptForm {...form} arrival={null} />
  const state = (query.isPending ? { kind: 'initial-loading' }
    : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<CustomerArrivalList>
  if (state.kind !== 'ready') {
    return <div className={styles.page}><StateBlock state={state} subject={T.arrivalSubject} onRetry={() => void query.refetch()} /></div>
  }
  const arrival = state.data.items.find((item) => item.arrivalId === arrivalId)
  return arrival === undefined
    ? <div className={styles.page}><p role="alert">{T.arrivalGone}</p><Link to={CUSTOMER_RECEIPT_ROUTE.list}>{T.back}</Link></div>
    : <ReceiptForm {...form} arrival={arrival} />
}

function ReceiptForm({ companyId, pendingKey, arrival }: FormProps & { readonly arrival: CustomerArrival | null }) {
  const boundary = useAuthBoundary()
  const navigate = useNavigate()
  const [pending, setPending] = useState<PendingAttempt<CustomerReceiptRequest> | null>(() => recallReceipt(pendingKey))
  const [notice, setNotice] = useState<string | null>(() => (pending === null ? null : T.previousUnknown))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [owner, setOwner] = useState<PartyPickerChoice | null>(() => (arrival === null ? null
    : { partyId: arrival.ownerPartyId, companyAccountId: arrival.ownerCompanyAccountId, label: arrival.ownerName ?? T.ownerUnnamed(arrival.ownerPartyId) }))
  const [receivedOn, setReceivedOn] = useState('')
  const [documentNumber, setDocumentNumber] = useState('')
  const [documentDate, setDocumentDate] = useState('')
  const [weighingTicket, setWeighingTicket] = useState('')
  const [note, setNote] = useState('')
  const [locationTerm, setLocationTerm] = useState('')
  const [locations, setLocations] = useState<Source<OrganizationLocationCandidate>>({ type: 'idle' })
  const [locationId, setLocationId] = useState('')
  const [productTerm, setProductTerm] = useState('')
  const [products, setProducts] = useState<Source<ProductStockCandidate>>({ type: 'idle' })
  const [lines, setLines] = useState<readonly DraftLine[]>(() => [newLine()])
  const locationFence = useRef(createRequestFence())
  const productFence = useRef(createRequestFence())
  const mounted = useRef(true)
  const inFlight = useRef(false)

  useEffect(() => {
    mounted.current = true
    const [place, product] = [locationFence.current, productFence.current]
    return () => { mounted.current = false; place.invalidate(); product.invalidate() }
  }, [])

  async function search<Item>(fence: typeof locationFence, ask: (signal: AbortSignal) => Promise<ViewOutcome<{ readonly items: readonly Item[] }>>,
    set: (source: Source<Item>) => void) {
    const token = fence.current.capture()
    const security = boundary.capture()
    set({ type: 'loading' })
    const outcome = await ask(token.signal)
    if (!fence.current.isCurrent(token)) return
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    set(outcome.type === 'ok-single' ? { type: 'ready', items: outcome.data.items } : { type: 'failed' })
  }

  function findProducts() {
    if (!isDateOnly(receivedOn)) { setError(T.dateBeforeProducts); return }
    setError(null)
    void search(productFence, (signal) => fetchReceiptProducts(companyId, receivedOn, productTerm, signal), setProducts)
  }

  async function send(attempt: PendingAttempt<CustomerReceiptRequest>, resent: boolean) {
    if (inFlight.current) return
    inFlight.current = true
    keepAttempt(pendingKey, attempt)
    setPending(attempt); setBusy(true); setError(null); setNotice(null)
    const security = boundary.capture()
    const outcome = await recordCustomerReceipt(attempt.payload, companyId, attempt.idempotencyKey)
    inFlight.current = false
    if (outcome.type === 'applied') dropAttempt(pendingKey)
    if (!mounted.current) return
    setBusy(false)
    if (outcome.type === 'applied') {
      void navigate(customerReceiptPath(outcome.receipt.receiptId), { state: { customerReceipt: outcome.replayed ? 'replayed' : 'recorded' } })
      return
    }
    if (outcome.type === 'unknown') { setNotice(T.unknownResult); return }
    if (outcome.status === 401 || outcome.status === 403) boundary.report(outcome.status, security)
    setError(customerReceiptRefusal(outcome.status, outcome.code) + (outcome.lines.length === 0 ? '' : T.refusedLines(outcome.lines)))
    // After a lost answer an authority refusal does not say what happened to the first send; the attempt stays.
    if (resent && (outcome.status === 401 || outcome.status === 403)) { setNotice(T.unknownResult); return }
    dropAttempt(pendingKey); setPending(null)
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    if (pending !== null || busy) return
    if (owner === null || locationId === '' || !isDateOnly(receivedOn) || documentNumber.trim() === '' || !isDateOnly(documentDate)
      || weighingTicket.trim() === '') { setError(T.headerRequired); return }
    const codes = new Set<string>()
    const wire: CustomerReceiptLineRequest[] = []
    for (const [index, line] of lines.entries()) {
      const quantity = parseQuantityInput(line.quantityKg)
      const labelCode = line.labelCode.trim()
      if (line.product === null || !quantity.ok || labelCode === '' || codes.has(labelCode.toUpperCase())) { setError(T.lineRequired(index)); return }
      const pieceText = line.pieceCount.trim()
      if (pieceText !== '' && !/^[1-9]\d{0,8}$/.test(pieceText)) { setError(T.linePieces(index)); return }
      codes.add(labelCode.toUpperCase())
      wire.push({ labelCode, productId: line.product.productId, productVersion: line.product.productVersion, quantityKg: quantity.value,
        heatNumber: orNull(line.heatNumber), coilNumber: orNull(line.coilNumber), pieceCount: pieceText === '' ? null : Number(pieceText) })
    }
    void send({ idempotencyKey: newId(), payload: { receiptId: newId(), ownerPartyId: owner.partyId, ownerCompanyAccountId: owner.companyAccountId,
      locationId, receivedOn, documentNumber: documentNumber.trim(), documentDate, weighingTicketNumber: weighingTicket.trim(),
      note: orNull(note), arrivalId: arrival?.arrivalId ?? null, lines: wire } }, false)
  }

  const change = (key: string, patch: Partial<DraftLine>) =>
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)))
  const frozen = pending !== null || busy
  const productItems = products.type === 'ready' ? products.items : []
  return <div className={styles.page}>
    <header className={styles.header}><h1>{T.createTitle}</h1><Link to={CUSTOMER_RECEIPT_ROUTE.list}>{T.back}</Link></header>
    {arrival === null ? null : <section className={styles.warningCard}>
      <p>{T.completing(arrival.temporaryReference, T.missingOf(arrival.documentMissing, arrival.weighingMissing))}</p>
      {arrival.declaredKg === null ? null : <p>{T.completingDeclared(arrival.declaredKg)}</p>}</section>}
    {error === null ? null : <p role="alert" className={styles.error}>{error}</p>}
    {notice === null || pending === null ? null : <section className={styles.warningCard} role="alert"><p>{notice}</p>
      <div className={styles.actions}><Button type="button" variant="primary" onClick={() => void send(pending, true)}>{T.resend}</Button>
        <Link to={CUSTOMER_RECEIPT_ROUTE.list}>{T.close}</Link></div></section>}
    <form className={styles.form} onSubmit={submit} noValidate>
      <fieldset disabled={frozen}><legend>{T.source}</legend>
        <PartyPicker companyId={companyId} value={owner} onChange={setOwner} label={T.owner} help={T.ownerHelp} disabled={frozen || arrival !== null} knownLabel={owner?.label} />
        <Field label={T.receivedOn}>{(control) => <input {...control} type="date" value={receivedOn} onChange={(event) => {
          // A product is offered for the receipt day; another day asks again.
          productFence.current.invalidate(); setReceivedOn(event.target.value); setProducts({ type: 'idle' })
          setLines((current) => current.map((line) => ({ ...line, product: null })))
        }} />}</Field>
        <Field label={T.documentNumber}>{(control) => <input {...control} value={documentNumber} maxLength={64} onChange={(event) => setDocumentNumber(event.target.value)} />}</Field>
        <Field label={T.documentDate}>{(control) => <input {...control} type="date" value={documentDate} onChange={(event) => setDocumentDate(event.target.value)} />}</Field>
        <Field label={T.weighingTicket}>{(control) => <input {...control} value={weighingTicket} maxLength={64} onChange={(event) => setWeighingTicket(event.target.value)} />}</Field>
        <Field label={T.locationSearch}>{(control) => <div className={styles.searchRow}>
          <input {...control} value={locationTerm} maxLength={200} onChange={(event) => setLocationTerm(event.target.value)} />
          <Button type="button" onClick={() => { setLocationId(''); void search(locationFence, (signal) => fetchReceiptLocations(companyId, locationTerm, signal), setLocations) }}>{T.locationFetch}</Button></div>}</Field>
        <SourceState source={locations} />
        <Field label={T.location}>{(control) => <select {...control} value={locationId} onChange={(event) => setLocationId(event.target.value)}>
          <option value="">{T.choose}</option>
          {locations.type === 'ready' ? locations.items.map((item) => <option key={item.locationId} value={item.locationId}>{item.siteCode} / {item.locationCode} - {item.locationName}</option>) : null}
        </select>}</Field>
        <Field label={T.note}>{(control) => <textarea {...control} value={note} maxLength={1000} onChange={(event) => setNote(event.target.value)} />}</Field>
      </fieldset>
      <fieldset disabled={frozen}><legend>{T.pieces}</legend>
        <Field label={T.productSearch}>{(control) => <div className={styles.searchRow}>
          <input {...control} value={productTerm} maxLength={200} onChange={(event) => setProductTerm(event.target.value)} />
          <Button type="button" onClick={findProducts}>{T.productFetch}</Button></div>}</Field>
        <SourceState source={products} />
        {lines.map((line, index) => {
          // A product chosen from an earlier search stays offered on its own line.
          const offered = line.product === null || productItems.some((item) => item.productId === line.product!.productId)
            ? productItems : [line.product, ...productItems]
          return <section className={styles.lineCard} key={line.key} aria-label={T.piece(index)}>
            <h2>{T.piece(index)}</h2>
            <Field label={T.product}>{(control) => <select {...control} value={line.product?.productId ?? ''}
              onChange={(event) => change(line.key, { product: offered.find((item) => item.productId === event.target.value) ?? null })}>
              <option value="">{T.choose}</option>
              {offered.map((item) => <option key={item.productId} value={item.productId}>{item.code} - {item.name}</option>)}
            </select>}</Field>
            <Field label={T.labelCode}>{(control) => <input {...control} value={line.labelCode} maxLength={64} onChange={(event) => change(line.key, { labelCode: event.target.value })} />}</Field>
            <Field label={T.weighedKg}>{(control) => <input {...control} inputMode="decimal" value={line.quantityKg} onChange={(event) => change(line.key, { quantityKg: event.target.value })} />}</Field>
            <Field label={T.pieceCount}>{(control) => <input {...control} inputMode="numeric" value={line.pieceCount} onChange={(event) => change(line.key, { pieceCount: event.target.value })} />}</Field>
            <Field label={T.heat}>{(control) => <input {...control} value={line.heatNumber} maxLength={128} onChange={(event) => change(line.key, { heatNumber: event.target.value })} />}</Field>
            <Field label={T.coil}>{(control) => <input {...control} value={line.coilNumber} maxLength={128} onChange={(event) => change(line.key, { coilNumber: event.target.value })} />}</Field>
            {lines.length > 1 ? <Button type="button" className={styles.secondary} onClick={() => setLines((current) => current.filter((item) => item.key !== line.key))}>{T.removePiece}</Button> : null}
          </section>
        })}
        <Button type="button" className={styles.secondary} disabled={lines.length >= 100} onClick={() => setLines((current) => [...current, newLine(current.at(-1)?.product ?? null)])}>{T.addPiece}</Button>
      </fieldset>
      <div className={styles.actions}><Button type="submit" variant="primary" disabled={frozen}>{busy ? T.saving : T.save}</Button></div>
    </form>
  </div>
}

function SourceState({ source }: { readonly source: Source<unknown> }) {
  if (source.type === 'loading') return <p role="status">{T.sourceLoading}</p>
  if (source.type === 'failed') return <p role="alert">{T.sourceFailed}</p>
  return source.type === 'ready' && source.items.length === 0 ? <p role="status">{T.sourceEmpty}</p> : null
}
