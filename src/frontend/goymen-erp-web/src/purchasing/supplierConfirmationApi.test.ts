import { afterEach, describe, expect, it, vi } from 'vitest'
import { confirmationCommand, decodeSupplierConfirmation, sendSupplierConfirmation, type ConfirmationCommand } from './supplierConfirmationApi'
const COMPANY = '11111111-1111-4111-8111-111111111111', ORDER = '22222222-2222-4222-8222-222222222222', DOC = '33333333-3333-4333-8333-333333333333', ID = '44444444-4444-4444-8444-444444444444', SHA = 'a'.repeat(64)
const record = { id: ID, companyId: COMPANY, orderId: ORDER, orderVersion: '9007199254740993', supplierPartyId: DOC,
  documentId: DOC, documentVersion: 3, documentSha256: SHA, draftAnswerId: null, draftAnswerSha256: null, recordedBy: 'SENTETIK-human', recordedAtUtc: '2026-11-30T00:00:00Z' }
const command: ConfirmationCommand = { kind: 'record', confirmationId: ID, expectedOrderVersion: record.orderVersion, document: { documentId: DOC, versionNo: 3, sha256: SHA } }
afterEach(() => vi.unstubAllGlobals())
describe('B3 native supplier confirmation wire', () => {
  it('preserves exact Int64 version and actual document identity; wrong company/malformed provenance is refused', () => {
    expect(decodeSupplierConfirmation(record,COMPANY,ORDER)).toEqual(record)
    expect(decodeSupplierConfirmation({ ...record, orderVersion: Number(record.orderVersion) },COMPANY,ORDER)).toBeNull()
    expect(decodeSupplierConfirmation(record,ORDER,ORDER)).toBeNull()
    expect(decodeSupplierConfirmation({ ...record, draftAnswerSha256: SHA },COMPANY,ORDER)).toBeNull()
    expect(confirmationCommand(command)).toBe(true)
    expect(confirmationCommand({ ...command, grant: true })).toBe(false)
  })
  it('accepts native fresh 200 without replay headers and freezes the actual document version/hash', async () => {
    const fetcher = vi.fn().mockResolvedValue(new Response(JSON.stringify({ record, isReplay: false, originalCorrelationId: 'original' }),{ status: 200 }))
    vi.stubGlobal('fetch',fetcher)
    expect((await sendSupplierConfirmation(COMPANY,ORDER,command,'same-key')).type).toBe('applied')
    const init = fetcher.mock.calls[0][1] as RequestInit
    expect(JSON.parse(init.body as string)).toEqual({ confirmationId: ID, expectedOrderVersion: record.orderVersion, document: command.document })
    expect((init.headers as Record<string,string>)['Idempotency-Key']).toBe('same-key')
  })
  it.each([401,403])('withholds postcommit authority refusal %s as UNKNOWN and resolves the same key from its original receipt after authority returns', async status => {
    const fetcher = vi.fn().mockResolvedValueOnce(new Response('{}',{ status }))
      .mockResolvedValueOnce(new Response(JSON.stringify({ record,isReplay: true,originalCorrelationId: 'original' }),{ status: 200,headers: { 'Idempotency-Replayed': 'true','Idempotency-Original-Correlation-Id': 'original' } }))
    vi.stubGlobal('fetch',fetcher)
    expect(await sendSupplierConfirmation(COMPANY,ORDER,command,'retained-key')).toMatchObject({ type: 'unknown',authorityStatus: status })
    expect((await sendSupplierConfirmation(COMPANY,ORDER,command,'retained-key')).type).toBe('applied')
    expect(fetcher.mock.calls[1][1]).toEqual(fetcher.mock.calls[0][1])
  })
  it('retains source-upload postcommit 403 and binds the exact native vault receipt on the same-key replay', async () => {
    const source: ConfirmationCommand = { kind: 'source',draft: { answerId: ID,draftJson: '{"SENTETIK":"frozen-own-draft"}' },sizeBytes: 100,sha256: SHA }
    const document = { id: DOC,companyId: COMPANY,ownerKind: 'purchasing.purchase-order',ownerId: ORDER,versionNo: 1,fileName: 'supplier-confirmation.pdf',contentType: 'application/pdf',sizeBytes: 100,sha256: SHA,scanState: 'Clean',downloadable: true,uploadedBy: 'SENTETIK-human',uploadedAtUtc: '2026-11-30T00:00:00Z' }
    const fetcher = vi.fn().mockResolvedValueOnce(new Response('{}',{ status: 403 })).mockResolvedValueOnce(new Response(JSON.stringify({ document,duplicates: [],isReplay: true,originalCorrelationId: 'source-original' }),{ status: 200,headers: { 'Idempotency-Replayed': 'true','Idempotency-Original-Correlation-Id': 'source-original' } }))
    vi.stubGlobal('fetch',fetcher)
    expect((await sendSupplierConfirmation(COMPANY,ORDER,source,'source-key')).type).toBe('unknown')
    expect(await sendSupplierConfirmation(COMPANY,ORDER,source,'source-key')).toMatchObject({ type: 'applied',replayed: true,data: { kind: 'source',document: { id: DOC,versionNo: 1,sha256: SHA } } })
    expect(fetcher.mock.calls[1][1]).toEqual(fetcher.mock.calls[0][1])
    expect(JSON.parse(fetcher.mock.calls[0][1].body as string)).toEqual({ draft: source.draft })
  })
  it('requires the original correlation on replay and does not accept another selected document', async () => {
    vi.stubGlobal('fetch',vi.fn().mockImplementation(() => Promise.resolve(new Response(JSON.stringify({ record, isReplay: true, originalCorrelationId: 'original' }),{ status: 200, headers: { 'Idempotency-Replayed': 'true' } }))))
    expect((await sendSupplierConfirmation(COMPANY,ORDER,command,'key')).type).toBe('unknown')
    vi.stubGlobal('fetch',vi.fn().mockResolvedValue(new Response(JSON.stringify({ record: { ...record, documentVersion: 4 }, isReplay: false, originalCorrelationId: 'original' }),{ status: 200 })))
    expect((await sendSupplierConfirmation(COMPANY,ORDER,command,'key')).type).toBe('unknown')
  })
})
