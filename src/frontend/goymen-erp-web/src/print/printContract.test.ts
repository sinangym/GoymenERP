import { describe, expect, it } from 'vitest'
import { decodePrintCommandResult, decodePrintJob, decodePrintJobDetail, decodePrintJobPage } from './printContract'

// SENTETIK data. Written in the belge-yazdirma slice; NOT RUN there (node_modules absent; nothing installed).
const company = '58000000-0000-4000-8000-000000000001'
const jobId = '58000000-0000-4000-8000-0000000000a1'
const job = {
  id: jobId, companyId: company, status: 'Sent', origin: 'Automatic', trigger: 'finance.receipt.submitted-for-approval',
  sourceKind: 'finance.manual-bank-payment', sourceId: '58000000-0000-4000-8000-0000000000b1',
  documentId: '58000000-0000-4000-8000-0000000000c1', documentVersion: '4', printerKey: 'muhasebe', attemptCount: 1,
  dispatchPending: false, failureCode: null, reprintOfJobId: null, reprintReason: null, requestedBy: 'SENTETIK-maker',
  queuedAtUtc: '2026-12-20T09:00:00+00:00', sentAtUtc: '2026-12-20T09:00:01+00:00', printedAtUtc: null, failedAtUtc: null, cancelledAtUtc: null, version: '3',
}

describe('print queue contract', () => {
  it('accepts the exact job and keeps sent apart from printed', () => {
    const decoded = decodePrintJob(job, company)
    expect(decoded?.status).toBe('Sent')
    expect(decoded?.printedAtUtc).toBeNull()
  })
  it('refuses a missing, extra or mistyped field', () => {
    const { version: _dropped, ...missing } = job
    expect(decodePrintJob(missing, company)).toBeNull()
    expect(decodePrintJob({ ...job, amount: '1250.50' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, attemptCount: '1' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, status: 'Basıldı' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, version: '0' }, company)).toBeNull()
  })
  it('refuses another company and broken server invariants', () => {
    expect(decodePrintJob({ ...job, companyId: '58000000-0000-4000-8000-000000000002' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, status: 'Printed' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, status: 'Failed', failedAtUtc: '2026-12-20T09:00:02Z' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, reprintReason: 'Kâğıt sıkıştı' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, origin: 'ManualReprint' }, company)).toBeNull()
  })
  it('accepts a stopped job only with its moment and code and never as sent', () => {
    const queued = { ...job, status: 'Queued', sentAtUtc: null }
    expect(decodePrintJob({ ...queued, status: 'Cancelled', cancelledAtUtc: '2026-12-20T09:05:00Z', failureCode: 'submission_superseded' }, company)?.status).toBe('Cancelled')
    expect(decodePrintJob({ ...queued, status: 'Cancelled', cancelledAtUtc: null, failureCode: 'submission_superseded' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, status: 'Cancelled', cancelledAtUtc: '2026-12-20T09:05:00Z', failureCode: 'submission_superseded' }, company)).toBeNull()
  })
  it('accepts a manual first print with a reason and without a repeated job', () => {
    expect(decodePrintJob({ ...job, origin: 'ManualFirstPrint', reprintReason: 'Dekont sonradan geldi' }, company)?.origin).toBe('ManualFirstPrint')
    expect(decodePrintJob({ ...job, origin: 'ManualFirstPrint' }, company)).toBeNull()
    expect(decodePrintJob({ ...job, origin: 'ManualFirstPrint', reprintReason: 'x y z', reprintOfJobId: jobId }, company)).toBeNull()
  })
  it('decodes a page without duplicates and a canonical cursor', () => {
    expect(decodePrintJobPage({ companyId: company, items: [job], nextCursor: '17' }, company)?.items).toHaveLength(1)
    expect(decodePrintJobPage({ companyId: company, items: [job, job], nextCursor: null }, company)).toBeNull()
    expect(decodePrintJobPage({ companyId: company, items: [job], nextCursor: 'abc' }, company)).toBeNull()
  })
  it('decodes the history in sequence for the requested job only', () => {
    const step = { sequence: 1, kind: 'Queued', statusAfter: 'Queued', actorType: 'System',
      actorId: 'inbox.printing.receipt-auto-print', atUtc: '2026-12-20T09:00:00Z', detail: null }
    expect(decodePrintJobDetail({ job, history: [step] }, company, jobId)?.history).toHaveLength(1)
    expect(decodePrintJobDetail({ job, history: [{ ...step, sequence: 2 }] }, company, jobId)).toBeNull()
    expect(decodePrintJobDetail({ job, history: [step] }, company, '58000000-0000-4000-8000-0000000000a2')).toBeNull()
  })
  it('requires a job on a succeeded command and allows none on a refusal', () => {
    expect(decodePrintCommandResult({ outcome: 'Succeeded', job, isReplay: false, originalCorrelationId: 'c', code: null }, company)).not.toBeNull()
    expect(decodePrintCommandResult({ outcome: 'Succeeded', job: null, isReplay: false, originalCorrelationId: 'c', code: null }, company)).toBeNull()
    expect(decodePrintCommandResult({ outcome: 'ValidationFailed', job: null, isReplay: false, originalCorrelationId: 'c',
      code: 'print_job_not_retryable' }, company)?.code).toBe('print_job_not_retryable')
  })
})
