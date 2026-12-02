import { API_BASE, devHeaders } from '../finance/http'
import { isBoundUuid } from '../finance/contract'
import { hasExactKeys } from '../finance/wireShape'

export const RECORD_EMAIL_CAPABILITY = 'ai.email.send'
export type EmailOwnerKind = 'counterparty.party' | 'sales.order' | 'purchasing.purchase-order'
const PATH = '/ai/record-emails'
export interface EmailRecipient {
  readonly partyId: string
  readonly accountId: string
  readonly accountVersion: string
  readonly address: string
}
export interface EmailAttachment {
  readonly documentId: string
  readonly versionNo: number
  readonly sha256: string
}
export interface EmailPrepare {
  readonly operationId: string
  readonly ownerKind: EmailOwnerKind
  readonly ownerId: string
  readonly subject: string
  readonly body: string
  readonly recipients: readonly Omit<EmailRecipient, 'address'>[]
  readonly attachments: readonly EmailAttachment[]
}
export interface EmailPreview extends Omit<EmailPrepare, 'recipients'> {
  readonly companyId: string
  readonly version: string
  readonly previewHash: string
  readonly contentDigest: string
  readonly expiresAtUtc: string
  readonly vault: EmailAttachment
  readonly recipients: readonly EmailRecipient[]
  readonly queued: boolean
}
export type EmailOutcome<T> = { readonly type: 'ok'; readonly value: T }
  | { readonly type: 'http'; readonly status: number }
  | { readonly type: 'unknown' }
const object = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const text = (v: unknown): v is string => typeof v === 'string' && v.trim().length > 0
const uuid = (v: unknown): v is string => typeof v === 'string' && isBoundUuid(v)
const hash = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{64}$/.test(v)
const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()
const version = (v: unknown): v is string => typeof v === 'string' && /^[1-9][0-9]*$/.test(v)
  && v.length <= 19 && BigInt(v) <= 9223372036854775807n
export function decodeEmailRecipient(v: unknown, party: string): EmailRecipient | null {
  return object(v) && hasExactKeys(v, ['partyId', 'accountId', 'accountVersion', 'address'])
    && uuid(v.partyId) && same(v.partyId, party) && uuid(v.accountId) && text(v.accountVersion) && text(v.address)
    ? { partyId: v.partyId, accountId: v.accountId, accountVersion: v.accountVersion, address: v.address } : null
}
function attachment(v: unknown): v is EmailAttachment {
  return object(v) && hasExactKeys(v, ['documentId', 'versionNo', 'sha256']) && uuid(v.documentId)
    && typeof v.versionNo === 'number' && Number.isSafeInteger(v.versionNo) && v.versionNo > 0 && hash(v.sha256)
}
export function decodeEmailPreview(v: unknown, company: string, original: EmailPrepare): EmailPreview | null {
  if (!object(v) || !hasExactKeys(v, ['companyId', 'ownerKind', 'ownerId', 'operationId', 'version', 'previewHash', 'contentDigest',
    'expiresAtUtc', 'vault', 'subject', 'body', 'recipients', 'attachments', 'queued'])
    || !uuid(v.companyId) || !same(v.companyId, company) || v.ownerKind !== original.ownerKind
    || !uuid(v.ownerId) || !same(v.ownerId, original.ownerId) || !uuid(v.operationId) || !same(v.operationId, original.operationId)
    || !version(v.version) || !hash(v.previewHash) || !hash(v.contentDigest) || typeof v.expiresAtUtc !== 'string'
    || !/(?:Z|\+00:00)$/.test(v.expiresAtUtc) || !Number.isFinite(Date.parse(v.expiresAtUtc))
    || !attachment(v.vault) || v.subject !== original.subject || v.body !== original.body || typeof v.queued !== 'boolean'
    || !Array.isArray(v.recipients) || v.recipients.length !== original.recipients.length
    || !Array.isArray(v.attachments) || v.attachments.length !== original.attachments.length) return null
  const recipients: EmailRecipient[] = []
  for (let i = 0; i < original.recipients.length; i++) {
    const asked = original.recipients[i]
    const actual = decodeEmailRecipient(v.recipients[i], asked.partyId)
    if (actual === null || !same(actual.accountId, asked.accountId) || actual.accountVersion !== asked.accountVersion) return null
    recipients.push(actual)
  }
  const attachments: EmailAttachment[] = []
  for (let i = 0; i < original.attachments.length; i++) {
    const asked = original.attachments[i]
    const actual: unknown = v.attachments[i]
    if (!attachment(actual) || !same(actual.documentId, asked.documentId)
      || actual.versionNo !== asked.versionNo || actual.sha256 !== asked.sha256) return null
    attachments.push(actual)
  }
  return { ...original, companyId: v.companyId, version: v.version, previewHash: v.previewHash,
    contentDigest: v.contentDigest, expiresAtUtc: v.expiresAtUtc, vault: v.vault, recipients, attachments, queued: v.queued }
}
async function call<T>(company: string, path: string, decode: (v: unknown) => T | null,
  request?: { readonly body: unknown; readonly key?: string }, signal?: AbortSignal): Promise<EmailOutcome<T>> {
  try {
    const response = await fetch(`${API_BASE}${PATH}${path}`, { method: request ? 'POST' : 'GET', cache: 'no-store', signal,
      headers: { ...devHeaders(), 'X-Company-Id': company, Accept: 'application/json',
        ...(request ? { 'Content-Type': 'application/json' } : {}), ...(request?.key ? { 'Idempotency-Key': request.key } : {}) },
      ...(request ? { body: JSON.stringify(request.body) } : {}) })
    if (response.status !== 200) return { type: 'http', status: response.status }
    const value = decode(await response.json())
    return value === null ? { type: 'unknown' } : { type: 'ok', value }
  } catch { return { type: 'unknown' } }
}
export function fetchEmailRecipient(company: string, party: string, signal?: AbortSignal) {
  return call(company, `/recipient?partyId=${encodeURIComponent(party)}`, raw => object(raw) && hasExactKeys(raw, ['companyId', 'capability', 'recipient'])
    && typeof raw.companyId === 'string' && same(raw.companyId, company) && raw.capability === RECORD_EMAIL_CAPABILITY
    ? decodeEmailRecipient(raw.recipient, party) : null, undefined, signal)
}
export function prepareEmail(company: string, body: EmailPrepare, key: string) {
  return call(company, '/preview', raw => decodeEmailPreview(raw, company, body), { body, key })
}
export function readEmail(company: string, original: EmailPrepare) {
  return call(company, `/${original.operationId}`, raw => decodeEmailPreview(raw, company, original))
}
export function approveEmail(company: string, preview: EmailPreview) {
  return call(company, `/${preview.operationId}/approve`, raw => object(raw)
    && hasExactKeys(raw, ['operationId', 'companyId', 'digest', 'state']) && raw.operationId === preview.operationId
    && typeof raw.companyId === 'string' && same(raw.companyId, company) && raw.digest === preview.contentDigest && raw.state === 4
    ? true : null, { body: { expectedVersion: preview.version, previewHash: preview.previewHash } })
}

export interface ArchivedEmailClassification {
  readonly companyId: string
  readonly ownerKind: EmailOwnerKind
  readonly ownerId: string
  readonly source: EmailAttachment
  readonly messageId: string
  readonly contentDigest: string
  readonly classification: 1 | 2 | 3 | 4
}
export function decodeArchivedEmailClassification(raw: unknown, company: string, ownerId: string,
  source: EmailAttachment, ownerKind: EmailOwnerKind = 'counterparty.party'): ArchivedEmailClassification | null {
  if (!object(raw) || !hasExactKeys(raw, ['companyId', 'ownerKind', 'ownerId', 'source', 'messageId', 'contentDigest', 'classification'])
    || !uuid(raw.companyId) || !same(raw.companyId, company) || raw.ownerKind !== ownerKind
    || !uuid(raw.ownerId) || !same(raw.ownerId, ownerId) || !attachment(raw.source)
    || !same(raw.source.documentId, source.documentId) || raw.source.versionNo !== source.versionNo || raw.source.sha256 !== source.sha256
    || !uuid(raw.messageId) || !hash(raw.contentDigest) || ![1, 2, 3, 4].includes(raw.classification as number)) return null
  return { companyId: raw.companyId, ownerKind, ownerId: raw.ownerId, source: raw.source,
    messageId: raw.messageId, contentDigest: raw.contentDigest, classification: raw.classification as 1 | 2 | 3 | 4 }
}
export function classifyArchivedEmail(company: string, ownerId: string, source: EmailAttachment,
  ownerKind: EmailOwnerKind = 'counterparty.party') {
  return call(company, '/classify-reply', raw => decodeArchivedEmailClassification(raw, company, ownerId, source, ownerKind),
    { body: { ownerKind, ownerId, ...source } })
}
