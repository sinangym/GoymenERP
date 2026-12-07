/**
 * Counterparty (Cari) list contract — runtime decoding and validation.
 *
 * Mirrors the merged backend contract `GetCounterpartiesV1`
 * (`contracts/openapi/goymen-erp-v1.json`, PR #141).
 *
 * WHY THIS SURVIVES THE GENERATED CLIENT (Issue #122): a generated client gives
 * compile-time types. It does NOT validate a response at runtime. Codex #139/#145
 * review asks for exactly that: reject a malformed page instead of letting an
 * out-of-range enum, a duplicate id or an inconsistent cursor reach the screen.
 * When the generated client lands, the `interface`s below are replaced by generated
 * types; the decoders stay.
 */

/** `PartyKind` is an integer on the wire: 1 = LegalEntity, 2 = NaturalPerson. */
export const PARTY_KIND = { LegalEntity: 1, NaturalPerson: 2 } as const
export type PartyKind = (typeof PARTY_KIND)[keyof typeof PARTY_KIND]

/**
 * `PartyRole` is a BIT FLAG integer (1|2|4, max 7) — one account can carry several
 * roles at once. Codex #145 review: there is NOT a separate account row per role for
 * the same (CompanyId, PartyId); it is one account with combined flags.
 *
 * `0` carries no bit and means "no commercial classification". As of the 10 September
 * decision that is an ordinary account, not an unfinished one.
 *
 * KIM-D114 (Sinan, 5 Aralık 2026): the Hizmet (Service, 8) role is removed. A service bought makes the party a
 * Tedarikçi, a service sold a Müşteri; the bit 8 is an unknown bit and is rejected like any other.
 */
export const PARTY_ROLE_FLAG = {
  Customer: 1,
  Supplier: 2,
  Tolling: 4,
} as const
export type PartyRoleName = keyof typeof PARTY_ROLE_FLAG
const ALL_ROLE_FLAGS = 1 | 2 | 4

/**
 * KIM-D103/KIM-D104 (Sinan, 4 Aralık 2026): Fason names the kind of trade, not who invoices whom. The invoice direction
 * (Mikro 120 sales code or 320 purchase code) comes from Müşteri and Tedarikçi, so a role set with Fason also carries
 * Müşteri and/or Tedarikçi. No role at all stays valid. The server enforces the same rule (`direction_role_required`);
 * this is early feedback.
 */
export function lacksDirectionRole(flags: number): boolean {
  const tradeKind = PARTY_ROLE_FLAG.Tolling
  const direction = PARTY_ROLE_FLAG.Customer | PARTY_ROLE_FLAG.Supplier
  return (flags & tradeKind) !== 0 && (flags & direction) === 0
}

/**
 * Decompose the flag integer into role names. Order is stable (declaration order).
 * `0` yields an empty list — see `roleText.ts` for how a view is allowed to say that.
 */
export function rolesFromFlags(flags: number): PartyRoleName[] {
  return (Object.keys(PARTY_ROLE_FLAG) as PartyRoleName[]).filter(
    (name) => (flags & PARTY_ROLE_FLAG[name]) !== 0,
  )
}

export interface CounterpartyListAccount {
  readonly id: string
  readonly companyId: string
  /** Combined role flags. Use `rolesFromFlags` — never re-derive role names in a view. */
  readonly roles: number
  readonly isActive: boolean
  /** int64 — kept as string is unnecessary here (row version fits), but never math'd on. */
  readonly version: number
}

export interface CounterpartyListItem {
  readonly id: string
  readonly code: string
  readonly kind: PartyKind
  readonly legalName: string
  readonly tradeName: string | null
  /**
   * GLOBAL Party active state. Distinct from `CounterpartyListAccount.isActive`, which
   * is the account state inside one company (Codex #145 review). A view must not
   * collapse the two into a single "Aktif/Pasif" label.
   */
  readonly isActive: boolean
  readonly version: number
  readonly companyAccounts: readonly CounterpartyListAccount[]
}

export interface CounterpartyPage {
  readonly items: readonly CounterpartyListItem[]
  readonly nextCursor: string | null
  readonly hasMore: boolean
  /**
   * int64 that may exceed the JS safe-integer range, so the contract allows a string.
   * Kept verbatim as a string for display; never parsed into a `number`.
   */
  readonly totalCount: string | null
  readonly countScope: string | null
}

const UUID_RE = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/
const NIL_UUID = '00000000-0000-0000-0000-000000000000'

function isBoundUuid(value: unknown): value is string {
  return typeof value === 'string' && UUID_RE.test(value) && value !== NIL_UUID
}

function isNonEmptyString(value: unknown, max: number): value is string {
  return typeof value === 'string' && value.trim().length > 0 && value.length <= max
}

function isSafeIntish(value: unknown): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value)
}

/**
 * The only count scope the C-01 slice accepts (JIT spec §3.6). A count must never be
 * read as "all parties" — it is always filtered, authorized and visible-only.
 */
export const COUNT_SCOPE_FILTERED_AUTHORIZED = 'filtered-authorized-visible-parties'

/**
 * `totalCount` arrives as int64, string or null; normalise to a display string.
 * `undefined` is NOT null here — the property is required, so its absence is drift.
 */
function decodeTotalCount(value: unknown): { ok: true; value: string | null } | { ok: false } {
  if (value === null) return { ok: true, value: null }
  if (typeof value === 'number') {
    return Number.isSafeInteger(value) && value >= 0
      ? { ok: true, value: String(value) }
      : { ok: false }
  }
  if (typeof value === 'string' && /^(?:0|[1-9]\d*)$/.test(value)) {
    return { ok: true, value }
  }
  return { ok: false }
}

function decodeAccount(raw: unknown): CounterpartyListAccount | null {
  if (typeof raw !== 'object' || raw === null) return null
  const a = raw as Record<string, unknown>
  if (!isBoundUuid(a.id) || !isBoundUuid(a.companyId)) return null
  /**
   * Flags must be inside the declared range and carry no unknown bit.
   *
   * `0` is VALID and means "no commercial classification" (SINAN_KARARLARI_2026-09-10
   * §2, ILK_DILIM §3.1/§4.1). It used to be rejected, which made an ordinary
   * role-less counterparty poison the WHOLE page — one such record and the operator
   * saw `malformed-response` instead of a list.
   *
   * This is the forward-compatible consumer read ILK_DILIM §6 asks for FIRST: every
   * live consumer must be able to read `0` alongside the legacy 1..7 before any
   * role-less record can be written. The accepted wire contract still pins
   * `PartyRole minimum: 1`, so today this decoder accepts a value the server cannot
   * yet emit — that is the point of the ordering, not a gap in it.
   *
   * What does NOT relax: unknown bits, negatives, non-integers and the company
   * binding are all still rejected (§7). Moving one bound is not loosening the rest.
   */
  if (!isSafeIntish(a.roles) || a.roles < 0 || a.roles > ALL_ROLE_FLAGS) return null
  if ((a.roles & ~ALL_ROLE_FLAGS) !== 0) return null
  if (typeof a.isActive !== 'boolean') return null
  if (!isSafeIntish(a.version) || a.version < 0) return null
  return {
    id: a.id,
    companyId: a.companyId,
    roles: a.roles,
    isActive: a.isActive,
    version: a.version,
  }
}

/**
 * How the page must bind to the caller's company context (JIT spec §3.5).
 *
 * `single` is the C-01 slice: every Party must expose EXACTLY ONE account and it must
 * be the active company's. Zero accounts, a foreign company's account or a duplicate
 * for the selected company means the server returned something the shell must not
 * render — the whole page is rejected rather than filtered down, because a filtered
 * view would silently hide the fact that foreign data arrived.
 */
export type CounterpartyBinding =
  | { readonly mode: 'single'; readonly activeCompanyId: string }
  | { readonly mode: 'group' }

function decodeItem(raw: unknown, binding: CounterpartyBinding): CounterpartyListItem | null {
  if (typeof raw !== 'object' || raw === null) return null
  const i = raw as Record<string, unknown>
  if (!isBoundUuid(i.id)) return null
  if (!isNonEmptyString(i.code, 64)) return null
  if (i.kind !== PARTY_KIND.LegalEntity && i.kind !== PARTY_KIND.NaturalPerson) return null
  if (!isNonEmptyString(i.legalName, 250)) return null
  if (i.tradeName !== null && typeof i.tradeName !== 'string') return null
  if (typeof i.isActive !== 'boolean') return null
  if (!isSafeIntish(i.version) || i.version < 0) return null
  if (!Array.isArray(i.companyAccounts)) return null

  const accounts: CounterpartyListAccount[] = []
  const seenAccountIds = new Set<string>()
  const seenCompanyIds = new Set<string>()
  for (const rawAccount of i.companyAccounts) {
    const account = decodeAccount(rawAccount)
    if (account === null) return null
    // A party cannot hold two accounts in the same company, nor a duplicate account id.
    if (seenAccountIds.has(account.id) || seenCompanyIds.has(account.companyId)) return null
    seenAccountIds.add(account.id)
    seenCompanyIds.add(account.companyId)
    accounts.push(account)
  }

  if (binding.mode === 'single') {
    // Exactly one account, and it is the active company's. A foreign account here is a
    // leak, not a row to filter out.
    if (accounts.length !== 1) return null
    if (accounts[0].companyId !== binding.activeCompanyId) return null
  }

  return {
    id: i.id,
    code: i.code,
    kind: i.kind,
    legalName: i.legalName,
    tradeName: (i.tradeName as string | null) ?? null,
    isActive: i.isActive,
    version: i.version,
    companyAccounts: accounts,
  }
}

/**
 * Decode a `CounterpartyPage`. Returns null when ANYTHING is off — the caller maps
 * that to the `malformed-response` view state (fail-closed). Partial pages are never
 * returned: one bad row rejects the whole page rather than silently hiding a record.
 */
export function decodeCounterpartyPage(
  raw: unknown,
  binding: CounterpartyBinding,
  /** Whether the request carried `includeCount=true`. Binds the response to the ask. */
  countRequested = false,
): CounterpartyPage | null {
  if (typeof raw !== 'object' || raw === null) return null
  const p = raw as Record<string, unknown>
  if (!Array.isArray(p.items)) return null
  if (typeof p.hasMore !== 'boolean') return null
  if (p.nextCursor !== null && !isNonEmptyString(p.nextCursor, 4096)) return null

  // Both count fields are REQUIRED by the contract. An absent property is contract
  // drift, not an implicit null — normalising it away would silently accept a server
  // that stopped sending them (Codex/ChatGPT #147 P1-1).
  if (!Object.hasOwn(p, 'totalCount') || !Object.hasOwn(p, 'countScope')) return null

  const total = decodeTotalCount(p.totalCount)
  if (!total.ok) return null

  // JIT spec §3.6: count and scope travel together or not at all. A count without a
  // scope could be read as "all parties"; a scope without a count, or an unknown scope,
  // means we do not know what the number means.
  const scope = p.countScope
  if (total.value === null) {
    if (scope !== null) return null
  } else {
    if (scope !== COUNT_SCOPE_FILTERED_AUTHORIZED) return null
  }

  // ...and it must answer the question we asked. `includeCount=false` means the server
  // must not volunteer a number; one that arrives anyway counted something we never
  // specified, so we cannot label it.
  if (!countRequested && total.value !== null) return null

  // hasMore <-> nextCursor must agree; an inconsistent pair means we cannot page safely.
  if (p.hasMore && p.nextCursor === null) return null
  if (!p.hasMore && p.nextCursor !== null) return null

  const items: CounterpartyListItem[] = []
  const seenIds = new Set<string>()
  for (const rawItem of p.items) {
    const item = decodeItem(rawItem, binding)
    if (item === null) return null
    if (seenIds.has(item.id)) return null
    seenIds.add(item.id)
    items.push(item)
  }

  return {
    items,
    nextCursor: (p.nextCursor as string | null) ?? null,
    hasMore: p.hasMore,
    totalCount: total.value,
    countScope: total.value === null ? null : COUNT_SCOPE_FILTERED_AUTHORIZED,
  }
}

/**
 * Stable ProblemDetails codes (`ErpOpenApiContract.KnownProblemCodePattern`). UI
 * branches on `code` only — never on the localized `title`/`detail`.
 */
export const PROBLEM_CODE = {
  invalidCursor: 'invalid_cursor',
  /**
   * The client-contract gate (PR #230 `080e7a1`). `required` means this exchange
   * needed the `X-ERP-Counterparty-Contract` declaration and did not carry one;
   * `unsupported` means the declaration was empty, duplicated, combined or unknown.
   *
   * Both arrive as `409`, which is why they must be branched on by CODE: the generic
   * conflict message — "the record changed, review the difference" — is false for
   * them and would send the user looking for an edit that never happened.
   */
  clientContractRequired: 'client_contract_required',
  clientContractUnsupported: 'client_contract_unsupported',
  validationFailed: 'validation_failed',
  forbidden: 'forbidden',
  notFound: 'not_found',
  authenticationRequired: 'authentication_required',
  companyContextInvalid: 'company_context_invalid',
  serviceUnavailable: 'service_unavailable',
  internalError: 'internal_error',
  // Command (write) codes — C-02 create and CARI-LINK (spec §5, §8; OpenAPI
  // `x-erp-problem-codes`). Same rule: the UI branches on the code, never on text.
  // Transferred verbatim with the d46 sources; only the surrounding file is merged.
  commandMetadataInvalid: 'command_metadata_invalid',
  correlationMetadataInvalid: 'correlation_metadata_invalid',
  idempotencyConflict: 'idempotency_conflict',
  alreadyLinked: 'already_linked',
  /**
   * KIM-D104: create and link refuse Fason without Müşteri/Tedarikçi (400). Branched on by code so the screen
   * names the role to add instead of the generic validation text.
   */
  directionRoleRequired: 'direction_role_required',
  /**
   * The versioned-update fence. Already in the accepted contract on
   * `SetCounterpartyCompanyAccountActiveStateV1` (409 `x-erp-problem-codes`), and
   * on the card's contact-information update while that is still a Backend draft.
   *
   * Branched on by CODE for the same reason the two client-contract refusals are:
   * three different things arrive as 409 and the recovery is different for each. An
   * `idempotency_conflict` says this key was already spent on a different request; a
   * `version_conflict` says the record moved under the editor. Only the second one
   * is fixed by reading again, and neither is fixed by resending.
   */
  versionConflict: 'version_conflict',
  /**
   * ALS-D99: the account's deactivation warning (open balance / open documents, or a line the owner could not
   * answer) needs acknowledgement and the deactivation did not carry it. 422, never stored: the same attempt
   * resent WITH the acknowledgement is a new request the server evaluates afresh.
   */
  deactivationWarningAcknowledgementRequired: 'deactivation_warning_acknowledgement_required',
  /**
   * KIM-D72: the Mikro code is already held by another Cari account of the same company. A STORED terminal 409 of the
   * integration code command, so it is known here: only a known code lets the transport verify a lost answer's replay.
   */
  integrationCodeTaken: 'integration_code_taken',
} as const

export type ProblemCode = (typeof PROBLEM_CODE)[keyof typeof PROBLEM_CODE]

const KNOWN_PROBLEM_CODES = new Set<string>(Object.values(PROBLEM_CODE))

/** Extract the stable machine code from a ProblemDetails body, or null. */
export function problemCodeOf(raw: unknown): ProblemCode | null {
  if (typeof raw !== 'object' || raw === null) return null
  const code = (raw as Record<string, unknown>).code
  return typeof code === 'string' && KNOWN_PROBLEM_CODES.has(code) ? (code as ProblemCode) : null
}
