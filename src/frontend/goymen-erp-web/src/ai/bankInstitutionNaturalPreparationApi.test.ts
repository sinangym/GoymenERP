import { afterEach, expect, it, vi } from 'vitest'
import { prepareBankInstitutionFromText } from './bankInstitutionNaturalPreparationApi'
const company = '11111111-1111-4111-8111-111111111111', actor = 'SyntheticActor', bank = '22222222-2222-4222-8222-222222222222'
const proposal = { expectedVersion: '9007199254740993', bankInstitutionId: bank, name: 'Synthetic', eftCode: '0007', active: false, validFrom: '2026-11-29', validThrough: null, reason: 'Synthetic reason' }
const request = { question: 'Kurum adını Synthetic yap ve etkinliği kapat.', expectedVersion: proposal.expectedVersion, bankInstitutionId: bank }
const handoff = () => ({ proposal, preparation: { companyId: company, actorId: actor, sourceSha256: 'a'.repeat(64), screenPath: '/ayarlar/banka-kurumlari',
  nativeRequest: { expectedVersion: proposal.expectedVersion, validFrom: proposal.validFrom, validThrough: null, entries: [{ bankInstitutionId: bank, name: proposal.name, eftCode: proposal.eftCode, active: false }], reason: proposal.reason },
  changes: [{ field: 'active', before: 'True', after: 'False' }], hasSegregationOfDutiesConflict: null, affectedOperations: null } })
const json = (raw: unknown) => new Response(JSON.stringify(raw), { headers: { 'Content-Type': 'application/json' } })
afterEach(() => vi.unstubAllGlobals())
it('sends only text and the explicit target/version to the existing preparation family and retains native human handoff', async () => {
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    expect(url).toContain('/ai/preparations/bank-institutions/from-text'); expect(JSON.parse(String(init?.body))).toEqual(request)
    expect(new Headers(init?.headers).get('Idempotency-Key')).toBeNull(); return json(handoff())
  }))
  expect(await prepareBankInstitutionFromText(request, company, actor)).toEqual({ type: 'ok-single', data: handoff() })
})
it.each(['target', 'version', 'actor', 'unknown-safe'])('rejects a model handoff that widens its %s binding', async mutation => {
  const raw = handoff()
  if (mutation === 'target') raw.proposal = { ...proposal, bankInstitutionId: company }
  if (mutation === 'version') raw.proposal = { ...proposal, expectedVersion: '2' }
  if (mutation === 'actor') raw.preparation.actorId = 'OtherActor'
  const output = mutation === 'unknown-safe' ? { ...raw, preparation: { ...raw.preparation, hasSegregationOfDutiesConflict: false } } : raw
  vi.stubGlobal('fetch', vi.fn(async () => json(output)))
  expect((await prepareBankInstitutionFromText(request, company, actor)).type).toBe('malformed')
})
