/**
 * Test-only SENTETIK fixtures for the E-18 cash account master (NOT_ENV). Every identity is synthetic.
 */

export const CA_COMPANY = '11111111-1111-4111-8111-111111111111'
export const CA_OTHER_COMPANY = '99999999-9999-4999-8999-999999999999'
export const CA_CURRENCY = '22222222-2222-4222-8222-222222222222'
export const CA_OTHER_CURRENCY = '33333333-3333-4333-8333-333333333333'
export const caId = (n: number) => `cccccccc-0000-4000-8000-${String(n).padStart(12, '0')}`

export function account(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    id: caId(1),
    companyId: CA_COMPANY,
    currencyId: CA_CURRENCY,
    displayName: 'Merkez kasa',
    status: 'Approved',
    isActive: true,
    rejectionReason: null,
    pendingChange: null,
    version: '3',
    ...overrides,
  }
}

export function item(view: Record<string, unknown> = account(), isOwnProposal = false,
  isOwnPendingChange = false): Record<string, unknown> {
  return { account: view, isOwnProposal, isOwnPendingChange }
}

export function masterPage(items: readonly Record<string, unknown>[] = [item()],
  companyId = CA_COMPANY): Record<string, unknown> {
  return { companyId, items }
}

export function candidates(items: readonly Record<string, unknown>[] = [
  { currencyId: CA_CURRENCY, code: 'TRY', displayLabel: 'Türk lirası' },
  { currencyId: CA_OTHER_CURRENCY, code: 'USD', displayLabel: 'ABD doları' },
], companyId = CA_COMPANY): Record<string, unknown> {
  return { companyId, items }
}

export function commandResult(resource: Record<string, unknown> | null, overrides: Record<string, unknown> = {}) {
  return {
    outcome: resource === null ? 'ValidationFailed' : 'Succeeded',
    resource,
    isReplay: false,
    originalCorrelationId: '',
    issues: [],
    ...overrides,
  }
}

export const jsonResponse = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
