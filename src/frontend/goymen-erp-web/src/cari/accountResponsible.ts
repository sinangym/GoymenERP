/**
 * AG-046 — the responsible person of the Cari card's selected-company account.
 *
 * Mirrors `CounterpartyAccountResponsibleView` and `CounterpartyResponsibleCandidateList` (operations
 * `GetCounterpartyAccountResponsibleV1`, `SearchCounterpartyResponsibleCandidatesV1`,
 * `AssignCounterpartyAccountResponsibleV1`). The field feeds the list's "Kendi carilerim" filter; it never decides who
 * sees a card. The decoders are strict: an unknown shape is `null`, never a partly trusted object.
 */

import { putVersionedCommand, type CommandContext, type CommandOutcome } from './commandApi'
import { GROUP_PROBLEM_CODE } from './customerGroup'
import { getJson, type GroupReadOutcome } from './customerGroupApi'
import { isBoundUuid, isLosslessVersion } from './wireGuards'

export interface ResponsiblePerson {
  readonly userId: string
  /** Both null when the server could not read the user directory; never shown as "active" then. */
  readonly displayName: string | null
  readonly isActiveInCompany: boolean | null
}

export interface AccountResponsible {
  readonly version: string
  readonly responsible: ResponsiblePerson | null
  readonly viewer: { readonly canAssign: boolean }
}

export interface ResponsibleCandidate {
  readonly userId: string
  readonly displayName: string
}

export interface ResponsibleCandidates {
  readonly items: readonly ResponsibleCandidate[]
  readonly hasMore: boolean
}

const isObject = (raw: unknown): raw is Record<string, unknown> => typeof raw === 'object' && raw !== null
const isName = (raw: unknown): raw is string => typeof raw === 'string' && raw.trim().length > 0

function decodePerson(raw: unknown): ResponsiblePerson | null {
  if (!isObject(raw) || !isBoundUuid(raw.userId)) return null
  if (raw.displayName === null && raw.isActiveInCompany === null) {
    return { userId: raw.userId, displayName: null, isActiveInCompany: null }
  }
  return isName(raw.displayName) && typeof raw.isActiveInCompany === 'boolean'
    ? { userId: raw.userId, displayName: raw.displayName, isActiveInCompany: raw.isActiveInCompany }
    : null
}

/** The answer must be for the party and company the request named. */
export function decodeAccountResponsible(
  raw: unknown,
  expected: { readonly partyId: string; readonly companyId: string },
): AccountResponsible | null {
  if (
    !isObject(raw) ||
    raw.partyId !== expected.partyId ||
    raw.companyId !== expected.companyId ||
    !isBoundUuid(raw.accountId) ||
    !isLosslessVersion(raw.version) ||
    typeof raw.accountIsActive !== 'boolean' ||
    !isObject(raw.viewer) ||
    typeof raw.viewer.canAssign !== 'boolean'
  ) {
    return null
  }
  const responsible = raw.responsible === null ? null : decodePerson(raw.responsible)
  if (raw.responsible !== null && responsible === null) return null
  return { version: raw.version, responsible, viewer: { canAssign: raw.viewer.canAssign } }
}

export function decodeResponsibleCandidates(raw: unknown): ResponsibleCandidates | null {
  if (!isObject(raw) || !Array.isArray(raw.items) || typeof raw.hasMore !== 'boolean') return null
  const items: ResponsibleCandidate[] = []
  const ids = new Set<string>()
  for (const item of raw.items as unknown[]) {
    if (!isObject(item) || !isBoundUuid(item.userId) || !isName(item.displayName) || ids.has(item.userId)) return null
    ids.add(item.userId)
    items.push({ userId: item.userId, displayName: item.displayName })
  }
  return { items, hasMore: raw.hasMore }
}

const responsiblePath = (partyId: string) =>
  `/counterparties/${encodeURIComponent(partyId)}/company-account/responsible`

export function fetchAccountResponsible(
  partyId: string,
  companyId: string,
  signal?: AbortSignal,
): Promise<GroupReadOutcome<AccountResponsible>> {
  return getJson(responsiblePath(partyId), companyId, (raw) => decodeAccountResponsible(raw, { partyId, companyId }), signal, null)
}

export function fetchResponsibleCandidates(
  companyId: string,
  search: string,
  signal?: AbortSignal,
): Promise<GroupReadOutcome<ResponsibleCandidates>> {
  const text = search.trim()
  const query = text === '' ? '' : `?q=${encodeURIComponent(text)}`
  return getJson(`/counterparties/responsible-candidates${query}`, companyId, decodeResponsibleCandidates, signal, null)
}

const REPLAYABLE = new Map([
  [404, new Set<string>([GROUP_PROBLEM_CODE.notFound])],
  [409, new Set<string>([GROUP_PROBLEM_CODE.versionConflict])],
  [422, new Set<string>([GROUP_PROBLEM_CODE.responsibleNotEligible])],
])

/** `null` clears the person and is sent explicitly; `expectedVersion` is the ACCOUNT version that was read. */
export function assignAccountResponsible(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  responsibleUserId: string | null,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(responsiblePath(partyId), context, expectedVersion, { responsibleUserId }, undefined, REPLAYABLE)
}

export const RESPONSIBLE_TEXT = {
  heading: 'Sorumlu temsilci',
  note: 'Listedeki “Kendi carilerim” süzgeci bu alana bakar. Carinin kimlere göründüğünü değiştirmez.',
  loading: 'Sorumlu temsilci yükleniyor…',
  error: 'Sorumlu temsilci okunamadı.',
  forbidden: 'Sorumlu temsilciyi görme yetkiniz yok.',
  none: 'Temsilci atanmamış',
  noneOption: '— Temsilci yok —',
  nameUnavailable: 'Temsilci atanmış; adı şu an okunamadı',
  passiveSuffix: ' (pasif)',
  searchLabel: 'Kişi ara',
  search: 'Ara',
  selectLabel: 'Sorumlu temsilci seçin',
  candidatesLoading: 'Kişiler yükleniyor…',
  candidatesError: 'Kişi listesi okunamadı.',
  noCandidates: 'Aramaya uyan etkin kişi yok.',
  hasMore: 'Listede daha çok kişi var. Aradığınız kişi görünmüyorsa adını yazıp arayın.',
  readAgain: 'Yeniden dene',
  save: 'Temsilciyi kaydet',
  saving: 'Kaydediliyor…',
  assigned: 'Sorumlu temsilci kaydedildi.',
  cleared: 'Sorumlu temsilci kaldırıldı.',
  retrySame: 'Aynı isteği yeniden gönder',
} as const
