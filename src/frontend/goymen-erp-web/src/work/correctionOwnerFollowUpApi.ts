import { hasExactKeys } from '../finance/wireShape'
import { isBoundUuid } from '../finance/contract'
import { readJson } from '../settings/discountLimitApi'

export const CORRECTION_FOLLOW_UP_PATH = '/work/accounting-correction-follow-ups'
export interface CorrectionFollowUp {
  readonly proposalId: string
  readonly sourceJournalId: string
  readonly correctionJournalId: string
  readonly sourceReference: string
  readonly waitingSinceUtc: string
  readonly state: 'ExternalProofPending'
  readonly link: string
}
export interface CorrectionFollowUpPage {
  readonly companyId: string
  readonly items: readonly CorrectionFollowUp[]
  readonly nextOffset: number | null
}
const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const uuid = (value: unknown): value is string => typeof value === 'string' && value.length === 36 && isBoundUuid(value)
const instant = (value: unknown): value is string => typeof value === 'string'
  && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(value)
  && !value.startsWith('0000') && Number.isFinite(Date.parse(value))
  && new Date(value).toISOString().slice(0, 19) === value.slice(0, 19)
const fields = ['proposalId', 'sourceJournalId', 'correctionJournalId', 'sourceReference', 'waitingSinceUtc', 'state', 'link']
export function decodeCorrectionFollowUps(raw: unknown, companyId: string, offset: number): CorrectionFollowUpPage | null {
  if (!object(raw) || !hasExactKeys(raw, ['companyId', 'items', 'nextOffset']) || !uuid(raw.companyId)
    || raw.companyId.toLowerCase() !== companyId.toLowerCase() || !Array.isArray(raw.items) || raw.items.length > 20
    || raw.nextOffset !== null && (raw.nextOffset !== offset + 20 || !Number.isSafeInteger(raw.nextOffset))) return null
  const seen = new Set<string>()
  for (const item of raw.items) {
    if (!object(item) || !hasExactKeys(item, fields) || !uuid(item.proposalId) || !uuid(item.sourceJournalId)
      || !uuid(item.correctionJournalId) || item.sourceJournalId === item.correctionJournalId
      || item.state !== 'ExternalProofPending' || !instant(item.waitingSinceUtc)
      || item.sourceReference !== item.proposalId.slice(0, 8)
      || item.link !== `/muhasebe/mali-siniflandirma?duzeltme=${item.proposalId}`) return null
    const key = item.proposalId.toLowerCase()
    if (seen.has(key)) return null
    seen.add(key)
  }
  return raw as unknown as CorrectionFollowUpPage
}
export const fetchCorrectionFollowUps = (companyId: string, offset: number, signal?: AbortSignal) =>
  readJson(`${CORRECTION_FOLLOW_UP_PATH}?offset=${offset}`, companyId,
    raw => decodeCorrectionFollowUps(raw, companyId, offset), signal)
