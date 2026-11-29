import { afterEach, expect, it, vi } from 'vitest'
import { sendPaymentAllocation, type PaymentAllocationRequest } from './PaymentAllocationHttp'

const id = (n: number) => `${n.toString().padStart(8, '0')}-1111-4111-8111-111111111111`
const company = id(1), allocation = id(2), payment = id(3), item = id(4)
afterEach(() => vi.unstubAllGlobals())

it.each(['create', 'release'] as const)('settles %s only for its retained own economic date and never substitutes the audit timestamp', async (operation) => {
  const request: PaymentAllocationRequest = operation === 'create'
    ? { operation, body: { allocationId: allocation, paymentId: payment, expectedPaymentVersion: '3', openItemId: item,
      expectedOpenItemVersion: '1', amount: '25.00', reason: 'SENTETIK', economicDate: '2026-11-30' } }
    : { operation, body: { allocationId: allocation, expectedAllocationVersion: '1', expectedOpenItemVersion: '2',
      reason: 'SENTETIK', economicDate: '2026-12-05' } }
  let date = request.body.economicDate
  const fetchMock = vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
    expect(JSON.parse(String(init?.body))).toEqual(request.body)
    return new Response(JSON.stringify({ outcome: 'Succeeded', isReplay: false, originalCorrelationId: '', issues: [], resource: {
      id: allocation, companyId: company, paymentId: payment, openItemId: item, currencyId: id(5), amount: '25.00',
      status: operation === 'create' ? 'Active' : 'Released', version: operation === 'create' ? '1' : '2',
      reason: 'SENTETIK', createdBy: 'SENTETIK', createdAtUtc: '2026-12-06T08:00:00Z',
      releasedBy: operation === 'create' ? null : 'SENTETIK', releasedAtUtc: operation === 'create' ? null : '2026-12-06T08:00:00Z',
      releaseReason: operation === 'create' ? null : 'SENTETIK',
      ...(operation === 'create' ? { economicDate: date } : { economicDate: '2026-11-30', releaseEconomicDate: date }),
    } }))
  })
  vi.stubGlobal('fetch', fetchMock)
  expect((await sendPaymentAllocation(company, 'SENTETIK-key', request)).kind).toBe('answered')
  date = '2026-12-06'
  expect((await sendPaymentAllocation(company, 'SENTETIK-key', request)).kind).toBe('unknown')
})
