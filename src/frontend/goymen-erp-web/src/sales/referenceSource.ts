import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import {
  fetchAccountDefaultCurrency,
  fetchAccountOptions,
  fetchContactInformationOptions,
  fetchCurrencyOptions,
  fetchProductOptions,
  type AccountOption,
  type ProductOffer,
  type ReferenceListOutcome,
} from './api'
import type { AccountDefaultCurrency, ContactInformationOptions, CurrencyOption } from './contract'
import type { OrderDraftOptions } from './orderDraftForm'
import { isDateOnly, isReferenceId } from './wirePrimitives'

/**
 * Where the create form's selection options come from. `ready` only when every reference the
 * form needs (accounts, currencies, products with their order units) is offered by its real owner;
 * otherwise `unavailable` names what is missing and why, so the screen withholds the lines and the
 * submit with an honest reason (never a guessed option, never a default). SALES-A2a: the HEADER
 * references (accounts, currencies) are offered as `header` even while the products are missing, so
 * the header selects are real on main; the lines stay withheld until the product list (E1).
 */
export type ReferenceSourceName = 'accounts' | 'currencies' | 'products'

export type MissingReference = {
  readonly source: ReferenceSourceName
  /** `no-list-route`: the owner offers no list on main; `http-<status>[:<code>]`, `network`, `malformed`: the real answer. */
  readonly reason: string
}

/**
 * One keyed list read's own state (SALES-A2a): `idle` while its inputs are incomplete (nothing is
 * asked), `loading` while the real answer is pending, `ready` with the owner's list (an empty list is
 * "the owner lists none", not a failure), `unavailable` with the real reason and a retry.
 */
export type ReferenceReadState<T> =
  | { readonly status: 'idle' }
  | { readonly status: 'loading' }
  | { readonly status: 'ready'; readonly data: T }
  | { readonly status: 'unavailable'; readonly reason: string; readonly retry: () => void }

export type CurrencyReadState = ReferenceReadState<readonly CurrencyOption[]>
export type ContactInformationReadState = ReferenceReadState<ContactInformationOptions>
export type ProductReadState = ReferenceReadState<ProductOffer>

/** The currencies usable for a sales draft on the business date; idle until a real date is entered. */
export type UseCurrencyOptions = (companyId: string, effectiveOn: string) => CurrencyReadState
/** The chosen party account's active addresses and contacts; idle until an account is chosen. */
export type UseContactInformation = (companyId: string, partyId: string, companyAccountId: string) => ContactInformationReadState
export type AccountDefaultCurrencyReadState = ReferenceReadState<AccountDefaultCurrency>
/** #1189 7657376509 item 7: the chosen account's suggested currency; idle until an account is chosen. */
export type UseAccountDefaultCurrency = (companyId: string, partyId: string, companyAccountId: string) => AccountDefaultCurrencyReadState

/**
 * The accounts offered so far for the current search: the pages read, the server's cursor for the next page (null =
 * the end), and the continuation. Never filtered on the client; the server matched `q`.
 */
export interface AccountsOffer {
  readonly items: readonly AccountOption[]
  readonly nextCursor: string | null
  readonly loadingMore: boolean
  readonly moreFailed: string | null
  readonly loadMore: () => void
  /** True while the page shown is the previous term's and the new term's page is being read. */
  readonly searching?: boolean
  /**
   * #1294 review N3: the new term's read failed; the page shown is the last one read for this company (the form, the
   * typed term and its focus stay). `retrySearch` reads the term again.
   */
  readonly searchFailed?: string | null
  readonly retrySearch?: () => void
}

/** The longest customer search term the search-and-choose boxes accept (screen review C4; the order form's limit). */
export const ACCOUNT_SEARCH_MAX_LENGTH = 200

/** What the form can already show while the lines wait for the product list. */
export interface HeaderOptions {
  readonly accounts: readonly AccountOption[]
  readonly accountsOffer: AccountsOffer
  readonly currencies: CurrencyReadState
  readonly products?: ProductReadState
}

export type ReferenceSourceState =
  | { readonly status: 'unavailable'; readonly missing?: readonly MissingReference[]; readonly header?: HeaderOptions }
  | {
      readonly status: 'ready'
      readonly options: OrderDraftOptions
      readonly productOffer?: ProductOffer
      /** The accounts offer (continuation, `searching`) behind `options.accounts`; absent from test sources. */
      readonly accountsOffer?: AccountsOffer
    }

/** Search values are the servers' own `q` parameters ('' = no search); the source re-reads when either changes. */
export type UseReferenceOptions = (
  companyId: string,
  businessDate: string,
  accountSearch?: string,
  productSearch?: string,
  /** SAT-D176 (EK25): a subcontract service order's picker asks the server for the service products only. */
  productItemType?: ProductItemTypeFilter,
) => ReferenceSourceState

/** SAT-D176: the Product owner's item type wire value the product candidates are narrowed to (only "Service" is asked). */
export type ProductItemTypeFilter = 'Service'

export const unavailableReferenceSource: UseReferenceOptions = () => ({ status: 'unavailable' })

/**
 * The Sales reference routes list accounts, currencies and Product E1's bounded operational
 * candidates. Every read is company/date scoped and measured independently; the composed source is
 * ready only when all three owners answered. Nothing here invents an option.
 */
function failureReason<T>(outcome: ReferenceListOutcome<T>): string | null {
  switch (outcome.type) {
    case 'ready':
      return null
    case 'http':
      return `http-${outcome.status}${outcome.code === null ? '' : `:${outcome.code}`}`
    case 'network':
      return 'network'
    case 'malformed':
      return 'malformed'
  }
}

function readState<T>(outcome: ReferenceListOutcome<T>, retry: () => void): ReferenceReadState<T> {
  const reason = failureReason(outcome)
  if (reason !== null) return { status: 'unavailable', reason, retry }
  return outcome.type === 'ready' ? { status: 'ready', data: outcome.data } : { status: 'unavailable', reason: 'malformed', retry }
}

type Held<T> = { readonly key: string; readonly value: ReferenceReadState<T> }

type AccountPages = { readonly items: readonly AccountOption[]; readonly nextCursor: string | null }

/**
 * The accounts list per company AND search term (S03; #361): the first page is read whenever the company or the
 * server's `q` changes; `loadMore` reads the next page with the server's cursor and appends it. A failed next page
 * keeps the rows already shown and reports its reason; nothing is filtered on the client.
 */
function useHttpAccountOptions(companyId: string, accountSearch: string): ReferenceReadState<AccountsOffer> {
  const q = accountSearch.trim()
  const key = companyId === '' ? null : `${companyId}|${q}`
  // #1297 review P3-2: each answered first page gets its own generation, so a continuation of an earlier read of the
  // SAME term (X → Y → X) is not appended to the newer first page.
  const [state, setState] = useState<(Held<AccountPages> & { readonly generation: number }) | null>(null)
  const generations = useRef(0)
  // The last first page answered for a company: offered while another term is read, or after its read failed.
  const [lastReady, setLastReady] = useState<{ readonly key: string; readonly items: readonly AccountOption[] } | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [more, setMore] = useState<{ readonly generation: number; readonly key: string; readonly loading: boolean; readonly failed: string | null }>({ generation: -1, key: '', loading: false, failed: null })
  useEffect(() => {
    if (key === null) return
    const controller = new AbortController()
    fetchAccountOptions(companyId, controller.signal, { q }).then((outcome) => {
      if (controller.signal.aborted) return
      const retry = () => setAttempt((n) => n + 1)
      const value: ReferenceReadState<AccountPages> =
        outcome.type === 'ready'
          ? { status: 'ready', data: { items: outcome.accounts, nextCursor: outcome.nextCursor } }
          : { status: 'unavailable', reason: failureReason(outcome) ?? 'malformed', retry }
      generations.current += 1
      const generation = generations.current
      setState({ key, value, generation })
      if (outcome.type === 'ready') setLastReady({ key, items: outcome.accounts })
      setMore({ generation, key, loading: false, failed: null })
    })
    return () => controller.abort()
  }, [companyId, q, key, attempt])
  const loadMore = useCallback(() => {
    if (key === null || state === null || state.key !== key || state.value.status !== 'ready') return
    const cursor = state.value.data.nextCursor
    if (cursor === null || (more.key === key && more.loading)) return
    const generation = state.generation
    setMore({ generation, key, loading: true, failed: null })
    fetchAccountOptions(companyId, undefined, { q, cursor }).then((outcome) => {
      // #1294 review N2: a continuation that answers after another term was typed is dropped; it never writes its
      // older key over the newer term's page.
      if (outcome.type === 'ready') {
        setState((current) =>
          current === null || current.key !== key || current.generation !== generation || current.value.status !== 'ready'
            ? current
            : { key, generation, value: { status: 'ready', data: { items: [...current.value.data.items, ...outcome.accounts], nextCursor: outcome.nextCursor } } },
        )
        // #1318 review P3-1: the kept page grows with its continuation, so a later term does not shorten the list shown.
        setLastReady((kept) => (kept !== null && kept.key === key && generations.current === generation ? { key, items: [...kept.items, ...outcome.accounts] } : kept))
        setMore((current) => (current.generation === generation ? { generation, key, loading: false, failed: null } : current))
        return
      }
      const failed = failureReason(outcome) ?? 'malformed'
      setMore((current) => (current.generation === generation ? { generation, key, loading: false, failed } : current))
    })
  }, [companyId, key, more.key, more.loading, q, state])
  if (key === null) return { status: 'idle' }
  // Screen review C4 (#1294 P1): while a new term of the SAME company is read, the last answered page stays offered,
  // so the form (and the search box with the typed term and its focus) is not torn down between keystrokes. Its
  // continuation is not offered until the new page answers (`loadMore` refuses a page of another key).
  const current = state !== null && state.key === key ? state : null
  // #1318 review P2: the last page of THIS company is kept even when it is the very term being read again (back to the
  // last good term after a failed one): the form stays, never "loading" over a page this company already answered.
  const kept = lastReady !== null && lastReady.key.startsWith(`${companyId}|`) ? lastReady : null
  if (kept !== null && current === null) {
    return {
      status: 'ready',
      data: { items: kept.items, nextCursor: null, loadingMore: false, moreFailed: null, loadMore, searching: true },
    }
  }
  // #1294 review N3: the new term's read failed, but an earlier page of this company was read: it stays offered with
  // the reason and a retry, instead of the whole form turning into "the references cannot be read".
  if (kept !== null && current !== null && current.value.status === 'unavailable') {
    return {
      status: 'ready',
      data: {
        items: kept.items, nextCursor: null, loadingMore: false, moreFailed: null, loadMore, searching: false,
        searchFailed: current.value.reason, retrySearch: current.value.retry,
      },
    }
  }
  if (state === null || state.key !== key) return { status: 'loading' }
  if (state.value.status !== 'ready') return state.value
  const pages = state.value.data
  return {
    status: 'ready',
    data: {
      items: pages.items,
      nextCursor: pages.nextCursor,
      loadingMore: more.key === key && more.loading,
      moreFailed: more.key === key ? more.failed : null,
      loadMore,
      searching: false,
      searchFailed: null,
    },
  }
}

/** SALES-A2a: the real currencies list, re-read whenever the company or the business date changes. */
export const useHttpCurrencyOptions: UseCurrencyOptions = (companyId, effectiveOn) => {
  const key = companyId !== '' && isDateOnly(effectiveOn) ? `${companyId}|${effectiveOn}` : null
  const [state, setState] = useState<Held<readonly CurrencyOption[]> | null>(null)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    if (key === null) return
    const controller = new AbortController()
    fetchCurrencyOptions(effectiveOn, companyId, controller.signal).then((outcome) => {
      if (controller.signal.aborted) return
      setState({ key, value: readState(outcome, () => setAttempt((n) => n + 1)) })
    })
    return () => controller.abort()
  }, [key, companyId, effectiveOn, attempt])
  if (key === null) return { status: 'idle' }
  return state !== null && state.key === key ? state.value : { status: 'loading' }
}

/** Product E1: bounded owner candidates for the business date and the server's normalized search. */
export const useHttpProductOptions = (
  companyId: string,
  effectiveOn: string,
  productSearch = '',
  itemType?: ProductItemTypeFilter,
): ProductReadState => {
  const q = productSearch.trim()
  const key = companyId !== '' && isDateOnly(effectiveOn) ? `${companyId}|${effectiveOn}|${q}|${itemType ?? ''}` : null
  const [state, setState] = useState<Held<ProductOffer> | null>(null)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    if (key === null) return
    const controller = new AbortController()
    fetchProductOptions(effectiveOn, companyId, controller.signal, q, itemType).then((outcome) => {
      if (controller.signal.aborted) return
      setState({ key, value: readState(outcome, () => setAttempt((n) => n + 1)) })
    })
    return () => controller.abort()
  }, [key, companyId, effectiveOn, q, itemType, attempt])
  if (key === null) return { status: 'idle' }
  return state !== null && state.key === key ? state.value : { status: 'loading' }
}

/** SALES-A2a: the real contact information of the chosen account, re-read whenever the account changes. */
export const useHttpContactInformation: UseContactInformation = (companyId, partyId, companyAccountId) => {
  const key =
    companyId !== '' && isReferenceId(partyId) && isReferenceId(companyAccountId)
      ? `${companyId}|${partyId}|${companyAccountId}`
      : null
  const [state, setState] = useState<Held<ContactInformationOptions> | null>(null)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    if (key === null) return
    const controller = new AbortController()
    fetchContactInformationOptions(partyId, companyAccountId, companyId, controller.signal).then((outcome) => {
      if (controller.signal.aborted) return
      setState({ key, value: readState(outcome, () => setAttempt((n) => n + 1)) })
    })
    return () => controller.abort()
  }, [key, companyId, partyId, companyAccountId, attempt])
  if (key === null) return { status: 'idle' }
  return state !== null && state.key === key ? state.value : { status: 'loading' }
}

/** #1189 7657376509 item 7: the suggested currency of the chosen account, re-read whenever the account changes. */
export const useHttpAccountDefaultCurrency: UseAccountDefaultCurrency = (companyId, partyId, companyAccountId) => {
  const key =
    companyId !== '' && isReferenceId(partyId) && isReferenceId(companyAccountId)
      ? `${companyId}|${partyId}|${companyAccountId}`
      : null
  const [state, setState] = useState<Held<AccountDefaultCurrency> | null>(null)
  const [attempt, setAttempt] = useState(0)
  useEffect(() => {
    if (key === null) return
    const controller = new AbortController()
    fetchAccountDefaultCurrency(partyId, companyAccountId, companyId, controller.signal).then((outcome) => {
      if (controller.signal.aborted) return
      setState({ key, value: readState(outcome, () => setAttempt((n) => n + 1)) })
    })
    return () => controller.abort()
  }, [key, companyId, partyId, companyAccountId, attempt])
  if (key === null) return { status: 'idle' }
  return state !== null && state.key === key ? state.value : { status: 'loading' }
}

/**
 * The running app binds the real sources by default; tests and isolated screens provide their own
 * through the contexts. A provided source always wins over the default.
 */
export const SalesCurrencySourceContext = createContext<UseCurrencyOptions>(useHttpCurrencyOptions)
export const SalesContactInformationSourceContext = createContext<UseContactInformation>(useHttpContactInformation)
export const SalesAccountDefaultCurrencySourceContext = createContext<UseAccountDefaultCurrency>(useHttpAccountDefaultCurrency)

/** Bound as an option list for the form: the code is the label; the id is the only identity sent back. */
export const currencyOptionsOf = (currencies: readonly CurrencyOption[]): OrderDraftOptions['currencies'] =>
  currencies.map((c) => ({ currencyId: c.currencyId, label: c.code }))

/**
 * The real-API source: reads accounts, currencies and bounded product candidates; otherwise returns
 * the measured reasons and the header the form can already offer.
 */
export const useHttpReferenceOptions: UseReferenceOptions = (
  companyId,
  businessDate,
  accountSearch = '',
  productSearch = '',
  productItemType,
) => {
  const accounts = useHttpAccountOptions(companyId, accountSearch)
  const useCurrencies = useContext(SalesCurrencySourceContext)
  const currencies = useCurrencies(companyId, businessDate)
  const products = useHttpProductOptions(companyId, businessDate, productSearch, productItemType)
  // Until the real accounts answer arrives, or for another company, nothing is offered.
  if (accounts.status === 'idle' || accounts.status === 'loading') return { status: 'unavailable' }
  const missing: MissingReference[] = []
  if (accounts.status === 'unavailable') missing.push({ source: 'accounts', reason: accounts.reason })
  if (currencies.status === 'unavailable') missing.push({ source: 'currencies', reason: currencies.reason })
  if (products.status === 'unavailable') missing.push({ source: 'products', reason: products.reason })
  if (accounts.status === 'unavailable') return { status: 'unavailable', missing }
  if (currencies.status === 'ready' && products.status === 'ready') {
    return {
      status: 'ready',
      options: {
        accounts: accounts.data.items,
        currencies: currencyOptionsOf(currencies.data),
        products: products.data.items,
      },
      productOffer: products.data,
      accountsOffer: accounts.data,
    }
  }
  return {
    status: 'unavailable',
    missing,
    header: { accounts: accounts.data.items, accountsOffer: accounts.data, currencies, products },
  }
}

export const SalesReferenceSourceContext = createContext<UseReferenceOptions>(useHttpReferenceOptions)
