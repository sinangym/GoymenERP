/**
 * AT-009 — VKN/TCKN on the Cari card (user decision 2026-09-30).
 *
 *  - VALIDATION mirrors the server's `TaxIdentityNumber` exactly: 10 digits = VKN (Gelir İdaresi check digit),
 *    11 digits = TCKN (first digit not 0, NVİ check digits 10 and 11). Only surrounding whitespace is trimmed;
 *    anything else is refused, never cleaned. The client check only saves a round trip — the server refuses an
 *    invalid number on its own (`tax_identity_invalid`), and that answer is what counts.
 *  - DUPLICATE: the same number on another card of the SAME company is a warning; the save still goes through.
 *  - CHANGE: an existing number is never overwritten; a change is a request another person decides.
 *  - KIM-D80 (P2-c3): a stored foreign tax identity is changed or removed the same way: a request with a reason that
 *    another person approves once; the stored identity does not move until then.
 *
 * The decoders are strict: an unknown shape is `null`, never a partly trusted object.
 */

import { isBoundUuid, isLosslessVersion } from './wireGuards'

export const TAX_IDENTITY_KIND = { vkn: 'vkn', tckn: 'tckn' } as const
export type TaxIdentityKind = (typeof TAX_IDENTITY_KIND)[keyof typeof TAX_IDENTITY_KIND]

export const TAX_CHANGE_STATUS = { pending: 'pending', approved: 'approved', rejected: 'rejected' } as const
export type TaxChangeStatus = (typeof TAX_CHANGE_STATUS)[keyof typeof TAX_CHANGE_STATUS]

/** The endpoint's own stable codes (`CounterpartyProblemCodesV1`). */
export const TAX_PROBLEM_CODE = {
  invalid: 'tax_identity_invalid',
  requiresApproval: 'tax_identity_change_requires_approval',
  notSet: 'tax_identity_not_set',
  unchanged: 'tax_identity_unchanged',
  changePending: 'tax_identity_change_pending',
  changeNotPending: 'tax_identity_change_not_pending',
  changeStale: 'tax_identity_change_stale',
  selfDecision: 'tax_identity_self_decision',
  taxOfficeRequiresTaxIdentity: 'tax_office_requires_tax_identity',
  /** KIM-D73: a stored foreign identity is never replaced by the first-entry command. */
  foreignRequiresApproval: 'foreign_tax_identity_change_requires_approval',
  /** KIM-D79: the party carries the other kind of tax identity (VKN/TCKN or foreign). */
  kindConflict: 'tax_identity_kind_conflict',
  /** KIM-D84: the number of the stored lone foreign country is entered directly (KIM-D78), never requested. */
  foreignNumberEntryIsDirect: 'foreign_tax_number_entry_is_direct',
  versionConflict: 'version_conflict',
  notFound: 'not_found',
  idempotencyConflict: 'idempotency_conflict',
  validationFailed: 'validation_failed',
  clientContractRequired: 'client_contract_required',
  clientContractUnsupported: 'client_contract_unsupported',
} as const

export type TaxIdentityCheck =
  | { readonly ok: true; readonly value: string; readonly kind: TaxIdentityKind }
  | { readonly ok: false; readonly message: string }

export function isValidVkn(digits: string): boolean {
  if (!/^[0-9]{10}$/.test(digits)) return false
  let sum = 0
  for (let i = 1; i <= 9; i++) {
    const t = (Number(digits[i - 1]) + 10 - i) % 10
    sum += t === 9 ? 9 : (t * 2 ** (10 - i)) % 9
  }
  return (10 - (sum % 10)) % 10 === Number(digits[9])
}

export function isValidTckn(digits: string): boolean {
  if (!/^[1-9][0-9]{10}$/.test(digits)) return false
  const d = [...digits].map(Number)
  const odd = d[0] + d[2] + d[4] + d[6] + d[8]
  const even = d[1] + d[3] + d[5] + d[7]
  const tenth = (((odd * 7 - even) % 10) + 10) % 10
  if (tenth !== d[9]) return false
  const firstTen = d.slice(0, 10).reduce((a, b) => a + b, 0)
  return firstTen % 10 === d[10]
}

export function checkTaxIdentity(text: string): TaxIdentityCheck {
  const value = text.trim()
  if (value.length === 0) return { ok: false, message: TAX_IDENTITY_TEXT.invalidEmpty }
  if (!/^[0-9]+$/.test(value)) return { ok: false, message: TAX_IDENTITY_TEXT.invalidCharacters }
  if (value.length === 10) {
    return isValidVkn(value)
      ? { ok: true, value, kind: TAX_IDENTITY_KIND.vkn }
      : { ok: false, message: TAX_IDENTITY_TEXT.invalidVkn }
  }
  if (value.length === 11) {
    return isValidTckn(value)
      ? { ok: true, value, kind: TAX_IDENTITY_KIND.tckn }
      : { ok: false, message: TAX_IDENTITY_TEXT.invalidTckn }
  }
  return { ok: false, message: TAX_IDENTITY_TEXT.invalidLength }
}

export interface TaxDuplicate {
  readonly partyId: string
  readonly code: string
  readonly legalName: string
  readonly accountIsActive: boolean
}

export interface TaxChange {
  readonly id: string
  readonly status: TaxChangeStatus
  readonly currentTaxIdentityNumber: string
  readonly proposedTaxIdentityNumber: string
  readonly proposedKind: TaxIdentityKind
  readonly reason: string
  readonly requestedBy: string
  readonly requestedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionNote: string | null
  readonly proposedDuplicates: readonly TaxDuplicate[]
}

/** KIM-D80: what a foreign tax identity request asks for: a new country (with or without a number), or removal. */
export const FOREIGN_CHANGE_OPERATION = { change: 'change', remove: 'remove' } as const
export type ForeignChangeOperation = (typeof FOREIGN_CHANGE_OPERATION)[keyof typeof FOREIGN_CHANGE_OPERATION]

/**
 * KIM-D80: a change or removal request of the stored foreign tax identity. `current*` is the identity the request was
 * made against; a removal proposes neither a country nor a number.
 */
export interface ForeignTaxChange {
  readonly id: string
  readonly status: TaxChangeStatus
  readonly operation: ForeignChangeOperation
  readonly currentCountryCode: string
  readonly currentTaxNumber: string | null
  readonly proposedCountryCode: string | null
  readonly proposedTaxNumber: string | null
  readonly reason: string
  readonly requestedBy: string
  readonly requestedAtUtc: string
  readonly decidedBy: string | null
  readonly decidedAtUtc: string | null
  readonly decisionNote: string | null
  readonly proposedDuplicates: readonly TaxDuplicate[]
}

export interface TaxIdentityView {
  readonly partyId: string
  readonly companyId: string
  readonly version: string
  readonly taxIdentityNumber: string | null
  readonly kind: TaxIdentityKind | null
  readonly duplicates: readonly TaxDuplicate[]
  readonly pendingChange: TaxChange | null
  readonly lastDecidedChange: TaxChange | null
  readonly viewer: {
    readonly canUpdate: boolean
    readonly canApprove: boolean
    readonly isRequesterOfPending: boolean
    /** KIM-D80: the reader opened the pending foreign identity request (false when there is none). */
    readonly isRequesterOfPendingForeignChange: boolean
  }
  /** KIM-D62: the party's tax office, or null; changed directly with the update permission. */
  readonly taxOffice: string | null
  /**
   * KIM-D65/KIM-D77: a foreign Cari's country (ISO alpha-2, never TR) and, when known, its tax number; never a number
   * without a country, both null for a domestic Cari.
   */
  readonly foreignTaxCountryCode: string | null
  readonly foreignTaxNumber: string | null
  /** KIM-D73: other cards of the ACTIVE company carrying the same country + number (a warning; empty without a number). */
  readonly foreignDuplicates: readonly TaxDuplicate[]
  /** KIM-D80: the pending foreign identity request of the active company, or null. */
  readonly pendingForeignChange: ForeignTaxChange | null
  /** KIM-D80: the last decided foreign identity request of the active company, or null. */
  readonly lastDecidedForeignChange: ForeignTaxChange | null
}

/** The longest tax office the server stores (Party.TaxOfficeMaximumLength). */
export const TAX_OFFICE_MAXIMUM_LENGTH = 100
/** The longest foreign tax number the server stores (Party.ForeignTaxNumberMaximumLength). */
export const FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH = 50

const isStoredText = (value: unknown, maximum: number): value is string =>
  typeof value === 'string' && value.length > 0 && value.length <= maximum && value === value.trim() &&
  !/\p{Cc}/u.test(value)

/** KIM-D73: the probe's answer for a foreign country + number, as the party would store it. */
export interface ForeignTaxDuplicateCheck {
  readonly countryCode: string
  readonly taxNumber: string
  readonly duplicates: readonly TaxDuplicate[]
}

export type ForeignTaxIdentityCheck =
  | { readonly ok: true; readonly countryCode: string; readonly taxNumber: string | null }
  | { readonly ok: false; readonly field: 'country' | 'number'; readonly message: string }

/** KIM-D65/KIM-D77: numbers that stand in for a buyer on a document; never a Cari's (foreign) tax number. */
export const TAX_IDENTITY_PLACEHOLDERS: readonly string[] = ['1111111111', '2222222222', '11111111111']

/**
 * KIM-D73 with KIM-D77, the server's own rule (`Party.NormalizeForeignTaxIdentity`): the country is required, two Latin
 * letters other than TR (upper-cased); the number is optional (blank = unknown, sent as null), trimmed, at most 50
 * characters, no control character and never a placeholder. The client check only saves a round trip; the server
 * refuses on its own (`validation_failed`).
 */
export function checkForeignTaxIdentity(country: string, number: string): ForeignTaxIdentityCheck {
  const countryCode = country.trim().toUpperCase()
  const taxNumber = number.trim()
  if (countryCode === '') return { ok: false, field: 'country', message: TAX_IDENTITY_TEXT.foreignCountryRequired }
  if (!/^[A-Z]{2}$/.test(countryCode) || countryCode === 'TR') {
    return { ok: false, field: 'country', message: TAX_IDENTITY_TEXT.foreignCountryInvalid }
  }
  if (taxNumber === '') return { ok: true, countryCode, taxNumber: null }
  if (taxNumber.length > FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH) {
    return { ok: false, field: 'number', message: TAX_IDENTITY_TEXT.foreignNumberTooLong }
  }
  if (/\p{Cc}/u.test(taxNumber)) return { ok: false, field: 'number', message: TAX_IDENTITY_TEXT.foreignNumberControl }
  if (TAX_IDENTITY_PLACEHOLDERS.includes(taxNumber)) {
    return { ok: false, field: 'number', message: TAX_IDENTITY_TEXT.foreignNumberPlaceholder }
  }
  return { ok: true, countryCode, taxNumber }
}

export interface TaxDuplicateCheck {
  readonly taxIdentityNumber: string
  readonly kind: TaxIdentityKind
  readonly duplicates: readonly TaxDuplicate[]
}

const isObject = (raw: unknown): raw is Record<string, unknown> => typeof raw === 'object' && raw !== null
const isString = (raw: unknown): raw is string => typeof raw === 'string'
const isNullableString = (raw: unknown): raw is string | null => raw === null || typeof raw === 'string'
const isKind = (raw: unknown): raw is TaxIdentityKind => raw === TAX_IDENTITY_KIND.vkn || raw === TAX_IDENTITY_KIND.tckn
const isStatus = (raw: unknown): raw is TaxChangeStatus =>
  raw === TAX_CHANGE_STATUS.pending || raw === TAX_CHANGE_STATUS.approved || raw === TAX_CHANGE_STATUS.rejected
const isStoredNumber = (raw: unknown): raw is string => isString(raw) && checkTaxIdentity(raw).ok
const kindOfStoredNumber = (value: string): TaxIdentityKind =>
  value.length === 10 ? TAX_IDENTITY_KIND.vkn : TAX_IDENTITY_KIND.tckn

function decodeDuplicates(raw: unknown): TaxDuplicate[] | null {
  if (!Array.isArray(raw)) return null
  const out: TaxDuplicate[] = []
  for (const item of raw) {
    if (
      !isObject(item) ||
      !isBoundUuid(item.partyId) ||
      !isString(item.code) ||
      !isString(item.legalName) ||
      typeof item.accountIsActive !== 'boolean'
    ) {
      return null
    }
    out.push({
      partyId: item.partyId,
      code: item.code,
      legalName: item.legalName,
      accountIsActive: item.accountIsActive,
    })
  }
  return out
}

function decodeChange(raw: unknown): TaxChange | null {
  if (!isObject(raw)) return null
  const proposedDuplicates = decodeDuplicates(raw.proposedDuplicates)
  if (
    !isBoundUuid(raw.id) ||
    !isStatus(raw.status) ||
    !isStoredNumber(raw.currentTaxIdentityNumber) ||
    !isStoredNumber(raw.proposedTaxIdentityNumber) ||
    !isKind(raw.proposedKind) ||
    raw.proposedKind !== kindOfStoredNumber(raw.proposedTaxIdentityNumber) ||
    !isString(raw.reason) ||
    !isString(raw.requestedBy) ||
    !isString(raw.requestedAtUtc) ||
    !isNullableString(raw.decidedBy) ||
    !isNullableString(raw.decidedAtUtc) ||
    !isNullableString(raw.decisionNote) ||
    proposedDuplicates === null
  ) {
    return null
  }
  const pending = raw.status === TAX_CHANGE_STATUS.pending
  if (
    (pending && (raw.decidedBy !== null || raw.decidedAtUtc !== null || raw.decisionNote !== null)) ||
    (!pending && (raw.decidedBy === null || raw.decidedAtUtc === null))
  ) {
    return null
  }
  return {
    id: raw.id,
    status: raw.status,
    currentTaxIdentityNumber: raw.currentTaxIdentityNumber,
    proposedTaxIdentityNumber: raw.proposedTaxIdentityNumber,
    proposedKind: raw.proposedKind,
    reason: raw.reason,
    requestedBy: raw.requestedBy,
    requestedAtUtc: raw.requestedAtUtc,
    decidedBy: raw.decidedBy,
    decidedAtUtc: raw.decidedAtUtc,
    decisionNote: raw.decisionNote,
    proposedDuplicates,
  }
}

const FOREIGN_CHANGE_KEYS = [
  'currentCountryCode',
  'currentTaxNumber',
  'decidedAtUtc',
  'decidedBy',
  'decisionNote',
  'id',
  'operation',
  'proposedCountryCode',
  'proposedDuplicates',
  'proposedTaxNumber',
  'reason',
  'requestedAtUtc',
  'requestedBy',
  'status',
].join(',')

const isForeignCountry = (raw: unknown): raw is string =>
  typeof raw === 'string' && /^[A-Z]{2}$/.test(raw) && raw !== 'TR'
const isForeignNumber = (raw: unknown): raw is string | null =>
  raw === null || (isStoredText(raw, FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH) && !TAX_IDENTITY_PLACEHOLDERS.includes(raw))
/** The number a request was made against, as stored: a placeholder saved before KIM-D77 is what the change replaces. */
const isStoredForeignNumber = (raw: unknown): raw is string | null =>
  raw === null || isStoredText(raw, FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH)

/**
 * KIM-D80, the server's own shape (`PartyForeignTaxIdentityChangeRequest`): exact keys; a removal proposes neither a
 * country nor a number, a change proposes a valid country (never a placeholder number; the stored number it was made
 * against may be one saved before KIM-D77); the proposal differs from the identity it was made against;
 * duplicates only beside a proposed number and never the party itself; decided fields only on a decided request.
 */
function decodeForeignChange(raw: unknown, partyId: string): ForeignTaxChange | null {
  if (!isObject(raw) || Object.keys(raw).sort().join(',') !== FOREIGN_CHANGE_KEYS) return null
  const proposedDuplicates = decodeDuplicates(raw.proposedDuplicates)
  const removal = raw.operation === FOREIGN_CHANGE_OPERATION.remove
  if (
    !isBoundUuid(raw.id) ||
    !isStatus(raw.status) ||
    !(removal || raw.operation === FOREIGN_CHANGE_OPERATION.change) ||
    !isForeignCountry(raw.currentCountryCode) ||
    !isStoredForeignNumber(raw.currentTaxNumber) ||
    (removal
      ? raw.proposedCountryCode !== null || raw.proposedTaxNumber !== null
      : !isForeignCountry(raw.proposedCountryCode) || !isForeignNumber(raw.proposedTaxNumber)) ||
    (raw.proposedCountryCode === raw.currentCountryCode && raw.proposedTaxNumber === raw.currentTaxNumber) ||
    !isString(raw.reason) ||
    !isString(raw.requestedBy) ||
    !isString(raw.requestedAtUtc) ||
    !isNullableString(raw.decidedBy) ||
    !isNullableString(raw.decidedAtUtc) ||
    !isNullableString(raw.decisionNote) ||
    proposedDuplicates === null ||
    (raw.proposedTaxNumber === null && proposedDuplicates.length > 0) ||
    proposedDuplicates.some((row) => row.partyId === partyId)
  ) {
    return null
  }
  const pending = raw.status === TAX_CHANGE_STATUS.pending
  if (
    (pending && (raw.decidedBy !== null || raw.decidedAtUtc !== null || raw.decisionNote !== null)) ||
    (!pending && (raw.decidedBy === null || raw.decidedAtUtc === null))
  ) {
    return null
  }
  return {
    id: raw.id,
    status: raw.status,
    operation: removal ? FOREIGN_CHANGE_OPERATION.remove : FOREIGN_CHANGE_OPERATION.change,
    currentCountryCode: raw.currentCountryCode,
    currentTaxNumber: raw.currentTaxNumber,
    proposedCountryCode: raw.proposedCountryCode as string | null,
    proposedTaxNumber: raw.proposedTaxNumber as string | null,
    reason: raw.reason,
    requestedBy: raw.requestedBy,
    requestedAtUtc: raw.requestedAtUtc,
    decidedBy: raw.decidedBy,
    decidedAtUtc: raw.decidedAtUtc,
    decisionNote: raw.decisionNote,
    proposedDuplicates,
  }
}

/** The GET body, bound to the party and company it was asked for; anything else is `null`. */
export function decodeTaxIdentityView(
  raw: unknown,
  expected: { readonly partyId: string; readonly companyId: string },
): TaxIdentityView | null {
  if (!isObject(raw) || !isObject(raw.viewer)) return null
  const duplicates = decodeDuplicates(raw.duplicates)
  const pendingChange = raw.pendingChange === null ? null : decodeChange(raw.pendingChange)
  const lastDecidedChange = raw.lastDecidedChange === null ? null : decodeChange(raw.lastDecidedChange)
  const foreignDuplicates = decodeDuplicates(raw.foreignDuplicates)
  const pendingForeignChange =
    raw.pendingForeignChange === null ? null : decodeForeignChange(raw.pendingForeignChange, expected.partyId)
  const lastDecidedForeignChange =
    raw.lastDecidedForeignChange === null ? null : decodeForeignChange(raw.lastDecidedForeignChange, expected.partyId)
  const viewer = raw.viewer
  if (
    raw.partyId !== expected.partyId ||
    raw.companyId !== expected.companyId ||
    !isLosslessVersion(raw.version) ||
    !(raw.taxIdentityNumber === null || isStoredNumber(raw.taxIdentityNumber)) ||
    !(raw.kind === null || isKind(raw.kind)) ||
    (raw.taxIdentityNumber === null) !== (raw.kind === null) ||
    (isString(raw.taxIdentityNumber) && isKind(raw.kind) && raw.kind !== kindOfStoredNumber(raw.taxIdentityNumber)) ||
    duplicates === null ||
    (raw.pendingChange !== null && (pendingChange === null || pendingChange.status !== TAX_CHANGE_STATUS.pending)) ||
    (raw.lastDecidedChange !== null &&
      (lastDecidedChange === null || lastDecidedChange.status === TAX_CHANGE_STATUS.pending)) ||
    typeof viewer.canUpdate !== 'boolean' ||
    typeof viewer.canApprove !== 'boolean' ||
    typeof viewer.isRequesterOfPending !== 'boolean' ||
    !(raw.taxOffice === null || isStoredText(raw.taxOffice, TAX_OFFICE_MAXIMUM_LENGTH)) ||
    !(
      (raw.foreignTaxCountryCode === null && raw.foreignTaxNumber === null) ||
      (typeof raw.foreignTaxCountryCode === 'string' && /^[A-Z]{2}$/.test(raw.foreignTaxCountryCode) &&
        raw.foreignTaxCountryCode !== 'TR' &&
        (raw.foreignTaxNumber === null || isStoredText(raw.foreignTaxNumber, FOREIGN_TAX_NUMBER_MAXIMUM_LENGTH)))
    ) ||
    foreignDuplicates === null ||
    (raw.foreignTaxNumber === null && foreignDuplicates.length > 0) ||
    foreignDuplicates.some((row) => row.partyId === expected.partyId) ||
    (raw.pendingForeignChange !== null &&
      (pendingForeignChange === null || pendingForeignChange.status !== TAX_CHANGE_STATUS.pending)) ||
    (raw.lastDecidedForeignChange !== null &&
      (lastDecidedForeignChange === null || lastDecidedForeignChange.status === TAX_CHANGE_STATUS.pending)) ||
    typeof viewer.isRequesterOfPendingForeignChange !== 'boolean' ||
    (viewer.isRequesterOfPendingForeignChange && pendingForeignChange === null)
  ) {
    return null
  }
  return {
    partyId: raw.partyId,
    companyId: raw.companyId,
    version: raw.version,
    taxIdentityNumber: raw.taxIdentityNumber as string | null,
    kind: raw.kind as TaxIdentityKind | null,
    duplicates,
    pendingChange,
    lastDecidedChange,
    viewer: {
      canUpdate: viewer.canUpdate,
      canApprove: viewer.canApprove,
      isRequesterOfPending: viewer.isRequesterOfPending,
      isRequesterOfPendingForeignChange: viewer.isRequesterOfPendingForeignChange,
    },
    taxOffice: raw.taxOffice as string | null,
    foreignTaxCountryCode: raw.foreignTaxCountryCode as string | null,
    foreignTaxNumber: raw.foreignTaxNumber as string | null,
    foreignDuplicates,
    pendingForeignChange,
    lastDecidedForeignChange,
  }
}

/** KIM-D73 probe answer, bound to the pair as the client normalized it; anything else is `null`. */
export function decodeForeignTaxDuplicateCheck(
  raw: unknown,
  expected: { readonly countryCode: string; readonly taxNumber: string },
): ForeignTaxDuplicateCheck | null {
  if (!isObject(raw) || Object.keys(raw).sort().join(',') !== 'countryCode,duplicates,taxNumber') return null
  const duplicates = decodeDuplicates(raw.duplicates)
  if (
    raw.countryCode !== expected.countryCode ||
    raw.taxNumber !== expected.taxNumber ||
    duplicates === null ||
    duplicates.length > 20 ||
    new Set(duplicates.map((row) => row.partyId.toLowerCase())).size !== duplicates.length
  ) {
    return null
  }
  return { countryCode: expected.countryCode, taxNumber: expected.taxNumber, duplicates }
}

export function decodeTaxDuplicateCheck(raw: unknown, expectedNumber: string): TaxDuplicateCheck | null {
  if (!isObject(raw)) return null
  const duplicates = decodeDuplicates(raw.duplicates)
  if (
    raw.taxIdentityNumber !== expectedNumber ||
    !isStoredNumber(raw.taxIdentityNumber) ||
    !isKind(raw.kind) ||
    raw.kind !== kindOfStoredNumber(raw.taxIdentityNumber) ||
    duplicates === null
  ) {
    return null
  }
  return { taxIdentityNumber: raw.taxIdentityNumber, kind: raw.kind, duplicates }
}

/** The stable code of a problem body, whatever it is (the shared decoder only knows the older codes). */
export function taxProblemCodeOf(raw: unknown): string | null {
  return isObject(raw) && isString(raw.code) ? raw.code : null
}

export const taxIdentityPath = (partyId: string) => `/counterparties/${encodeURIComponent(partyId)}/tax-identity`

export const KIND_LABEL: Record<TaxIdentityKind, string> = {
  [TAX_IDENTITY_KIND.vkn]: 'VKN',
  [TAX_IDENTITY_KIND.tckn]: 'TCKN',
}

export const TAX_IDENTITY_TEXT = {
  heading: 'Vergi / kimlik numarası',
  factLabel: 'VKN / TCKN',
  none: 'Girilmemiş',
  inputLabel: 'VKN (10 hane) veya TCKN (11 hane)',
  proposedLabel: 'Yeni VKN / TCKN',
  reasonLabel: 'Değişiklik gerekçesi',
  noteLabel: 'Karar notu (isteğe bağlı)',
  save: 'Kaydet',
  saveAnyway: 'Uyarıya rağmen kaydet',
  cancel: 'Vazgeç',
  requestChange: 'Numara değişikliği talep et',
  sendRequest: 'Onaya gönder',
  sendAnyway: 'Uyarıya rağmen onaya gönder',
  approve: 'Onayla',
  reject: 'Reddet',
  checking: 'Kontrol ediliyor…',
  sending: 'Gönderiliyor…',
  loading: 'Vergi/kimlik bilgisi yükleniyor…',
  loadFailed: 'Vergi/kimlik bilgisi okunamadı.',
  retry: 'Yeniden dene',
  saved: 'Numara kaydedildi.',
  requested: 'Değişiklik talebi onaya gönderildi. Başka bir yetkili onaylayana kadar kayıtlı numara geçerlidir.',
  approved: 'Değişiklik onaylandı; yeni numara kaydedildi.',
  rejected: 'Değişiklik talebi reddedildi; kayıtlı numara aynı kaldı.',
  duplicateTitle: 'Aynı numara bu şirketin başka cari kartında da kayıtlı',
  duplicateDetail: 'Şube veya aynı firma olabilir; kayıt engellenmez. Doğru cari olduğundan emin olun.',
  proposedDuplicateTitle: 'Önerilen numara bu şirketin başka cari kartında da kayıtlı',
  inactiveAccount: '(bu şirkette pasif)',
  pendingTitle: 'Onay bekleyen değişiklik',
  pendingCurrent: 'Kayıtlı numara',
  pendingProposed: 'Önerilen numara',
  pendingReason: 'Gerekçe',
  pendingRequestedAt: 'Talep zamanı',
  pendingBySelf: 'Bu talebi siz açtınız. Başka bir yetkili onaylamalı veya reddetmelidir.',
  pendingByOther: 'Talebi başka bir kullanıcı açtı.',
  pendingNoApprover: 'Bu değişikliği onaylama yetkiniz yok; yetkili bir kişi karara bağlayacak.',
  lastDecisionApproved: 'Son değişiklik talebi onaylandı',
  lastDecisionRejected: 'Son değişiklik talebi reddedildi',
  changeNote: 'Kayıtlı numara doğrudan değiştirilemez; değişiklik ikinci bir yetkilinin onayıyla uygulanır.',
  invalidEmpty: 'Numara boş olamaz.',
  invalidCharacters: 'Yalnız rakam girin (boşluk, tire veya harf olmadan).',
  invalidLength: 'VKN 10, TCKN 11 haneli olmalıdır.',
  invalidVkn: 'VKN geçersiz: kontrol hanesi tutmuyor.',
  invalidTckn: 'TCKN geçersiz: ilk hane 0 olamaz ve kontrol haneleri tutmalıdır.',
  reasonRequired: 'Değişiklik için gerekçe yazın (en çok 1000 karakter).',
  contractNotReady: 'Kart yeniden okunmadan işlem gönderilemez. Sayfayı yenileyin.',
  unknownOutcome:
    'Sunucudan kesin yanıt alınamadı; işlem uygulanmış olabilir. Bu ekrandaki “Aynı işlemi yeniden gönder” düğmesini kullanın; formu yeniden göndermeyin, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  unknownOutcomeNoRetry:
    'Sunucudan kesin yanıt alınamadı; işlem uygulanmış olabilir. Formu yeniden göndermeyin, sayfayı yenilemeyin. Böylece işlem iki kez kaydedilmez.',
  retrySame: 'Aynı işlemi yeniden gönder',
  taxOfficeLabel: 'Vergi dairesi',
  taxOfficeInputLabel: 'Vergi dairesi (boş bırakılırsa silinir)',
  taxOfficeSave: 'Vergi dairesini kaydet',
  taxOfficeSaved: 'Vergi dairesi kaydedildi.',
  taxOfficeTooLong: 'Vergi dairesi en çok 100 karakter olabilir.',
  taxOfficeNeedsNumber: 'Vergi dairesi, vergi/kimlik numarası girildikten sonra yazılabilir.',
  foreignIdentityLabel: 'Yurt dışı vergi kimliği',
  foreignNumberUnknown: 'numara yok',
  foreignOpen: 'Yurt dışı vergi kimliği gir',
  foreignAddNumberOpen: 'Yurt dışı vergi numarasını ekle',
  foreignCountryLabel: 'Ülke kodu (iki harf, ör. DE)',
  foreignStoredCountryLabel: 'Kayıtlı ülke',
  foreignNumberLabel: 'Yurt dışı vergi numarası (bilinmiyorsa boş bırakın)',
  foreignNumberToAddLabel: 'Yurt dışı vergi numarası',
  foreignSave: 'Yurt dışı vergi kimliğini kaydet',
  foreignAddNumberSave: 'Numarayı kaydet',
  foreignSaved: 'Yurt dışı vergi kimliği kaydedildi.',
  foreignCountryRequired: 'Ülke kodunu girin.',
  foreignCountryInvalid: 'Ülke kodu TR dışında iki Latin harfi olmalıdır (ör. DE, FR).',
  foreignNumberRequired: 'Eklenecek yurt dışı vergi numarasını girin.',
  foreignNumberTooLong: 'Yurt dışı vergi numarası en çok 50 karakter olabilir.',
  foreignNumberControl: 'Yurt dışı vergi numarasında sekme veya satır sonu gibi görünmeyen karakter olamaz.',
  foreignNumberPlaceholder:
    'Yer tutucu numara (1111111111 gibi) yazılamaz; numara bilinmiyorsa alanı boş bırakın.',
  foreignInvalid:
    'Ülke kodu veya numara kabul edilmedi: ülke TR dışında iki harf, numara en çok 50 karakter olmalı ve yer tutucu olmamalıdır.',
  foreignDuplicateTitle: 'Aynı yurt dışı vergi kimliği bu şirketin başka cari kartında da kayıtlı',
  foreignChangeNote:
    'Kayıtlı yurt dışı vergi kimliği doğrudan değiştirilemez; değişikliği ikinci bir yetkilinin onayını gerektirir.',
  foreignRequestOpen: 'Yurt dışı vergi kimliği değişikliği talep et',
  foreignOperationLegend: 'Talep',
  foreignOperationChange: 'Yeni ülke / numara öner',
  foreignOperationRemove: 'Yurt dışı vergi kimliğini kaldır',
  foreignProposedCountryLabel: 'Yeni ülke kodu (iki harf, ör. DE)',
  foreignProposedNumberLabel: 'Yeni yurt dışı vergi numarası (bilinmiyorsa boş bırakın)',
  foreignRemovalNote:
    'Onaylanırsa cari yurt dışı vergi kimliksiz kalır; kimlik daha sonra yeniden girilebilir.',
  foreignUnchanged: 'Önerilen yurt dışı vergi kimliği kayıtlı kimlikle aynı.',
  foreignNumberEntryIsDirect:
    'Kayıtlı ülkeye numara eklemek ilk giriştir ve onay istemez; numarayı "Yurt dışı vergi numarasını ekle" ile doğrudan girin. Talep yalnız ülkeyi değiştirmek veya kimliği kaldırmak içindir.',
  foreignRequested:
    'Yurt dışı vergi kimliği talebi onaya gönderildi. Başka bir yetkili onaylayana kadar kayıtlı kimlik geçerlidir.',
  foreignApproved: 'Talep onaylandı; yurt dışı vergi kimliği güncellendi.',
  foreignRemovalApproved: 'Talep onaylandı; yurt dışı vergi kimliği kaldırıldı.',
  foreignRejected: 'Talep reddedildi; kayıtlı yurt dışı vergi kimliği aynı kaldı.',
  foreignPendingTitle: 'Onay bekleyen yurt dışı vergi kimliği talebi',
  foreignPendingCurrent: 'Kayıtlı kimlik',
  foreignPendingProposed: 'Önerilen',
  foreignRemovalProposed: 'Kimlik kaldırılsın',
  foreignRemovalShort: 'kaldırma',
  foreignProposedDuplicateTitle: 'Önerilen yurt dışı vergi kimliği bu şirketin başka cari kartında da kayıtlı',
  foreignPendingNoApprover: 'Bu talebi onaylama yetkiniz yok; yetkili bir kişi karara bağlayacak.',
  foreignLastApproved: 'Son yurt dışı vergi kimliği talebi onaylandı',
  foreignLastRejected: 'Son yurt dışı vergi kimliği talebi reddedildi',
  kindNoteForeign:
    'Bu caride yurt dışı vergi kimliği kayıtlı; bir cari tek tür vergi kimliği taşır, VKN/TCKN girilemez.',
  kindNoteDomestic:
    'Bu caride VKN/TCKN kayıtlı; bir cari tek tür vergi kimliği taşır, yurt dışı vergi kimliği girilemez.',
  forbidden: 'Bu işlem için yetkiniz yok.',
  refusal: {
    tax_identity_invalid: 'Numara geçersiz; sunucu kaydetmedi.',
    tax_identity_change_requires_approval:
      'Bu carinin kayıtlı bir numarası var; değiştirmek için değişiklik talebi açın.',
    tax_identity_not_set: 'Bu carinin kayıtlı numarası yok; numarayı doğrudan girin.',
    tax_identity_unchanged: 'Önerilen numara kayıtlı numarayla aynı.',
    tax_identity_change_pending: 'Bu cari için onay bekleyen bir değişiklik talebi zaten var.',
    tax_identity_change_not_pending: 'Bu talep artık beklemede değil.',
    tax_identity_change_stale:
      'Kayıtlı numara talepten sonra değişmiş; talep onaylanamaz. Reddedip yeni talep açılmalı.',
    tax_identity_self_decision: 'Kendi açtığınız talebi onaylayamaz veya reddedemezsiniz.',
    tax_office_requires_tax_identity: 'Vergi dairesi yalnız vergi/kimlik numarası olan cariye yazılır.',
    foreign_tax_identity_change_requires_approval:
      'Bu carinin kayıtlı bir yurt dışı vergi kimliği var; doğrudan değiştirilemez, değişiklik ikinci bir yetkilinin onayını gerektirir.',
    tax_identity_kind_conflict:
      'Bir cari ya VKN/TCKN ya da yurt dışı vergi kimliği taşır; ikisi birlikte girilemez. Güncel bilgi yüklendi.',
    foreign_tax_number_entry_is_direct:
      'Kayıtlı ülkeye numara eklemek ilk giriştir; talep açılmaz, numara doğrudan girilir. Güncel bilgi yüklendi.',
    version_conflict: 'Cari kart başka bir işlemle değişmiş. Güncel bilgi yüklendi; tekrar deneyin.',
    not_found: 'Cari bu şirkette bulunamadı.',
    idempotency_conflict: 'Bu işlem daha önce farklı bilgilerle gönderilmiş; bu istek kaydedilmedi. İşlemi yeniden başlatın.',
    validation_failed: 'İstek geçersiz.',
    client_contract_required: 'Bu ekran sürümü sunucuyla uyumlu değil. Sayfayı yenileyin.',
    client_contract_unsupported: 'Bu ekran sürümü sunucuyla uyumlu değil. Sayfayı yenileyin.',
  } as Record<string, string>,
  /** KIM-D80: the same stable codes, said of the foreign identity request (they override `refusal` there). */
  foreignRefusal: {
    tax_identity_not_set: 'Bu caride kayıtlı yurt dışı vergi kimliği yok; kimlik doğrudan girilir. Güncel bilgi yüklendi.',
    tax_identity_unchanged: 'Önerilen yurt dışı vergi kimliği kayıtlı kimlikle aynı.',
    tax_identity_change_pending: 'Bu cari için onay bekleyen bir yurt dışı vergi kimliği talebi zaten var.',
    tax_identity_change_stale:
      'Yurt dışı vergi kimliği talepten sonra değişmiş; talep onaylanamaz. Reddedip yeni talep açılmalı.',
  } as Record<string, string>,
  genericRefusal: 'İşlem tamamlanamadı.',
} as const
