/**
 * Wire-level guards shared by the Cari decoders that landed with the C-02 create
 * and CARI-LINK slice (mutationContract.ts, candidateContract.ts).
 *
 * The list and detail decoders keep their own private copies on purpose: they
 * were accepted as-is and this slice does not edit them. Anything here mirrors
 * those copies exactly — same UUID rule, same lossless-version rule, same role
 * flag range — so a later consolidation is a move, not a behaviour change.
 */

export const UUID_RE = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/
export const NIL_UUID = '00000000-0000-0000-0000-000000000000'

/** Int64.MaxValue is 19 digits; the contract pins `maxLength: 19`. */
export const MAX_VERSION_DIGITS = 19

/**
 * Int64.MaxValue itself, as the decimal string the contract pins
 * (`1..9223372036854775807`).
 *
 * The digit count alone is not the bound: `9223372036854775808` is also 19 digits and
 * is one past the largest value an Int64 can hold, so a length-only guard accepted a
 * token the server can never have issued — as a decoded version, as a child version,
 * and as the fence on a write.
 */
export const INT64_MAX_DECIMAL = '9223372036854775807'

/** Customer | Supplier | Tolling. KIM-D114: the former Service bit (8) is unknown. */
export const ALL_ROLE_FLAGS = 1 | 2 | 4

export function isBoundUuid(value: unknown): value is string {
  return typeof value === 'string' && UUID_RE.test(value) && value !== NIL_UUID
}

export function isNonEmptyString(value: unknown, max: number): value is string {
  return typeof value === 'string' && value.trim().length > 0 && value.length <= max
}

export function isSafeIntish(value: unknown): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value)
}

/**
 * An int64 row version on the wire: a decimal STRING, no leading zeros, at most
 * 19 digits (contract pattern ^[1-9][0-9]*$). A JSON number is rejected — the
 * server moved to a string precisely because a version past 2^53 cannot survive
 * an IEEE-754 double, and a silently rounded concurrency token is worse than a
 * rejected response. The token is carried verbatim and never parsed.
 */
export function isLosslessVersion(value: unknown): value is string {
  if (typeof value !== 'string') return false
  if (!/^[1-9][0-9]*$/.test(value)) return false
  if (value.length > MAX_VERSION_DIGITS) return false
  /**
   * At the full width the value has to be compared, not just counted. Both operands are
   * the same length and hold only digits, so a lexicographic comparison IS the numeric
   * one — and doing it this way keeps the token unparsed, which is the whole point of
   * carrying it as a string.
   */
  return value.length < MAX_VERSION_DIGITS || value <= INT64_MAX_DECIMAL
}

/**
 * Role flags inside the declared response range: a required integer 0..7.
 *
 * `0` is VALID and means "no commercial classification" — the 10 September decision
 * removed the mandatory trade role, and the accepted contract (PR #230 `080e7a1`)
 * pins `PartyRole` in every account projection (0..7 since KIM-D114 removed the Service bit 8). `7` is
 * valid too: it is the value adjacent to the first REJECTED one, so it is the end where an off-by-one
 * hides.
 *
 * Rejecting `0` here was not a display bug. It ran through `mutationContract` and
 * `candidateContract`, so a role-less create returned 201 and the SCREEN reported a
 * malformed response: the write succeeded and the user was told it had not.
 *
 * What does NOT relax, because the request being permissive says nothing about the
 * response: `null`, a missing property, a string, a fraction, a negative and any
 * unknown bit are all still rejected. There is no fallback that reads them as 0 —
 * a guessed 0 is a claim about the record we are not entitled to make.
 */
export function isKnownRoleFlags(value: unknown): value is number {
  return (
    isSafeIntish(value) &&
    value >= 0 &&
    value <= ALL_ROLE_FLAGS &&
    (value & ~ALL_ROLE_FLAGS) === 0
  )
}
