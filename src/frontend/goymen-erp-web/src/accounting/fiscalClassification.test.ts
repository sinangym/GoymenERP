import { afterEach, describe, expect, it, vi } from 'vitest'
import { decodeFiscalWorkspace, fiscalAttempt, recordFiscalShares, type FiscalLine } from './fiscalClassificationApi'
const company = 'aaaaaaaa-0000-0000-0000-000000000001'
const line: FiscalLine = { sourceId: 'aaaaaaaa-0000-0000-0000-000000000002', sourceLineId: 'aaaaaaaa-0000-0000-0000-000000000003',
  sourceVersion: '9007199254740993', admissionVersion: '9007199254740993', classificationVersion: '0',
  unitId: 'aaaaaaaa-0000-0000-0000-000000000004', unitProfileId: 'aaaaaaaa-0000-0000-0000-000000000005',
  unitProfileVersion: '9007199254740993', quantityScale: 2, sourceQuantity: '12345678901234567890.12', state: 'AdmissionWaiting',
  shares: [{ purpose: 'resale', quantity: '12345678901234567890.12' }] }
const workspace = () => ({ companyId: company, lines: [line], nextOffset: null })
afterEach(() => vi.unstubAllGlobals())
describe('native fiscal classification workspace', () => {
  it('preserves quantity and I64 identity lexemes without JS arithmetic', () => {
    expect(decodeFiscalWorkspace(workspace(), company)?.lines[0]).toEqual(line)
    const attempt = fiscalAttempt(line, '12345678901234567890,11', '0,01', 'SENTETIK-key')
    expect(attempt?.body).toContain('"expectedAdmissionVersion":9007199254740993')
    expect(attempt?.body).toContain('"quantity":12345678901234567890.11')
    expect(attempt?.body).toContain('"quantity":0.01')
  })
  it('keeps owner-supplied invoice and line labels without deriving a unit name', () => {
    const label = { ...line, sourceInvoiceNumber: 'SENTETIK-ALIS-2026', sourceLineNumber: 4 }
    const answer = decodeFiscalWorkspace({ ...workspace(), lines: [label] }, company)
    expect(answer?.lines[0].sourceInvoiceNumber).toBe('SENTETIK-ALIS-2026')
    expect(answer?.lines[0].sourceLineNumber).toBe(4)
    expect(answer?.lines[0]).not.toHaveProperty('unitName')
  })
  it.each([{ sourceInvoiceNumber: 123 }, { sourceInvoiceNumber: '' }, { sourceLineNumber: '4' }, { sourceLineNumber: 0 }])('rejects malformed owner labels %j', extra => {
    expect(decodeFiscalWorkspace({ ...workspace(), lines: [{ ...line, ...extra }] }, company)).toBeNull()
  })
  it('supports approved 28-scale quantity without inventing kilograms', () => {
    const precise = { ...line, quantityScale: 28, sourceQuantity: '0.0000000000000000000000000001', shares: [{ purpose: 'resale', quantity: '0.0000000000000000000000000001' }] }
    expect(decodeFiscalWorkspace({ ...workspace(), lines: [precise] }, company)).not.toBeNull()
    expect(fiscalAttempt({ ...precise, shares: [] } as FiscalLine, '', '0,0000000000000000000000000001', 'key')?.body).toContain('"quantity":0.0000000000000000000000000001')
  })
  it.each(['Posted', 'Cancelled'])('refuses unsupported %s source', state => {
    expect(decodeFiscalWorkspace({ ...workspace(), lines: [{ ...line, state }] }, company)).toBeNull()
  })
  it('binds an unposted native voucher version exactly and omits the field for waiting admission', () => {
    const draft: FiscalLine = { ...line, state: 'AwaitingPosting', sourceLineNumber: 4, voucherId: line.unitId, voucherVersion: '9007199254740995' }
    expect(decodeFiscalWorkspace({ ...workspace(), lines: [draft] }, company)).not.toBeNull()
    expect(fiscalAttempt(draft, '', '10', 'draft-key')?.body).toContain('"expectedVoucherVersion":9007199254740995')
    expect(fiscalAttempt(line, '', '10', 'waiting-key')?.body).not.toContain('expectedVoucherVersion')
  })
  it.each([{ voucherId: null }, { voucherVersion: null }, { voucherVersion: '0' }, { voucherVersion: 2 }, { sourceLineNumber: null }])('refuses incomplete current voucher proof %j', fault => {
    const draft = { ...line, state: 'AwaitingPosting', sourceLineNumber: 4, voucherId: line.unitId, voucherVersion: '2', ...fault }
    expect(decodeFiscalWorkspace({ ...workspace(), lines: [draft] }, company)).toBeNull()
  })
  it('does not attach a voucher to an AdmissionWaiting source', () => {
    expect(decodeFiscalWorkspace({ ...workspace(), lines: [{ ...line, voucherId: line.unitId, voucherVersion: '2' }] }, company)).toBeNull()
  })
  it.each(['company', 'unknown-member', 'duplicate-line', 'numeric-version', 'precision', 'unknown-purpose'])('refuses %s source drift', fault => {
    const body = workspace() as unknown as Record<string, unknown>
    if (fault === 'company') body.companyId = line.sourceId
    if (fault === 'unknown-member') body.accounts = []
    if (fault === 'duplicate-line') body.lines = [line, line]
    if (fault === 'numeric-version') body.lines = [{ ...line, admissionVersion: 9007199254740992 }]
    if (fault === 'precision') body.lines = [{ ...line, sourceQuantity: '79228162514264337593543950336' }]
    if (fault === 'unknown-purpose') body.lines = [{ ...line, shares: [{ purpose: 'expense', quantity: '1' }] }]
    expect(decodeFiscalWorkspace(body, company)).toBeNull()
  })
  it.each(['1.2', '-1', '1e3', '0', '1,00000000000000000000000000001'])('refuses invalid input %s before transport', input => {
    expect(fiscalAttempt(line, input, '', 'key')).toBeNull()
  })
  it('keeps a release-fence denial uncertain because the command may already be committed', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{}', { status: 403 })))
    const attempt = fiscalAttempt(line, '', '10', 'same-key')!
    expect(await recordFiscalShares(company, attempt)).toEqual({ type: 'unknown', status: 403 })
  })
  it('retries exactly the original unknown request and idempotency key', async () => {
    const fetcher = vi.fn().mockRejectedValueOnce(new Error('lost response')).mockResolvedValueOnce(new Response('{}', { status: 200 }))
    vi.stubGlobal('fetch', fetcher)
    const attempt = fiscalAttempt(line, '', '12345678901234567890,12', 'SENTETIK-key')!
    expect(await recordFiscalShares(company, attempt)).toEqual({ type: 'unknown' })
    expect(await recordFiscalShares(company, attempt)).toEqual({ type: 'acknowledged' })
    expect(fetcher.mock.calls[0][1]).toEqual(fetcher.mock.calls[1][1])
  })
})
