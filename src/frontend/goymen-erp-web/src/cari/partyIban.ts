/**
 * FNS-D121 cari IBAN list — wire contract and strict decoders (exact key sets, fail-closed null). IBANs are Confidential
 * personal data (AI-D42); the screen shows them only to a reader the server allowed.
 */
export interface PartyIbanView {
  readonly id: string
  readonly companyId: string
  readonly partyId: string
  readonly iban: string
  readonly bankName: string
  readonly description: string | null
  readonly isActive: boolean
  readonly version: string
  readonly addedBy: string
  readonly addedAtUtc: string
  readonly deactivatedBy: string | null
  readonly deactivatedAtUtc: string | null
  readonly deactivationReason: string | null
}
/**
 * KIM-D64 / CARI-DEC-004 (AG-034): a request to add or deactivate an IBAN. Pending at version 1; decided once (version 2) by
 * another person. A pending add is not on the list; a pending deactivation leaves the IBAN active.
 */
export type PartyIbanChangeAction = 'Add' | 'Deactivate'
export type PartyIbanChangeStatus = 'Pending' | 'Approved' | 'Rejected'
export interface PartyIbanChangeRequest {
  readonly id: string
  readonly companyId: string
  readonly partyId: string
  readonly action: PartyIbanChangeAction
  readonly ibanId: string
  readonly iban: string
  readonly bankName: string
  readonly description: string | null
  readonly reason: string | null
  readonly status: PartyIbanChangeStatus
  readonly version: string
  readonly requestedBy: string
  readonly requestedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionNote: string | null
}
export interface PartyIbanList {
  readonly companyId: string
  readonly partyId: string
  readonly ibans: readonly PartyIbanView[]
  readonly requests: readonly PartyIbanChangeRequest[]
}
export type PartyIbanOutcome = 'Unavailable' | 'Denied' | 'NotFound' | 'ValidationFailed' | 'VersionConflict' | 'IdempotencyConflict' | 'Succeeded'
export interface PartyIbanCommandResult {
  readonly outcome: PartyIbanOutcome
  readonly resource: PartyIbanView | null
  readonly code: string | null
  readonly replayed: boolean
  readonly request: PartyIbanChangeRequest | null
}

const VIEW_KEYS = ['id', 'companyId', 'partyId', 'iban', 'bankName', 'description', 'isActive', 'version', 'addedBy', 'addedAtUtc',
  'deactivatedBy', 'deactivatedAtUtc', 'deactivationReason'] as const
const REQUEST_KEYS = ['id', 'companyId', 'partyId', 'action', 'ibanId', 'iban', 'bankName', 'description', 'reason', 'status',
  'version', 'requestedBy', 'requestedAtUtc', 'decidedBy', 'decidedAtUtc', 'decisionNote'] as const
const OUTCOMES: readonly PartyIbanOutcome[] = ['Unavailable', 'Denied', 'NotFound', 'ValidationFailed', 'VersionConflict', 'IdempotencyConflict', 'Succeeded']
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const rec = (v: unknown): Record<string, unknown> | null => typeof v === 'object' && v !== null && !Array.isArray(v) ? v as Record<string, unknown> : null
const exact = (v: Record<string, unknown>, keys: readonly string[]) => Object.keys(v).length === keys.length && keys.every((k) => Object.hasOwn(v, k))
const id = (v: unknown): v is string => typeof v === 'string' && UUID.test(v) && v !== '00000000-0000-0000-0000-000000000000'
const text = (v: unknown): v is string => typeof v === 'string' && v.length > 0 && v.trim() === v
const instant = (v: unknown): v is string => typeof v === 'string' && v.length <= 64 && !Number.isNaN(Date.parse(v)) && /[Zz]|[+-]\d{2}:\d{2}$/.test(v)

/**
 * FNS-D122: an IBAN's ISO 13616 shape and check digits — two-letter country, two digits, 15..34 upper-case letters/digits,
 * mod-97 = 1; a Turkish IBAN keeps TR + 24 digits (FNS-D121). The per-country length table is the server's alone
 * (IbanRegistryV1): an unknown country or a wrong length is answered by the server with its own code, never guessed here.
 */
export function isIbanShape(value: string): boolean {
  if (!/^[A-Z]{2}\d{2}[A-Z0-9]{11,30}$/.test(value)) return false
  if (value.startsWith('TR') && !/^TR\d{24}$/.test(value)) return false
  const moved = value.slice(4) + value.slice(0, 4)
  let remainder = 0
  for (const char of moved) {
    const digits = /\d/.test(char) ? char : String(char.charCodeAt(0) - 55)
    for (const digit of digits) remainder = (remainder * 10 + Number(digit)) % 97
  }
  return remainder === 1
}

/** FNS-D121 shell controls inside C-03; listing them grants nothing (the server snapshot decides). */
export const PARTY_IBAN_CAPABILITY = {
  read: 'cari.party-ibans.read',
  manage: 'cari.party-ibans.manage',
  /** AG-034 (KIM-D64): approve or reject another person's pending IBAN request. */
  approve: 'cari.party-ibans.approve',
} as const

export const normalizeIban = (value: string) => value.replace(/[\s-]/g, '').toUpperCase()
export const groupIban = (value: string) => value.replace(/(.{4})/g, '$1 ').trim()

export function decodePartyIban(value: unknown, companyId: string, partyId: string): PartyIbanView | null {
  const v = rec(value)
  if (v === null || !exact(v, VIEW_KEYS) || !id(v.id) || v.companyId !== companyId || v.partyId !== partyId
    || typeof v.iban !== 'string' || !isIbanShape(v.iban) || !text(v.bankName) || (v.description !== null && !text(v.description))
    || typeof v.isActive !== 'boolean' || !text(v.addedBy) || !instant(v.addedAtUtc)) return null
  if (v.isActive ? v.version !== '1' || v.deactivatedBy !== null || v.deactivatedAtUtc !== null || v.deactivationReason !== null
    : v.version !== '2' || !text(v.deactivatedBy) || !instant(v.deactivatedAtUtc) || !text(v.deactivationReason)) return null
  return v as unknown as PartyIbanView
}

export function decodePartyIbanChangeRequest(value: unknown, companyId: string, partyId: string): PartyIbanChangeRequest | null {
  const v = rec(value)
  if (v === null || !exact(v, REQUEST_KEYS) || !id(v.id) || v.companyId !== companyId || v.partyId !== partyId || !id(v.ibanId)
    || (v.action !== 'Add' && v.action !== 'Deactivate') || typeof v.iban !== 'string' || !isIbanShape(v.iban)
    || !text(v.bankName) || (v.description !== null && !text(v.description)) || !text(v.requestedBy) || !instant(v.requestedAtUtc))
    return null
  if (v.action === 'Deactivate' ? !text(v.reason) : v.reason !== null) return null
  if (v.status === 'Pending') {
    if (v.version !== '1' || v.decidedBy !== null || v.decidedAtUtc !== null || v.decisionNote !== null) return null
  } else if (v.status === 'Approved' || v.status === 'Rejected') {
    // KIM-D64: a decision is never the requester's; a rejection carries its note.
    if (v.version !== '2' || !text(v.decidedBy) || v.decidedBy === v.requestedBy || !instant(v.decidedAtUtc)
      || (v.decisionNote !== null && !text(v.decisionNote)) || (v.status === 'Rejected' && v.decisionNote === null)) return null
  } else return null
  return v as unknown as PartyIbanChangeRequest
}

export function decodePartyIbanList(value: unknown, companyId: string, partyId: string): PartyIbanList | null {
  const v = rec(value)
  if (v === null || !exact(v, ['companyId', 'partyId', 'ibans', 'requests']) || v.companyId !== companyId || v.partyId !== partyId
    || !Array.isArray(v.ibans) || !Array.isArray(v.requests)) return null
  const rows = v.ibans.map((row) => decodePartyIban(row, companyId, partyId))
  if (rows.some((row) => row === null) || new Set(rows.map((row) => row?.id)).size !== rows.length) return null
  const requests = v.requests.map((row) => decodePartyIbanChangeRequest(row, companyId, partyId))
  if (requests.some((row) => row === null) || new Set(requests.map((row) => row?.id)).size !== requests.length) return null
  return { companyId, partyId, ibans: rows as PartyIbanView[], requests: requests as PartyIbanChangeRequest[] }
}

export function decodePartyIbanCommandResult(value: unknown, companyId: string, partyId: string): PartyIbanCommandResult | null {
  const v = rec(value)
  if (v === null || !exact(v, ['outcome', 'resource', 'code', 'replayed', 'request']) || !OUTCOMES.includes(v.outcome as PartyIbanOutcome)
    || typeof v.replayed !== 'boolean' || (v.code !== null && !text(v.code))) return null
  const resource = v.resource === null ? null : decodePartyIban(v.resource, companyId, partyId)
  if (v.resource !== null && resource === null) return null
  const request = v.request === null ? null : decodePartyIbanChangeRequest(v.request, companyId, partyId)
  if (v.request !== null && request === null) return null
  // KIM-D64: a successful add or deactivation answers its request; a decision answers its request and (approval) the IBAN.
  if ((v.outcome === 'Succeeded') !== (request !== null) || (resource !== null && request === null)) return null
  return { outcome: v.outcome as PartyIbanOutcome, resource, code: v.code as string | null, replayed: v.replayed, request }
}
