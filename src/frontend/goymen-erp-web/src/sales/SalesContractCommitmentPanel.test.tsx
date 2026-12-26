/**
 * AG-079 / AG-108 (SAT-D524, K-04): the bağlantı panel shows the server's committed / bound / remaining text (20 → 22 leaves 78),
 * the strict decoder refuses an unknown key, a bind sends the commitment's version, the exceeded refusal is named "ayrı ticari
 * revizyon", and an unknown outcome keeps the same key for the retry. Checked through the presentational view with a stub
 * transport (the contract screen is not routed yet). Every identity is synthetic.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { OrderCommandOutcome } from './orderAttempt'
import { decodeSalesContractCommitment, type CommitmentMutation, type SalesContractCommitment } from './salesContractCommitment'
import { SALES_CONTRACT_COMMITMENT_TEXT as T } from './salesContractCommitmentText'
import { CommitmentView, type PendingCommitmentAction } from './SalesContractCommitmentPanel'

type Body = Record<string, any>

const CONTRACT = '5c5c5c5c-5c5c-4c5c-8c5c-5c5c5c5c5c5c'
const ORDER = '6d6d6d6d-6d6d-4d6d-8d6d-6d6d6d6d6d6d'
const LINE = '7e7e7e7e-7e7e-4e7e-8e7e-7e7e7e7e7e7e'
const PRODUCT = '8f8f8f8f-8f8f-4f8f-8f8f-8f8f8f8f8f8f'
const ALLOCATION = '9a9a9a9a-9a9a-4a9a-8a9a-9a9a9a9a9a9a'

const wire = (overrides: Body = {}): Body => ({
  contractId: CONTRACT, contractNo: 1, partyId: '11111111-1111-4111-8111-111111111111',
  companyAccountId: '22222222-2222-4222-8222-222222222222', unitId: '33333333-3333-4333-8333-333333333333',
  committedQuantity: '100', allocatedQuantity: '40', productUndeterminedQuantity: '60', shippedQuantity: '15',
  determinedNotShippedQuantity: '25', notShippedQuantity: '85', openShipmentRequestQuantity: '5', version: '3',
  createdBy: 'synthetic-seller',
  createdAtUtc: '2026-12-20T06:00:00+00:00',
  increaseProposals: [],
  allocations: [{
    allocationId: ALLOCATION, orderId: ORDER, orderLineId: LINE, productId: PRODUCT, revision: 2, quantity: '22', isActive: true,
    revisions: [
      { revision: 1, quantity: '20', delta: '20', change: 'Bound', productId: PRODUCT, recordedBy: 'synthetic-seller',
        recordedAtUtc: '2026-12-20T06:00:00+00:00', reason: null },
      { revision: 2, quantity: '22', delta: '2', change: 'Revised', productId: PRODUCT, recordedBy: 'synthetic-seller',
        recordedAtUtc: '2026-12-20T07:00:00+00:00', reason: null },
    ],
  }],
  ...overrides,
})

const commitment = (overrides: Body = {}) => decodeSalesContractCommitment(wire(overrides)) as SalesContractCommitment

afterEach(cleanup)

describe('SalesContractCommitmentPanel', () => {
  it('decodes the server text strictly and refuses an unknown key', () => {
    expect(decodeSalesContractCommitment(wire())?.productUndeterminedQuantity).toBe('60')
    expect(decodeSalesContractCommitment(wire({ shippedQuantity: null }))).toBeNull()
    expect(decodeSalesContractCommitment({ ...wire(), extra: true })).toBeNull()
    expect(decodeSalesContractCommitment(wire(), '00000000-0000-4000-8000-000000000001')).toBeNull()
  })

  it('says the shipment is unknown instead of showing 0', () => {
    const unknown = decodeSalesContractCommitment(wire({ shippedQuantity: null, determinedNotShippedQuantity: null,
      notShippedQuantity: null, openShipmentRequestQuantity: null })) as SalesContractCommitment
    render(<CommitmentView contractId={CONTRACT} commitment={unknown} canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    expect(screen.getByTestId(`sales-contract-commitment-${CONTRACT}-figures`).textContent).toContain(T.shippedUnknown)
  })

  it('shows T−Ü, Ü−S and T−S (100/40/15 → 60/25/85) and the open requests separately, never a lone remaining', () => {
    render(<CommitmentView contractId={CONTRACT} commitment={commitment()} canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    const figures = screen.getByTestId(`sales-contract-commitment-${CONTRACT}-figures`).textContent
    expect(figures).toContain(T.productUndetermined('60'))
    expect(figures).toContain(T.determinedNotShipped('25'))
    expect(figures).toContain(T.notShipped('85'))
    expect(screen.getByTestId(`sales-contract-commitment-${CONTRACT}-open-requests`).textContent).toBe(T.openRequests('5'))
    expect(screen.queryByTestId(`sales-contract-commitment-${CONTRACT}-bind`)).toBeNull()
  })

  it('AG-049: shows the bağlantı\'s four buckets and the excess as the server sent them (SAT-D561: 100, share 25, 25 shipped, 5 returned), never recomputed', () => {
    const view = decodeSalesContractCommitment(wire({ quantityBuckets:
      { productUndetermined: '75', notRequested: '0', openRequested: '0', countedShipped: '25', overShipped: '0', requestedBeyondShare: '0',
        totalShipped: '25', remaining: '75', returned: '5', withCustomer: '20', shareCorrectionWaiting: '5' } })) as SalesContractCommitment
    render(<CommitmentView contractId={CONTRACT} commitment={view} canWrite={false} send={vi.fn()} onRecorded={vi.fn()} />)
    const row = screen.getByTestId(`sales-contract-commitment-${CONTRACT}-buckets-commitment`)
    expect(Array.from(row.querySelectorAll('td')).map((cell) => cell.textContent)).toEqual(['Bağlantı', '75', '0', '0', '25', '0', '25', '0', '75', '5', '20'])
    expect(Array.from(row.closest('table')!.querySelectorAll('th[scope="col"]')).map((cell) => cell.textContent)).toEqual(['Kalem', 'Ürünü belirlenmemiş',
      'Sevki istenmemiş', 'Açık istek', 'Bağlantıya sayılan', 'Fazla sevkBağlantı payını aşan sevk', 'Siparişten sevk edilen toplam', 'Paydan fazla istek', 'Bağlantıda kalan', 'İade edilen', 'Müşteride kalan'])
    expect(screen.getByTestId(`sales-contract-commitment-${CONTRACT}-buckets-commitment-correction`).textContent).toContain('Pay düzeltmesi bekliyor: 5 iade edildiği hâlde')
    expect(decodeSalesContractCommitment(wire({ quantityBuckets: { productUndetermined: '80' } }))).toBeNull()
    expect(commitment().quantityBuckets).toBeNull()
  })

  it('SAT-D561: asks for the reason before it sends a share decrease while a return correction waits', async () => {
    const view = decodeSalesContractCommitment(wire({ quantityBuckets:
      { productUndetermined: '75', notRequested: '0', openRequested: '0', countedShipped: '25', overShipped: '0', requestedBeyondShare: '0',
        totalShipped: '25', remaining: '75', returned: '5', withCustomer: '20', shareCorrectionWaiting: '5' } })) as SalesContractCommitment
    const send = vi.fn(async (_: PendingCommitmentAction): Promise<OrderCommandOutcome<CommitmentMutation>> => ({
      type: 'http', status: 422,
      problem: { status: 422, code: 'validation_failed', correlationId: 'corr-1',
        errors: [{ field: 'reason', code: 'sales_contract_reason_required' }] } as any,
    }))
    render(<CommitmentView contractId={CONTRACT} commitment={view} canWrite send={send} onRecorded={vi.fn()} />)
    const row = screen.getByTestId(`sales-contract-commitment-${CONTRACT}-allocation-${ALLOCATION}`)
    fireEvent.change(within(row).getByLabelText(T.newQuantity), { target: { value: '20' } })
    fireEvent.click(within(row).getByRole('button', { name: T.revise }))
    const notice = () => screen.getByTestId(`sales-contract-commitment-${CONTRACT}-notice`).textContent
    expect(notice()).toContain(T.correctionReasonRequired)
    expect(send).not.toHaveBeenCalled()

    fireEvent.change(within(row).getByLabelText(T.reason), { target: { value: 'SENTETIK iade' } })
    fireEvent.click(within(row).getByRole('button', { name: T.revise }))
    await waitFor(() => expect(notice()).toContain(T.problem.sales_contract_reason_required))
    expect(send.mock.calls[0][0]).toMatchObject({ kind: 'revise', payload: { quantity: '20', reason: 'SENTETIK iade' } })
  })

  it('binds with the commitment version and names the exceeded refusal', async () => {
    const send = vi.fn(async (_: PendingCommitmentAction): Promise<OrderCommandOutcome<CommitmentMutation>> => ({
      type: 'http', status: 422,
      problem: { status: 422, code: 'sales_contract_commitment_exceeded', correlationId: 'corr-1', errors: [] } as any,
    }))
    render(<CommitmentView contractId={CONTRACT} commitment={commitment()} canWrite send={send} onRecorded={vi.fn()} />)
    fireEvent.change(screen.getByLabelText(T.orderId), { target: { value: ORDER } })
    fireEvent.change(screen.getByLabelText(T.orderLineId), { target: { value: '0b0b0b0b-0b0b-4b0b-8b0b-0b0b0b0b0b0b' } })
    fireEvent.change(screen.getAllByLabelText(T.quantity)[0], { target: { value: '79' } })
    fireEvent.click(screen.getByRole('button', { name: T.bind }))

    await waitFor(() => expect(screen.getByTestId(`sales-contract-commitment-${CONTRACT}-notice`).textContent)
      .toContain(T.problem.sales_contract_commitment_exceeded))
    const action = send.mock.calls[0][0]
    expect(action.kind).toBe('bind')
    expect(action.kind === 'bind' ? action.payload : null).toEqual({
      expectedVersion: '3', orderId: ORDER, orderLineId: '0b0b0b0b-0b0b-4b0b-8b0b-0b0b0b0b0b0b', quantity: '79' })
  })

  it('keeps the same key for the retry of an unknown outcome', async () => {
    const send = vi.fn(async (): Promise<OrderCommandOutcome<CommitmentMutation>> => ({ type: 'network-error' }))
    render(<CommitmentView contractId={CONTRACT} commitment={null} canWrite send={send} onRecorded={vi.fn()} />)
    fireEvent.change(screen.getByLabelText(T.unitId), { target: { value: '33333333-3333-4333-8333-333333333333' } })
    fireEvent.change(screen.getByLabelText(T.quantity), { target: { value: '100' } })
    fireEvent.click(screen.getByRole('button', { name: T.record }))
    await waitFor(() => expect(screen.getByTestId(`sales-contract-commitment-${CONTRACT}-retry`)).toBeTruthy())
    fireEvent.click(screen.getByTestId(`sales-contract-commitment-${CONTRACT}-retry`))
    await waitFor(() => expect(send).toHaveBeenCalledTimes(2))
    const [first, second] = send.mock.calls.map((call: any[]) => call[0] as PendingCommitmentAction)
    expect(second.key).toBe(first.key)
  })

  it('proposes an increase at the commitment version and offers no decision without the decide capability (R6)', async () => {
    const send = vi.fn(async (_: PendingCommitmentAction): Promise<OrderCommandOutcome<CommitmentMutation>> => ({ type: 'offline' }))
    const pending = commitment({ increaseProposals: [{
      proposalId: '1c1c1c1c-1c1c-4c1c-8c1c-1c1c1c1c1c1c', proposalNo: 1, fromQuantity: '100', toQuantity: '120', state: 'Pending',
      proposedBy: 'synthetic-seller', proposedAtUtc: '2026-12-20T08:00:00+00:00', reason: null, decidedBy: null, decidedAtUtc: null,
      decisionReason: null }] })
    render(<CommitmentView contractId={CONTRACT} commitment={pending} canWrite send={send} onRecorded={vi.fn()} />)
    expect(screen.queryByRole('button', { name: T.approveIncrease })).toBeNull()
    expect(screen.queryByTestId(`sales-contract-commitment-${CONTRACT}-propose-increase`)).toBeNull()
    cleanup()

    render(<CommitmentView contractId={CONTRACT} commitment={commitment()} canWrite send={send} onRecorded={vi.fn()} />)
    fireEvent.change(screen.getByLabelText(T.increaseQuantity), { target: { value: '120' } })
    fireEvent.click(screen.getByRole('button', { name: T.proposeIncrease }))
    await waitFor(() => expect(send).toHaveBeenCalledTimes(1))
    expect(send.mock.calls[0][0]).toMatchObject({ kind: 'propose-increase', payload: { expectedVersion: '3', quantity: '120', reason: null } })
  })
})
