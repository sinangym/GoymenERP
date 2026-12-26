import { beforeEach, describe, expect, it, vi } from 'vitest'
import { financeReasonText } from './financeReasonText'
import { fetchSalesInvoice, sendInvoiceFinalization } from './invoiceApi'
import { resendWaiting, type WaitingLine } from './waitingResend'

vi.mock('./invoiceApi', () => ({ fetchSalesInvoice: vi.fn(), sendInvoiceFinalization: vi.fn() }))

const read = vi.mocked(fetchSalesInvoice)
const send = vi.mocked(sendInvoiceFinalization)
const detail = (financeStatus: string, reason: string | null = null) =>
  ({ state: 'Finalized', version: '4', finalization: { financeStatus, lastOutcome: reason, lastOutcomeParsed: { reason } } }) as never
const rows = [{ id: 'a', documentNo: 'SF-1' }, { id: 'b', documentNo: 'SF-2' }]

describe('resendWaiting', () => {
  beforeEach(() => vi.resetAllMocks())

  it('sends only the waiting invoices and shows each answer, keeping the key of an unknown one', async () => {
    read.mockImplementation(async (id) => ({ type: 'ok-single', data: detail(id === 'a' ? 'admitted' : 'waiting') }))
    send.mockResolvedValue({ type: 'network-error' })
    const keys = new Map<string, string>()
    const lines: WaitingLine[] = []
    await resendWaiting(rows, 'company', keys, (line) => lines.push(line), () => true)
    expect(lines).toEqual([{ id: 'b', documentNo: 'SF-2', result: { kind: 'unknown' } }])
    expect(send).toHaveBeenCalledTimes(1)
    const first = send.mock.calls[0][2].idempotencyKey

    send.mockResolvedValue({ type: 'succeeded', data: detail('waiting', 'finance_invoice_opening_cutoff_not_confi') })
    lines.length = 0
    await resendWaiting(rows, 'company', keys, (line) => lines.push(line), () => true)
    expect(send.mock.calls[1][2].idempotencyKey).toBe(first)
    expect(lines[0].result).toEqual({ kind: 'waiting', reason: 'Açılış kesim tarihi onaylanmadı.' })
    expect(keys.size).toBe(0)
  })

  it('stops at a denial', async () => {
    read.mockResolvedValue({ type: 'ok-single', data: detail('waiting') })
    send.mockResolvedValue({ type: 'http', status: 403, problem: null })
    expect(await resendWaiting(rows, 'company', new Map(), () => {}, () => true)).toEqual({ denied: 403 })
    expect(send).toHaveBeenCalledTimes(1)
  })

  it('matches a reason by the forty characters Sales keeps', () => {
    expect(financeReasonText('finance_invoice_date_required_for_openin')).toBe('Fatura tarihi olmadan açılış kesimiyle karşılaştırılamaz.')
    expect(financeReasonText('denied')).toBeNull()
  })
})
