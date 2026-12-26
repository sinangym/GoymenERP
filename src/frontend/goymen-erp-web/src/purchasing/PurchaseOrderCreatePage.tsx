import { useCallback, useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { Link } from 'react-router'
import { CariQuickCreate } from '../cari/CariQuickCreate'
import { findQuickCreatedOffer } from '../cari/quickCreateSelection'
import { PARTY_ROLE_FLAG } from '../cari/contract'
import { createPurchaseOrder, fetchPurchasingCurrencyCandidates, fetchPurchasingProductCandidates, fetchPurchasingSupplierOptions, type CreatePurchaseOrderOutcome } from './api'
import { PURCHASING_CAPABILITY, PURCHASING_ROUTE, purchaseOrderDetailPath } from './capabilities'
import type { CreatePurchaseOrderLinePriceRequest, CreatePurchaseOrderLineRequest, CreatePurchaseOrderRequest, ProductPurchaseCandidates, PurchasingCurrencyCandidates, PurchasingSupplierOffer } from './contract'
import { pendingPurchaseOrderCreateKey, recallPendingPurchaseOrderCreate, releasePendingPurchaseOrderCreate, reservePendingPurchaseOrderCreate, type PendingPurchaseOrderCreate } from './pendingCreateStore'
import { createRequestFence } from './requestFence'
import { isDateOnly, parseDecimalInput, parseQuantityInput } from '../sales/wirePrimitives'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useShellDispatch, useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { Button } from '../ui/Button'
import { CertificateRequestSelect } from '../ui/CertificateRequest'
import { CERTIFICATE_REQUEST_LABEL, CERTIFICATE_REQUEST_TEXT, type CertificateRequest } from '../ui/certificateRequest'
import { StatusIndicator } from '../ui/StatusIndicator'
import { SupportDetail } from '../ui/SupportDetail'
import { PURCHASE_ORDER_STATUS_TONE } from './purchaseOrderStatus'
import { CREATE_FORM_TEXT as F, DOCUMENT_NUMBER_FORMAT_MISSING, ORDER_CREATE_TEXT as T, ORDER_PRICE_TEXT as P, PURCHASE_ORDER_STATUS_LABEL } from './purchasingText'
import styles from './purchasing.module.css'

type ReadState<T> =
  | { readonly type: 'idle' | 'loading' }
  | { readonly type: 'ready'; readonly data: T }
  | { readonly type: 'failed'; readonly message: string; readonly detail?: string | number | null }

type Attempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'submitting'; readonly snapshot: PendingPurchaseOrderCreate }
  | { readonly phase: 'unknown'; readonly snapshot: PendingPurchaseOrderCreate; readonly reason: string }
  | { readonly phase: 'failed'; readonly message: string; readonly detail?: string; readonly snapshot?: PendingPurchaseOrderCreate; readonly unresolvedSince?: string }
  | { readonly phase: 'completed'; readonly result: Extract<CreatePurchaseOrderOutcome, { type: 'applied' }>; readonly pricePending: number }

function newId(): string {
  const bytes = new Uint8Array(16)
  globalThis.crypto.getRandomValues(bytes)
  bytes[6] = (bytes[6] & 0x0f) | 0x40
  bytes[8] = (bytes[8] & 0x3f) | 0x80
  const hex = Array.from(bytes, (value) => value.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}

// Personel kullanımı (e): the sentence says what happened and what to do; the HTTP status or server code is the support detail.
function readFailure(outcome: Exclude<Awaited<ReturnType<typeof fetchPurchasingSupplierOptions>>, { type: 'ok-single' }>):
  { readonly message: string; readonly detail: string | number | null } {
  if (outcome.type === 'http') return { message: outcome.status === 403 ? T.supplierReadDenied : T.supplierSourceUnavailable, detail: outcome.status }
  if (outcome.type === 'offline') return { message: T.offline, detail: null }
  if (outcome.type === 'fence-stale') return { message: T.fenceStale, detail: null }
  return outcome.type === 'malformed' ? { message: T.supplierMalformed, detail: 'malformed' } : { message: T.supplierUnreachable, detail: outcome.type }
}

function commandFailure(outcome: Extract<CreatePurchaseOrderOutcome, { type: 'failed' }>): { readonly message: string; readonly detail: string } {
  const code = outcome.priceCode ?? outcome.code
  const detail = code === undefined || code === null ? String(outcome.status) : `${outcome.status} · ${code}`
  if (outcome.status === 401 || outcome.status === 403) return { message: T.createDenied, detail }
  if (outcome.code === DOCUMENT_NUMBER_FORMAT_MISSING.code) return { message: T.numberFormatMissing, detail }
  if (outcome.status === 409) return { message: T.stateChanged, detail }
  // A2a-1: a refused price or currency names its own rule (`lines[i].price` / `currencyId`); the screen never decides it.
  if (outcome.status === 422 && outcome.priceCode !== undefined) return { message: P.priceRejected(outcome.priceCode), detail }
  if (outcome.status === 422) return { message: T.lineRejected, detail }
  return { message: T.notSaved, detail }
}

type DiscountKind = 'none' | 'percent' | 'amount'

const DIRTY_SCOPE = 'purchasing.orders.create'

/** Enter in a search box searches; it never sends the whole order (it did: a one-line order was saved from the product search). */
const searchOnEnter = (search: () => void) => (event: KeyboardEvent<HTMLInputElement>) => {
  if (event.key !== 'Enter' || event.nativeEvent.isComposing) return
  event.preventDefault()
  search()
}

type FormField = 'supplier' | 'effective-on' | 'product' | 'quantity' | 'currency' | 'unit-price' | 'discount-value'
const FORM_ERROR_ID = 'purchase-order-form-error'
/** Where the focus goes when the named field cannot take it (an input switched off while no currency is offered). */
const FOCUS_FALLBACK: Readonly<Record<FormField, readonly string[]>> = {
  supplier: ['supplier', 'supplier-search'], 'effective-on': ['effective-on'], product: ['product', 'product-search'], quantity: ['quantity'],
  currency: ['currency', 'currency-refresh'], 'unit-price': ['unit-price', 'price-later'], 'discount-value': ['discount-value', 'unit-price'],
}

/**
 * A2a-1 (ALS-D5): the typed price as wire text — empty price = no price ("fiyat bekliyor", ALS-D18). Only the shape is judged
 * here (a positive decimal, a percent within 0..100); the decimals, the unit and every amount are the server's.
 */
function priceOf(unitPrice: string, kind: DiscountKind, discount: string, later: boolean):
  | { readonly ok: true; readonly price: CreatePurchaseOrderLinePriceRequest | null }
  | { readonly ok: false; readonly message: string } {
  if (unitPrice.trim() === '') {
    if (kind !== 'none' && discount.trim() !== '') return { ok: false, message: P.discountWithoutPrice }
    // ASSUMPTION-ALSD18-1: an unpriced line only by the explicit "Fiyatı sonra gireceğim" choice, never by an empty box.
    return later ? { ok: true, price: null } : { ok: false, message: P.priceOrLaterRequired }
  }
  if (later) return { ok: false, message: P.priceAndLater }
  // Sinan (#66 6704170096): an explicit 0 is a price (line amount 0), apart from an empty price.
  const parsed = parseDecimalInput(unitPrice)
  if (!parsed.ok) return { ok: false, message: parsed.error === 'ambiguous-separator' ? P.ambiguousSeparator : P.priceInvalid }
  if (kind === 'none') return { ok: true, price: { unitPrice: parsed.value } }
  const value = parseDecimalInput(discount)
  if (!value.ok) return { ok: false, message: value.error === 'ambiguous-separator' ? P.ambiguousSeparator : P.discountInvalid }
  if (kind === 'percent' && percentOver100(value.value)) return { ok: false, message: P.discountInvalid }
  return { ok: true, price: kind === 'percent' ? { unitPrice: parsed.value, discountPercent: value.value } : { unitPrice: parsed.value, discountAmount: value.value } }
}

/** An explicit zero price ("0", "0,00"): allowed, but the person is told the line amount is 0. */
function isZeroPrice(unitPrice: string): boolean {
  const parsed = parseDecimalInput(unitPrice)
  return parsed.ok && /^0+(\.0+)?$/.test(parsed.value)
}

/** #944 review P3: the percent bound compared as canonical text, never through a JS number. */
function percentOver100(canonical: string): boolean {
  const [integer, fraction = ''] = canonical.split('.')
  if (integer.length !== 3) return integer.length > 3
  return integer > '100' || (integer === '100' && /[1-9]/.test(fraction))
}

function currencyFailure(outcome: Exclude<Awaited<ReturnType<typeof fetchPurchasingCurrencyCandidates>>, { type: 'ok-single' }>): string {
  if (outcome.type === 'http' && outcome.status === 503) return P.currencyUnavailable
  if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) return P.currencyDenied
  return P.currencyFailed
}

export function PurchaseOrderCreatePage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <PurchaseOrderCreate key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function PurchaseOrderCreate({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const dispatch = useShellDispatch()
  const boundary = useAuthBoundary()
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const actorId = shell.activeContext?.userId ?? null
  const storeKey = pendingPurchaseOrderCreateKey(shell.sessionEpoch, actorId, companyId)
  const recalled = recallPendingPurchaseOrderCreate(storeKey)
  const [attempt, setAttempt] = useState<Attempt>(() => recalled === null
    ? { phase: 'idle' }
    : { phase: 'unknown', snapshot: recalled, reason: F.previousUnknown })
  const [quickUnresolved, setQuickUnresolved] = useState(false)
  const [supplierSearch, setSupplierSearch] = useState('')
  const [productSearch, setProductSearch] = useState('')
  const [effectiveOn, setEffectiveOn] = useState('')
  const [quantity, setQuantity] = useState('')
  const [certificate, setCertificate] = useState<CertificateRequest>('NotSpecified')
  const [supplierId, setSupplierId] = useState('')
  const [productId, setProductId] = useState('')
  const [suppliers, setSuppliers] = useState<ReadState<PurchasingSupplierOffer>>({ type: 'loading' })
  const [products, setProducts] = useState<ReadState<ProductPurchaseCandidates>>({ type: 'idle' })
  const [currencies, setCurrencies] = useState<ReadState<PurchasingCurrencyCandidates>>({ type: 'loading' })
  const [currencyId, setCurrencyId] = useState('')
  const [unitPrice, setUnitPrice] = useState('')
  const [discountKind, setDiscountKind] = useState<DiscountKind>('none')
  const [discount, setDiscount] = useState('')
  const [priceLater, setPriceLater] = useState(false)
  const [queuedLines, setQueuedLines] = useState<readonly { readonly line: CreatePurchaseOrderLineRequest; readonly label: string }[]>([])
  const currencyFence = useRef(createRequestFence())
  // C review P3-1: the price typed while its currency was dropped from the list waits for a check — it stays marked until the price
  // changes or the person says "Fiyat doğru"; until then no priced line is added or saved.
  const [priceCheck, setPriceCheck] = useState<{ readonly price: string } | null>(null)
  const currencyIdRef = useRef(currencyId)
  const unitPriceRef = useRef(unitPrice)
  useEffect(() => { currencyIdRef.current = currencyId; unitPriceRef.current = unitPrice })
  // Personel kullanımı (f): a form problem names its first field; that field is marked and receives the focus.
  const [formError, setFormErrorState] = useState<{ readonly message: string; readonly field: FormField } | null>(null)
  const setFormError = (message: string | null, field: FormField = 'supplier') =>
    setFormErrorState(message === null ? null : { message, field })
  const supplierFence = useRef(createRequestFence())
  const productFence = useRef(createRequestFence())
  const commandGeneration = useRef(0)
  const inFlight = useRef(false)

  const readSuppliers = useCallback(async (cursor?: string, append = false) => {
    if (companyId === null) return
    const token = supplierFence.current.capture()
    if (!append) setSuppliers({ type: 'loading' })
    const security = boundary.capture()
    const outcome = await fetchPurchasingSupplierOptions(companyId, { q: supplierSearch, cursor }, token.signal)
    if (!supplierFence.current.isCurrent(token)) return
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    if (outcome.type !== 'ok-single') {
      setSuppliers({ type: 'failed', ...readFailure(outcome) })
      return
    }
    setSuppliers((current) => append && current.type === 'ready'
      ? { type: 'ready', data: { items: [...current.data.items, ...outcome.data.items.filter((item) => !current.data.items.some((old) => old.supplierPartyId === item.supplierPartyId && old.companyAccountId === item.companyAccountId))], nextCursor: outcome.data.nextCursor } }
      : { type: 'ready', data: outcome.data })
  }, [boundary, companyId, supplierSearch])

  const readProducts = useCallback(async () => {
    if (companyId === null || !isDateOnly(effectiveOn)) {
      setFormError(F.dateBeforeProductSearch, 'effective-on')
      return
    }
    const token = productFence.current.capture()
    setProducts({ type: 'loading' })
    const security = boundary.capture()
    const outcome = await fetchPurchasingProductCandidates(companyId, effectiveOn, productSearch, token.signal)
    if (!productFence.current.isCurrent(token)) return
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    setProducts(outcome.type === 'ok-single'
        ? { type: 'ready', data: outcome.data }
        : outcome.type === 'http' ? { type: 'failed', message: F.productSourceUnavailable, detail: outcome.status } : { type: 'failed', message: F.productSourceFailed, detail: outcome.type })
  }, [boundary, companyId, effectiveOn, productSearch])

  // A2a-1: the purchasing currencies; a failure never blocks the form — the order is then opened without prices.
  const readCurrencies = useCallback(async () => {
    if (companyId === null) return
    const token = currencyFence.current.capture()
    setCurrencies({ type: 'loading' })
    const outcome = await fetchPurchasingCurrencyCandidates(companyId, token.signal)
    if (!currencyFence.current.isCurrent(token)) return
    // A failed read keeps the typed price, discount and currency on screen: nothing is dropped, and nothing priced is sent until
    // the list is read again (see draftLine/submit). Only a list that no longer offers the chosen currency removes that choice,
    // so a typed price is never carried into another currency without the person choosing it.
    if (outcome.type === 'ok-single') {
      const offered = outcome.data.items
      // C review P3-2: the state is read and changed here, never inside another state's updater.
      const chosen = currencyIdRef.current
      if (chosen !== '' && !offered.some((item) => item.currencyId === chosen)) {
        setCurrencyId('')
        setPriceCheck({ price: unitPriceRef.current })
      }
    }
    setCurrencies(outcome.type === 'ok-single' ? { type: 'ready', data: outcome.data } : { type: 'failed', message: currencyFailure(outcome) })
  }, [companyId])

  useEffect(() => {
    void readSuppliers()
    void readCurrencies()
    return () => { supplierFence.current.invalidate(); productFence.current.invalidate(); currencyFence.current.invalidate(); commandGeneration.current += 1 }
  }, [namespace, shell.routeEntryGeneration])

  // What a company switch would throw away, so the shell asks first (as the sales order form does).
  // C review P3-3: a chosen currency or discount kind is unsaved work as well.
  const unsaved = attempt.phase !== 'completed' && (queuedLines.length > 0 || supplierId !== '' || productId !== '' || priceLater
    || currencyId !== '' || discountKind !== 'none'
    || [effectiveOn, quantity, unitPrice, discount].some((typed) => typed.trim() !== ''))
  useEffect(() => {
    dispatch({ type: unsaved ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: DIRTY_SCOPE })
  }, [dispatch, unsaved])
  useEffect(() => () => dispatch({ type: 'DIRTY_CLEAR', scope: DIRTY_SCOPE }), [dispatch])
  useEffect(() => {
    if (formError === null) return
    const target = FOCUS_FALLBACK[formError.field].map((id) => document.getElementById(id))
      .find((element): element is HTMLElement => element !== null && !(element as HTMLInputElement).disabled)
    target?.focus()
  }, [formError])

  const send = useCallback(async (snapshot: PendingPurchaseOrderCreate, unresolvedSince?: string) => {
    if (companyId === null || actorId === null || snapshot.companyId !== companyId || snapshot.actorId !== actorId || inFlight.current) return
    inFlight.current = true
    const generation = ++commandGeneration.current
    reservePendingPurchaseOrderCreate(storeKey, snapshot)
    setAttempt({ phase: 'submitting', snapshot })
    const security = boundary.capture()
    const outcome = await createPurchaseOrder(snapshot.payload, { companyId: snapshot.companyId, idempotencyKey: snapshot.idempotencyKey })
    if (generation !== commandGeneration.current) return
    inFlight.current = false
    if (outcome.type === 'failed' && (outcome.status === 401 || outcome.status === 403)) boundary.report(outcome.status, security)
    if (outcome.type === 'unknown') {
      setAttempt({ phase: 'unknown', snapshot, reason: unresolvedSince ?? F.unknownRetry })
      return
    }
    if (outcome.type === 'failed' && unresolvedSince !== undefined) {
      setAttempt({ phase: 'failed', snapshot, unresolvedSince, ...commandFailure(outcome) })
      return
    }
    releasePendingPurchaseOrderCreate(storeKey, snapshot.idempotencyKey)
    setAttempt(outcome.type === 'applied'
      ? { phase: 'completed', result: outcome, pricePending: snapshot.payload.lines.filter((line) => line.price === undefined).length }
      : { phase: 'failed', ...commandFailure(outcome) })
  }, [actorId, boundary, companyId, storeKey])

  const priceCheckOpen = priceCheck !== null && priceCheck.price === unitPrice && unitPrice.trim() !== ''
  /** Why a typed price cannot go out now: the list is being read, could not be read, or no currency is chosen. */
  function currencyProblem(): string {
    if (currencies.type === 'loading') return P.priceWaitsForCurrency
    if (currencies.type !== 'ready' || currencies.data.items.length === 0) return P.priceCurrencyUnverified
    return queuedLines.some((item) => item.line.price !== undefined) ? P.queuedCurrencyDropped : P.currencyRequired
  }

  function draftLine() {
    const product = products.type === 'ready' ? products.data.items.find((item) => item.productId === productId) : undefined
    const parsedQuantity = parseQuantityInput(quantity)
    if (product !== undefined && isDateOnly(effectiveOn) && !parsedQuantity.ok && parsedQuantity.error === 'ambiguous-separator') {
      setFormError(T.quantityAmbiguous, 'quantity')
      return
    }
    if (product === undefined || !isDateOnly(effectiveOn) || !parsedQuantity.ok) {
      setFormError(T.fieldsRequired, !isDateOnly(effectiveOn) ? 'effective-on' : product === undefined ? 'product' : 'quantity')
      return
    }
    // Read from the inputs whatever the list's state is: a price on screen is sent as typed or the line is refused, never left out.
    const priced = priceOf(unitPrice, discountKind, discount, priceLater)
    if (!priced.ok) {
      // Without a currency there is no price box to fill: the only way on is the explicit choice, and the message says so.
      const noPriceBox = priced.message === P.priceOrLaterRequired && !(currencies.type === 'ready' && currencies.data.items.length > 0)
      setFormError(noPriceBox ? P.laterRequiredNoCurrency : priced.message,
        priced.message === P.discountInvalid || priced.message === P.discountWithoutPrice ? 'discount-value' : 'unit-price')
      return
    }
    const currency = currencies.type === 'ready' ? currencies.data.items.find((item) => item.currencyId === currencyId) : undefined
    if (priced.price !== null && currency === undefined) {
      setFormError(currencyProblem(), 'currency')
      return
    }
    if (priced.price !== null && priceCheckOpen) {
      setFormError(P.priceCheckPending, 'unit-price')
      return
    }
    const line: CreatePurchaseOrderLineRequest = {
      lineId: newId(), productId: product.productId, expectedProductVersion: product.productVersion,
      unitId: product.unitId, quantity: parsedQuantity.value, sourceRequestLineId: null,
      ...(priced.price === null ? {} : { price: priced.price }),
      ...(certificate === 'NotSpecified' ? {} : { certificateRequest: certificate }),
    }
    return { line, label: F.productOption(product.code, product.name, product.unitCode) }
  }

  function queueLine() {
    const candidate = draftLine()
    if (candidate === undefined) return
    setQueuedLines(current => [...current, candidate])
    setProductId('')
    setQuantity('')
    setCertificate('NotSpecified')
    setUnitPrice('')
    setDiscountKind('none')
    setDiscount('')
    // Each line makes its own choice: the next line starts without "Fiyatı sonra gireceğim".
    setPriceLater(false)
    setFormError(null)
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    if (quickUnresolved) return
    if (attempt.phase === 'submitting' || attempt.phase === 'unknown' || (attempt.phase === 'failed' && attempt.unresolvedSince !== undefined) || companyId === null || actorId === null) return
    const supplier = suppliers.type === 'ready' ? suppliers.data.items.find((item) => `${item.supplierPartyId}|${item.companyAccountId}` === supplierId) : undefined
    if (supplier === undefined || !isDateOnly(effectiveOn)) return setFormError(T.fieldsRequired, supplier === undefined ? 'supplier' : 'effective-on')
    const hasDraft = productId !== '' || quantity.trim() !== '' || unitPrice.trim() !== '' || discount.trim() !== '' || certificate !== 'NotSpecified'
    const candidate = hasDraft || queuedLines.length === 0 ? draftLine() : undefined
    if ((hasDraft || queuedLines.length === 0) && candidate === undefined) return
    const lines = [...queuedLines.map(item => item.line), ...(candidate === undefined ? [] : [candidate.line])]
    const currency = currencies.type === 'ready' ? currencies.data.items.find(item => item.currencyId === currencyId) : undefined
    if (lines.some(line => line.price !== undefined) && currency === undefined) return setFormError(currencyProblem(), 'currency')
    setFormError(null)
    const payload: CreatePurchaseOrderRequest = {
      supplierPartyId: supplier.supplierPartyId,
      companyAccountId: supplier.companyAccountId,
      sourceRequestId: null,
      effectiveOn,
      lines,
      ...(currency === undefined ? {} : { currencyId: currency.currencyId }),
    }
    void send({ actorId, companyId, payload, idempotencyKey: newId() })
  }

  if (companyId === null || actorId === null) return <main className={styles.page}><p role="alert">{T.noContext}</p></main>
  if (attempt.phase === 'completed') {
    const order = attempt.result.response.detail.order
    return <main className={styles.page}><section className={styles.successCard} role="status"><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.saved}</h1><p className={styles.mono}>{F.version(order.id, order.version)}</p>{attempt.result.replayed ? <p>{F.replayed}</p> : null}{attempt.pricePending > 0 ? <p data-testid="purchase-order-price-pending-count">{P.pendingAfterSave(attempt.pricePending)}</p> : null}<div className={styles.actions}>{hasCapability(shell, PURCHASING_CAPABILITY.orderDetail) ? <Link className={styles.primaryLink} to={purchaseOrderDetailPath(order.id)}>{F.openSame}</Link> : null}{hasCapability(shell, PURCHASING_CAPABILITY.orderList) ? <Link to={PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderList]}>{F.backToList}</Link> : null}</div></section></main>
  }
  // The field a form problem names: marked invalid and tied to the message, besides the colour of the message.
  const invalid = (field: FormField) => formError?.field === field ? { 'aria-invalid': true as const, 'aria-describedby': FORM_ERROR_ID } : {}
  const frozen = attempt.phase === 'submitting' || attempt.phase === 'unknown' || (attempt.phase === 'failed' && attempt.unresolvedSince !== undefined)
  // #944 review P3: without a purchasing currency to choose, no price can be started (unpriced order). A price typed before the
  // list went away stays editable, so the person can check it or empty it.
  const priceTyped = unitPrice.trim() !== '' || discountKind !== 'none' || discount.trim() !== ''
  const priceInputsOff = !(currencies.type === 'ready' && currencies.data.items.length > 0) && !priceTyped
  const priceUnverified = priceTyped && (currencies.type === 'failed' || (currencies.type === 'ready' && currencies.data.items.length === 0))
  // The units shown next to the quantity and price come from the chosen product and currency; nothing is assumed (no fixed kg/TL).
  const selectedProduct = products.type === 'ready' ? products.data.items.find((item) => item.productId === productId) : undefined
  const selectedCurrency = currencies.type === 'ready' ? currencies.data.items.find((item) => item.currencyId === currencyId) : undefined
  // The path to a new supplier card is shown once a search came back empty, not to everyone on opening the form.
  const suppliersEmpty = suppliers.type === 'ready' && suppliers.data.items.length === 0
  return <main className={styles.page}><header className={styles.header}><div><p className={styles.eyebrow}>{T.eyebrow}</p><h1>{T.heading}</h1><StatusIndicator tone={PURCHASE_ORDER_STATUS_TONE.Draft}>{PURCHASE_ORDER_STATUS_LABEL.Draft}</StatusIndicator></div><Link to={PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderList]}>{T.back}</Link></header>
    {attempt.phase === 'unknown' ? <section className={styles.warningCard} role="alert"><p>{attempt.reason}</p><div className={styles.actions}><Button type="button" onClick={() => void send(attempt.snapshot, attempt.reason)}>{F.retrySameKey}</Button><Link className={styles.secondary} to={PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderList]}>{F.closeForm}</Link></div></section> : null}
    {attempt.phase === 'failed' && attempt.unresolvedSince !== undefined && attempt.snapshot !== undefined ? <section className={styles.warningCard} role="alert"><p>{attempt.message} {F.stillUnknown}</p><SupportDetail detail={attempt.detail} /><div className={styles.actions}><Button type="button" onClick={() => void send(attempt.snapshot!, attempt.unresolvedSince)}>{F.retrySameKey}</Button><Link className={styles.secondary} to={PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderList]}>{F.closeForm}</Link></div></section> : attempt.phase === 'failed' ? <><p role="alert" className={styles.error}>{attempt.message}</p><SupportDetail detail={attempt.detail} /></> : null}
    {formError === null ? null : <p role="alert" id={FORM_ERROR_ID} className={styles.error}>{formError.message}</p>}
    <form className={styles.createForm} onSubmit={submit} noValidate>
      <fieldset disabled={frozen}><legend>{T.supplierLegend}</legend><div className={styles.searchRow}><label htmlFor="supplier-search">{T.supplierSearch}</label><input id="supplier-search" value={supplierSearch} onChange={(event) => setSupplierSearch(event.target.value)} onKeyDown={searchOnEnter(() => void readSuppliers())} /><Button type="button" onClick={() => void readSuppliers()}>{F.search}</Button></div>{suppliers.type === 'loading' ? <p role="status">{T.suppliersLoading}</p> : suppliers.type === 'failed' ? <><p role="alert">{suppliers.message}</p><SupportDetail detail={suppliers.detail} /></> : <><label htmlFor="supplier">{T.supplierAccount}</label><select id="supplier" {...invalid('supplier')} value={supplierId} onChange={(event) => setSupplierId(event.target.value)}><option value="">{F.choose}</option>{suppliers.type === 'ready' ? suppliers.data.items.map((item) => <option key={`${item.supplierPartyId}|${item.companyAccountId}`} value={`${item.supplierPartyId}|${item.companyAccountId}`}>{item.label}</option>) : null}</select>{suppliersEmpty ? <p role="status" data-testid="purchase-order-supplier-empty">{T.supplierSearchEmpty}</p> : null}{suppliers.type === 'ready' && suppliers.data.nextCursor !== null ? <Button type="button" onClick={() => void readSuppliers(suppliers.data.nextCursor ?? undefined, true)}>{T.moreSuppliers}</Button> : null}</>}
      <CariQuickCreate onUnresolvedChange={setQuickUnresolved} initialRoles={PARTY_ROLE_FLAG.Supplier} disabled={frozen}
        openLabel={T.newSupplier} deniedPathVisible={suppliersEmpty} onCreated={async (record, signal) => {
        if (companyId === null || record.account.companyId !== companyId) return false
        const security = boundary.capture()
        const found = await findQuickCreatedOffer(signal, async cursor => {
          const result = await fetchPurchasingSupplierOptions(companyId, { q: record.code, cursor }, signal)
          if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, security)
          return result.type === 'ok-single' ? result.data : null
        }, item => item.supplierPartyId === record.id && item.companyAccountId === record.account.id)
        if (found === null || signal.aborted) return false
        supplierFence.current.invalidate()
        setSuppliers(current => ({ type: 'ready', data: { items: [...(current.type === 'ready' ? current.data.items.filter(item => item.companyAccountId !== found.companyAccountId) : []), found], nextCursor: current.type === 'ready' ? current.data.nextCursor : null } }))
        setSupplierId(`${found.supplierPartyId}|${found.companyAccountId}`)
        return true
      }} />
      </fieldset>
      <fieldset disabled={frozen}><legend>{T.lineLegend}</legend><div className={styles.formGrid}><label htmlFor="effective-on">{T.orderDate}</label><input id="effective-on" {...invalid('effective-on')} type="date" disabled={queuedLines.length > 0} value={effectiveOn} onChange={(event) => { productFence.current.invalidate(); setEffectiveOn(event.target.value); setProductId(''); setProducts({ type: 'idle' }) }} /><label htmlFor="product-search">{F.productSearch}</label><div className={styles.searchRow}><input id="product-search" value={productSearch} onChange={(event) => setProductSearch(event.target.value)} onKeyDown={searchOnEnter(() => void readProducts())} /><Button type="button" onClick={() => void readProducts()}>{F.search}</Button></div><label htmlFor="product">{T.product}</label>{products.type === 'loading' ? <p role="status">{F.productsLoading}</p> : products.type === 'failed' ? <><p role="alert">{products.message}</p><SupportDetail detail={products.detail} /></> : <select id="product" {...invalid('product')} value={productId} onChange={(event) => setProductId(event.target.value)}><option value="">{F.choose}</option>{products.type === 'ready' ? products.data.items.map((item) => <option key={item.productId} value={item.productId}>{F.productOption(item.code, item.name, item.unitCode)}</option>) : null}</select>} {products.type === 'ready' && products.data.searchWindowFull ? <p className={styles.note}>{T.searchWindowFull}</p> : null}<label htmlFor="quantity">{selectedProduct === undefined ? F.quantity : F.quantityWithUnit(selectedProduct.unitCode)}</label><input id="quantity" {...invalid('quantity')} inputMode="decimal" value={quantity} onChange={(event) => setQuantity(event.target.value)} placeholder={T.quantityPlaceholder} /><label htmlFor="certificate-request">{CERTIFICATE_REQUEST_LABEL}</label><CertificateRequestSelect control={{ id: 'certificate-request' }} value={certificate} onChange={setCertificate} /></div></fieldset>
      <fieldset disabled={frozen} data-testid="purchase-order-price"><legend>{P.legend}</legend><p className={styles.note}>{P.note}</p>{priceUnverified ? <p role="status" data-testid="purchase-order-price-unverified">{P.priceCurrencyUnverified}</p> : null}{priceCheckOpen ? <div role="status" data-testid="purchase-order-currency-dropped"><p>{P.currencyDropped}</p><Button type="button" onClick={() => setPriceCheck(null)}>{P.priceConfirm}</Button></div> : null}<div className={styles.formGrid}>
        <label htmlFor="currency">{P.currency}</label><div>{currencies.type === 'loading' ? <p role="status">{P.currencyLoading}</p> : currencies.type === 'failed' ? <p role="alert">{currencies.message}</p> : currencies.type === 'ready' && currencies.data.items.length === 0 ? <p role="status">{P.currencyNone}</p> : <select id="currency" {...invalid('currency')} disabled={queuedLines.length > 0} value={currencyId} onChange={(event) => setCurrencyId(event.target.value)}><option value="">{F.choose}</option>{currencies.type === 'ready' ? currencies.data.items.map((item) => <option key={item.currencyId} value={item.currencyId}>{item.displayLabel}</option>) : null}</select>}{currencies.type === 'loading' ? null : <Button id="currency-refresh" type="button" onClick={() => void readCurrencies()}>{P.currencyRefresh}</Button>}</div>
        <label htmlFor="unit-price">{selectedProduct !== undefined && selectedCurrency !== undefined ? P.unitPriceWithUnit(selectedCurrency.code, selectedProduct.unitCode) : P.unitPrice}</label><input id="unit-price" inputMode="decimal" disabled={priceInputsOff} value={unitPrice} onChange={(event) => setUnitPrice(event.target.value)} placeholder={P.unitPricePlaceholder} aria-invalid={formError?.field === 'unit-price' || undefined} aria-describedby={formError?.field === 'unit-price' ? `price-unit ${FORM_ERROR_ID}` : 'price-unit'} />
        <span />{(() => { const product = products.type === 'ready' ? products.data.items.find((item) => item.productId === productId) : undefined; return <p id="price-unit" className={styles.mono}>{product === undefined ? P.priceUnitPending : P.priceUnit(product.unitCode)}</p> })()}
        <label htmlFor="discount-kind">{P.discountKind}</label><select id="discount-kind" disabled={priceInputsOff} value={discountKind} onChange={(event) => setDiscountKind(event.target.value as DiscountKind)}><option value="none">{P.discountNone}</option><option value="percent">{P.discountPercent}</option><option value="amount">{P.discountAmount}</option></select>
        {unitPrice.trim() !== '' && isZeroPrice(unitPrice) ? <><span /><p role="status" className={styles.note} data-testid="purchase-order-zero-price">{P.zeroPrice}</p></> : null}
        <span /><label className={styles.checkRow}><input id="price-later" type="checkbox" checked={priceLater} onChange={(event) => setPriceLater(event.target.checked)} data-testid="purchase-order-price-later" />{P.priceLater}</label>
        {discountKind === 'none' ? null : <><label htmlFor="discount-value">{P.discountValue}</label><input id="discount-value" {...invalid('discount-value')} inputMode="decimal" disabled={priceInputsOff} value={discount} onChange={(event) => setDiscount(event.target.value)} placeholder={P.discountPlaceholder} /></>}
      </div></fieldset>
      <div className={styles.actions}><Button type="button" disabled={frozen} onClick={queueLine}>{T.addLine}</Button></div>
      {queuedLines.length > 0 ? <section aria-label={T.linesHeading}>
        <p className={styles.note}>{T.linesContextLocked}</p>
        <div className={styles.tableWrap}><table className={styles.table}><caption>{T.linesHeading}</caption><thead><tr><th scope="col">{T.product}</th><th scope="col">{F.quantity}</th><th scope="col">{CERTIFICATE_REQUEST_LABEL}</th><th scope="col">{P.unitPrice}</th><th scope="col">{P.discountKind}</th><th scope="col">{T.lineActions}</th></tr></thead>
          <tbody>{queuedLines.map((item, index) => <tr key={item.line.lineId}>
            <td>{item.label}</td><td>{item.line.quantity}</td><td>{CERTIFICATE_REQUEST_TEXT[item.line.certificateRequest ?? 'NotSpecified']}</td><td>{item.line.price?.unitPrice ?? T.pricePending}</td>
            <td>{item.line.price?.discountPercent !== undefined ? `${P.discountPercent}: ${item.line.price.discountPercent}`
              : item.line.price?.discountAmount !== undefined ? `${P.discountAmount}: ${item.line.price.discountAmount}` : P.discountNone}</td>
            <td><Button type="button" disabled={frozen} aria-label={T.removeLineLabel(index + 1)}
              onClick={() => setQueuedLines(current => current.filter(row => row.line.lineId !== item.line.lineId))}>{T.removeLine}</Button></td>
          </tr>)}</tbody></table></div>
      </section> : null}
      <div className={styles.actions}><Button type="submit" variant="primary" disabled={frozen || quickUnresolved}>{attempt.phase === 'submitting' ? F.saving : T.submit}</Button></div>
    </form>
  </main>
}
