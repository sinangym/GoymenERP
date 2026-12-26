/**
 * S-03 — new sales order draft, pinned to `POST /api/v1/sales/drafts` (#257).
 *
 * The screen is thin on purpose; the rules live in tested modules:
 *  - ./orderDraftForm.ts — what may be sent (chosen references, client line/slice ids,
 *    null for unknown, the exact slice plan);
 *  - ./orderAttempt.ts — one key per snapshot, unknown keeps it, a changed payload
 *    does not open a second attempt while the first is unresolved;
 *  - ./api.ts — 201/false vs 200/true, and "this answer describes THIS attempt";
 *  - ./pendingDrafts.ts — the attempt survives the screen being closed under it.
 *
 * What the screen adds is ordering: the attempt is stored BEFORE the send awaits;
 * a late answer is stored for the binding that sent it but reaches THIS screen only
 * if the screen is still mounted under that same binding — so company A's answer
 * never paints, navigates or announces in company B.
 *
 * GOY-DS-001 layout (SALES-DS-CREATE-01): the shared Button, Field and StatusIndicator; short named sections with the
 * required choices first; the optional details (header date and note, a line's date, note and delivery slices) behind
 * a visible toggle that says what is already filled and opens by itself when a field inside holds an error; and, before
 * saving, the company, the party and every product in full. None of this changes what is sent.
 *
 * Fails closed without a selection source (see ./referenceSource.ts): no guessed
 * account, product, version, unit or currency is ever offered. SALES-A2a: the header
 * references are real on main — the accounts list, the currencies list for the business
 * date, and the chosen account's delivery addresses / contact persons (the Cari owner's
 * contact information) — while the lines and the submit stay withheld until the product
 * list (E1); the withheld notice says so honestly.
 *
 * UI-14 (on TEK-03): each line takes a unit price, its price unit and a discount percent ONLY when the shell publishes the
 * price-write control (`sales.orders.price.write`) to this actor; otherwise the fields are not rendered and nothing of a
 * price is sent. The server measures the permission again on the send (403 `price_write_forbidden`), checks the scale
 * against the currency's money profile and computes every amount; this screen shows no total or net (API-03 / UI-15).
 */

import { useCallback, useContext, useEffect, useId, useMemo, useRef, useState } from 'react'
import { Link, useLocation } from 'react-router'
import { CariQuickCreate } from '../cari/CariQuickCreate'
import { findQuickCreatedOffer } from '../cari/quickCreateSelection'
import { PARTY_ROLE_FLAG } from '../cari/contract'
import { createDraft, fetchAccountOptions, type AccountOption, type ProductOffer, type ProductOption } from './api'
import { LEGACY_LINE_NO_MAX, LEGACY_ORDER_NO_MAX, SALES_DRAFT_PATH, SALES_PROBLEM_CODE } from './contract'
import {
  abandon,
  applyOutcome,
  beginSend,
  decideSubmit,
  generateOrderAttemptKey,
  isOutcomeStillUnknown,
  liveSnapshot,
  orderAttemptBinding,
  type OrderAttemptSnapshot,
} from './orderAttempt'
import { attemptNotice } from './orderAttemptNotice'
import {
  ORDER_FIELD,
  addLine,
  addSlice,
  browserIds,
  emptyOrderDraftForm,
  istanbulToday,
  formFieldForServerPath,
  isOrderDraftPristine,
  lineFieldId,
  linePlanHint,
  removeLine,
  removeSlice,
  setAccount,
  setLineProduct,
  sliceFieldId,
  updateLine,
  updateSlice,
  validateOrderDraft,
  type DeliveryReferenceOptions,
  type LineValues,
  type OrderDraftErrors,
  type OrderDraftFormValues,
  type OrderDraftOptions,
} from './orderDraftForm'
import { rememberDraftAttempt, recallDraftAttempt, type DraftAttempt } from './pendingDrafts'
import {
  ACCOUNT_SEARCH_MAX_LENGTH,
  SalesContactInformationSourceContext,
  SalesReferenceSourceContext,
  currencyOptionsOf,
  type CurrencyReadState,
  type MissingReference,
  type ProductReadState,
  type ReferenceReadState,
} from './referenceSource'
import { SALES_CAPABILITY, SALES_PRICE_WRITE_CAPABILITY, SALES_ROUTE, salesDetailPath } from './capabilities'
import { contactLabel, formatBusinessDate } from './format'
import { pieceUnitNote } from './pieceUnitText'
import { ORDER_CREATE_LAYOUT_TEXT as PAGE, ORDER_DRAFT_TEXT as T, createFieldErrorText } from './salesText'
import { useAccountCurrencyDefault } from './accountDefaultCurrency'
import type { DraftCreateRequest, DraftMutation } from './contract'
import { useShellDispatch, useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useCompanyDirectory } from '../shell/useShellOrchestrator'
import { Button } from '../ui/Button'
import { HelpTip } from '../ui/HelpTip'
import { Field } from '../ui/Field'
import { CertificateRequestSelect } from '../ui/CertificateRequest'
import { CERTIFICATE_REQUEST_LABEL } from '../ui/certificateRequest'
import { SearchPicker } from '../ui/SearchPicker'
import { StatusIndicator } from '../ui/StatusIndicator'
import { SupportDetail } from '../ui/SupportDetail'
import { SalesDueTermsEditor } from './SalesDueTermsEditor'
import { BuyerTaxFields } from './SalesTaxFields'
import { EMPTY_BUYER_TAX_INPUT, readOptions, situationOf } from './orderTax'
import { useTaxOptions } from './useTaxOptions'
import { AI_DOCUMENT_DRAFT_STATE_KEY, decodeDocumentDraftHandoff } from '../ai/documentDraftContract'
import { DOCUMENT_DRAFT_OWNER_TEXT as DOCUMENT } from '../ai/documentDraftOwnerText'
import { prepareSalesDocumentLines, verifiedDocumentDate } from './documentDraftHandoff'
import styles from './SalesDraftCreatePage.module.css'


/** The shell's dirty scope: a company switch ASKS while this form holds work. */
export const SALES_CREATE_DIRTY_SCOPE = 'sales.order.create'

export function SalesDraftCreatePage() {
  const shell = useShellState()
  const binding = orderAttemptBinding(shell, SALES_CREATE_DIRTY_SCOPE)
  const companyId = shell.activeContext?.companyId ?? null

  if (binding === null || companyId === null) {
    // A group view is not a write target (#254 §2); nothing can be bound here.
    return (
      <section className={styles.page}>
        <h1 className={styles.title}>{T.heading}</h1>
        <p role="status">{T.singleCompanyOnly}</p>
      </section>
    )
  }
  return (
    <CreateForm
      // A new actor, session or company is a new form; a capability re-check is not.
      key={binding}
      binding={binding}
      companyId={companyId}
    />
  )
}

/**
 * A form remembered by an earlier build may predate the SALES-A2a members or the UI-14 price members: nothing chosen,
 * nothing typed, never undefined.
 */
function withDeliveryMembers(values: OrderDraftFormValues): OrderDraftFormValues {
  const remembered: Partial<Pick<OrderDraftFormValues, 'deliveryAddressId' | 'contactId' | 'instalments'>> = values
  return {
    ...values,
    deliveryAddressId: remembered.deliveryAddressId ?? '',
    contactId: remembered.contactId ?? '',
    // SAT-D123: an attempt remembered before the create carried due terms had none.
    instalments: remembered.instalments ?? null,
    lines: values.lines.map((line) => {
      const price: Partial<Pick<LineValues, 'unitPriceText' | 'priceUnitId' | 'discountPercentText'>> = line
      return {
        ...line,
        unitPriceText: price.unitPriceText ?? '',
        priceUnitId: price.priceUnitId ?? '',
        discountPercentText: price.discountPercentText ?? '',
      }
    }),
  }
}

function CreateForm({ binding, companyId }: { readonly binding: string; readonly companyId: string }) {
  const shell = useShellState()
  const dispatch = useShellDispatch()
  const boundary = useAuthBoundary()
  const directory = useCompanyDirectory()
  const company = directory.find((entry) => entry.id === companyId)
  // UI-14: the shell's price-write control, re-read on every render (a capability refresh hides the fields at once).
  const priceWrite = hasCapability(shell, SALES_PRICE_WRITE_CAPABILITY)
  const location = useLocation()
  const draftContext = hasCapability(shell, SALES_CAPABILITY.draftsCreate) && shell.sessionBinding && shell.activeContext?.userId
    ? { companyId, actorId: shell.activeContext.userId, sessionEpoch: shell.sessionEpoch, sessionBinding: shell.sessionBinding } : null
  const documentDraft = decodeDocumentDraftHandoff(location.state?.[AI_DOCUMENT_DRAFT_STATE_KEY], draftContext, 'sales.drafts.create')

  const [recalled] = useState(() => recallDraftAttempt(binding))
  // The order date starts as today (Europe/Istanbul); a form left at that start value is still untouched.
  const [startDate] = useState(() => istanbulToday())
  const [values, setValues] = useState<OrderDraftFormValues>(() =>
    recalled === null ? emptyOrderDraftForm(browserIds(), startDate) : withDeliveryMembers(recalled.values),
  )
  // Blank or still the starting day: a document's verified date may take its place, a person's own choice is kept.
  const dateUntouched = values.businessDate === '' || values.businessDate === startDate
  const [attempt, setAttempt] = useState<DraftAttempt>(recalled?.attempt ?? { phase: 'idle' })
  const [errors, setErrors] = useState<OrderDraftErrors>({})
  const [serverMessages, setServerMessages] = useState<readonly string[]>([])
  const [blockedChange, setBlockedChange] = useState(false)
  const [summaryRequest, setSummaryRequest] = useState(0)
  const summaryRef = useRef<HTMLDivElement>(null)

  // The selection sources (S03 / SALES-A2a): the accounts + products composition for the company, the
  // currencies for the business date, and the chosen account's contact information. Each is a real read
  // with its own state; nothing is offered before its owner answered.
  const useOptions = useContext(SalesReferenceSourceContext)
  // #361: the customer select is one server page; the person searches with the server's own `q` (submitted, never
  // typed-through) or continues with the server's cursor. The chosen account is kept across searches in the STATE and
  // on the SCREEN: when the current page does not carry it, the option is merged back in with the label captured at
  // the choice (no extra read), so the select keeps showing it and the submit is validated against the list shown.
  const [accountSearch, setAccountSearch] = useState('')
  const [quickUnresolved, setQuickUnresolved] = useState(false)
  const [chosenAccount, setChosenAccount] = useState<AccountOption | null>(null)
  const [productSearchInput, setProductSearchInput] = useState('')
  const [productSearch, setProductSearch] = useState('')
  const [chosenProducts, setChosenProducts] = useState<readonly { readonly effectiveOn: string; readonly option: ProductOption }[]>([])
  // SAT-D175/D176 (EK25): a subcontract service ("fason") order offers only the service products (the server narrows the list).
  const subcontract = values.subcontractService === true
  const source = useOptions(companyId, values.businessDate, accountSearch, productSearch, subcontract ? 'Service' : undefined)
  // MOD-03 → Sales (SAT-D140/D158): the Settings buyer situation list in force on the order's business date.
  const taxOptionsRead = useTaxOptions(shell, companyId, values.businessDate === '' ? null : values.businessDate)
  const buyerTaxValue = values.buyerTax ?? EMPTY_BUYER_TAX_INPUT
  const useContactInformation = useContext(SalesContactInformationSourceContext)
  const delivery = useContactInformation(companyId, values.partyId, values.companyAccountId)
  /** The full options (lines included) — only when every owner has answered for this company/date/search. */
  const sourceOptions: OrderDraftOptions | null = source.status === 'ready' ? source.options : null
  const productOffer: ProductOffer | null =
    source.status === 'ready'
      ? (source.productOffer ?? { items: source.options.products, searchWindowFull: false })
      : source.header?.products?.status === 'ready'
        ? source.header.products.data
        : null
  const productState: ProductReadState | null =
    source.status === 'ready'
      ? { status: 'ready', data: productOffer as ProductOffer }
      : (source.header?.products ?? null)
  const options = useMemo<OrderDraftOptions | null>(() => {
    if (sourceOptions === null) return null
    const retained = chosenProducts.filter(
      (selected) =>
        selected.effectiveOn === values.businessDate &&
        values.lines.some((line) => line.productId === selected.option.productId),
    )
    // Prefer the explicit selection snapshot even when a fresh result window contains the same id at
    // another version. The effect below then invalidates it; no intervening submit can silently send v8.
    const products = sourceOptions.products.map(
      (product) => retained.find((selected) => selected.option.productId === product.productId)?.option ?? product,
    )
    for (const selected of retained) {
      if (!products.some((product) => product.productId === selected.option.productId)) products.push(selected.option)
    }
    return { ...sourceOptions, products }
  }, [chosenProducts, sourceOptions, values.businessDate, values.lines])
  const pageAccounts = source.status === 'ready' ? source.options.accounts : (source.header?.accounts ?? null)
  const accounts = useMemo<readonly AccountOption[] | null>(() => {
    if (pageAccounts === null) return null
    const chosen =
      chosenAccount !== null && chosenAccount.partyId === values.partyId && chosenAccount.companyAccountId === values.companyAccountId
        ? chosenAccount
        : null
    if (chosen === null || pageAccounts.some((a) => a.partyId === chosen.partyId && a.companyAccountId === chosen.companyAccountId)) return pageAccounts
    return [...pageAccounts, chosen]
  }, [pageAccounts, chosenAccount, values.partyId, values.companyAccountId])
  const accountsOffer = source.status === 'ready' ? (source.accountsOffer ?? null) : (source.header?.accountsOffer ?? null)
  const currencyState: CurrencyReadState | null = source.status === 'ready' ? null : (source.header?.currencies ?? null)
  const missing: readonly MissingReference[] | null = source.status === 'unavailable' ? (source.missing ?? null) : null
  const currencyOptions = useMemo<OrderDraftOptions['currencies']>(
    () =>
      source.status === 'ready'
        ? source.options.currencies
        : currencyState?.status === 'ready'
          ? currencyOptionsOf(currencyState.data)
          : [],
    [source, currencyState],
  )
  const currenciesListed = source.status === 'ready' || currencyState?.status === 'ready'
  // #1189 7657376509 item 7: the chosen customer's currency (else the company's) preselected until the person picks one.
  const currencyDefault = useAccountCurrencyDefault({
    companyId,
    partyId: values.partyId,
    companyAccountId: values.companyAccountId,
    currencyId: values.currencyId,
    offered: currencyOptions,
    apply: (currencyId) => setValues((v) => ({ ...v, currencyId })),
  })
  const deliveryOptions: DeliveryReferenceOptions | null =
    delivery.status === 'ready' ? { addresses: delivery.data.addresses, contacts: delivery.data.contacts } : null

  // Product candidates are effective-date facts. A date change clears the old product/unit selections rather than
  // carrying a candidate into a date for which the owner never offered it.
  const productDateRef = useRef(values.businessDate)
  useEffect(() => {
    if (productDateRef.current === values.businessDate) return
    productDateRef.current = values.businessDate
    setProductSearchInput('')
    setProductSearch('')
    setChosenProducts([])
    setValues((current) => ({
      ...current,
      lines: current.lines.map((line) => ({ ...line, productId: '', orderUnitId: '', priceUnitId: '' })),
    }))
  }, [values.businessDate])

  // A later candidate answer may carry the same product identity at another owner version. Never
  // rewrite the selected snapshot silently: clear product + unit and require an explicit reselect.
  useEffect(() => {
    if (sourceOptions === null) return
    const stale = chosenProducts.filter((selected) => {
      if (selected.effectiveOn !== values.businessDate) return false
      const fresh = sourceOptions.products.find((product) => product.productId === selected.option.productId)
      return fresh !== undefined && fresh.productVersion !== selected.option.productVersion
    })
    if (stale.length === 0) return
    const staleIds = new Set(stale.map((selected) => selected.option.productId))
    const staleLines = values.lines.filter((line) => staleIds.has(line.productId))
    setChosenProducts((current) => current.filter((selected) => !staleIds.has(selected.option.productId)))
    setValues((current) => ({
      ...current,
      lines: current.lines.map((line) =>
        staleIds.has(line.productId) ? { ...line, productId: '', orderUnitId: '', priceUnitId: '' } : line,
      ),
    }))
    setErrors((current) => ({
      ...current,
      ...Object.fromEntries(
        staleLines.map((line) => [lineFieldId(line.lineId, 'productId'), T.validation.productNotOffered]),
      ),
    }))
  }, [chosenProducts, sourceOptions, values.businessDate, values.lines])

  // A chosen currency the real list (for this date) no longer offers is cleared and said so: the form
  // never sends a reference nobody offered, and never keeps one silently.
  useEffect(() => {
    if (!currenciesListed || values.currencyId === '' || currencyOptions.some((c) => c.currencyId === values.currencyId)) return
    setValues((v) => ({ ...v, currencyId: '' }))
    setErrors((e) => ({ ...e, [ORDER_FIELD.currency]: T.validation.currencyNotOffered }))
  }, [currenciesListed, currencyOptions, values.currencyId])

  // Mirrors for the async continuation, written in effects (render purity).
  const attemptRef = useRef(attempt)
  const valuesRef = useRef(values)
  const currentBindingRef = useRef<string | null>(binding)
  const mountedRef = useRef(false)
  const liveBinding = orderAttemptBinding(shell, SALES_CREATE_DIRTY_SCOPE)
  useEffect(() => {
    attemptRef.current = attempt
    valuesRef.current = values
    currentBindingRef.current = liveBinding
  })
  useEffect(() => {
    mountedRef.current = true
    return () => {
      mountedRef.current = false
    }
  }, [])

  const unresolved =
    isOutcomeStillUnknown(attempt) || (attempt.phase !== 'completed'
      && !isOrderDraftPristine(values.businessDate === startDate ? { ...values, businessDate: '' } : values))
  useEffect(() => {
    dispatch({ type: unresolved ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: SALES_CREATE_DIRTY_SCOPE })
  }, [unresolved, dispatch])
  useEffect(() => () => dispatch({ type: 'DIRTY_CLEAR', scope: SALES_CREATE_DIRTY_SCOPE }), [dispatch])

  // A success that has now actually been rendered is settled; until then the store keeps it.
  useEffect(() => {
    if (attempt.phase === 'completed') rememberDraftAttempt(binding, attempt, values, true)
  }, [attempt, binding, values])

  useEffect(() => {
    if (summaryRequest > 0) summaryRef.current?.focus()
  }, [summaryRequest])

  const send = useCallback(
    async (snapshot: OrderAttemptSnapshot<DraftCreateRequest>) => {
      const previous = attemptRef.current
      const inFlight: DraftAttempt = beginSend<DraftCreateRequest, DraftMutation>(snapshot)
      // Stored BEFORE the await: a 403 answering this send can close the route first.
      rememberDraftAttempt(snapshot.binding, inFlight, valuesRef.current, false)
      attemptRef.current = inFlight
      setAttempt(inFlight)
      setServerMessages([])
      const security = boundary.capture()
      // Company and key travel FROM THE SNAPSHOT, never from the shell's current state.
      const outcome = await createDraft(snapshot.payload, {
        idempotencyKey: snapshot.key,
        companyId: snapshot.companyId,
      })
      const next = applyOutcome(inFlight, snapshot, snapshot.binding, outcome, previous)
      // The truth for the binding that sent it, written before any boundary report
      // can unmount this screen. A success is written unseen; the render acknowledges it.
      rememberDraftAttempt(snapshot.binding, next, valuesRef.current, false)
      if (outcome.type === 'http') boundary.report(outcome.status, security)
      // Departed: another company, actor or session, or no screen at all. Nothing is
      // painted, announced or navigated, and no new write is unlocked here.
      if (!mountedRef.current || currentBindingRef.current !== snapshot.binding) return
      attemptRef.current = next
      setAttempt(next)
      if (next.phase === 'failed' && next.problem !== null && next.problem.errors.length > 0) {
        const fieldErrors: Record<string, string> = {}
        const unplaced: string[] = []
        for (const error of next.problem.errors) {
          const field = formFieldForServerPath(error.field, snapshot.payload.lines)
          // A stale delivery address / contact is the Cari owner's version moving, not the product's.
          const referenceMoved =
            (field === ORDER_FIELD.deliveryAddress || field === ORDER_FIELD.contact) && error.code === SALES_PROBLEM_CODE.versionConflict
          const message = referenceMoved ? T.references.versionConflict : (createFieldErrorText(error.code) ?? T.attempt.unexpected)
          if (field === null) unplaced.push(message)
          else fieldErrors[field] = message
        }
        setErrors(fieldErrors)
        setServerMessages(unplaced)
        setSummaryRequest((n) => n + 1)
      }
    },
    [boundary],
  )

  function onSubmit(event: React.FormEvent) {
    event.preventDefault()
    if (quickUnresolved) return
    if (options === null) return
    // The same list the select renders from, the chosen account merged in: screen and payload never disagree.
    const validation = validateOrderDraft(
      values,
      accounts === null ? options : { ...options, accounts },
      deliveryOptions,
      priceWrite,
      situationOf(readOptions(taxOptionsRead.data).options, buyerTaxValue.situation),
    )
    if (!validation.ok) {
      // Nothing was sent, so no key is minted.
      setErrors(validation.errors)
      setServerMessages([])
      setSummaryRequest((n) => n + 1)
      return
    }
    setErrors({})
    const decision = decideSubmit(
      attemptRef.current,
      { path: SALES_DRAFT_PATH, binding, companyId, payload: validation.payload },
      generateOrderAttemptKey,
    )
    if (decision.type === 'blocked') {
      if (decision.reason === 'unresolved-other-payload') setBlockedChange(true)
      return
    }
    setBlockedChange(false)
    void send(decision.snapshot)
  }

  function retry() {
    const live = liveSnapshot(attemptRef.current)
    if (live === null || attemptRef.current.phase === 'submitting') return
    setBlockedChange(false)
    void send(live)
  }

  function leaveAttempt() {
    const next = abandon(attemptRef.current)
    attemptRef.current = next
    rememberDraftAttempt(binding, next, values, true)
    setBlockedChange(false)
    setAttempt(next)
  }

  const sentPrice =
    attempt.phase === 'failed' &&
    attempt.snapshot.payload.lines.some((line) => line.unitPrice !== null || line.priceUnitId !== null || line.discountPercent !== null)
  const notice = attemptNotice(attempt, blockedChange, sentPrice)
  const errorEntries = useMemo(() => Object.entries(errors), [errors])

  // The optional header details stay closed until asked for — unless they already hold a value or an error.
  const headerMoreIds = [ORDER_FIELD.requestedDeliveryDate, ORDER_FIELD.note, ORDER_FIELD.legacyOrderNo]
  const [headerMoreAsked, setHeaderMoreAsked] = useState(() => values.requestedDeliveryDate !== '' || values.note !== ''
    || (values.legacyOrderNo ?? '') !== '')
  const headerMoreOpen = headerMoreAsked || headerMoreIds.some((id) => errors[id] !== undefined)

  if (attempt.phase === 'completed') {
    const draft = attempt.result.detail.draft
    return (
      <section className={styles.page} aria-labelledby="sales-created-heading">
        <div role="status" className={styles.done}>
          <h1 id="sales-created-heading" className={styles.title}>
            {T.attempt.completed}
          </h1>
          <p className={styles.doneFacts}>
            {draft.documentNo} · {draft.revision} · {T.summary.notApproved}
          </p>
          {attempt.result.isReplay ? <p className={styles.muted}>{T.attempt.replayed}</p> : null}
          <div className={styles.actions}>
            {hasCapability(shell, SALES_CAPABILITY.draftsDetail) ? (
              <Link className={styles.primaryLink} to={salesDetailPath(draft.id)}>
                {PAGE.openDraft}
              </Link>
            ) : null}
            {hasCapability(shell, SALES_CAPABILITY.draftsList) ? (
              <Link className={styles.link} to={SALES_ROUTE.list}>
                {PAGE.list}
              </Link>
            ) : null}
          </div>
        </div>
      </section>
    )
  }

  const frozen = attempt.phase === 'submitting'
  const chosenCustomerLabel =
    accounts?.find((a) => a.partyId === values.partyId && a.companyAccountId === values.companyAccountId)?.label ?? null
  const headerMoreFilled = [
    values.requestedDeliveryDate === '' ? null : `${T.field.requestedDeliveryDate}: ${formatBusinessDate(values.requestedDeliveryDate)}`,
    values.note.trim() === '' ? null : PAGE.noteFilled,
  ].filter((part): part is string => part !== null)

  return (
    <section className={styles.page} aria-labelledby="sales-create-heading">
      <header className={styles.header}>
        <h1 id="sales-create-heading" className={styles.title}>
          {T.heading}
        </h1>
        <StatusIndicator tone="warning">{T.statusNew}</StatusIndicator>
        {hasCapability(shell, SALES_CAPABILITY.draftsList) ? (
          <Link className={styles.backLink} to={SALES_ROUTE.list}>
            ← {PAGE.list}
          </Link>
        ) : null}
      </header>

      {documentDraft === null ? null : <section aria-label={DOCUMENT.heading}>
        <h2>{DOCUMENT.heading}</h2><p>{DOCUMENT.notice}</p>
        <p>{DOCUMENT.source}: {documentDraft.source.sha256}</p>
        <Button type="button" disabled={attempt.phase !== 'idle' || !dateUntouched || verifiedDocumentDate(documentDraft) === null}
          onClick={() => { if (attempt.phase === 'idle' && dateUntouched) setValues(current => ({ ...current, businessDate: verifiedDocumentDate(documentDraft) ?? '' })) }}>{DOCUMENT.date}</Button>
        <Button type="button" disabled={attempt.phase !== 'idle' || sourceOptions === null}
          onClick={() => {
            if (attempt.phase !== 'idle' || sourceOptions === null) return
            const prepared = prepareSalesDocumentLines(documentDraft, values, sourceOptions)
            if (prepared === null) { setServerMessages([DOCUMENT.unavailable]); return }
            setChosenProducts(sourceOptions.products.filter(product => prepared.lines.some(line => line.productId === product.productId))
              .map(option => ({ effectiveOn: values.businessDate, option })))
            setValues(prepared); setErrors({}); setServerMessages([])
          }}>{DOCUMENT.lines}</Button>
      </section>}

      {notice === null ? null : (
        <div
          className={styles.notice}
          data-tone={notice.tone}
          role={notice.live === 'assertive' ? 'alert' : 'status'}
          aria-live={notice.live}
        >
          <p>{notice.message}</p>
          {notice.actions.length > 0 ? (
            <div className={styles.actions}>
              <Button type="button" variant="primary" onClick={retry}>
                {T.attempt.retry}
              </Button>
              <Button type="button" onClick={leaveAttempt}>
                {T.attempt.abandon}
              </Button>
            </div>
          ) : null}
        </div>
      )}

      {accounts === null ? (
        <div role="status" className={styles.notice} data-tone="unknown">
          <p>{T.referencesUnavailable}</p>
          {missing !== null && missing.length > 0 ? (
            <><p data-testid="sales-references-missing">{T.referencesMissing(missing)}</p><SupportDetail detail={T.referencesMissingDetail(missing)} /></>
          ) : null}
        </div>
      ) : (
        <form onSubmit={onSubmit} noValidate className={styles.form}>
          {errorEntries.length > 0 || serverMessages.length > 0 ? (
            <div ref={summaryRef} tabIndex={-1} role="alert" className={styles.errorSummary}>
              <p>{isOutcomeStillUnknown(attempt) ? T.errorSummaryUnresolved : T.errorSummary}</p>
              <ul>
                {errorEntries.map(([id, message]) => (
                  <li key={id}>
                    <a
                      href={`#${id}`}
                      onClick={(event) => {
                        event.preventDefault()
                        document.getElementById(id)?.focus()
                      }}
                    >
                      {message}
                    </a>
                  </li>
                ))}
                {serverMessages.map((message, index) => (
                  <li key={`server-${index}`}>{message}</li>
                ))}
              </ul>
            </div>
          ) : null}

          {/* One fieldset freezes every control while a send is in flight; the sections inside carry the names. */}
          <fieldset disabled={frozen} className={styles.frame}>
            <section className={styles.section} aria-labelledby="sales-create-customer">
              <h2 id="sales-create-customer">{PAGE.sections.customer}</h2>
              <div className={styles.customerRow}>
              {/* Screen review C4: one box finds and chooses the customer; the list is the server's answer. */}
              <Field id={ORDER_FIELD.customer} label={T.field.customer} error={errors[ORDER_FIELD.customer]}
                help={T.references.accountPickerHint} helpTipSubject={T.field.customer}>
                {(control) => (
                  <SearchPicker
                    control={control}
                    options={accounts.map((a) => ({ key: `${a.partyId}|${a.companyAccountId}`, label: a.label }))}
                    selectedKey={values.partyId === '' ? '' : `${values.partyId}|${values.companyAccountId}`}
                    selectedLabel={chosenCustomerLabel}
                    onSearch={setAccountSearch}
                    onSelect={(key) => {
                      const [partyId = '', companyAccountId = ''] = key.split('|')
                      setChosenAccount(accounts.find((a) => a.partyId === partyId && a.companyAccountId === companyAccountId) ?? null)
                      setValues((v) => setAccount(v, partyId, companyAccountId))
                    }}
                    loading={accountsOffer?.searching ?? false}
                    text={T.references.accountPicker}
                    maxLength={ACCOUNT_SEARCH_MAX_LENGTH}
                    testId="sales-customer-picker"
                  />
                )}
              </Field>
              <CariQuickCreate onUnresolvedChange={setQuickUnresolved} initialRoles={PARTY_ROLE_FLAG.Customer} disabled={frozen}
                openLabel={T.newCustomer} deniedPathVisible={accountsOffer !== null && accountsOffer.searching !== true && accountsOffer.items.length === 0}
                onCreated={async (record, signal) => {
                if (record.account.companyId !== companyId) return false
                const security = boundary.capture()
                const found = await findQuickCreatedOffer(signal, async cursor => {
                  const result = await fetchAccountOptions(companyId, signal, { q: record.code, cursor })
                  if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, security)
                  return result.type === 'ready' ? { items: result.accounts, nextCursor: result.nextCursor } : null
                }, item => item.partyId === record.id && item.companyAccountId === record.account.id)
                if (found === null || signal.aborted) return false
                setChosenAccount(found)
                setValues(current => setAccount(current, found.partyId, found.companyAccountId))
                return true
              }} />
              </div>
              {accountsOffer !== null && accountsOffer.searchFailed != null ? (
                <p className={styles.readStatus} role="alert" data-testid="sales-customer-search-failed">
                  {T.references.accountsSearchFailed}{' '}
                  <Button type="button" size="sm" variant="ghost" onClick={accountsOffer.retrySearch}>
                    {T.references.accountsSearchRetry}
                  </Button>
                  <SupportDetail detail={accountsOffer.searchFailed} />
                </p>
              ) : null}
              {/* While a new term is read the old page has no continuation; "end of list" would be wrong then. */}
              {accountsOffer !== null && accountsOffer.searching !== true && accountsOffer.searchFailed == null ? (
                <p className={styles.readStatus} data-testid="sales-customer-more-status">
                  {accountsOffer.nextCursor !== null ? (
                    <Button
                      type="button"
                      size="sm"
                      onClick={accountsOffer.loadMore}
                      disabled={accountsOffer.loadingMore}
                      aria-busy={accountsOffer.loadingMore}
                      data-testid="sales-customer-more"
                    >
                      {accountsOffer.loadingMore ? T.references.accountsMoreLoading : T.references.accountsMore}
                    </Button>
                  ) : (
                    T.references.accountsEnd
                  )}
                  {accountsOffer.moreFailed !== null ? <> {T.references.accountsMoreFailed}<SupportDetail detail={accountsOffer.moreFailed} /></> : null}
                </p>
              ) : null}
            </section>

            <section className={styles.section} aria-labelledby="sales-create-order">
              <h2 id="sales-create-order">{PAGE.sections.order}</h2>
              <div className={styles.shortPair}>
                <Field id={ORDER_FIELD.businessDate} label={T.field.businessDate} error={errors[ORDER_FIELD.businessDate]}>
                  {(control) => (
                    <input
                      {...control}
                      className={styles.control}
                      type="date"
                      value={values.businessDate}
                      onChange={(event) => setValues((v) => ({ ...v, businessDate: event.target.value }))}
                    />
                  )}
                </Field>
                <div className={styles.stack}>
                  <Field id={ORDER_FIELD.currency} label={T.field.currency} error={errors[ORDER_FIELD.currency]}>
                    {(control) => (
                      <select
                        {...control}
                        className={styles.control}
                        data-testid="sales-currency-select"
                        value={values.currencyId}
                        disabled={!currenciesListed}
                        onChange={(event) => {
                          currencyDefault.markManual()
                          setValues((v) => ({ ...v, currencyId: event.target.value }))
                        }}
                      >
                        <option value="">{T.choose}</option>
                        {currencyOptions.map((c) => (
                          <option key={c.currencyId} value={c.currencyId}>
                            {c.label}
                          </option>
                        ))}
                      </select>
                    )}
                  </Field>
                  {currencyDefault.source === null ? null : (
                    <p className={styles.readStatus} data-testid="sales-currency-default-hint">
                      {currencyDefault.source === 'CustomerCreditLimit'
                        ? T.references.currencyFromCustomer
                        : T.references.currencyFromCompany}
                    </p>
                  )}
                  {currencyState === null ? null : (
                    <ReadStatus
                      testId="sales-currency-status"
                      state={currencyState}
                      idle={T.references.currencyIdle}
                      loading={T.references.currencyLoading}
                      empty={currencyState.status === 'ready' && currencyState.data.length === 0 ? T.references.currencyEmpty : null}
                      unavailable={T.references.currencyUnavailable}
                      retryTestId="sales-currency-retry"
                    />
                  )}
                </div>
              </div>
              <div className={styles.pair}>
                <Field id={ORDER_FIELD.deliveryAddress} label={T.field.deliveryAddress} error={errors[ORDER_FIELD.deliveryAddress]}>
                  {(control) => (
                    <select
                      {...control}
                      className={styles.control}
                      data-testid="sales-delivery-address-select"
                      value={values.deliveryAddressId}
                      disabled={delivery.status !== 'ready' || delivery.data.addresses.length === 0}
                      onChange={(event) => setValues((v) => ({ ...v, deliveryAddressId: event.target.value }))}
                    >
                      {delivery.status === 'ready' && delivery.data.addresses.length === 0 ? (
                        <option value="" disabled>
                          {T.references.noAddress}
                        </option>
                      ) : (
                        <option value="">{delivery.status === 'loading' ? T.references.deliveryLoading : T.notChosen}</option>
                      )}
                      {delivery.status === 'ready'
                        ? delivery.data.addresses.map((a) => (
                            <option key={a.id} value={a.id}>
                              {a.text}
                            </option>
                          ))
                        : null}
                    </select>
                  )}
                </Field>
                <Field id={ORDER_FIELD.contact} label={T.field.deliveryContact} error={errors[ORDER_FIELD.contact]}>
                  {(control) => (
                    <select
                      {...control}
                      className={styles.control}
                      data-testid="sales-delivery-contact-select"
                      value={values.contactId}
                      disabled={delivery.status !== 'ready' || delivery.data.contacts.length === 0}
                      onChange={(event) => setValues((v) => ({ ...v, contactId: event.target.value }))}
                    >
                      {delivery.status === 'ready' && delivery.data.contacts.length === 0 ? (
                        <option value="" disabled>
                          {T.references.noContact}
                        </option>
                      ) : (
                        <option value="">{delivery.status === 'loading' ? T.references.deliveryLoading : T.notChosen}</option>
                      )}
                      {delivery.status === 'ready'
                        ? delivery.data.contacts.map((c) => (
                            <option key={c.id} value={c.id}>
                              {contactLabel(c)}
                            </option>
                          ))
                        : null}
                    </select>
                  )}
                </Field>
              </div>
              <ReadStatus
                testId="sales-delivery-status"
                state={delivery}
                idle={T.references.deliveryIdle}
                loading={T.references.deliveryLoading}
                empty={null}
                unavailable={T.references.deliveryUnavailable}
                retryTestId="sales-contact-information-retry"
              />
              <More
                label={PAGE.headerMore}
                open={headerMoreOpen}
                filled={headerMoreFilled}
                onToggle={() => setHeaderMoreAsked(!headerMoreOpen)}
                testId="sales-create-header-more"
              >
                <div className={styles.pair}>
                  <Field
                    id={ORDER_FIELD.requestedDeliveryDate}
                    label={T.field.requestedDeliveryDate}
                    error={errors[ORDER_FIELD.requestedDeliveryDate]}
                  >
                    {(control) => (
                      <input
                        {...control}
                        className={styles.control}
                        type="date"
                        value={values.requestedDeliveryDate}
                        onChange={(event) => setValues((v) => ({ ...v, requestedDeliveryDate: event.target.value }))}
                      />
                    )}
                  </Field>
                  <Field id={ORDER_FIELD.note} label={T.field.note} error={errors[ORDER_FIELD.note]}>
                    {(control) => (
                      <textarea
                        {...control}
                        className={styles.control}
                        value={values.note}
                        onChange={(event) => setValues((v) => ({ ...v, note: event.target.value }))}
                      />
                    )}
                  </Field>
                  {/* YOL-D259 (A8): an order carried over from the old system names its old order number (blank = a normal order). */}
                  <Field id={ORDER_FIELD.legacyOrderNo} label={T.field.legacyOrderNo} help={T.field.legacyOrderNoHelp}
                    error={errors[ORDER_FIELD.legacyOrderNo]}>
                    {(control) => (
                      <input
                        {...control}
                        className={styles.control}
                        type="text"
                        maxLength={LEGACY_ORDER_NO_MAX}
                        value={values.legacyOrderNo ?? ''}
                        data-testid="sales-create-legacy-order-no"
                        onChange={(event) => setValues((v) => ({ ...v, legacyOrderNo: event.target.value }))}
                      />
                    )}
                  </Field>
                </div>
              </More>
              {/* SAT-D123 / SAT-D127: the due terms typed at create (optional, never defaulted); the header revision's editor. */}
              <div id={ORDER_FIELD.dueTerms} tabIndex={-1} data-testid="sales-create-due-terms">
                <SalesDueTermsEditor
                  rows={values.instalments}
                  onChange={(instalments) => setValues((v) => ({ ...v, instalments }))}
                  nextKey={browserIds}
                  error={errors[ORDER_FIELD.dueTerms] ?? null}
                  errorId={`${ORDER_FIELD.dueTerms}-error`}
                />
              </div>
              {/* MOD-03 → Sales (SAT-D140): the buyer tax situation, chosen per order from the Settings list. */}
              <div id={ORDER_FIELD.buyerTax} tabIndex={-1} data-testid="sales-create-buyer-tax-field">
                <BuyerTaxFields
                  idPrefix="sales-create"
                  value={buyerTaxValue}
                  outcome={taxOptionsRead.data}
                  disabled={false}
                  onChange={(buyerTax) => setValues((v) => ({ ...v, buyerTax }))}
                  onRetry={() => { void taxOptionsRead.refetch() }}
                  retrying={taxOptionsRead.isFetching}
                />
                {errors[ORDER_FIELD.buyerTax] === undefined ? null : (
                  <p role="alert" className={styles.error} id={`${ORDER_FIELD.buyerTax}-error`}>{errors[ORDER_FIELD.buyerTax]}</p>
                )}
              </div>
            </section>

            <section className={styles.section} aria-labelledby="sales-create-lines">
              <h2 id="sales-create-lines">{T.field.lines}</h2>
              <SubcontractToggle
                checked={subcontract}
                locked={values.lines.some((line) => line.productId !== '')}
                onChange={(checked) => setValues((v) => ({ ...v, subcontractService: checked }))}
              />
              <Field id="sales-product-search" label={T.references.productSearch} help={T.references.productSearchHint}
                helpTipSubject={T.references.productSearch}>
                {(control) => (
                  <div className={styles.searchRow}>
                    <input
                      {...control}
                      className={styles.control}
                      type="search"
                      maxLength={200}
                      value={productSearchInput}
                      disabled={values.businessDate === ''}
                      onChange={(event) => setProductSearchInput(event.target.value)}
                      onKeyDown={(event) => {
                        if (event.key === 'Enter') {
                          event.preventDefault()
                          setProductSearch(productSearchInput)
                        }
                      }}
                      data-testid="sales-product-search"
                    />
                    <Button
                      type="button"
                      disabled={values.businessDate === ''}
                      onClick={() => setProductSearch(productSearchInput)}
                      data-testid="sales-product-search-button"
                    >
                      {T.references.productSearchSubmit}
                    </Button>
                  </div>
                )}
              </Field>
              {productState === null ? null : (
                <ReadStatus
                  testId="sales-product-status"
                  state={productState}
                  idle={T.references.productIdle}
                  loading={T.references.productLoading}
                  empty={productState.status === 'ready' && productState.data.items.length === 0 ? T.references.productEmpty : null}
                  unavailable={T.references.productUnavailable}
                  retryTestId="sales-product-retry"
                />
              )}
              {productOffer?.searchWindowFull ? (
                <p className={styles.readStatus} data-testid="sales-product-window-full">
                  {T.references.productWindowFull}
                </p>
              ) : null}

              {options === null ? (
                // The header remains usable; lines and submit wait for the current Product owner read. Said plainly.
                <div role="status" className={styles.notice} data-tone="unknown" data-testid="sales-lines-withheld">
                  <p>{T.references.linesWithheld}</p>
                  {missing !== null && missing.length > 0 ? (
                    <><p data-testid="sales-references-missing">{T.referencesMissing(missing)}</p><SupportDetail detail={T.referencesMissingDetail(missing)} /></>
                  ) : null}
                </div>
              ) : (
                <div id={ORDER_FIELD.lines} tabIndex={-1} className={styles.lines}>
                  {errors[ORDER_FIELD.lines] === undefined ? null : (
                    <p id={`${ORDER_FIELD.lines}-error`} className={styles.error}>
                      {errors[ORDER_FIELD.lines]}
                    </p>
                  )}
                  {values.lines.map((line, index) => (
                    <LineEditor
                      key={line.lineId}
                      line={line}
                      index={index}
                      options={options}
                      errors={errors}
                      priceWrite={priceWrite}
                      subcontract={subcontract}
                      legacy={(values.legacyOrderNo ?? '').trim() !== ''}
                      onChange={setValues}
                      onProductChange={(productId) => {
                        const candidate = options.products.find((product) => product.productId === productId)
                        if (candidate !== undefined) {
                          setChosenProducts((current) => [
                            ...current.filter((entry) => entry.option.productId !== candidate.productId),
                            { effectiveOn: values.businessDate, option: candidate },
                          ])
                        }
                        setValues((current) => setLineProduct(current, line.lineId, productId))
                      }}
                    />
                  ))}
                  <div>
                    <Button type="button" onClick={() => setValues((v) => addLine(v, browserIds()))}>
                      {T.addLine}
                    </Button>
                  </div>
                </div>
              )}
            </section>
          </fieldset>

          <section className={styles.summary} aria-labelledby="sales-summary-heading">
            <h2 id="sales-summary-heading">{T.summary.heading}</h2>
            {/* What is about to be saved, in full: the party and each product are never shortened here. */}
            <dl className={styles.summaryFacts}>
              <div>
                <dt>{T.summary.company}</dt>
                <dd>
                  <strong>{company === undefined ? companyId : `${company.code} — ${company.legalName}`}</strong>
                </dd>
              </div>
              <div>
                <dt>{T.field.customer}</dt>
                <dd data-testid="sales-summary-customer">{chosenCustomerLabel ?? T.notChosen}</dd>
              </div>
              {options === null ? null : (
                <div>
                  <dt>{T.field.lines}</dt>
                  <dd>
                    <ol className={styles.summaryLines} data-testid="sales-summary-lines">
                      {values.lines.map((line) => {
                        const product = options.products.find((p) => p.productId === line.productId)
                        const unit = product?.orderUnits.find((u) => u.unitId === line.orderUnitId)
                        const quantity = [line.quantityText.trim(), unit?.label ?? ''].filter((part) => part !== '').join(' ')
                        // UI-14: the price exactly as typed, beside its unit — no amount is derived here.
                        const priceUnit = product?.orderUnits.find((u) => u.unitId === line.priceUnitId)
                        const price = [
                          !priceWrite || line.unitPriceText.trim() === ''
                            ? null
                            : T.summary.priceFact(line.unitPriceText.trim(), priceUnit?.label ?? T.notChosen),
                          !priceWrite || line.discountPercentText.trim() === '' ? null : T.summary.discountFact(line.discountPercentText.trim()),
                        ].filter((part): part is string => part !== null)
                        return (
                          <li key={line.lineId}>
                            {product?.label ?? T.notChosen}
                            {quantity === '' ? null : <span className={styles.quantity}> · {quantity}</span>}
                            {price.length === 0 ? null : <span className={styles.quantity}> · {price.join(' · ')}</span>}
                          </li>
                        )
                      })}
                    </ol>
                  </dd>
                </div>
              )}
            </dl>
            <p className={styles.badges}>
              <PriceBadge priceWrite={priceWrite} lines={values.lines} />
              <StatusIndicator>{T.summary.notApproved}</StatusIndicator>
              <HelpTip subject={T.summary.heading}>{T.summary.noEffects}</HelpTip>
            </p>
          </section>

          {options === null ? null : (
            <div className={styles.actions}>
              <Button type="submit" variant="primary" disabled={frozen || quickUnresolved} aria-busy={frozen}>
                {T.save}
              </Button>
            </div>
          )}
        </form>
      )}
    </section>
  )
}

/** UI-14: whether the lines carry a typed price — a count of filled fields, never an amount. */
/**
 * SAT-D175/D176 (EK25): the "fason hizmet" flag of the order being opened. It is fixed at create (no later screen changes it) and
 * cannot change while a line holds a chosen product — a goods line never sits on a subcontract order; the server refuses it too.
 */
function SubcontractToggle({
  checked,
  locked,
  onChange,
}: {
  readonly checked: boolean
  readonly locked: boolean
  readonly onChange: (checked: boolean) => void
}) {
  const helpId = 'sales-create-subcontract-help'
  const stateId = 'sales-create-subcontract-state'
  return (
    <div className={styles.readStatus} data-testid="sales-create-subcontract">
      <label>
        <input
          type="checkbox"
          checked={checked}
          disabled={locked}
          aria-describedby={`${helpId} ${stateId}`}
          onChange={(event) => onChange(event.target.checked)}
          data-testid="sales-create-subcontract-toggle"
        />
        <span>{T.subcontract.toggle}</span>
      </label>
      <HelpTip subject={T.subcontract.toggle} id={helpId}>{T.subcontract.help}</HelpTip>
      <p id={stateId}>
        {locked ? <span data-testid="sales-create-subcontract-locked"> {T.subcontract.lockedByLines}</span> : null}
        {checked ? <span data-testid="sales-create-subcontract-picker"> {T.subcontract.pickerNote}</span> : null}
      </p>
    </div>
  )
}

function PriceBadge({ priceWrite, lines }: { readonly priceWrite: boolean; readonly lines: readonly LineValues[] }) {
  const priced = priceWrite ? lines.filter((line) => line.unitPriceText.trim() !== '').length : 0
  if (priced > 0 && priced === lines.length) return <StatusIndicator>{T.summary.pricesEntered}</StatusIndicator>
  return <StatusIndicator tone="warning">{priced > 0 ? T.summary.partlyPriced : T.summary.notPriced}</StatusIndicator>
}

/**
 * Optional fields behind a visible toggle (mouse, touch and keyboard: a real button). Closed, it names what is already
 * filled in, so nothing entered is out of sight; the caller opens it whenever a field inside holds an error.
 */
function More({
  label,
  open,
  filled,
  onToggle,
  testId,
  aside,
  children,
}: {
  readonly label: string
  readonly open: boolean
  /** What the closed toggle says is filled in; empty when nothing is. */
  readonly filled: readonly string[]
  readonly onToggle: () => void
  readonly testId: string
  /** A control that shares the toggle's row (a line's remove button), so it costs no row of its own. */
  readonly aside?: React.ReactNode
  readonly children: React.ReactNode
}) {
  const panelId = useId()
  return (
    <div className={styles.more} data-testid={testId} data-open={open}>
      <div className={styles.moreHead}>
        <Button type="button" variant="ghost" size="sm" aria-expanded={open} aria-controls={open ? panelId : undefined} onClick={onToggle}>
          <span aria-hidden="true">{open ? '▾' : '▸'}</span>
          {label}
        </Button>
        {!open && filled.length > 0 ? <span className={styles.moreFilled}>{filled.join(' · ')}</span> : null}
        {aside === undefined ? null : <span className={styles.moreAside}>{aside}</span>}
      </div>
      {open ? (
        <div id={panelId} className={styles.morePanel}>
          {children}
        </div>
      ) : null}
    </div>
  )
}

/**
 * One list read's state beside its select: idle (inputs incomplete), loading, empty (the owner lists
 * none), or unavailable with the real reason and a retry. Nothing is shown for a ready, non-empty list.
 */
function ReadStatus({
  testId,
  state,
  idle,
  loading,
  empty,
  unavailable,
  retryTestId,
}: {
  readonly testId: string
  readonly state: ReferenceReadState<unknown>
  readonly idle: string
  readonly loading: string
  readonly empty: string | null
  readonly unavailable: (reason: string) => string
  readonly retryTestId: string
}) {
  switch (state.status) {
    case 'idle':
      return (
        <p className={styles.readStatus} data-testid={testId} data-state="idle">
          {idle}
        </p>
      )
    case 'loading':
      return (
        <p className={styles.readStatus} data-testid={testId} data-state="loading" aria-live="polite">
          {loading}
        </p>
      )
    case 'ready':
      return empty === null ? null : (
        <p className={styles.readStatus} data-testid={testId} data-state="empty">
          {empty}
        </p>
      )
    case 'unavailable':
      return (
        <p className={styles.readFailed} data-testid={testId} data-state="unavailable" role="status">
          {unavailable(state.reason)}{' '}
          <Button type="button" variant="ghost" size="sm" data-testid={retryTestId} onClick={state.retry}>
            {T.references.retry}
          </Button>
        </p>
      )
  }
}

function LineEditor({
  line,
  index,
  options,
  errors,
  priceWrite,
  subcontract,
  legacy,
  onChange,
  onProductChange,
}: {
  readonly line: LineValues
  readonly index: number
  readonly options: OrderDraftOptions
  readonly errors: OrderDraftErrors
  /** UI-14: render the price group only for an actor the shell published the price-write control to. */
  readonly priceWrite: boolean
  /** SAT-D195 (EK29): a subcontract service order's per-kg manual price rule is explained beside the price fields. */
  readonly subcontract: boolean
  /** YOL-D259: the order names an old order number — every line then names its old line number. */
  readonly legacy: boolean
  readonly onChange: React.Dispatch<React.SetStateAction<OrderDraftFormValues>>
  readonly onProductChange: (productId: string) => void
}) {
  const product = options.products.find((p) => p.productId === line.productId)
  const hint = linePlanHint(line)
  const id = (field: Parameters<typeof lineFieldId>[1]) => lineFieldId(line.lineId, field)
  const slices = line.slices ?? []
  // The line's optional details stay closed until asked for — unless they already hold a value or an error.
  const moreIds = [
    id('requestedDeliveryDate'), id('note'), id('slices'),
    ...slices.flatMap((slice) => [
      sliceFieldId(line.lineId, slice.sliceId, 'quantity'),
      sliceFieldId(line.lineId, slice.sliceId, 'requestedDeliveryDate'),
    ]),
  ]
  const [moreAsked, setMoreAsked] = useState(() => line.requestedDeliveryDate !== '' || line.note !== '' || slices.length > 0)
  const moreOpen = moreAsked || moreIds.some((fieldId) => errors[fieldId] !== undefined)
  const moreFilled = [
    line.requestedDeliveryDate === '' ? null : `${T.field.lineDeliveryDate}: ${formatBusinessDate(line.requestedDeliveryDate)}`,
    slices.length === 0 ? null : PAGE.slicesFilled(slices.length),
    line.note.trim() === '' ? null : PAGE.lineNoteFilled,
  ].filter((part): part is string => part !== null)
  return (
    <fieldset className={styles.line} data-testid={`sales-line-editor-${index + 1}`}>
      <legend>{PAGE.line(index + 1)}</legend>
      <div className={styles.lineMain}>
      <Field id={id('productId')} label={T.field.product} error={errors[id('productId')]} className={styles.lineProduct}>
        {(control) => (
          <select {...control} className={styles.control} value={line.productId} onChange={(event) => onProductChange(event.target.value)}>
            <option value="">{T.choose}</option>
            {options.products.map((p) => (
              <option key={p.productId} value={p.productId}>
                {p.label}
              </option>
            ))}
          </select>
        )}
      </Field>
        {legacy ? (
          <Field id={id('legacyLineNo')} label={T.field.legacyLineNo} error={errors[id('legacyLineNo')]}>
            {(control) => (
              <input
                {...control}
                className={styles.control}
                type="text"
                maxLength={LEGACY_LINE_NO_MAX}
                value={line.legacyLineNo ?? ''}
                data-testid={`sales-create-line-${index + 1}-legacy-line-no`}
                onChange={(event) => onChange((v) => updateLine(v, line.lineId, { legacyLineNo: event.target.value }))}
              />
            )}
          </Field>
        ) : null}
        <Field id={id('quantity')} label={T.field.quantity} error={errors[id('quantity')]}>
          {(control) => (
            <input
              {...control}
              className={styles.control}
              type="text"
              inputMode="decimal"
              autoComplete="off"
              value={line.quantityText}
              onChange={(event) => onChange((v) => updateLine(v, line.lineId, { quantityText: event.target.value }))}
            />
          )}
        </Field>
        <Field id={id('orderUnitId')} label={T.field.orderUnit} help={pieceUnitNote(product?.orderUnits ?? [])}
          error={errors[id('orderUnitId')]}>
          {(control) => (
            <select
              {...control}
              className={styles.control}
              value={line.orderUnitId}
              onChange={(event) => onChange((v) => updateLine(v, line.lineId, { orderUnitId: event.target.value }))}
            >
              <option value="">{T.choose}</option>
              {(product?.orderUnits ?? []).map((u) => (
                <option key={u.unitId} value={u.unitId}>
                  {u.label}
                </option>
              ))}
            </select>
          )}
        </Field>
        {/* SAT-D556: the shared certificate choice, one per line (ui/CertificateRequest). */}
        <Field id={id('certificateRequest')} label={CERTIFICATE_REQUEST_LABEL} error={errors[id('certificateRequest')]}>
          {(control) => (
            <CertificateRequestSelect
              control={control}
              className={styles.control}
              value={line.certificateRequest}
              onChange={(next) => onChange((v) => updateLine(v, line.lineId, { certificateRequest: next }))}
            />
          )}
        </Field>
      </div>

      {priceWrite ? (
        <LinePrice line={line} index={index} product={product} errors={errors} subcontract={subcontract} onChange={onChange} />
      ) : null}

      <More
        label={PAGE.lineMore}
        open={moreOpen}
        filled={moreFilled}
        onToggle={() => setMoreAsked(!moreOpen)}
        testId={`sales-line-editor-${index + 1}-more`}
        aside={
          <Button
            type="button"
            variant="ghost"
            size="sm"
            aria-label={`${PAGE.line(index + 1)}: ${T.removeLine}`}
            onClick={() => onChange((v) => removeLine(v, line.lineId))}
          >
            {T.removeLine}
          </Button>
        }
      >
        <div className={styles.pair}>
          <Field id={id('requestedDeliveryDate')} label={T.field.lineDeliveryDate} error={errors[id('requestedDeliveryDate')]}>
            {(control) => (
              <input
                {...control}
                className={styles.control}
                type="date"
                value={line.requestedDeliveryDate}
                onChange={(event) => onChange((v) => updateLine(v, line.lineId, { requestedDeliveryDate: event.target.value }))}
              />
            )}
          </Field>
          <Field id={id('note')} label={T.field.lineNote} error={errors[id('note')]}>
            {(control) => (
              <textarea
                {...control}
                className={styles.control}
                value={line.note}
                onChange={(event) => onChange((v) => updateLine(v, line.lineId, { note: event.target.value }))}
              />
            )}
          </Field>
        </div>

        <fieldset
          className={styles.slices}
          id={id('slices')}
          tabIndex={-1}
          aria-describedby={errors[id('slices')] === undefined ? undefined : `${id('slices')}-error`}
        >
          <legend>{T.field.slices}</legend>
          {slices.map((slice, sliceIndex) => {
            const q = sliceFieldId(line.lineId, slice.sliceId, 'quantity')
            const d = sliceFieldId(line.lineId, slice.sliceId, 'requestedDeliveryDate')
            return (
              <div key={slice.sliceId} className={styles.sliceRow}>
                <Field id={q} label={`${sliceIndex + 1}. ${T.field.sliceQuantity}`} error={errors[q]}>
                  {(control) => (
                    <input
                      {...control}
                      className={styles.control}
                      type="text"
                      inputMode="decimal"
                      autoComplete="off"
                      value={slice.quantityText}
                      onChange={(event) =>
                        onChange((v) => updateSlice(v, line.lineId, slice.sliceId, { quantityText: event.target.value }))
                      }
                    />
                  )}
                </Field>
                <Field id={d} label={`${sliceIndex + 1}. ${T.field.sliceDate}`} error={errors[d]}>
                  {(control) => (
                    <input
                      {...control}
                      className={styles.control}
                      type="date"
                      value={slice.requestedDeliveryDate}
                      onChange={(event) =>
                        onChange((v) => updateSlice(v, line.lineId, slice.sliceId, { requestedDeliveryDate: event.target.value }))
                      }
                    />
                  )}
                </Field>
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  className={styles.sliceRemove}
                  aria-label={`${sliceIndex + 1}. ${T.removeSlice}`}
                  onClick={() => onChange((v) => removeSlice(v, line.lineId, slice.sliceId))}
                >
                  {T.removeSlice}
                </Button>
              </div>
            )
          })}
          {errors[id('slices')] === undefined ? null : (
            <p id={`${id('slices')}-error`} className={styles.error}>
              {errors[id('slices')]}
            </p>
          )}
          {hint === null ? null : 'exceeds' in hint ? null : (
            <p className={styles.readStatus} aria-live="polite" data-testid={`sales-line-editor-${index + 1}-unplanned`}>
              {T.unplanned(hint.unplanned)} {T.unplannedNote}
            </p>
          )}
          <div>
            <Button type="button" size="sm" onClick={() => onChange((v) => addSlice(v, line.lineId, browserIds()))}>
              {T.addSlice}
            </Button>
          </div>
        </fieldset>
      </More>
    </fieldset>
  )
}

/**
 * UI-14: one line's price group — the unit price and the discount as text (`inputMode="decimal"`, the quantity's separator
 * rule), the price unit CHOSEN from the units the Product owner offers for the line's product. The help names what the
 * server decides (scale, discount range, every amount); nothing here computes a net, a line amount or a total.
 */
function LinePrice({
  line,
  index,
  product,
  errors,
  subcontract,
  onChange,
}: {
  readonly line: LineValues
  readonly index: number
  readonly product: OrderDraftOptions['products'][number] | undefined
  readonly errors: OrderDraftErrors
  readonly subcontract: boolean
  readonly onChange: React.Dispatch<React.SetStateAction<OrderDraftFormValues>>
}) {
  const id = (field: Parameters<typeof lineFieldId>[1]) => lineFieldId(line.lineId, field)
  const helpId = `${line.lineId}-price-help`
  const nameId = `${line.lineId}-price-name`
  const freeId = `${line.lineId}-price-free`
  return (
    <fieldset className={styles.price} aria-labelledby={nameId} aria-describedby={subcontract ? `${helpId} ${freeId}` : helpId}
      data-testid={`sales-line-editor-${index + 1}-price`}>
      <legend>
        <span id={nameId}>{T.pricing.legend}</span>{' '}
        <HelpTip subject={T.pricing.legend} id={helpId}>{T.pricing.help} {T.pricing.referenceLater}</HelpTip>
      </legend>
      {subcontract ? <p id={freeId} className={styles.readStatus} data-testid={`sales-line-editor-${index + 1}-subcontract-price`}>{T.pricing.subcontractFree}</p> : null}
      <div className={styles.priceFields}>
        <Field id={id('unitPrice')} label={T.field.unitPrice} error={errors[id('unitPrice')]}>
          {(control) => (
            <input
              {...control}
              className={styles.control}
              type="text"
              inputMode="decimal"
              autoComplete="off"
              value={line.unitPriceText}
              onChange={(event) => onChange((v) => updateLine(v, line.lineId, { unitPriceText: event.target.value }))}
            />
          )}
        </Field>
        <Field id={id('priceUnitId')} label={T.field.priceUnit} error={errors[id('priceUnitId')]}>
          {(control) => (
            <select
              {...control}
              className={styles.control}
              value={line.priceUnitId}
              onChange={(event) => onChange((v) => updateLine(v, line.lineId, { priceUnitId: event.target.value }))}
            >
              <option value="">{T.choose}</option>
              {(product?.orderUnits ?? []).map((u) => (
                <option key={u.unitId} value={u.unitId}>
                  {u.label}
                </option>
              ))}
            </select>
          )}
        </Field>
        <Field id={id('discountPercent')} label={T.field.discountPercent} error={errors[id('discountPercent')]}>
          {(control) => (
            <input
              {...control}
              className={styles.control}
              type="text"
              inputMode="decimal"
              autoComplete="off"
              value={line.discountPercentText}
              onChange={(event) => onChange((v) => updateLine(v, line.lineId, { discountPercentText: event.target.value }))}
            />
          )}
        </Field>
      </div>
    </fieldset>
  )
}
