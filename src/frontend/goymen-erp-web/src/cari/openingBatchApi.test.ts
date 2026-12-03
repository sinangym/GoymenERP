import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  CARI_OPENING_BATCHES_PATH,
  decideCariOpeningBatch,
  excludeCariOpeningBatchLines,
  fetchCariOpeningBatchLines,
  fetchCariOpeningBatchQueue,
  previewCariOpeningBatch,
  readCariFileAsBase64,
  submitCariOpeningBatch,
} from './openingBatchApi'
import { COUNTERPARTY_CONTRACT_HEADER, COUNTERPARTY_CONTRACT_VERSION } from './clientContract'

const COMPANY = '11111111-1111-4111-8111-111111111111'
const BATCH = '44444444-5555-4666-8777-888888888888'
const SHA = 'c'.repeat(64)
const FILE = { fileName: 'SENTETIK-cari.csv', contentBase64: 'c291cmNlU3lzdGVt' }

function view(overrides: Record<string, unknown> = {}) {
  return {
    batchId: BATCH, status: 'Submitted', fileName: FILE.fileName, contentSha256: SHA, lineCount: 2, groupCount: 1,
    createCount: 1, linkCount: 0, mapCount: 0, warningCount: 0, submittedBy: 'SENTETIK-a', submittedAtUtc: '2026-12-03T08:00:00Z',
    decidedBy: null, decidedAtUtc: null, decisionReason: null, version: 1, appliedLines: 0, excludedLines: 0, applyFailureCode: null,
    ...overrides,
  }
}

const approved = (overrides: Record<string, unknown> = {}) => view({ status: 'Approved', decidedBy: 'SENTETIK-b',
  decidedAtUtc: '2026-12-03T09:00:00Z', version: 2, appliedLines: 2, ...overrides })

function respond(status: number, body: unknown, headers: Record<string, string> = {}) {
  // A fresh Response per call: a body can be read once.
  return vi.fn().mockImplementation(() => Promise.resolve(
    new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })))
}

function sent(fetchMock: ReturnType<typeof vi.fn>, index = 0) {
  const [url, init] = fetchMock.mock.calls[index] as [string, RequestInit]
  return { url, init, headers: init.headers as Record<string, string> }
}

afterEach(() => { vi.unstubAllGlobals() })

describe('Cari opening batch API client (P2-c)', () => {
  it('reads the chosen bytes as base64 without any text decoding', async () => {
    expect(await readCariFileAsBase64(new Blob([new Uint8Array([0xef, 0xbb, 0xbf, 0x41, 0x0a, 0xff])]))).toBe('77u/QQr/')
  })

  it('previews with the Cari client contract and the file as base64 JSON, never with an idempotency key', async () => {
    const fetchMock = respond(200, { fileName: FILE.fileName, contentSha256: SHA, lineCount: 2, groupCount: 1, createCount: 1,
      linkCount: 0, mapCount: 0, issues: [], warnings: [] })
    vi.stubGlobal('fetch', fetchMock)
    expect((await previewCariOpeningBatch(COMPANY, FILE)).type).toBe('previewed')
    const { url, init, headers } = sent(fetchMock)
    expect(url).toBe(`${CARI_OPENING_BATCHES_PATH}/preview`)
    expect(JSON.parse(init.body as string)).toEqual({ fileName: FILE.fileName, content: FILE.contentBase64 })
    expect(headers[COUNTERPARTY_CONTRACT_HEADER]).toBe(COUNTERPARTY_CONTRACT_VERSION)
    expect(headers['X-Company-Id']).toBe(COMPANY)
    expect(headers['Idempotency-Key']).toBeUndefined()
  })

  it('treats a refused preview by its code and a 5xx as unknown', async () => {
    vi.stubGlobal('fetch', respond(400, { code: 'counterparty_opening_batch_header_invalid' }))
    expect(await previewCariOpeningBatch(COMPANY, FILE))
      .toEqual({ type: 'refused', status: 400, code: 'counterparty_opening_batch_header_invalid' })
    vi.stubGlobal('fetch', respond(503, {}))
    expect(await previewCariOpeningBatch(COMPANY, FILE)).toEqual({ type: 'unknown', reason: 'service-unavailable' })
  })

  it('submits bound to the previewed hash: 201 is a first apply, 200 a replay only with both replay headers', async () => {
    const created = respond(201, view())
    vi.stubGlobal('fetch', created)
    expect(await submitCariOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toMatchObject({ type: 'applied', replayed: false })
    const { headers, init } = sent(created)
    expect(headers['Idempotency-Key']).toBe('SENTETIK-key-1')
    expect(headers[COUNTERPARTY_CONTRACT_HEADER]).toBe(COUNTERPARTY_CONTRACT_VERSION)
    expect(JSON.parse(init.body as string)).toEqual({ fileName: FILE.fileName, content: FILE.contentBase64, expectedContentSha256: SHA })

    vi.stubGlobal('fetch', respond(200, view(), { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'corr-1' }))
    expect(await submitCariOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toMatchObject({ type: 'applied', replayed: true })
    vi.stubGlobal('fetch', respond(200, view()))
    expect(await submitCariOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toEqual({ type: 'unknown', reason: 'undecodable' })
    vi.stubGlobal('fetch', respond(201, view({ contentSha256: 'd'.repeat(64) })))
    expect(await submitCariOpeningBatch(COMPANY, FILE, SHA, 'SENTETIK-key-1')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('returns the refused lines of a 409 stale approval and keeps a malformed issue list unknown', async () => {
    vi.stubGlobal('fetch', respond(409, { code: 'counterparty_opening_batch_stale',
      issues: [{ lineNumber: 3, field: 'taxId', code: 'account_exists' }] }))
    const decision = { approve: true, expectedVersion: 1, contentSha256: SHA, reason: null }
    expect(await decideCariOpeningBatch(COMPANY, BATCH, decision, 'SENTETIK-key-2')).toEqual({ type: 'failed', status: 409,
      code: 'counterparty_opening_batch_stale', replayed: false, issues: [{ lineNumber: 3, field: 'taxId', code: 'account_exists' }] })
    vi.stubGlobal('fetch', respond(409, { code: 'counterparty_opening_batch_stale', issues: 'x' }))
    expect(await decideCariOpeningBatch(COMPANY, BATCH, decision, 'SENTETIK-key-2')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('accepts a decision answer only for the same batch, hash and verdict, partial approvals included', async () => {
    const decision = { approve: true, expectedVersion: 1, contentSha256: SHA, reason: null }
    vi.stubGlobal('fetch', respond(200, { batch: approved({ appliedLines: 1 }), appliedLines: 1, totalLines: 2 }))
    expect(await decideCariOpeningBatch(COMPANY, BATCH, decision, 'k')).toMatchObject({ type: 'applied', replayed: false })
    vi.stubGlobal('fetch', respond(200, { batch: approved(), appliedLines: 2, totalLines: 2 }))
    expect(await decideCariOpeningBatch(COMPANY, BATCH, { ...decision, approve: false }, 'k'))
      .toEqual({ type: 'unknown', reason: 'undecodable' })
    vi.stubGlobal('fetch', respond(200, { batch: approved(), appliedLines: 2, totalLines: 2 }, { 'Idempotency-Replayed': 'true' }))
    expect(await decideCariOpeningBatch(COMPANY, BATCH, decision, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('excludes lines and accepts only an answer past the shown version with at least those lines excluded', async () => {
    const exclusion = { expectedVersion: 2, contentSha256: SHA, lineNumbers: [3], reason: 'SENTETIK' }
    const fetchMock = respond(200, { batch: approved({ version: 3, appliedLines: 1, excludedLines: 1 }), appliedLines: 1, totalLines: 1 })
    vi.stubGlobal('fetch', fetchMock)
    expect(await excludeCariOpeningBatchLines(COMPANY, BATCH, exclusion, 'k')).toMatchObject({ type: 'applied' })
    expect(sent(fetchMock).url).toBe(`${CARI_OPENING_BATCHES_PATH}/${BATCH}/exclusions`)
    vi.stubGlobal('fetch', respond(200, { batch: approved({ version: 2, appliedLines: 1, excludedLines: 1 }), appliedLines: 1, totalLines: 1 }))
    expect(await excludeCariOpeningBatchLines(COMPANY, BATCH, exclusion, 'k')).toEqual({ type: 'unknown', reason: 'undecodable' })
  })

  it('pages the preparer lines and the approver review lines with offset and limit only', async () => {
    const page = { batchId: BATCH, version: 1, total: 2, offset: 0, items: [] }
    const fetchMock = respond(200, page)
    vi.stubGlobal('fetch', fetchMock)
    expect((await fetchCariOpeningBatchLines(COMPANY, BATCH, false, 0)).type).toBe('ok-single')
    expect(sent(fetchMock).url).toBe(`${CARI_OPENING_BATCHES_PATH}/${BATCH}/lines?offset=0&limit=100`)
    expect((await fetchCariOpeningBatchLines(COMPANY, BATCH, true, 0)).type).toBe('ok-single')
    expect(sent(fetchMock, 1).url).toBe(`${CARI_OPENING_BATCHES_PATH}/${BATCH}/review/lines?offset=0&limit=100`)
    vi.stubGlobal('fetch', respond(200, page))
    expect(await fetchCariOpeningBatchLines(COMPANY, BATCH, true, 100)).toEqual({ type: 'malformed' })
  })

  it('reads the review queue and passes an error status through for the shell states', async () => {
    vi.stubGlobal('fetch', respond(200, { items: [view()] }))
    expect(await fetchCariOpeningBatchQueue(COMPANY)).toMatchObject({ type: 'ok-single' })
    vi.stubGlobal('fetch', respond(403, {}))
    expect(await fetchCariOpeningBatchQueue(COMPANY)).toMatchObject({ type: 'http', status: 403 })
  })
})
