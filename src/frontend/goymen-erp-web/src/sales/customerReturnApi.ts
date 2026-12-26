/**
 * UI-70b S-10 transport — API-40 customer return invoices (SAT-D288…SAT-D294).
 *
 *   GET  /api/v1/sales/customer-returns[?invoiceId]       → the list (one page; the server sends no cursor)
 *   GET  /api/v1/sales/customer-returns/{id}              → the detail
 *   POST /api/v1/sales/customer-returns                   → 201 the recorded Draft
 *   GET  /api/v1/sales/customer-returns/{id}/installments → the open installments and Finance's prefill (FNS-D81)
 *   POST /api/v1/sales/customer-returns/{id}/{command}    → 200 the moved return (finalization: `allocations` when partial)
 *   POST /api/v1/sales/customer-returns/{id}/rejection    → 200 the rejected return (`{ expectedVersion, reason }`)
 *   POST /api/v1/sales/customer-returns/{id}/cancellation → 200 the cancelled return (`{ expectedVersion, reason }`)
 *
 * `X-Company-Id` is the company frozen with the attempt and `Idempotency-Key` the attempt's key. The view carries no
 * `isReplay`: a replay is said ONLY by the `Idempotency-Replayed` header, and a replay must name its original correlation
 * while a first answer must not — anything else, a body the strict decoder refuses, or a body in the wrong state is
 * `malformed`, so the caller keeps the key (the write may have happened).
 */
import { headers, readFailure, request } from './api'
import { CREATED_STATUS, STATE_COMMAND_STATUS, decodeProblem } from './contract'
import {
  SALES_CUSTOMER_RETURNS_PATH,
  decodeCustomerReturnInstallments,
  decodeCustomerReturnList,
  decodeCustomerReturnView,
  salesCustomerReturnApiPath,
  salesCustomerReturnInstallmentsPath,
  salesCustomerReturnFinanceClosurePath,
  decodeCustomerReturnFinanceClosure,
  type CustomerReturnFinanceClosure,
  type CustomerReturnInstallments,
  salesCustomerReturnsListPath,
  type CustomerReturnState,
  type CustomerReturnListPage,
  type CustomerReturnView,
} from './customerReturnContract'
import type { OrderCommandOutcome } from './orderAttempt'
import type { ViewOutcome } from '../shell/uiState'

/** The query key part of the Finance refusal reading, re-read after a refused finalization (KT-16 v2). */
export const FINANCE_CLOSURE_QUERY = 'sales-customer-return-finance-closure'

/** The list as the pool paging reads it: one server page and its cursor of the older returns (D list finding). */
export type CustomerReturnPage = CustomerReturnListPage

export async function fetchCustomerReturnPage(
  cursor: string | null,
  companyId: string,
  signal: AbortSignal | undefined,
  invoiceId: string | null,
): Promise<ViewOutcome<CustomerReturnPage>> {
  const raw = await request(salesCustomerReturnsListPath(invoiceId, cursor), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const page = decodeCustomerReturnList(raw.body, invoiceId)
  return page === null ? { type: 'malformed' } : { type: 'ok-single', data: page }
}

export async function fetchCustomerReturn(
  returnId: string,
  companyId: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<CustomerReturnView>> {
  const raw = await request(salesCustomerReturnApiPath(returnId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const view = decodeCustomerReturnView(raw.body, returnId)
  return view === null ? { type: 'malformed' } : { type: 'ok-single', data: view }
}

/** FNS-D81: the installments an approved return may reduce; a read, never a write (no idempotency key). */
export async function fetchCustomerReturnInstallments(
  returnId: string,
  companyId: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<CustomerReturnInstallments>> {
  const raw = await request(salesCustomerReturnInstallmentsPath(returnId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const installments = decodeCustomerReturnInstallments(raw.body, returnId)
  return installments === null ? { type: 'malformed' } : { type: 'ok-single', data: installments }
}

export interface CreateCustomerReturnLineBody {
  readonly originalInvoiceLineId: string
  readonly quantity: string
}

/** `CreateSalesCustomerReturnRequest`, every member present (`shipmentId` null when the return names no shipment). */
export interface CreateCustomerReturnBody {
  readonly originalInvoiceId: string
  readonly customerDocumentNo: string
  readonly customerDocumentDate: string
  readonly shipmentId: string | null
  readonly lines: readonly CreateCustomerReturnLineBody[]
}

/** One chosen installment and the part of the return put on it (`SalesCustomerReturnAllocationRequest`). */
export interface CustomerReturnAllocationBody {
  readonly openItemId: string
  readonly amount: string
}

/**
 * `SalesDraftStateCommandRequest` (submission, approval) or `FinalizeSalesCustomerReturnRequest` (finalization): the version
 * the screen read and, for a partial return's finalization only, the user's installment selection (FNS-D81). Without a
 * selection the member is not sent at all — an empty list is malformed for the server.
 */
export interface CustomerReturnCommandBody {
  readonly expectedVersion: string
  readonly allocations?: readonly CustomerReturnAllocationBody[]
}

export type CustomerReturnCommand = 'submission' | 'approval' | 'finalization'

/** The state each command lands in; a 200 in any other state is not the pinned success. */
export const CUSTOMER_RETURN_COMMAND_TARGET: Readonly<Record<CustomerReturnCommand, CustomerReturnState>> = {
  submission: 'PendingApproval',
  approval: 'Approved',
  finalization: 'Finalized',
}

/** The two terminal decisions of SAT-D290 (2, 3); each carries an optional reason (the invoice's body). */
export type CustomerReturnDecision = 'rejection' | 'cancellation'

/** `SalesDraftStateCommandRequest` with its reason: the version the screen read and the trimmed reason, or null for none. */
export interface CustomerReturnDecisionBody {
  readonly expectedVersion: string
  readonly reason: string | null
}

export const CUSTOMER_RETURN_DECISION_TARGET: Readonly<Record<CustomerReturnDecision, CustomerReturnState>> = {
  rejection: 'Rejected',
  cancellation: 'Cancelled',
}

export const customerReturnCommandPath = (returnId: string, command: CustomerReturnCommand | CustomerReturnDecision) =>
  `${salesCustomerReturnApiPath(returnId)}/${command}`

/** A recorded answer and whether it was the replay of an earlier send (the header, not the body). */
export interface CustomerReturnMutation {
  readonly view: CustomerReturnView
  readonly isReplay: boolean
}

export interface CustomerReturnCommandContext {
  readonly idempotencyKey: string
  /** The company frozen with the attempt, not whatever the shell holds at retry time. */
  readonly companyId: string
}

type Answer = Awaited<ReturnType<typeof request>>

function interpret(
  raw: Answer,
  expectedStatus: number,
  accept: (body: unknown) => CustomerReturnView | null,
): OrderCommandOutcome<CustomerReturnMutation> {
  if ('failure' in raw) {
    if (raw.failure === 'aborted') return { type: 'aborted' }
    if (raw.failure === 'offline') return { type: 'offline' }
    return { type: 'network-error' }
  }
  if (raw.status !== expectedStatus) {
    if (raw.status >= 200 && raw.status < 300) return { type: 'malformed' }
    return { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const view = accept(raw.body)
  // A replay names its original correlation; a first answer does not.
  if (view === null || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: { view, isReplay: raw.replayed } }
}

function post(path: string, body: unknown, context: CustomerReturnCommandContext, signal?: AbortSignal) {
  return request(
    path,
    {
      method: 'POST',
      headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey },
      body: JSON.stringify(body),
    },
    signal,
  )
}

export async function createCustomerReturn(
  payload: CreateCustomerReturnBody,
  context: CustomerReturnCommandContext,
  signal?: AbortSignal,
): Promise<OrderCommandOutcome<CustomerReturnMutation>> {
  const body: CreateCustomerReturnBody = {
    originalInvoiceId: payload.originalInvoiceId,
    customerDocumentNo: payload.customerDocumentNo,
    customerDocumentDate: payload.customerDocumentDate,
    shipmentId: payload.shipmentId,
    lines: payload.lines.map((line) => ({ originalInvoiceLineId: line.originalInvoiceLineId, quantity: line.quantity })),
  }
  const raw = await post(SALES_CUSTOMER_RETURNS_PATH, body, context, signal)
  return interpret(raw, CREATED_STATUS, (value) => {
    if (typeof value !== 'object' || value === null || typeof (value as { id?: unknown }).id !== 'string') return null
    const view = decodeCustomerReturnView(value, (value as { id: string }).id)
    return view !== null
      && view.state === 'Draft'
      && view.originalInvoiceId.toLowerCase() === payload.originalInvoiceId.toLowerCase()
      && view.lines.length === payload.lines.length
      ? view
      : null
  })
}

export async function sendCustomerReturnCommand(
  command: CustomerReturnCommand,
  returnId: string,
  payload: CustomerReturnCommandBody,
  context: CustomerReturnCommandContext,
  signal?: AbortSignal,
): Promise<OrderCommandOutcome<CustomerReturnMutation>> {
  const allocations = command === 'finalization' && payload.allocations !== undefined && payload.allocations.length > 0
    ? payload.allocations.map((allocation) => ({ openItemId: allocation.openItemId, amount: allocation.amount }))
    : undefined
  const body = allocations === undefined
    ? { expectedVersion: payload.expectedVersion }
    : { expectedVersion: payload.expectedVersion, allocations }
  const raw = await post(customerReturnCommandPath(returnId, command), body, context, signal)
  return interpret(raw, STATE_COMMAND_STATUS, (value) => {
    const view = decodeCustomerReturnView(value, returnId)
    return view !== null && view.state === CUSTOMER_RETURN_COMMAND_TARGET[command] ? view : null
  })
}

async function sendCustomerReturnDecision(
  decision: CustomerReturnDecision,
  returnId: string,
  payload: CustomerReturnDecisionBody,
  context: CustomerReturnCommandContext,
  signal?: AbortSignal,
): Promise<OrderCommandOutcome<CustomerReturnMutation>> {
  const raw = await post(
    customerReturnCommandPath(returnId, decision),
    { expectedVersion: payload.expectedVersion, reason: payload.reason },
    context,
    signal,
  )
  return interpret(raw, STATE_COMMAND_STATUS, (value) => {
    const view = decodeCustomerReturnView(value, returnId)
    return view !== null && view.state === CUSTOMER_RETURN_DECISION_TARGET[decision] ? view : null
  })
}

/** SAT-D290 (2, 3): `PendingApproval → Rejected` (`sales.returns.approve`; never the preparer or the submitter — 409). */
export function rejectCustomerReturn(
  returnId: string,
  payload: CustomerReturnDecisionBody,
  context: CustomerReturnCommandContext,
  signal?: AbortSignal,
): Promise<OrderCommandOutcome<CustomerReturnMutation>> {
  return sendCustomerReturnDecision('rejection', returnId, payload, context, signal)
}

/** SAT-D290 (2): `Draft | PendingApproval → Cancelled` (`sales.returns.write`), before approval only. */
export function cancelCustomerReturn(
  returnId: string,
  payload: CustomerReturnDecisionBody,
  context: CustomerReturnCommandContext,
  signal?: AbortSignal,
): Promise<OrderCommandOutcome<CustomerReturnMutation>> {
  return sendCustomerReturnDecision('cancellation', returnId, payload, context, signal)
}

/** KT-16: the closure, Finance's reading and the physical arrival of exactly `returnId`; a read (no idempotency key). */
export async function fetchCustomerReturnFinanceClosure(
  returnId: string,
  companyId: string,
  signal?: AbortSignal,
): Promise<ViewOutcome<CustomerReturnFinanceClosure>> {
  const raw = await request(salesCustomerReturnFinanceClosurePath(returnId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const view = decodeCustomerReturnFinanceClosure(raw.body, returnId)
  return view === null ? { type: 'malformed' } : { type: 'ok-single', data: view }
}

/** KT-16: `Approved → FinanceRefusedClosed` (`sales.returns.approve`, a second person, a required reason). */
export async function closeCustomerReturnAfterFinanceRefusal(
  returnId: string,
  payload: { readonly expectedVersion: string; readonly reason: string },
  context: CustomerReturnCommandContext,
  signal?: AbortSignal,
): Promise<OrderCommandOutcome<CustomerReturnMutation>> {
  const raw = await post(salesCustomerReturnFinanceClosurePath(returnId),
    { expectedVersion: payload.expectedVersion, reason: payload.reason }, context, signal)
  return interpret(raw, STATE_COMMAND_STATUS, (value) => {
    const view = decodeCustomerReturnView(value, returnId)
    return view !== null && view.state === 'FinanceRefusedClosed' ? view : null
  })
}
