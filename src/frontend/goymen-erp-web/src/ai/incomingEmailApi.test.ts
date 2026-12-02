import { afterEach, describe, expect, it, vi } from 'vitest'
import { classifyArchivedEmail, decodeArchivedEmailClassification } from './recordEmailApi'
const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const owner = '11111111-1111-4111-8111-111111111111'
const document = '22222222-2222-4222-8222-222222222222'
const message = '33333333-3333-4333-8333-333333333333'
const source = { documentId: document, versionNo: 7, sha256: 'a'.repeat(64) }
const response = () => ({ companyId: company, ownerKind: 'counterparty.party', ownerId: owner,
  source, messageId: message, contentDigest: 'b'.repeat(64), classification: 3 })
afterEach(() => vi.unstubAllGlobals())
describe('archived incoming email proof', () => {
  it('accepts only exact current company owner immutable source and closed enum', () => {
    expect(decodeArchivedEmailClassification(response(), company, owner, source)?.classification).toBe(3)
    for (const raw of [{ ...response(), companyId: owner }, { ...response(), ownerId: document },
      { ...response(), source: { ...source, versionNo: 8 } }, { ...response(), source: { ...source, sha256: 'c'.repeat(64) } },
      { ...response(), classification: 999 }, { ...response(), classification: '3' }, { ...response(), command: 'approve' }])
      expect(decodeArchivedEmailClassification(raw, company, owner, source)).toBeNull()
  })
  it('sends only real selected archive ref and never free text actor or company selectors', async () => {
    const fetch = vi.fn().mockResolvedValue(new Response(JSON.stringify(response())))
    vi.stubGlobal('fetch', fetch)
    expect((await classifyArchivedEmail(company, owner, source)).type).toBe('ok')
    const [url, init] = fetch.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toContain('/ai/record-emails/classify-reply')
    expect(JSON.parse(String(init.body))).toEqual({ ownerKind: 'counterparty.party', ownerId: owner, ...source })
    expect((init.headers as Record<string, string>)['X-Company-Id']).toBe(company)
    expect(init.cache).toBe('no-store')
  })
})
