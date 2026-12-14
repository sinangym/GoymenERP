/**
 * KIM-D72 (Sinan 2026-12-03, Issue #1189 7376170493) — the accounting program's (Mikro) code of the SELECTED company's
 * Cari account.
 *
 * Shown to everyone who may read the card (KIM-D60). Set, changed or cleared directly on the card, without
 * maker-checker, by whoever holds the separate registered name `counterparty.accounts.integration-code.update`; the
 * shell publishes that as the control capability below. The code is unique per company (the same code on two Cari
 * accounts of one company is refused with 409 `integration_code_taken`), the value is trimmed as the server stores it,
 * and a blank value clears it.
 *
 * A CONTROL, not a route: it gates a form inside C-03 and is read straight from the server snapshot, the same shape as
 * the account status and IBAN controls, so it does not enter `shell/capabilities.ts`.
 *
 * KIM-D92 (Sinan 2026-12-04): the account carries two Mikro codes. The code above is the sales (customer) code; the
 * purchase (supplier) code is edited the same way on its own route under the same permission and control. Each is unique
 * in the company across both fields (a code another Cari holds as either code is `integration_code_taken`), while one
 * Cari may carry the same code in both when Mikro keeps one code for the firm (KIM-D101).
 */

import { putVersionedCommand, type CommandContext, type CommandOutcome, type ReplayableFailures } from './commandApi'
import { PROBLEM_CODE } from './contract'

export const INTEGRATION_CODE_CAPABILITY = 'cari.accounts.integration-code.update'

/** `CompanyPartyAccount.ExternalIntegrationCodeMaximumLength` on the server. */
export const INTEGRATION_CODE_MAXIMUM_LENGTH = 128

export const INTEGRATION_CODE_PROBLEM_CODE = {
  taken: PROBLEM_CODE.integrationCodeTaken,
} as const

/** Which of the account's two Mikro codes an editor writes (KIM-D92). */
export type IntegrationCodeField = 'sales' | 'purchase'

export type IntegrationCodeCheck =
  | { readonly ok: true; readonly value: string | null }
  | { readonly ok: false; readonly reason: 'too-long' | 'control-character' }

/** The server's own rule: trim, blank clears, at most 128 characters, no control character (`char.IsControl`). */
export function checkIntegrationCode(text: string): IntegrationCodeCheck {
  const value = text.trim()
  if (value === '') return { ok: true, value: null }
  if (value.length > INTEGRATION_CODE_MAXIMUM_LENGTH) return { ok: false, reason: 'too-long' }
  // eslint-disable-next-line no-control-regex
  if (/[\u0000-\u001f\u007f-\u009f]/.test(value)) return { ok: false, reason: 'control-character' }
  return { ok: true, value }
}

export function integrationCodeProblemOf(body: unknown): string | null {
  if (typeof body !== 'object' || body === null) return null
  const code = (body as Record<string, unknown>).code
  return typeof code === 'string' ? code : null
}

export const INTEGRATION_CODE_TEXT = {
  inputLabel: 'Mikro satış kodunu değiştir',
  hint: 'Satış belgeleri Mikro\'ya bu kodla gider. Boş bırakıp kaydederseniz kod silinir. Bir kod bu şirkette yalnız bir caride kullanılabilir.',
  save: 'Satış kodunu kaydet',
  saving: 'Kaydediliyor…',
  saved: 'Mikro satış kodu kaydedildi.',
  cleared: 'Mikro satış kodu silindi.',
  tooLong: `Mikro kodu en fazla ${INTEGRATION_CODE_MAXIMUM_LENGTH} karakter olabilir.`,
  controlCharacter: 'Mikro kodunda sekme veya satır sonu gibi görünmeyen karakter olamaz.',
  taken:
    'Bu kod bu şirkette başka bir caride (satış veya alış kodu olarak) kullanılıyor. Önce o cariden kaldırın veya başka bir kod girin.',
  versionConflict: 'Hesap siz düzenlerken değişti; güncel bilgi yeniden okundu. Kodu kontrol edip tekrar kaydedin.',
  notFound: 'Bu carinin seçili şirkette hesabı bulunamadı; bilgi yeniden okundu.',
  validation: 'Mikro kodu kabul edilmedi. Uzunluğu ve karakterleri kontrol edin.',
  forbidden: 'Mikro kodunu değiştirme yetkiniz yok.',
  contractNotReady: 'Bu işlem şu an yapılamıyor: ekran sürümü sunucuyla doğrulanamadı. Sayfayı yenileyip tekrar deneyin.',
  genericRefusal: 'Mikro kodu kaydedilemedi. Sayfayı yenileyip tekrar deneyin.',
  unknownOutcome:
    'İşlemin sonucu belirsiz: bağlantı kesildi veya yanıt doğrulanamadı. Aynı isteği güvenle yeniden gönderebilirsiniz.',
  retrySame: 'Aynı isteği yeniden gönder',
} as const

/** KIM-D92: the purchase (supplier) code's own words; everything else reads as for the sales code. */
export const PURCHASE_INTEGRATION_CODE_TEXT = {
  ...INTEGRATION_CODE_TEXT,
  inputLabel: 'Mikro alış kodunu değiştir',
  hint:
    'Alış belgeleri Mikro\'ya bu kodla gider. Firma Mikro\'da tek kodla tutuluyorsa satış koduyla aynı kodu girebilirsiniz. Boş bırakıp kaydederseniz alış kodu silinir.',
  save: 'Alış kodunu kaydet',
  saved: 'Mikro alış kodu kaydedildi.',
  cleared: 'Mikro alış kodu silindi.',
} as const

export type IntegrationCodeText = { readonly [K in keyof typeof INTEGRATION_CODE_TEXT]: string }

/**
 * `UpdateCounterpartyIntegrationCodeV1` and `UpdateCounterpartyPurchaseIntegrationCodeV1` store 204, 404 not_found and
 * 409 version_conflict / integration_code_taken.
 */
const REPLAYABLE: ReplayableFailures = new Map([
  [404, new Set<string>([PROBLEM_CODE.notFound])],
  [409, new Set<string>([PROBLEM_CODE.versionConflict, INTEGRATION_CODE_PROBLEM_CODE.taken])],
])

/** `expectedVersion` is the ACCOUNT version of the card's read; `null` clears the code. */
export function updateIntegrationCode(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  integrationCode: string | null,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `/counterparties/${encodeURIComponent(partyId)}/integration-code`,
    context,
    expectedVersion,
    { integrationCode },
    signal,
    REPLAYABLE,
  )
}

/** KIM-D92: the purchase (supplier) code. `expectedVersion` is the ACCOUNT version of the card's read; `null` clears it. */
export function updatePurchaseIntegrationCode(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  purchaseIntegrationCode: string | null,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `/counterparties/${encodeURIComponent(partyId)}/purchase-integration-code`,
    context,
    expectedVersion,
    { purchaseIntegrationCode },
    signal,
    REPLAYABLE,
  )
}
