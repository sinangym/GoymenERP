import { afterEach, describe, expect, it, vi } from 'vitest'
import { decodeSignedApprovals, fetchSignedApprovals, sendSignedApproval, signedApprovalsPath, type SignedApprovals, type SignedApprovalCommand } from './signedApproval'
import type { OrderAttemptSnapshot } from './orderAttempt'
const ORDER = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', DOCUMENT = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb'
const APPROVAL = 'cccccccc-cccc-cccc-cccc-cccccccccccc', COMPANY = '99999999-9999-9999-9999-999999999999'
const HASH = 'a'.repeat(64)
export const signedFixture = (): SignedApprovals => ({ orderId: ORDER, orderVersion: '9007199254740993', orderRevision: 'Rev.0', signedApprovalReceived: true, customerAccepted: true,
  active: { id: APPROVAL, orderId: ORDER, orderRevision: 'Rev.0', documentId: DOCUMENT, documentVersionNo: 2, documentSha256: HASH, state: 'Active', version: '1', recordedBy: 'sales-user', recordedAtUtc: '2026-11-29T12:00:00+00:00', deactivationKind: null, deactivatedBy: null, deactivatedAtUtc: null, deactivationReason: null, supersededById: null }, items: [] })
function fixture() { const value = signedFixture(); return { ...value, items: [value.active!] } }
const snapshot = (): OrderAttemptSnapshot<SignedApprovalCommand> => ({ key: 'attempt-01', path: signedApprovalsPath(ORDER), companyId: COMPANY, binding: 'actor/company', payload: { documentId: DOCUMENT, expectedOrderVersion: '9007199254740993', expectedDocumentVersionNo: 2, expectedDocumentSha256: HASH } })
afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks() })
describe('WP13 signed native response', () => {
  it('preserves exact versions, aliases and revision zero with a native active proof', () => expect(decodeSignedApprovals(fixture(), ORDER)).toEqual(fixture()))
  it.each([
    (v: ReturnType<typeof fixture>) => ({ ...v, orderId: COMPANY }),
    (v: ReturnType<typeof fixture>) => ({ ...v, orderVersion: 9007199254740992 }),
    (v: ReturnType<typeof fixture>) => ({ ...v, active: null }),
    (v: ReturnType<typeof fixture>) => ({ ...v, items: [...v.items, ...v.items] }),
    (v: ReturnType<typeof fixture>) => ({ ...v, extra: 'unknown' }),
    (v: ReturnType<typeof fixture>) => ({ ...v, active: { ...v.active, documentSha256: 'invalid' } }),
  ])('refuses mismatched or incomplete owner evidence', change => expect(decodeSignedApprovals(change(fixture()), ORDER)).toBeNull())
  it('preserves the native false status with a current active document without deriving unavailable order approval', () => {
    const value = { ...fixture(), signedApprovalReceived: false }
    expect(decodeSignedApprovals(value, ORDER)).toEqual(value)
  })
  it('refuses a positive received flag for an old revision', () => {
    expect(decodeSignedApprovals({ ...fixture(), orderRevision: 'Rev.1' }, ORDER)).toBeNull()
  })
  it('keeps an old active revision distinct from current signed acceptance', () => {
    const old = { ...fixture(), orderRevision: 'Rev.1', signedApprovalReceived: false }
    expect(decodeSignedApprovals(old, ORDER)).toEqual(old)
  })
  it('decodes reasoned withdrawal and rejects a passive item without native reason', () => {
    const passive = { ...fixture().items[0], state: 'Passive', version: '2', deactivationKind: 'Withdrawn', deactivatedBy: 'manager', deactivatedAtUtc: '2026-11-29T13:00:00Z', deactivationReason: 'Yanlış belge' }
    const value = { ...fixture(), active: null, signedApprovalReceived: false, items: [passive] }
    expect(decodeSignedApprovals(value, ORDER)).toEqual(value)
    expect(decodeSignedApprovals({ ...value, items: [{ ...passive, deactivationReason: null }] }, ORDER)).toBeNull()
  })
})
describe('WP13 single native command and proof binding', () => {
  it('sends paired immutable document proof and exactly one command under frozen headers', async () => {
    const fetcher = vi.fn(async () => new Response(JSON.stringify(fixture()), { status: 201 }))
    vi.stubGlobal('fetch', fetcher)
    expect((await sendSignedApproval(ORDER, snapshot(), new AbortController().signal)).type).toBe('succeeded')
    expect(fetcher).toHaveBeenCalledTimes(1)
    const call = fetcher.mock.calls as unknown as [string, RequestInit][]
    expect(call[0][0]).toBe(`/api/v1${signedApprovalsPath(ORDER)}`)
    expect(JSON.parse(call[0][1].body as string)).toEqual(snapshot().payload)
    expect(call[0][1].headers).toMatchObject({ 'X-Company-Id': COMPANY, 'Idempotency-Key': 'attempt-01', 'X-Correlation-Id': 'attempt-01' })
  })
  it.each<Record<string, string>>([{ 'Idempotency-Replayed': 'true' }, { 'Idempotency-Replayed': 'other' }])('refuses success without valid replay evidence %j', async headers => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(fixture()), { status: 201, headers })))
    expect((await sendSignedApproval(ORDER, snapshot(), new AbortController().signal)).type).toBe('malformed')
  })
  it.each<Record<string, string>>([
    { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'original-native-correlation' },
    { 'Idempotency-Replayed': 'false' },
  ])('accepts a valid replay proof or explicit legacy fresh marker %j', async headers => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(fixture()), { status: 201, headers })))
    expect((await sendSignedApproval(ORDER, snapshot(), new AbortController().signal)).type).toBe('succeeded')
  })
  it('does not treat a different document version as the submitted signed proof', async () => {
    const value = fixture(); const other = { ...value.active!, documentVersionNo: 3 }
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ ...value, active: other, items: [other] }), { status: 201 })))
    expect((await sendSignedApproval(ORDER, snapshot(), new AbortController().signal)).type).toBe('malformed')
  })
  it('preserves a native 409 rather than retrying or accepting the customer separately', async () => {
    const fetcher = vi.fn(async () => new Response(JSON.stringify({ status: 409, code: 'version_conflict' }), { status: 409 }))
    vi.stubGlobal('fetch', fetcher)
    expect(await sendSignedApproval(ORDER, snapshot(), new AbortController().signal)).toMatchObject({ type: 'http', status: 409 })
    expect(fetcher).toHaveBeenCalledTimes(1)
  })
  it('refuses another order on native GET', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ ...fixture(), orderId: COMPANY }), { status: 200 })))
    expect((await fetchSignedApprovals(ORDER, COMPANY, new AbortController().signal)).type).toBe('malformed')
  })
})
