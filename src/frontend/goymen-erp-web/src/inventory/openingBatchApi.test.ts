import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  INVENTORY_OPENING_BATCHES_PATH,
  decideOpeningBatch,
  excludeOpeningBatchLines,
  fetchOpeningBatchPendingLines,
  fetchOpeningBatchQueue,
  previewOpeningBatch,
  readFileAsBase64,
  submitOpeningBatch,
} from './openingBatchApi'
import { openingBatchProblemText } from './openingBatchText'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const BATCH = '11111111-2222-4333-8444-555555555555'
const SHA = 'b'.repeat(64)
const FILE = { fileName: 'SENTETIK-acilis.csv', countedOn: '2026-12-31', contentBase64: 'c291cmNlU3lzdGVt' }

function view(overrides: Record<string, unknown> = {}) {
  return {
    batchId: BATCH, status: 'Submitted', fileName: FILE.fileName, contentSha256: SHA, countedOn: FILE.countedOn,
    lineCount: 2, totalKg: '10.500', submittedBy: 'SENTETIK-a', submittedAtUtc: '2026-12-02T17:00:00+00:00',
    decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedPieces: 0, excludedPieces: 0, applyFailureCode: null, ...overrides,
  }
}

function respond(status: number, body: unknown, headers: Record<string, string> = {}) {
  return vi.fn().mockResolvedValue(new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } }))
}

afterEach(() => { vi.unstubAllGlobals() })

describe('opening batch API client (P2-b)', () => {
  it('reads the chosen bytes as base64 without any text decoding', async () => {
    const bytes = new Uint8Array([0xef, 0xbb, 0xbf, 0x41, 0x0a, 0xff])
    expect(await readFileAsBase64(new Blob([bytes]))).toBe('77u/QQr/')
  })

  it('previews with the file as base64 JSON and never sends an idempotency key', async () => {
    const fetchMock = respond(200, {
      fileName: FILE.fileName, contentSha256: SHA, countedOn: FILE.countedOn, lineCount: 2, totalKg: '10.500',
      locations: [{ locationCode: 'SENTETIK-HOL', pieces: 2, totalKg: '10.500' }], issues: [],
    })
    vi.stubGlobal('fetch', fetchMock)
    const outcome = await previewOpeningBatch(COMPANY, FILE)
    expect(outcome.type).toBe('previewed')
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(url).toBe(`${INVENTORY_OPENING_BATCHES_PATH}/preview`)
    expect(JSON.parse(init.body as string)).toEqual({ fileName: FILE.fileName, countedOn: FILE.countedOn, content: FILE.contentBase64 })
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBeUndefined()
    expect((init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY)
  })

  it('treats a preview for another date as undecodable and a 5xx as unknown', async () => {
    vi.stubGlobal('fetch', respond(200, {
      fileName: FILE.fileName, contentSha256: SHA, countedOn: '2026-12-30', lineCount: 0, totalKg: '0.000', locations: [], issues: [],
    }))
    expect(await previewOpeningBatch(COMPANY, FILE)).toEqual({ type: 'unknown', reason: 'undecodable' })
    vi.stubGlobal('fetch', respond(503, { code: 'inventory_product_eligibility_unavailable' }))
    expect(await previewOpeningBatch(COMPANY, FILE)).toEqual({ type: 'unknown', reason: 'service-unavailable' })
  })

  it('submits bound to the previewed hash: 201 is a first apply, 200 a replay only with both replay headers', async () => {
    const created = respond(201, view())
    vi.stubGlobal('fetch', created)
    const first = await submitOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')
    expect(first).toMatchObject({ type: 'applied', replayed: false })
    const [, init] = created.mock.calls[0] as [string, RequestInit]
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('SENTETIK-key-1')
    expect(JSON.parse(init.body as string).expectedContentSha256).toBe(SHA)

    vi.stubGlobal('fetch', respond(200, view(), { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-1' }))
    expect(await submitOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toMatchObject({ type: 'applied', replayed: true })
    vi.stubGlobal('fetch', respond(200, view()))
    expect(await submitOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toEqual({ type: 'unknown', reason: 'undecodable' })
    vi.stubGlobal('fetch', respond(201, view({ contentSha256: 'c'.repeat(64) })))
    expect(await submitOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('returns the refused lines of a 422 and the code of a 409', async () => {
    vi.stubGlobal('fetch', respond(422, {
      code: 'inventory_opening_batch_has_issues', issues: [{ lineNumber: 3, field: 'labelCode', code: 'label_code_taken' }],
    }))
    expect(await submitOpeningBatch(COMPANY, FILE, SHA, 'k')).toEqual({
      type: 'failed', status: 422, code: 'inventory_opening_batch_has_issues', replayed: false,
      issues: [{ lineNumber: 3, field: 'labelCode', code: 'label_code_taken' }],
    })
    vi.stubGlobal('fetch', respond(409, { code: 'inventory_opening_batch_hash_mismatch' }))
    expect(await submitOpeningBatch(COMPANY, FILE, SHA, 'k')).toMatchObject({ type: 'failed', status: 409, code: 'inventory_opening_batch_hash_mismatch', issues: [] })
    vi.stubGlobal('fetch', respond(409, { code: 'inventory_opening_batch_stale', issues: [{ lineNumber: 2, field: 'locationCode', code: 'location_inactive' }] }))
    expect(await decideOpeningBatch(COMPANY, BATCH, { approve: true, expectedVersion: 1, contentSha256: SHA, reason: null }, 'k')).toMatchObject({
      type: 'failed', status: 409, code: 'inventory_opening_batch_stale', issues: [{ lineNumber: 2, field: 'locationCode', code: 'location_inactive' }] })
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('network')))
    expect((await submitOpeningBatch(COMPANY, FILE, SHA, 'k')).type).toBe('unknown')
    // The opening period gate refuses before any write: a named refusal ("Dönem kaydı girilmemiş"), not an unknown outcome.
    vi.stubGlobal('fetch', respond(503, { code: 'inventory_opening_period_unavailable' }))
    expect(await submitOpeningBatch(COMPANY, FILE, SHA, 'k')).toEqual({
      type: 'failed', status: 503, code: 'inventory_opening_period_unavailable', replayed: false, issues: [] })
    expect(openingBatchProblemText(503, 'inventory_opening_period_unavailable')).toMatch(/^Dönem kaydı girilmemiş/)
    vi.stubGlobal('fetch', respond(503, {}))
    expect((await submitOpeningBatch(COMPANY, FILE, SHA, 'k')).type).toBe('unknown')
  })

  it('decides at the shown version and hash: 200 without replay headers is the first apply', async () => {
    const decided = { batch: view({ status: 'Approved', decidedBy: 'SENTETIK-b', decidedAtUtc: '2026-12-02T18:00:00Z', version: 2, appliedPieces: 2 }), recordedPieces: 2, totalPieces: 2 }
    const fetchMock = respond(200, decided)
    vi.stubGlobal('fetch', fetchMock)
    const decision = { approve: true, expectedVersion: 1, contentSha256: SHA, reason: null }
    expect(await decideOpeningBatch(COMPANY, BATCH, decision, 'k-2')).toMatchObject({ type: 'applied', replayed: false })
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(url).toBe(`${INVENTORY_OPENING_BATCHES_PATH}/${BATCH}/decision`)
    expect(JSON.parse(init.body as string)).toEqual(decision)
    vi.stubGlobal('fetch', respond(200, decided, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-2' }))
    expect(await decideOpeningBatch(COMPANY, BATCH, decision, 'k-2')).toMatchObject({ type: 'applied', replayed: true })
    // An answer for the opposite decision never counts as this one.
    vi.stubGlobal('fetch', respond(200, decided))
    expect(await decideOpeningBatch(COMPANY, BATCH, { ...decision, approve: false, reason: 'x' }, 'k-3')).toEqual({ type: 'unknown', reason: 'undecodable' })
    vi.stubGlobal('fetch', respond(403, null))
    expect(await decideOpeningBatch(COMPANY, BATCH, decision, 'k-4')).toMatchObject({ type: 'failed', status: 403 })
  })

  it('excludes lines on the exclusions route at the shown version and reads pending lines on their route (YOL-D55)', async () => {
    const after = { batch: view({ status: 'Approved', decidedBy: 'SENTETIK-b', decidedAtUtc: '2026-12-02T18:00:00Z', version: 3, appliedPieces: 1,
      excludedPieces: 1 }), recordedPieces: 1, totalPieces: 1 }
    const fetchMock = respond(200, after)
    vi.stubGlobal('fetch', fetchMock)
    const exclusion = { expectedVersion: 2, contentSha256: SHA, lineNumbers: [3], reason: 'SENTETIK' }
    expect(await excludeOpeningBatchLines(COMPANY, BATCH, exclusion, 'k-x')).toMatchObject({ type: 'applied', replayed: false })
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(url).toBe(`${INVENTORY_OPENING_BATCHES_PATH}/${BATCH}/exclusions`)
    expect(JSON.parse(init.body as string)).toEqual(exclusion)
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('k-x')
    // An answer that did not move past the shown version is not this exclusion.
    vi.stubGlobal('fetch', respond(200, { ...after, batch: { ...after.batch, version: 2 } }))
    expect(await excludeOpeningBatchLines(COMPANY, BATCH, exclusion, 'k-y')).toEqual({ type: 'unknown', reason: 'undecodable' })
    vi.stubGlobal('fetch', respond(422, { code: 'inventory_opening_batch_lines_invalid', issues: [{ lineNumber: 9, field: 'lineNumbers', code: 'line_not_pending' }] }))
    expect(await excludeOpeningBatchLines(COMPANY, BATCH, exclusion, 'k-z')).toMatchObject({ type: 'failed', status: 422,
      issues: [{ lineNumber: 9, field: 'lineNumbers', code: 'line_not_pending' }] })

    const pending = respond(200, { batchId: BATCH, version: 2, items: [{ lineNumber: 2, sourceSystem: 'STOKERP', sourceId: 'S-1',
      locationId: BATCH, labelCode: 'SENTETIK-1', productId: BATCH, quantityKg: '1.000', blocks: [] }] })
    vi.stubGlobal('fetch', pending)
    expect((await fetchOpeningBatchPendingLines(COMPANY, BATCH)).type).toBe('ok-single')
    expect((pending.mock.calls[0] as [string])[0]).toBe(`${INVENTORY_OPENING_BATCHES_PATH}/${BATCH}/pending-lines`)
  })

  it('reads the approver queue on its own route and fails closed on a completed approval', async () => {
    const fetchMock = respond(200, { items: [view()] })
    vi.stubGlobal('fetch', fetchMock)
    expect((await fetchOpeningBatchQueue(COMPANY)).type).toBe('ok-single')
    expect((fetchMock.mock.calls[0] as [string])[0]).toBe(`${INVENTORY_OPENING_BATCHES_PATH}/review-queue`)
    // A completed approval is never in the queue; an unfinished one is.
    vi.stubGlobal('fetch', respond(200, { items: [view({ status: 'Approved', decidedBy: 'x', decidedAtUtc: '2026-12-02T18:00:00Z', appliedPieces: 2 })] }))
    expect(await fetchOpeningBatchQueue(COMPANY)).toEqual({ type: 'malformed' })
    vi.stubGlobal('fetch', respond(200, { items: [view({ status: 'Approved', decidedBy: 'x', decidedAtUtc: '2026-12-02T18:00:00Z', appliedPieces: 1 })] }))
    expect((await fetchOpeningBatchQueue(COMPANY)).type).toBe('ok-single')
  })
})
