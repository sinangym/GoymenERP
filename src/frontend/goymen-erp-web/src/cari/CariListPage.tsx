/**
 * C-01 Cari Kartlar — list.
 *
 * Scope (CARI_UI_VERTICAL_SLICE_v1 screenScope + DEC-CAR-001..003): the LIST only.
 * Deliberately absent, and forbidden by the accepted contract's `mockTruthForbidden`:
 * balance, open items, risk, credit limit, bank/tax/registry, documents, orders, stock,
 * allocations, CRM, AI. No create (C-02), no 360 (C-03).
 *
 * Every column below maps to a field the merged API actually returns.
 *
 * CARI-DS-01: laid out on GOY-DS-001 — the shared DataTable on wider screens, one labelled card per counterparty
 * at phone width, Field/Button for the controls. The reads, the filters, the cursor, the gates and the context
 * fence below are unchanged; only how the same facts are drawn moved.
 *
 * CARI-FILTER-UI-01 (#691): the list can be narrowed by an address — city, district and address kind — behind an
 * explicit "Tüm filtreler" control. The three go to the server in one query and the server matches them against one
 * address row before paging; nothing is filtered, completed or looked up on this side, and no city list is offered
 * because none is published. Every applied filter is a chip that says what it is and can be removed on its own.
 */

import { useEffect, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router'
import {
  ADDRESS_FILTER_MAX_LENGTH,
  ADDRESS_TYPE_FILTERS,
  fetchCounterparties,
  type AccountStateFilter,
  type AddressTypeFilter,
  type CounterpartyScope,
  type KindFilter,
  type PartyStateFilter,
  type RoleFilter,
  type RoleMatch,
  type SortDirection,
  type SortField,
} from './api'
import {
  COUNT_SCOPE_FILTERED_AUTHORIZED,
  PARTY_KIND,
  PROBLEM_CODE,
  problemCodeOf,
  type CounterpartyListItem,
  type CounterpartyPage,
} from './contract'
import {
  LEGACY_ROLE_FILTER_HEADING,
  LEGACY_ROLE_HEADING,
  NO_COMMERCIAL_ROLE_LIST,
  ROLE_LABEL,
  rolesText,
} from './roleText'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useShellState } from '../shell/shellContext'
import { contextKeyString, contextKey, hasCapability } from '../shell/shellState'
import { CAPABILITY } from '../shell/capabilities'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { allowed, isRendered, notEntitled, type ActionGate } from './actionGating'
import { API_BASE, type ContractContext } from './clientContract'
import {
  addressFilterCount,
  clearedFilters,
  DEFAULT_CARI_LIST_VIEW,
  isFiltered,
  PAGE_SIZE_OPTIONS,
  readCariListView,
  rememberOpenedRecord,
  takeOpenedRecord,
  withEntryQuery,
  writeCariListView,
  CARI_LIST_ENTRY_QUERY_PARAM,
  type CariListView,
} from './listViewState'
import { DataTable, type DataTableColumn } from '../ui/DataTable'
import { Field } from '../ui/Field'
import { Button } from '../ui/Button'
import { StatusIndicator } from '../ui/StatusIndicator'
import { CUSTOMER_GROUPS_ROUTE } from './customerGroupRoute'
import { CARI_CONTRACT_REFUSAL_TEXT } from './cariCommandText'
import { CUSTOMER_GROUP_TEXT } from './customerGroup'
import { CariListExport } from './CariListExport'
import styles from './CariListPage.module.css'

/**
 * Phone width: the same bound the shell uses for its compact layout, so the list turns into cards exactly when the
 * navigation does. Without `matchMedia` (jsdom, old engines) the table is drawn, which is the layout every existing
 * test and spec was written against.
 */
const CARD_VIEWPORT = '(max-width: 767px)'

function subscribeCards(onChange: () => void): () => void {
  if (typeof window.matchMedia !== 'function') return () => {}
  const query = window.matchMedia(CARD_VIEWPORT)
  query.addEventListener('change', onChange)
  return () => query.removeEventListener('change', onChange)
}

function readCards(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia(CARD_VIEWPORT).matches
}

/**
 * The sorts the table headers offer, as one control for the cards, which have no headers. The same two fields and
 * two directions — nothing the table cannot already do.
 */
const CARD_SORT_OPTIONS: readonly { readonly value: string; readonly label: string }[] = [
  { value: 'code:asc', label: 'Kod (artan)' },
  { value: 'code:desc', label: 'Kod (azalan)' },
  { value: 'legalName:asc', label: 'Unvan (A→Z)' },
  { value: 'legalName:desc', label: 'Unvan (Z→A)' },
]

/** The per-cell state markers the table mirrors onto their `<td>` (see the effect in CariList). */
const CELL_MARKERS = ['data-party-state', 'data-account-state', 'data-roles'] as const
const CELL_MARKER_SELECTOR = CELL_MARKERS.map((name) => `[${name}]`).join(', ')

const KIND_LABEL: Record<number, string> = {
  [PARTY_KIND.LegalEntity]: 'Tüzel kişi',
  [PARTY_KIND.NaturalPerson]: 'Gerçek kişi',
}

const ROLE_OPTIONS: readonly RoleFilter[] = ['Customer', 'Supplier', 'Tolling']

const PARTY_STATE_LABEL: Record<PartyStateFilter, string> = {
  active: 'Aktif',
  inactive: 'Pasif',
  all: 'Hepsi',
}
const ACCOUNT_STATE_LABEL: Record<AccountStateFilter, string> = {
  all: 'Hepsi',
  active: 'Aktif',
  inactive: 'Pasif',
}

/** The address kinds in the user's words. They label query tokens only; no stored name is rewritten. */
const ADDRESS_TYPE_LABEL: Record<AddressTypeFilter, string> = {
  billing: 'Fatura',
  delivery: 'Teslimat',
  operational: 'Operasyon',
}

/** One applied filter: which one it is (so it can be removed on its own) and how it reads. */
type FilterKey = 'q' | 'kind' | 'roles' | 'addressCity' | 'addressDistrict' | 'addressType' | 'partyState' | 'accountState' | 'responsibleToMe'
interface ActiveFilter {
  readonly key: FilterKey
  readonly label: string
}

/**
 * The client-contract refusals (PR #230 `080e7a1`), which must NOT be shown as a
 * generic conflict.
 *
 * Both arrive as `409`, and the shell maps any 409 to "Kayıt başka bir işlemle
 * değişti; farkı gözden geçirin." That sentence is false here — nothing changed and
 * there is no difference to review — and it sends the user hunting for an edit that
 * never happened. Branch on the stable CODE, exactly as the invalid-cursor recovery
 * does, never on the localized text.
 *
 * The wording follows the server's own resource so the two surfaces cannot drift into
 * telling the user different things about the same refusal.
 */
const CONTRACT_PROBLEM_CODES = new Set<string>([
  PROBLEM_CODE.clientContractRequired,
  PROBLEM_CODE.clientContractUnsupported,
])

const CONTRACT_REFUSAL_TITLE = CARI_CONTRACT_REFUSAL_TEXT.title
const CONTRACT_REFUSAL_DETAIL = CARI_CONTRACT_REFUSAL_TEXT.detail

/**
 * How many EXTRA pages a return may read forward before giving up.
 *
 * A budget rather than "until found": the remembered record may have left the result
 * set, and an unbounded walk would page through the whole company to prove a negative
 * — on a screen the user is waiting to look at. Four extra pages covers the realistic
 * case (a record opened a page or two down) at a bounded number of reads.
 */
const RETURN_PAGE_WALK_LIMIT = 4

/**
 * What the number in the caption counts (UX review §8.7/65: "toplam kapsamı").
 *
 * ASSUMPTION-CARI-001. `filtered-authorized-visible-parties` is the ONLY scope the
 * C-01 slice accepts, and it is a machine token — printing it tells an operator
 * nothing, which is why the count was previously not requested at all. This is the
 * Turkish reading of the token's three parts, chosen rather than asked: the count
 * covers the records the current FILTERS match, that this user is AUTHORIZED for,
 * and that are VISIBLE in the active company.
 *
 * It matters because the alternative reading — "the company has 128 counterparties"
 * — is a claim about data the caller may not be entitled to see. Reversible text
 * decision; the token it labels is contract-fixed and is asserted against the
 * decoder's constant, so a new scope cannot silently inherit this sentence.
 */
const COUNT_SCOPE_LABEL: Record<string, string> = {
  [COUNT_SCOPE_FILTERED_AUTHORIZED]: 'Filtrelenmiş, yetkili ve görünür cariler',
}

/**
 * What the user has narrowed the list by, in their own words.
 *
 * A filter the user cannot see is a filter they cannot undo: the UX walkthrough hit
 * an "empty" list whose cause — a party-state left on Pasif two records ago — was
 * three controls away and looked exactly like having no counterparties at all.
 * Naming each active filter makes the cause of an empty result readable without
 * inspecting every control.
 *
 * Defaults are deliberately absent from this list. Announcing "Taraf durumu: Aktif"
 * on a screen nobody has touched would make the normal state look like something the
 * user did.
 */
function activeFilters(view: CariListView): readonly ActiveFilter[] {
  const filters: ActiveFilter[] = []
  const labels = { push: (key: FilterKey, label: string) => filters.push({ key, label }) }
  if (view.q.trim().length > 0) labels.push('q', `Arama: “${view.q.trim()}”`)
  if (view.kind !== '') labels.push('kind', `Tür: ${KIND_LABEL[PARTY_KIND[view.kind]]}`)
  if (view.roles.length > 0) {
    const names = view.roles.map((role) => ROLE_LABEL[role]).join(', ')
    /**
     * "Geçmiş rol", not "Rol". The chip is often the ONLY place an applied role
     * filter is visible — the control itself lives in a block that can be folded
     * away — so it is the place that has to say what the filter actually selects:
     * a classification recorded earlier, not today's commercial direction
     * (ILK_DILIM §4.1).
     *
     * The match mode only changes the query with 2+ roles, so it is only named there.
     */
    labels.push(
      'roles',
      view.roles.length > 1 && view.roleMatch === 'all'
        ? `Geçmiş rol (hepsi birden): ${names}`
        : `Geçmiş rol: ${names}`,
    )
  }
  // The address values are shown as typed (trimmed): a city or district is never re-cased here.
  if (view.addressCity.trim().length > 0) labels.push('addressCity', `İl: ${view.addressCity.trim()}`)
  if (view.addressDistrict.trim().length > 0) labels.push('addressDistrict', `İlçe: ${view.addressDistrict.trim()}`)
  if (view.addressType !== '') labels.push('addressType', `Adres türü: ${ADDRESS_TYPE_LABEL[view.addressType]}`)
  if (view.partyState !== DEFAULT_CARI_LIST_VIEW.partyState) {
    labels.push('partyState', `Taraf durumu: ${PARTY_STATE_LABEL[view.partyState]}`)
  }
  if (view.accountState !== DEFAULT_CARI_LIST_VIEW.accountState) {
    labels.push('accountState', `Şirket hesabı durumu: ${ACCOUNT_STATE_LABEL[view.accountState]}`)
  }
  if (view.responsibleToMe) labels.push('responsibleToMe', 'Kendi carilerim')
  return filters
}

/**
 * The ONLY failures a continuation may survive: the request did not get through, or
 * the service is temporarily down. Everything else must fail closed.
 *
 * This is an allowlist on purpose (DECISION_PACK Q8=A, "kapsam dışı/korunan güvenlik").
 * `state.kind !== 'ready'` would have kept the rows on screen for a 401 — showing
 * data from a session the server has already rejected — for a 403 after
 * authorization was revoked mid-session, and for a malformed page, burying a
 * broken server behind a reassuring "mevcut kayıtlar korunuyor". Keeping what the
 * user already has is a courtesy for transport failures, not a place to hide any
 * of those.
 */
const CONTINUATION_SURVIVABLE = new Set(['offline', 'network-error', 'service-unavailable'])

/**
 * The context fence for this screen (Codex/ChatGPT #147 P1-2).
 *
 * The list is REMOUNTED whenever the context namespace changes — a different actor,
 * company, capability generation or committed revision. That destroys both the
 * component's accumulated rows/cursor and the query observer, so nothing from company
 * A can survive into company B. Doing this with a `key` rather than a reset effect
 * makes the bridge structurally unrepresentable instead of merely repaired: there is
 * no render in which the old rows and the new context coexist.
 */
export function CariListPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <CariList key={namespace ?? 'no-context'} namespace={namespace} />
}

function CariList({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  /**
   * Read ONCE, at mount. This component is remounted whenever the namespace changes
   * (see the `key` above), so "once per mount" is exactly "once per context" — and a
   * view saved under another actor or company is unreachable rather than merely
   * unused.
   */
  /**
   * AT-002: an entry carrying `?q=` (the global search's "Tümünü listede gör") starts from that search on the default
   * filters, so the list continues exactly the search the user came from; any other entry restores the saved view.
   */
  const [searchParams] = useSearchParams()
  const [restored] = useState<CariListView>(() =>
    withEntryQuery(readCariListView(namespace), searchParams.get(CARI_LIST_ENTRY_QUERY_PARAM)),
  )
  const [q, setQ] = useState(restored.q)
  const [kind, setKind] = useState<KindFilter | ''>(restored.kind)
  const [roles, setRoles] = useState<readonly RoleFilter[]>(restored.roles)
  const [roleMatch, setRoleMatch] = useState<RoleMatch>(restored.roleMatch)
  const [addressCity, setAddressCity] = useState(restored.addressCity)
  const [addressDistrict, setAddressDistrict] = useState(restored.addressDistrict)
  const [addressType, setAddressType] = useState<AddressTypeFilter | ''>(restored.addressType)
  /**
   * Whether "Tüm filtreler" is open. Closed on entry even over a restored address filter: unlike the legacy block,
   * what it holds is never out of sight — the toggle counts it and every applied filter is a chip below.
   */
  const [moreOpen, setMoreOpen] = useState(false)
  const [partyState, setPartyState] = useState<PartyStateFilter>(restored.partyState)
  const [accountState, setAccountState] = useState<AccountStateFilter>(restored.accountState)
  const [responsibleToMe, setResponsibleToMe] = useState(restored.responsibleToMe)
  const [sort, setSort] = useState<SortField>(restored.sort)
  const [direction, setDirection] = useState<SortDirection>(restored.direction)
  const [pageSize, setPageSize] = useState<number>(restored.pageSize)
  /**
   * Whether the legacy-classification block is open.
   *
   * Seeded from the RESTORED view, not from a constant: coming back to a list that
   * still carries a role filter must not present a folded block over a silently
   * narrowed list. A filter the user cannot see is the §4.1 failure whether it was
   * just applied or restored from two screens ago.
   */
  const [legacyOpen, setLegacyOpen] = useState(restored.roles.length > 0)
  const [cursor, setCursor] = useState<string | undefined>(undefined)
  const [loaded, setLoaded] = useState<readonly CounterpartyListItem[]>([])
  const searchRef = useRef<HTMLInputElement>(null)
  /** Cards or table is a layout choice only: the same rows, the same order, no new read when it flips. */
  const cards = useSyncExternalStore(subscribeCards, readCards, () => false)
  const tableHostRef = useRef<HTMLDivElement>(null)
  /**
   * The row to return to, read ONCE at mount for the same reason the view is: this
   * component is remounted per context, so "once per mount" is "once per return".
   */
  const [returnToId] = useState<string | null>(() => takeOpenedRecord(namespace))
  const returnHandled = useRef(false)
  const returnPagesWalked = useRef(0)

  const activeCompanyId = shell.activeContext?.companyId ?? null
  const scopeMode = shell.activeContext?.scopeMode ?? 'single'
  const scope: CounterpartyScope = useMemo(
    () => ({ mode: scopeMode, companyId: activeCompanyId }),
    [scopeMode, activeCompanyId],
  )

  /**
   * C-01A is the accepted deliverable: ONE selected company. Group mode has no
   * accepted per-company representation yet (Codex/ChatGPT #147 P1-3), and rendering
   * it through the single-company columns would print `—` for roles and account state
   * — silently omitting the facts that differ per company. Fail closed instead of
   * showing an incomplete truth.
   */
  // The central security boundary for every authenticated read on this screen.
  const boundary = useAuthBoundary()
  /**
   * Opening a record is a SEPARATE grant (#182); holding the list does not imply it.
   *
   * Stated as a gate rather than a boolean so the reason it is hidden — rather than
   * disabled with an explanation — is carried by the value itself. See
   * actionGating.ts: this is the `not-entitled` half of the rule, and the type has
   * nowhere to put a message precisely so that no one can add one here later.
   */
  const detailGate: ActionGate = hasCapability(shell, CAPABILITY.cariPartiesDetail)
    ? allowed
    : notEntitled
  // See CapabilityRoute: the entry generation makes a revisit addressable, so it
  // cannot be served from the previous entry's cache (#146).
  const entryGeneration = shell.routeEntryGeneration

  const singleCompanyContext = scopeMode === 'single' && activeCompanyId !== null

  /**
   * Origin + namespace: the API we are talking to, plus actor, scope mode, company,
   * capability generation and committed revision. Exactly what the contract binds
   * readiness to.
   */
  const contractContext: ContractContext | null = useMemo(
    () => (namespace === null ? null : { origin: API_BASE, namespace }),
    [namespace],
  )

  const view: CariListView = useMemo(
    () => ({
      q, kind, roles, roleMatch, addressCity, addressDistrict, addressType, partyState, accountState, responsibleToMe, sort, direction, pageSize,
    }),
    [q, kind, roles, roleMatch, addressCity, addressDistrict, addressType, partyState, accountState, responsibleToMe, sort, direction, pageSize],
  )
  const filterActive = isFiltered(view)
  const filters = useMemo(() => activeFilters(view), [view])
  const addressFilters = addressFilterCount(view)

  /**
   * Remember the query the user chose, so leaving for a record and coming back does
   * not silently drop their search. The DATA is not remembered — see listViewState.ts.
   */
  useEffect(() => {
    writeCariListView(namespace, view)
  }, [namespace, view])

  const query = useQuery({
    // INV-NS: the company context owns the cache namespace, so a company switch can
    // never surface another company's page.
    queryKey: [
      namespace ?? 'no-context',
      // ENTRY-SCOPED. A route entry gets its own cache namespace, so a revisit
      // cannot be served from the previous entry's rows while its authorization
      // is being revalidated. Paging and sorting inside one entry still cache
      // normally, because the generation only moves when the route is entered.
      entryGeneration,
      'counterparties',
      { q, kind, roles, roleMatch, addressCity, addressDistrict, addressType, partyState, accountState, responsibleToMe, sort, direction, pageSize, cursor },
    ],
    enabled: namespace !== null && singleCompanyContext,
    /**
     * Safe ONLY because <CariListPage> remounts this component on a namespace change:
     * the observer that holds the previous data is destroyed with it, so "previous"
     * can only ever mean a different filter or sort inside the SAME company.
     */
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => {
      // SAB-001: the security bindings are captured BEFORE the request starts.
      // Deriving them at response time would let a slow 401 from a departed
      // actor reset the session of whoever is here now.
      const snapshot = boundary.capture()
      const outcome = await fetchCounterparties(
        scope,
        {
          q,
          kind: kind === '' ? undefined : kind,
          role: roles.length > 0 ? roles : undefined,
          roleMatch: roles.length > 1 ? roleMatch : undefined,
          // One query carries all three: the server matches them against the same address row (#691).
          addressCity,
          addressDistrict,
          addressType: addressType === '' ? undefined : addressType,
          partyState,
          accountState,
          responsibleToMe,
          sort,
          direction,
          pageSize,
          /**
           * ASK for the count (§8.7/65). The decoder binds the response to this
           * flag in both directions — a count that arrives unrequested is still
           * malformed — so the number on screen is always one we asked for and
           * can label.
           */
          includeCount: true,
          cursor,
        },
        signal,
        /**
         * Bind what this read establishes to the context that issued it. A successful,
         * validated, acknowledged read here is what later permits commands in THIS
         * context — and only here; a company switch, a re-login or a new capability
         * generation produces a different namespace and therefore a different binding.
         */
        contractContext,
      )
      // SAB-006: first page, continuation and refetch all report here. There is
      // no weaker per-path variant — this IS the path.
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        // The reducer decides whether this is current and what it means; a stale
        // result is discarded there and produces no effect (SAB-008/009).
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })

  const outcome = query.data
  const state = (
    query.isPending
      ? { kind: 'initial-loading' }
      : classifyOutcome(outcome ?? { type: 'malformed' })
  ) as RemoteViewState<CounterpartyPage>

  const page = state.kind === 'ready' ? state.data : null

  /**
   * While `keepPreviousData` is showing, `page` is the page we ALREADY have, not the
   * one `cursor` asked for (ChatGPT #147 P1). `loaded` holds that same validated page,
   * so appending it would produce every row twice — and the duplicate guard below
   * would then report the server as malformed for a fault entirely of our own making.
   *
   * A stale continuation therefore contributes nothing: we keep exactly the rows we
   * validated and let the button show that more is on the way.
   */
  const awaitingContinuation = cursor !== undefined && query.isPlaceholderData

  // Accumulate across cursor pages; a filter/sort change resets via resetPaging().
  const accumulated =
    page === null || awaitingContinuation
      ? loaded
      : cursor === undefined
        ? page.items
        : [...loaded, ...page.items]

  /**
   * A PartyId that repeats across cursor pages means the continuation is broken —
   * client-side de-duplication would paper over a server contract violation and show a
   * page that is quietly missing records. Reject instead (Codex/ChatGPT #147 P2).
   */
  const crossPageDuplicate = new Set(accumulated.map((item) => item.id)).size !== accumulated.length
  const items = crossPageDuplicate ? [] : accumulated

  /**
   * A CONTINUATION failed. The user asked for more; more did not arrive. What they
   * already had is still valid and server-verified — replacing the whole screen
   * throws away good data as a punishment for asking, and loses their place in the
   * list. The FIRST page is different: there is nothing to keep.
   */
  const continuationFailed =
    cursor !== undefined &&
    loaded.length > 0 &&
    !crossPageDuplicate &&
    CONTINUATION_SURVIVABLE.has(state.kind)

  function resetPaging() {
    setCursor(undefined)
    setLoaded([])
    /**
     * The user changed what they are looking at, so the record they left is no longer
     * what they are asking for. Abandon the return walk rather than fighting them for
     * the cursor, and drop the notice, which would now describe a list that no longer
     * exists.
     */
    returnHandled.current = true
    setReturnNotice(null)
  }

  function toggleRole(role: RoleFilter) {
    setRoles((current) =>
      current.includes(role) ? current.filter((r) => r !== role) : [...current, role],
    )
    resetPaging()
  }

  function clearFilters() {
    const cleared = clearedFilters(view)
    setQ(cleared.q)
    setKind(cleared.kind)
    setRoles(cleared.roles)
    setRoleMatch(cleared.roleMatch)
    setAddressCity(cleared.addressCity)
    setAddressDistrict(cleared.addressDistrict)
    setAddressType(cleared.addressType)
    setPartyState(cleared.partyState)
    setAccountState(cleared.accountState)
    setResponsibleToMe(cleared.responsibleToMe)
    // Page size is not a filter and survives, like the sort.
    // Nothing legacy is applied any more, so the block goes back to being a place
    // you open on purpose rather than a control standing open over an empty state.
    setLegacyOpen(false)
    // Sort is not a filter and is deliberately left alone (see listViewState.ts).
    resetPaging()
    /**
     * The button that was just activated is the LAST filter, so it unmounts with the
     * summary and focus would fall to <body> — a keyboard user would be returned to
     * the top of the document with no idea where they are. Hand focus to the search
     * box: it is the control this row is about, and it is where a re-narrowed search
     * starts.
     */
    searchRef.current?.focus()
  }

  /**
   * Removes ONE applied filter and leaves every other as it is. Paging restarts, exactly as when the same filter is
   * changed at its own control; and because the chip that was activated disappears, focus goes to the search box
   * rather than falling to the top of the document.
   */
  function clearFilter(key: FilterKey) {
    switch (key) {
      case 'q': setQ(DEFAULT_CARI_LIST_VIEW.q); break
      case 'kind': setKind(DEFAULT_CARI_LIST_VIEW.kind); break
      case 'roles':
        setRoles(DEFAULT_CARI_LIST_VIEW.roles)
        setRoleMatch(DEFAULT_CARI_LIST_VIEW.roleMatch)
        break
      case 'addressCity': setAddressCity(''); break
      case 'addressDistrict': setAddressDistrict(''); break
      case 'addressType': setAddressType(''); break
      case 'partyState': setPartyState(DEFAULT_CARI_LIST_VIEW.partyState); break
      case 'accountState': setAccountState(DEFAULT_CARI_LIST_VIEW.accountState); break
      case 'responsibleToMe': setResponsibleToMe(DEFAULT_CARI_LIST_VIEW.responsibleToMe); break
    }
    resetPaging()
    searchRef.current?.focus()
  }

  function toggleSort(field: SortField) {
    if (sort === field) setDirection((d) => (d === 'asc' ? 'desc' : 'asc'))
    else {
      setSort(field)
      setDirection('asc')
    }
    resetPaging()
  }

  function loadMore() {
    if (page === null || !page.hasMore || page.nextCursor === null) return
    setLoaded(items)
    setCursor(page.nextCursor)
  }

  /**
   * A contract refusal is about THIS CLIENT, not about the record, so it gets its own
   * block instead of the conflict text. It is also the one read failure a reload can
   * actually fix, which is why the message says so.
   */
  const contractRefusal =
    outcome?.type === 'http' &&
    outcome.status === 409 &&
    CONTRACT_PROBLEM_CODES.has(problemCodeOf(outcome.body) ?? '')

  // An expired or otherwise invalid cursor must not strand the user on a broken page:
  // fall back to the first page. Branches on the STABLE code, never the localized text.
  const isInvalidCursor =
    outcome?.type === 'http' &&
    outcome.status === 400 &&
    problemCodeOf(outcome.body) === PROBLEM_CODE.invalidCursor

  // An effect is the right tool here: the trigger is the SERVER rejecting our cursor,
  // not a user action, and it cannot be derived during render — deriving it would flip
  // the query key back and forth forever (bad cursor -> page 1 -> valid -> bad cursor).
  // The ref makes recovery happen at most once per rejected cursor.
  const recoveredCursor = useRef<string | null>(null)
  const [cursorRecovered, setCursorRecovered] = useState(false)
  /** How a return ended. See the effect below. */
  const [returnNotice, setReturnNotice] = useState<'restored' | 'not-found' | null>(null)
  // oxlint-disable-next-line react/set-state-in-effect -- see the note above
  useEffect(() => {
    if (isInvalidCursor && cursor !== undefined && recoveredCursor.current !== cursor) {
      recoveredCursor.current = cursor
      setCursor(undefined)
      setLoaded([])
      // The list silently jumping back to page 1 is a change the user must be told
      // about, not a repair to hide (Codex/ChatGPT #147 P2).
      setCursorRecovered(true)
    }
  }, [isInvalidCursor, cursor])

  /**
   * Put the keyboard back where it was.
   *
   * Runs after the rows exist, which is why it is an effect and not a render-time
   * decision: on return the list re-reads, so at first paint there is no row to
   * focus. The ref makes it happen at most once — a focus move the user cannot
   * account for is worse than none — and a marker whose row is no longer in the
   * page (filtered out, or on a page that was not re-accumulated) simply finds
   * nothing and leaves focus alone.
   */
  useEffect(() => {
    if (returnToId === null || returnHandled.current) return
    // Nothing has been read back yet; there is no page to look in.
    if (state.kind !== 'ready') return
    /**
     * Decide nothing while data is moving.
     *
     * `keepPreviousData` means an in-flight walk shows the page we already had, so
     * "the row is not here" is not yet an answer — it is the question still being
     * asked. Without this the first walk step declared its own fetch a failure and
     * announced "not found" over a record that arrived a moment later.
     */
    if (query.isFetching) return

    // Matched by reading the attribute rather than by interpolating the id into a
    // selector: an id in a selector needs escaping, and `CSS.escape` is not
    // guaranteed to exist in every environment this renders in.
    const link = [...document.querySelectorAll<HTMLAnchorElement>('[data-row-link]')].find(
      (candidate) => candidate.dataset.rowLink === returnToId,
    )
    if (link !== undefined) {
      returnHandled.current = true
      link.focus()
      /**
       * Announced ONLY when the row was not already on the first page. Landing back on
       * page one is what the user expects and needs no narration; arriving three pages
       * deep without being told is the case that reads as the screen acting on its own.
       */
      if (returnPagesWalked.current > 0) {
        // oxlint-disable-next-line react/set-state-in-effect -- see the note below
        setReturnNotice('restored')
      }
      return
    }

    /**
     * The record is not in what has been read back so far — the ordinary case for a
     * record opened from a continuation page, because coming back re-reads the FIRST
     * page only.
     *
     * WALK FORWARD, WITH FRESH READS. What is never replayed is the REMEMBERED cursor
     * chain: those tokens were minted under the previous route entry's authorization,
     * and rebuilding a view out of them is the exact frame `CapabilityRoute` bumps the
     * entry generation to close (#146/#148). The cursor used below is a different
     * thing — it comes out of the response just received, under the CURRENT entry
     * generation, and every page it fetches is authorized again on arrival. The
     * position is restored by reading forward, not by trusting anything old.
     *
     * BOUNDED, because "walk until found" is a promise this screen cannot keep: the
     * record may have left the result set entirely, and an unbounded walk would then
     * page through the whole company to prove a negative while the user waits.
     */
    if (
      page !== null &&
      page.hasMore &&
      page.nextCursor !== null &&
      returnPagesWalked.current < RETURN_PAGE_WALK_LIMIT
    ) {
      returnPagesWalked.current += 1
      setLoaded(items)
      setCursor(page.nextCursor)
      return
    }

    /**
     * Out of pages, or out of budget. Say where the user IS — not what happened to the
     * record, because we cannot tell "further down than we looked" from "passivated
     * while you were away".
     *
     * Not derivable during render: the trigger is whether the freshly-read pages
     * CONTAIN the row, which is the same question this effect already had to ask the
     * DOM in order to move focus. Deriving it during render would answer it twice,
     * from two different sources.
     */
    returnHandled.current = true
    // oxlint-disable-next-line react/set-state-in-effect -- see the note above
    setReturnNotice('not-found')
    /**
     * The triggers are the count of rows on screen, the page we just received and
     * whether a read is in flight. `items` itself is deliberately NOT a trigger: it is
     * rebuilt on every render, so listing it would re-run this on every render — and
     * it is only READ here, for accumulation, where the closure already holds the
     * current value.
     */
    // oxlint-disable-next-line exhaustive-deps -- see the note above
  }, [returnToId, items.length, state.kind, page, query.isFetching])

  const ariaSort = (field: SortField): 'ascending' | 'descending' | 'none' =>
    sort !== field ? 'none' : direction === 'asc' ? 'ascending' : 'descending'

  /**
   * The shared DataTable draws `<table>`, `<th>` and `<td>` without taking attributes for them, but this screen's
   * accepted contract puts three facts exactly there: `aria-sort` on the sortable header cells (screen readers read
   * it from the header, nowhere else), `aria-busy` on the table while a read is in flight, and the party/account
   * state markers on their cells (`td[data-party-state]`, `td[data-account-state]`, `td[data-roles]`, which the
   * browser acceptance reads). Rather than drop them, they are written onto those elements after every render:
   * - each header's sort button names its field, and its `<th>` gets that field's aria-sort;
   * - each state marker inside a cell is mirrored onto its own `<td>`.
   * Only these attributes are touched and React never sets them, so nothing here competes with the reconciler.
   */
  const busy = query.isFetching
  useLayoutEffect(() => {
    const host = tableHostRef.current
    if (host === null) return
    host.querySelector('table')?.setAttribute('aria-busy', String(busy))
    for (const button of host.querySelectorAll<HTMLButtonElement>('button[data-sort-field]')) {
      button.closest('th')?.setAttribute('aria-sort', ariaSort(button.dataset.sortField as SortField))
    }
    for (const marker of host.querySelectorAll<HTMLElement>(CELL_MARKER_SELECTOR)) {
      const cell = marker.closest('td')
      if (cell === null) continue
      for (const name of CELL_MARKERS) {
        const value = marker.getAttribute(name)
        if (value !== null) cell.setAttribute(name, value)
      }
    }
  })

  function chooseCardSort(value: string) {
    const [field, dir] = value.split(':') as [SortField, SortDirection]
    setSort(field)
    setDirection(dir)
    resetPaging()
  }

  const sortHeader = (field: SortField, label: string) => (
    <Button
      type="button"
      variant="ghost"
      size="sm"
      className={styles.sortButton}
      data-sort-field={field}
      onClick={() => toggleSort(field)}
    >
      {label}
      {/* The direction is drawn for the eye; for a screen reader it is the header's aria-sort. */}
      <span aria-hidden="true" className={styles.sortMark}>
        {sort !== field ? '' : direction === 'asc' ? '▲' : '▼'}
      </span>
    </Button>
  )

  const codeCell = (item: CounterpartyListItem) =>
    /* The code is the row's identity, so it carries the link: short, unique and stable, which makes it a better
       target than a long legal name that wraps to three lines on a phone. The accessible name includes the legal
       name so a screen-reader user hearing the link out of context knows which counterparty it opens. */
    isRendered(detailGate) ? (
      <Link
        className={styles.rowLink}
        to={`/cari/${item.id}`}
        data-row-link={item.id}
        aria-label={`${item.code} — ${item.legalName}`}
        onClick={() => rememberOpenedRecord(namespace, item.id)}
      >
        {item.code}
      </Link>
    ) : (
      // No detail grant: the code is still shown, but as text — no link, no disabled link, no explanation.
      // Rendering a link the route would refuse anyway offers an action the caller is not entitled to and tells
      // them the screen exists. Codex caught this on #172 (P1-1); actionGating.ts now states it as the general rule.
      <span className={styles.code}>{item.code}</span>
    )

  const nameCell = (item: CounterpartyListItem) => (
    <>
      <span className={styles.legalName}>{item.legalName}</span>
      {item.tradeName !== null && item.tradeName !== item.legalName ? (
        <span className={styles.tradeName}>{item.tradeName}</span>
      ) : null}
    </>
  )

  /* An empty value here would read exactly like the "unknown" the two state facts were written to avoid. A
     counterparty with no commercial classification is an ordinary record as of the 10 September decision, and the
     value says so. DEC-CAR-002: the account of the ACTIVE company only; roles are never unioned across companies.
     The decoder guarantees this account exists and belongs to the active company in single mode. */
  const rolesCell = (item: CounterpartyListItem) => {
    const account = item.companyAccounts[0]
    return (
      <span data-roles={account.roles === 0 ? 'none' : 'legacy'}>
        {rolesText(account.roles, NO_COMMERCIAL_ROLE_LIST)}
      </span>
    )
  }

  /* AT-013 + DEC-CAR-002: two separate facts, both stated explicitly. Showing only the passive one would leave
     "active" as an absence, which reads the same as "unknown". The text carries the meaning; the dot is decoration. */
  const partyStateCell = (item: CounterpartyListItem) => (
    <span data-party-state={item.isActive ? 'active' : 'inactive'} className={styles.state}>
      <StatusIndicator tone={item.isActive ? 'success' : 'warning'}>{item.isActive ? 'Aktif' : 'Pasif'}</StatusIndicator>
    </span>
  )

  const accountStateCell = (item: CounterpartyListItem) => {
    const active = item.companyAccounts[0].isActive
    return (
      <span data-account-state={active ? 'active' : 'inactive'} className={styles.state}>
        <StatusIndicator tone={active ? 'success' : 'warning'}>{active ? 'Aktif' : 'Pasif'}</StatusIndicator>
      </span>
    )
  }

  const columns: readonly DataTableColumn<CounterpartyListItem>[] = [
    { key: 'code', header: sortHeader('code', 'Kod'), cell: codeCell, pin: 'start', className: styles.codeColumn },
    { key: 'legalName', header: sortHeader('legalName', 'Unvan'), cell: nameCell, className: styles.nameColumn },
    { key: 'kind', header: 'Tür', cell: (item) => KIND_LABEL[item.kind], className: styles.nowrap },
    /* Named as history, for the same reason the filter is: a column called "Bu şirketteki roller" states the
       classification as the counterparty's current commercial direction (ILK_DILIM §7). */
    { key: 'roles', header: LEGACY_ROLE_HEADING, cell: rolesCell, className: styles.rolesColumn },
    { key: 'partyState', header: 'Taraf durumu', cell: partyStateCell, className: styles.nowrap },
    { key: 'accountState', header: 'Şirket hesabı durumu', cell: accountStateCell, className: styles.nowrap },
  ]

  // C-01A only. Deliberately before any data render: no request is issued and no row
  // is drawn in a context this screen cannot represent honestly.
  if (!singleCompanyContext) {
    return (
      <section aria-labelledby="cari-list-heading" className={styles.page}>
        <h1 id="cari-list-heading">Cari Kartlar</h1>
        <StateBlock
          state={{ kind: 'no-authorized-company' }}
          subject="cari listesi için tek şirket bağlamı"
        />
      </section>
    )
  }

  return (
    <section aria-labelledby="cari-list-heading" className={styles.page}>
      <div className={styles.titleRow}>
        <h1 id="cari-list-heading" className={styles.title}>Cari Kartlar</h1>

        {/* SAT-D57: the company's customer group list, under this same list capability (see
            customerGroupRoute); before the create action, so the keyboard still walks from it to the filters. */}
        <Link to={CUSTOMER_GROUPS_ROUTE}>{CUSTOMER_GROUP_TEXT.pageLink}</Link>

        {/**
          * K5 (Sinan, 20 Eylül 2026): creation is ONE authorised "Yeni …" action INSIDE the relevant
          * list, and cari is named among the modules whose parallel sidebar-create must not be
          * duplicated. This is that action, and the sidebar entry is removed in the SAME change —
          * `navEntryPointInvariant.test.ts` warns that deleting one without adding the other
          * recreates the MFG-02 condition (a screen reachable from nowhere), so the two move
          * atomically.
          *
          * Gated on the create capability, not on a role: a reader without it gets a list with no
          * action rather than a button that exists in order to be refused.
          *
          * It navigates, so it stays a link; it is drawn as the design-system primary button.
          */}
        {hasCapability(shell, CAPABILITY.cariPartiesCreate) ? (
          <Link className={styles.primaryAction} to="/cari/yeni">
            Yeni Cari
          </Link>
        ) : null}
      </div>

      <div role="status" aria-live="polite" className={styles.announce}>
        {cursorRecovered
          ? 'Liste güncellendi; ilk sayfaya dönüldü.'
          : returnNotice === 'restored'
            ? 'Ayrıldığınız kayda dönüldü; sonraki sayfalar yeniden okundu.'
            : returnNotice === 'not-found'
              ? 'Ayrıldığınız kayıt okunan sayfalarda bulunamadı; liste ilk sayfadan yeniden okundu.'
              : ''}
      </div>

      <div className={styles.filters} role="search">
        {/* The search is the server's (`q`): typing restarts paging and nothing is filtered on this side. */}
        <Field id="cari-list-search" label="Ara" className={styles.searchField}>
          {(control) => (
            <input
              {...control}
              ref={searchRef}
              className={styles.input}
              type="search"
              value={q}
              placeholder="Kod, unvan veya ticari unvan"
              onChange={(event) => {
                setQ(event.target.value)
                resetPaging()
              }}
            />
          )}
        </Field>

        <Field id="cari-list-kind" label="Tür" className={styles.filterField}>
          {(control) => (
            <select
              {...control}
              className={styles.select}
              value={kind}
              onChange={(event) => {
                setKind(event.target.value as KindFilter | '')
                resetPaging()
              }}
            >
              <option value="">Hepsi</option>
              <option value="LegalEntity">Tüzel kişi</option>
              <option value="NaturalPerson">Gerçek kişi</option>
            </select>
          )}
        </Field>

        {/* Two INDEPENDENT facts, two filters. A Party can be globally active while its
            account in the selected company is passive, and the reverse never happens —
            collapsing them into one control would hide that (DEC-CAR-002). */}
        <Field id="cari-list-party-state" label="Taraf durumu" className={styles.filterField}>
          {(control) => (
            <select
              {...control}
              className={styles.select}
              value={partyState}
              onChange={(event) => {
                setPartyState(event.target.value as PartyStateFilter)
                resetPaging()
              }}
            >
              <option value="active">Aktif</option>
              <option value="inactive">Pasif</option>
              <option value="all">Hepsi</option>
            </select>
          )}
        </Field>

        <Field id="cari-list-account-state" label="Şirket hesabı durumu" className={styles.filterField}>
          {(control) => (
            <select
              {...control}
              className={styles.select}
              value={accountState}
              onChange={(event) => {
                setAccountState(event.target.value as AccountStateFilter)
                resetPaging()
              }}
            >
              <option value="all">Hepsi</option>
              <option value="active">Aktif</option>
              <option value="inactive">Pasif</option>
            </select>
          )}
        </Field>

        <Field id="cari-list-responsible" label="Sorumlu temsilci" className={styles.filterField}>
          {(control) => (
            <select
              {...control}
              className={styles.select}
              value={responsibleToMe ? 'me' : 'all'}
              onChange={(event) => {
                setResponsibleToMe(event.target.value === 'me')
                resetPaging()
              }}
            >
              <option value="all">Hepsi</option>
              <option value="me">Kendi carilerim</option>
            </select>
          )}
        </Field>

        {/* Changing the size restarts paging: the cursor already handed out was
            issued for the OLD size, and continuing it would silently mix two page
            lengths into one accumulated list. */}
        <Field id="cari-list-page-size" label="Sayfa boyutu" className={styles.sizeField}>
          {(control) => (
            <select
              {...control}
              className={styles.select}
              value={String(pageSize)}
              onChange={(event) => {
                setPageSize(Number(event.target.value))
                resetPaging()
              }}
            >
              {PAGE_SIZE_OPTIONS.map((size) => (
                <option key={size} value={String(size)}>
                  {size}
                </option>
              ))}
            </select>
          )}
        </Field>

        {/* The cards have no column headers to click, so the same sort is offered here. It sends exactly what a
            header click would (`sort` + `direction`) and restarts paging the same way. */}
        {cards ? (
          <Field id="cari-list-sort" label="Sıralama" className={styles.filterField}>
            {(control) => (
              <select
                {...control}
                className={styles.select}
                value={`${sort}:${direction}`}
                onChange={(event) => chooseCardSort(event.target.value)}
              >
                {CARD_SORT_OPTIONS.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            )}
          </Field>
        ) : null}

        {/* The less frequent filters stay one explicit step away, so the normal view is the search and the states.
            A real button: Tab reaches it, Enter and Space open it, and it says how many filters it holds. */}
        <Button
          type="button"
          variant="secondary"
          className={styles.moreToggle}
          aria-expanded={moreOpen}
          aria-controls={moreOpen ? 'cari-list-more-filters' : undefined}
          onClick={() => setMoreOpen((open) => !open)}
        >
          {addressFilters > 0 ? `Tüm filtreler (${addressFilters})` : 'Tüm filtreler'}
        </Button>

        {moreOpen ? (
          <div id="cari-list-more-filters" role="group" aria-labelledby="cari-list-more-heading" className={styles.morePanel}>
            <p id="cari-list-more-heading" className={styles.moreHeading}>Adres</p>
            <p className={styles.moreNote}>İl, ilçe ve adres türü aynı adres satırında birlikte aranır.</p>
            {/* Free text, because no city or district list is published: the server compares what is typed. */}
            <Field id="cari-list-address-city" label="İl" className={styles.filterField}>
              {(control) => (
                <input
                  {...control}
                  className={styles.input}
                  type="text"
                  autoComplete="off"
                  maxLength={ADDRESS_FILTER_MAX_LENGTH}
                  value={addressCity}
                  onChange={(event) => {
                    setAddressCity(event.target.value)
                    resetPaging()
                  }}
                />
              )}
            </Field>
            <Field id="cari-list-address-district" label="İlçe" className={styles.filterField}>
              {(control) => (
                <input
                  {...control}
                  className={styles.input}
                  type="text"
                  autoComplete="off"
                  maxLength={ADDRESS_FILTER_MAX_LENGTH}
                  value={addressDistrict}
                  onChange={(event) => {
                    setAddressDistrict(event.target.value)
                    resetPaging()
                  }}
                />
              )}
            </Field>
            <Field id="cari-list-address-type" label="Adres türü" className={styles.filterField}>
              {(control) => (
                <select
                  {...control}
                  className={styles.select}
                  value={addressType}
                  onChange={(event) => {
                    setAddressType(event.target.value as AddressTypeFilter | '')
                    resetPaging()
                  }}
                >
                  <option value="">Hepsi</option>
                  {ADDRESS_TYPE_FILTERS.map((type) => (
                    <option key={type} value={type}>
                      {ADDRESS_TYPE_LABEL[type]}
                    </option>
                  ))}
                </select>
              )}
            </Field>
          </div>
        ) : null}
      </div>

      {/*
        The legacy commercial classification (ILK_DILIM §4.1, §7).

        DEMOTED, not removed. The 10 September decision removes the mandatory
        commercial role, so a role filter presented as a peer of the search box
        would keep teaching the operator that classification is how you find a
        counterparty. The recorded 1..7 markers still exist and still deserve a
        way to be queried, so the surface stays — one fold away, and labelled as
        history.

        A native <details> rather than a bespoke toggle: the open/closed state, the
        keyboard behaviour and the screen-reader announcement all come from the
        element, and there is no way for our own aria-expanded to disagree with what
        is actually rendered.
      */}
      <details
        className={styles.legacy}
        open={legacyOpen}
        onToggle={(event) => setLegacyOpen(event.currentTarget.open)}
      >
        <summary className={styles.legacySummary}>{LEGACY_ROLE_FILTER_HEADING}</summary>
        <p className={styles.legacyNote}>
          Bu işaretler eski kayıtlardan gelir; ticari rol seçmek zorunlu değildir. Bir
          işaret seçtiğinizde, ticari rolü olmayan cariler listeden düşer.
        </p>
        <div className={styles.legacyControls}>
          <fieldset className={styles.roles}>
            <legend>Kayıtlı işaret</legend>
            {ROLE_OPTIONS.map((role) => (
              <label key={role}>
                <input
                  type="checkbox"
                  checked={roles.includes(role)}
                  onChange={() => toggleRole(role)}
                />
                {ROLE_LABEL[role]}
              </label>
            ))}
          </fieldset>

          {/* Only meaningful with 2+ roles — with one role `any` and `all` are the same
              query, so offering the choice would imply a distinction that does not exist. */}
          {roles.length > 1 ? (
            <Field id="cari-list-role-match" label="İşaret eşleşmesi" className={styles.filterField}>
              {(control) => (
                <select
                  {...control}
                  className={styles.select}
                  value={roleMatch}
                  onChange={(event) => {
                    setRoleMatch(event.target.value as RoleMatch)
                    resetPaging()
                  }}
                >
                  <option value="any">Herhangi biri</option>
                  <option value="all">Hepsi birden</option>
                </select>
              )}
            </Field>
          ) : null}
        </div>
      </details>

      {/* The way OUT of a narrowed list, and the way to see what narrowed it. Rendered
          only when something is actually applied, so an untouched screen carries no
          control that would do nothing. */}
      {filterActive ? (
        <div className={styles.activeFilters}>
          <span className={styles.activeFiltersLabel}>Etkin filtreler:</span>
          <ul className={styles.chips}>
            {filters.map((filter) => (
              <li key={filter.key} className={styles.chip}>
                <span>{filter.label}</span>
                {/* Named by what it removes; the cross is only its drawing. */}
                <button
                  type="button"
                  className={styles.chipRemove}
                  aria-label={`${filter.label} filtresini kaldır`}
                  onClick={() => clearFilter(filter.key)}
                >
                  <span aria-hidden="true">×</span>
                </button>
              </li>
            ))}
          </ul>
          <Button type="button" variant="secondary" size="sm" className={styles.clear} onClick={clearFilters}>
            Filtreleri temizle
          </Button>
        </div>
      ) : null}

      {contractRefusal ? (
        <div className={styles.contractRefusal} role="alert" data-state="client-contract">
          <p className={styles.contractRefusalTitle}>{CONTRACT_REFUSAL_TITLE}</p>
          <p>{CONTRACT_REFUSAL_DETAIL}</p>
        </div>
      ) : (state.kind !== 'ready' && !continuationFailed) || crossPageDuplicate ? (
        <StateBlock
          state={crossPageDuplicate ? { kind: 'malformed-response' } : state}
          subject="cari listesi"
          onRetry={() => {
            resetPaging()
            void query.refetch()
          }}
        />
      ) : items.length === 0 ? (
        /**
         * `keepPreviousData` hands back the PREVIOUS page while the new query is in
         * flight, so an empty result that is still being replaced is not evidence
         * about the filters now on screen. Labelling it anyway produced a real wrong
         * message: clearing the last filter showed "Kayıt yok — bu görünümde henüz
         * kayıt yok" over a company that has counterparties, for as long as the
         * refetch took. Say what is true instead: this is still loading.
         */
        query.isPlaceholderData ? (
          <StateBlock state={{ kind: 'initial-loading' }} subject="cari listesi" />
        ) : (
          <StateBlock
            state={{ kind: filterActive ? 'empty-filtered' : 'empty-no-data' }}
            subject="cari"
          />
        )
      ) : (
        <>
          {/* The total and WHAT IT COVERS, together (§8.7/65), right above the rows it counts.

              A bare "128 kayıt" over a filtered, authorization-scoped read invites the one reading we are not
              entitled to offer — "this company has 128 counterparties". The scope sentence is not decoration; it
              is the difference between a number and a claim.

              `totalCount` is carried as a STRING all the way here: it is an int64 that can exceed the JS safe
              range, and it is displayed, never math'd. That is also why "loaded" is stated separately instead of
              being subtracted from it. */}
          <p id="cari-list-count" className={styles.count} data-testid="cari-list-count">
            <span className={styles.countValue}>
              {page?.totalCount != null ? `${page.totalCount} kayıt` : `${items.length} kayıt yüklendi`}
            </span>
            {page?.totalCount != null && items.length > 0 ? (
              <span className={styles.countLoaded}>{` · ${items.length} tanesi yüklendi`}</span>
            ) : null}
            {page?.countScope != null && COUNT_SCOPE_LABEL[page.countScope] !== undefined ? (
              <span className={styles.countScope}>{COUNT_SCOPE_LABEL[page.countScope]}</span>
            ) : null}
          </p>
          <CariListExport companyId={activeCompanyId} view={view} />

          {/* The rows below are the last VALIDATED set. While a refetch is in flight (filter change, or a
              continuation page) that is a fact the user is entitled to, not a detail to hide behind
              unchanged-looking content — hence aria-busy on the table and on the card list. */}
          {cards ? (
            /* Phone: one card per counterparty, every fact labelled, in the table's order. Nothing is cut — a long
               legal name wraps for as many lines as it needs. */
            <ul
              className={styles.cards}
              aria-label="Cari listesi"
              aria-describedby="cari-list-count"
              aria-busy={busy}
              data-testid="cari-list-cards"
            >
              {items.map((item) => (
                <li key={item.id} className={styles.card} data-party-id={item.id} data-inactive={!item.isActive ? 'true' : undefined}>
                  <div className={styles.cardHead}>
                    {codeCell(item)}
                    <span className={styles.cardKind}>{KIND_LABEL[item.kind]}</span>
                  </div>
                  <div className={styles.cardName}>{nameCell(item)}</div>
                  <dl className={styles.cardFacts}>
                    <div>
                      <dt>Taraf durumu</dt>
                      <dd>{partyStateCell(item)}</dd>
                    </div>
                    <div>
                      <dt>Şirket hesabı durumu</dt>
                      <dd>{accountStateCell(item)}</dd>
                    </div>
                    <div className={styles.wide}>
                      <dt>{LEGACY_ROLE_HEADING}</dt>
                      <dd>{rolesCell(item)}</dd>
                    </div>
                  </dl>
                </li>
              ))}
            </ul>
          ) : (
            /* Six columns do not always fit. The TABLE may scroll sideways; the PAGE must not (WCAG 1.4.10). The
               scroll lives on this labelled region, and `tabindex=0` makes it reachable by keyboard — otherwise the
               off-screen columns are mouse-only. The code column stays pinned while it scrolls. */
            <div
              ref={tableHostRef}
              className={styles.tableScroll}
              // eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex
              tabIndex={0}
              role="region"
              aria-label="Cari listesi tablosu"
              aria-describedby="cari-list-count"
            >
              <DataTable
                label="Cari listesi"
                columns={columns}
                rows={items}
                rowKey={(item) => item.id}
                rowAttributes={(item): { [name: `data-${string}`]: string } =>
                  item.isActive ? {} : { 'data-inactive': 'true' }
                }
              />
            </div>
          )}

          {continuationFailed ? (
            /* Scoped to the continuation, not the list. Retry re-issues the SAME
               cursor request — it does not reset paging, so the rows above stay
               exactly where they are. */
            <div className={styles.continuationError} role="alert">
              <span>Daha fazla kayıt yüklenemedi; mevcut kayıtlar korunuyor.</span>
              <Button type="button" variant="secondary" size="sm" onClick={() => void query.refetch()} disabled={query.isFetching}>
                {query.isFetching ? 'Yükleniyor…' : 'Tekrar dene'}
              </Button>
            </div>
          ) : page?.hasMore ? (
            <Button
              type="button"
              variant="secondary"
              className={styles.more}
              onClick={loadMore}
              disabled={query.isFetching}
            >
              {query.isFetching ? 'Yükleniyor…' : 'Daha fazla yükle'}
            </Button>
          ) : null}
        </>
      )}
    </section>
  )
}
