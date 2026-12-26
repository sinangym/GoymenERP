import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { decodeCostDifference, fetchCostDifferences, sendCostDifference } from './manufacturingCostDifferenceApi'
import { ACCOUNTING_CAPABILITY } from './capabilities'
import { COMPANY_A, COMPANY_B, PREPARER, APPROVER, ACCOUNT_DEBIT, ACCOUNT_CREDIT, PERIOD_SEPTEMBER, installFetch, json, renderAt, requestsFor } from './testHarness'
import { keyProbes } from './exactKeysTestSupport'

const proposalId = 'c0623000-0000-4000-8000-000000000001'
const source = 'c0623000-0000-4000-8000-000000000002'
const fixture = (patch: Record<string, unknown> = {}) => ({ proposalId, companyId: COMPANY_A, manufacturingOrderId: source,
  generationId: source, generationVersion: '2', status: 'Prepared', version: 2, signedTlDifference: '600',
  outputs: [{ outputId: source, receiptMovementId: source, labelId: source, netQuantityKg: '100', remainingQuantityKg: '70',
    consumedQuantityKg: '30', tlUnitCostPerKg: '20', remainingTlValue: '1400', consumedTlDifference: '600', usdUnitCostPerKg: '4', originalTlAmount: '2000' }],
  sourceOccurredAtUtc: '2026-11-17T09:00:00Z', periodId: PERIOD_SEPTEMBER, accountingDate: '2026-09-17', transactionDate: '2026-09-16',
  debitAccountId: ACCOUNT_DEBIT, creditAccountId: ACCOUNT_CREDIT, preparedBy: PREPARER, approvedBy: null, journalId: null,
  reason: 'SENTETIK source cost', accountPlan: { packageId: source, packageVersion: 2, catalogVersion: 1,
    sourceVersion: 'SENTETIK-plan', sha256: 'a'.repeat(64), debit: { accountId: ACCOUNT_DEBIT, code: '620', name: 'SENTETIK debit' },
    credit: { accountId: ACCOUNT_CREDIT, code: '151', name: 'SENTETIK credit' } }, ...patch })

afterEach(() => { cleanup(); vi.unstubAllGlobals() })
describe('manufacturing consumed cost accounting suggestion', () => {
  it('displays the exact backend quantity fraction without computing or accepting a money fraction', () => {
    const output = { ...fixture().outputs[0], remainingQuantityKg: '2 / 3', consumedQuantityKg: '1 / 3' }
    expect(decodeCostDifference(fixture({ outputs: [output] }), COMPANY_A)?.outputs[0].consumedQuantityKg).toBe('1 / 3')
    for (const quantity of ['1/3', '1 / 0', '-1 / 3', '01 / 3', '1 / 03', 'NaN']) {
      expect(decodeCostDifference(fixture({ outputs: [{ ...output, consumedQuantityKg: quantity }] }), COMPANY_A)).toBeNull()
    }
    expect(decodeCostDifference(fixture({ outputs: [{ ...output, consumedTlDifference: '1 / 3' }] }), COMPANY_A)).toBeNull()
  })
  it('preserves decimal text and refuses foreign or incomplete preparation', () => {
    expect(decodeCostDifference(fixture(), COMPANY_A)?.signedTlDifference).toBe('600')
    expect(decodeCostDifference(fixture({ companyId: COMPANY_B }), COMPANY_A)).toBeNull()
    expect(decodeCostDifference(fixture({ periodId: null }), COMPANY_A)).toBeNull()
    expect(decodeCostDifference(fixture({ signedTlDifference: 600 }), COMPANY_A)).toBeNull()
    expect(decodeCostDifference(fixture({ status: 'Posted', approvedBy: PREPARER, journalId: source }), COMPANY_A)).toBeNull()
  })
  it('shows the source without offering the maker an approval', async () => {
    const requests = installFetch({ identityUserId: PREPARER, capabilities: [ACCOUNTING_CAPABILITY.costDifferenceApprove],
      respond: url => url.endsWith('/manufacturing-cost-differences') ? json({ companyId: COMPANY_A, items: [fixture()] }) : undefined })
    renderAt('/muhasebe/uretim-maliyet-farki-onay')
    fireEvent.click(await screen.findByRole('button', { name: 'Öneriyi aç' }))
    expect(screen.getByRole('table', { name: 'Üretim maliyet farkları' })).toBeTruthy()
    expect(screen.getByRole('table', { name: 'Çıktı' })).toBeTruthy()
    expect(await screen.findByText('Hazırladığınız öneriyi başka bir muhasebe yetkilisi onaylamalı.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Onayla ve fişi oluştur' })).toBeNull()
    expect(requests.filter(request => request.method === 'POST')).toHaveLength(0)
  })
  it.each([['mikroOwned', 'Resmî fişi Mikro\'da; ERP yalnız yönetim maliyetini gösterir'], ['ownerUnknown', 'Resmî defter sahibi tanımlı değil']])(
    'says %s instead of a waiting state and offers neither preparation nor approval', async (mark, label) => {
      const waiting = { status: 'AwaitingPreparation', version: 1, periodId: null, accountingDate: null, transactionDate: null, debitAccountId: null,
        creditAccountId: null, preparedBy: null, reason: null, accountPlan: null }
      for (const [path, capability, item, button] of [['/muhasebe/uretim-maliyet-farklari', ACCOUNTING_CAPABILITY.costDifferencePrepare, waiting, 'Onaya hazırla'],
        ['/muhasebe/uretim-maliyet-farki-onay', ACCOUNTING_CAPABILITY.costDifferenceApprove, {}, 'Onayla ve fişi oluştur']] as const) {
        const requests = installFetch({ identityUserId: APPROVER, capabilities: [capability],
          respond: url => url.endsWith('/manufacturing-cost-differences') ? json({ companyId: COMPANY_A, items: [fixture({ ...item, [mark]: true })] }) : undefined })
        renderAt(path)
        fireEvent.click(await screen.findByRole('button', { name: 'Öneriyi aç' }))
        expect(screen.getAllByText(label, { exact: false }).length).toBeGreaterThanOrEqual(2)
        expect(screen.queryByText(/Hazırlık bekliyor|Onay bekliyor/)).toBeNull(); expect(screen.queryByRole('button', { name: button })).toBeNull()
        expect(requests.filter(request => /account-plan/.test(request.url))).toHaveLength(0)
        cleanup(); vi.unstubAllGlobals()
      }
      for (const patch of [{ [mark]: false }, { mikroOwned: true, ownerUnknown: true }, { [mark]: true, status: 'Posted', version: 3, approvedBy: APPROVER, journalId: source }]) {
        expect(decodeCostDifference(fixture(patch), COMPANY_A)).toBeNull()
      }
    })
  it('keeps the exact command after an unknown response and retries its same key and body', async () => {
    let calls = 0
    const requests = installFetch({ identityUserId: APPROVER, capabilities: [ACCOUNTING_CAPABILITY.costDifferenceApprove], respond: (url, init) => {
      if (init?.method === 'POST') { calls++; return calls === 1 ? new Response('{}', { status: 503 }) : json(fixture({ status: 'Posted', version: 3, approvedBy: APPROVER, journalId: source })) }
      return url.endsWith('/manufacturing-cost-differences') ? json({ companyId: COMPANY_A, items: [fixture()] }) : undefined
    } })
    renderAt('/muhasebe/uretim-maliyet-farki-onay')
    fireEvent.click(await screen.findByRole('button', { name: 'Öneriyi aç' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Onayla ve fişi oluştur' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Aynı komutu yeniden gönder' }))
    await waitFor(() => expect(requestsFor(requests, '/approval', 'POST')).toHaveLength(2))
    const commands = requestsFor(requests, '/approval', 'POST')
    expect(commands[0].headers['Idempotency-Key']).toBe(commands[1].headers['Idempotency-Key'])
    expect(commands[0].body).toEqual(commands[1].body)
  })
  it('does not claim a malformed successful response is a definite refusal or success', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ status: 'Posted' })))
    expect(await sendCostDifference(COMPANY_A, { operation: 'approve', id: proposalId, key: 'same-key', request: { expectedVersion: 2 } })).toEqual({ type: 'unknown' })
  })
})
describe('manufacturing cost difference exact key sets', () => {
  it('rejects an unknown or missing key on the proposal, an output, the account plan and its accounts', () => {
    expect(decodeCostDifference(fixture(), COMPANY_A)).not.toBeNull()
    for (const [label, body] of keyProbes(fixture(), [[[], 'reason'], [['outputs', 0], 'labelId'], [['accountPlan'], 'sha256'],
      [['accountPlan', 'debit'], 'name'], [['accountPlan', 'credit'], 'code']]))
      expect(decodeCostDifference(body, COMPANY_A), label).toBeNull()
  })
  it('rejects an unknown or missing key on the list envelope', async () => {
    const list = { companyId: COMPANY_A, items: [fixture()] }
    vi.stubGlobal('fetch', vi.fn(async () => json(list)))
    expect((await fetchCostDifferences(COMPANY_A)).type).toBe('ok-single')
    for (const [label, body] of keyProbes(list, [[[], 'companyId'], [['items', 0], 'version']])) {
      vi.stubGlobal('fetch', vi.fn(async () => json(body)))
      expect((await fetchCostDifferences(COMPANY_A)).type, label).toBe('malformed')
    }
  })
})
describe('FNS-D265 General Manager hold', () => {
  it('maps the hold to a definite refusal that says who it waits for and keeps the proposal listed', async () => {
    const requests = installFetch({ identityUserId: APPROVER, capabilities: [ACCOUNTING_CAPABILITY.costDifferenceApprove], respond: (url, init) => {
      if (init?.method === 'POST') return json({ code: 'accounting_cost_correction_general_manager_pending' }, 422)
      return url.endsWith('/manufacturing-cost-differences') ? json({ companyId: COMPANY_A, items: [fixture()] }) : undefined
    } })
    renderAt('/muhasebe/uretim-maliyet-farki-onay')
    fireEvent.click(await screen.findByRole('button', { name: 'Öneriyi aç' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Onayla ve fişi oluştur' }))
    const alert = await screen.findByText(/Genel Müdür onayı gerekiyor/)
    expect(alert.textContent).toContain('Genel Müdür onay adımı devreye alınana kadar fiş yazılmaz. Öneri ve tutar korunur.')
    expect(screen.queryByText('Aynı komutu yeniden gönder')).toBeNull()
    expect(requestsFor(requests, '/approval', 'POST')).toHaveLength(1)
    expect(screen.getByRole('table', { name: 'Üretim maliyet farkları' })).toBeTruthy()
  })
  it('treats the hold code as a definite 422 refusal', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({ code: 'accounting_cost_correction_general_manager_pending' }, 422)))
    expect(await sendCostDifference(COMPANY_A, { operation: 'approve', id: proposalId, key: 'same-key', request: { expectedVersion: 2 } }))
      .toEqual({ type: 'refused', status: 422, code: 'accounting_cost_correction_general_manager_pending' })
  })
})
