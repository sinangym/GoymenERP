import { afterEach, describe, expect, it, vi } from 'vitest'
import { decodeEmailPreview, decodeEmailRecipient, prepareEmail, approveEmail, fetchEmailRecipient, type EmailPrepare } from './recordEmailApi'
const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const party = '11111111-1111-4111-8111-111111111111'
const account = '22222222-2222-4222-8222-222222222222'
const operation = '33333333-3333-4333-8333-333333333333'
const document = '44444444-4444-4444-8444-444444444444'
const hash = 'a'.repeat(64)
const recipient = { partyId: party, accountId: account, accountVersion: '9007199254740993', address: 'synthetic@example.invalid' }
const body: EmailPrepare = { operationId: operation, ownerKind: 'counterparty.party', ownerId: party,
  subject: 'SENTETIK', body: 'SENTETIK body', recipients: [{ partyId: party, accountId: account, accountVersion: recipient.accountVersion }], attachments: [] }
const response = () => ({ ...body, companyId: company, version: '9007199254740993', previewHash: hash, contentDigest: hash,
  expiresAtUtc: '2026-11-29T09:15:00+00:00', vault: { documentId: document, versionNo: 1, sha256: hash }, recipients: [recipient], queued: false })
afterEach(() => vi.unstubAllGlobals())
describe('native record email wire', () => {
  it.each(['sales.order', 'purchasing.purchase-order'] as const)('preserves %s ownership and the exact bulk recipient set', ownerKind => {
    const extra = { ...recipient, partyId: document, accountId: operation, address: 'second@example.invalid' }
    const original = { ...body, ownerKind, ownerId: operation, recipients: [body.recipients[0],
      { partyId: extra.partyId, accountId: extra.accountId, accountVersion: extra.accountVersion }] }
    const answer = { ...response(), ownerKind, ownerId: operation, recipients: [recipient, extra] }
    expect(decodeEmailPreview(answer, company, original)?.recipients).toEqual([recipient, extra])
    expect(decodeEmailPreview({ ...answer, recipients: [extra, recipient] }, company, original)).toBeNull()
    expect(decodeEmailPreview({ ...answer, ownerKind: 'counterparty.party' }, company, original)).toBeNull()
  })
  it('preserves exact versions and refuses changed or foreign concrete effects', () => {
    expect(decodeEmailRecipient(recipient, party)?.accountVersion).toBe('9007199254740993')
    expect(decodeEmailPreview(response(), company, body)?.version).toBe('9007199254740993')
    for (const changed of [{ ...response(), companyId: account }, { ...response(), ownerId: account },
      { ...response(), subject: 'changed' }, { ...response(), version: 9007199254740993 },
      { ...response(), recipients: [{ ...recipient, accountVersion: '2' }] },
      { ...response(), vault: { documentId: document, versionNo: 0, sha256: hash } },
      { ...response(), injected: true }]) expect(decodeEmailPreview(changed, company, body)).toBeNull()
  })
  it('retries the frozen original key and payload after an ambiguous response', async () => {
    const fetch = vi.fn().mockRejectedValueOnce(new Error('SENTETIK lost')).mockResolvedValueOnce(new Response(JSON.stringify(response())))
    vi.stubGlobal('fetch', fetch)
    expect((await prepareEmail(company, body, 'SENTETIK-key')).type).toBe('unknown')
    expect((await prepareEmail(company, body, 'SENTETIK-key')).type).toBe('ok')
    const first = fetch.mock.calls[0][1] as RequestInit
    const second = fetch.mock.calls[1][1] as RequestInit
    expect(second.body).toBe(first.body)
    expect((second.headers as Record<string, string>)['Idempotency-Key']).toBe('SENTETIK-key')
    expect((second.headers as Record<string, string>)['X-Company-Id']).toBe(company)
    expect(JSON.parse(String(first.body))).not.toHaveProperty('companyId')
    expect(JSON.parse(String(first.body)).recipients[0]).not.toHaveProperty('address')
  })
  it('does not infer availability from a registered address without explicit native capability proof', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(new Response(JSON.stringify(recipient)))
      .mockResolvedValueOnce(new Response(JSON.stringify({ companyId: company, capability: 'ai.email.send', recipient }))))
    expect((await fetchEmailRecipient(company, party)).type).toBe('unknown')
    expect((await fetchEmailRecipient(company, party)).type).toBe('ok')
  })
  it('accepts only exact durable queued receipt and never labels delivery as queue', async () => {
    const preview = decodeEmailPreview(response(), company, body)!
    vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(new Response(JSON.stringify({ operationId: operation, companyId: company, digest: hash, state: 5 })))
      .mockResolvedValueOnce(new Response(JSON.stringify({ operationId: operation, companyId: company, digest: hash, state: 4 }))))
    expect((await approveEmail(company, preview)).type).toBe('unknown')
    expect((await approveEmail(company, preview)).type).toBe('ok')
  })
})
