import { headers, readFailure, request } from './api'
import { decodeProblem } from './contract'
import { isDateOnly, isReferenceId, isVersionString } from './wirePrimitives'
import type { ViewOutcome } from '../shell/uiState'
import type { OrderCommandOutcome } from './orderAttempt'
import type { OfficialInvoiceKind } from './officialInvoiceCancellationApi'

/** FNS-D254: the two-person declaration that an invoice was cancelled in the official system. */
export interface CancellationDeclaration {
  readonly declarationId: string
  readonly invoiceId: string
  readonly cancelledOn: string
  readonly documentReference: string
  readonly status: 'Entered' | 'Confirmed' | 'Withdrawn'
  readonly version: string
  /** The asking user entered it and therefore cannot confirm it. */
  readonly viewerEntered: boolean
}
export type DeclarationCommand =
  | { readonly action: 'enter'; readonly kind: OfficialInvoiceKind; readonly invoiceId: string; readonly cancelledOn: string; readonly documentReference: string }
  | { readonly action: 'confirm'; readonly declarationId: string; readonly expectedVersion: string }
  | { readonly action: 'withdraw'; readonly declarationId: string; readonly expectedVersion: string; readonly reason: string }

export function decodeCancellationDeclaration(value: unknown, invoiceId?: string): CancellationDeclaration | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const o = value as Record<string, unknown>
  if (!isReferenceId(o.declarationId) || !isReferenceId(o.invoiceId) || (invoiceId !== undefined && o.invoiceId !== invoiceId)
    || typeof o.cancelledOn !== 'string' || !isDateOnly(o.cancelledOn) || typeof o.documentReference !== 'string' || o.documentReference === ''
    || (o.status !== 'Entered' && o.status !== 'Confirmed' && o.status !== 'Withdrawn') || !isVersionString(o.version)
    || typeof o.viewerEntered !== 'boolean') return null
  return { declarationId: o.declarationId, invoiceId: o.invoiceId, cancelledOn: o.cancelledOn, documentReference: o.documentReference,
    status: o.status, version: o.version, viewerEntered: o.viewerEntered }
}

export const declarationPath = (kind: OfficialInvoiceKind, id: string) =>
  `/sales/${kind === 'Normal' ? 'invoices' : 'subcontract-service-invoices'}/${encodeURIComponent(id)}/official-cancellation-declaration`

const commandPath = (command: DeclarationCommand) => command.action === 'enter'
  ? declarationPath(command.kind, command.invoiceId)
  : `/sales/official-cancellation-declarations/${encodeURIComponent(command.declarationId)}/${command.action === 'confirm' ? 'confirmation' : 'withdrawal'}`

export async function fetchCancellationDeclaration(kind: OfficialInvoiceKind, invoiceId: string, companyId: string, signal?: AbortSignal): Promise<ViewOutcome<CancellationDeclaration>> {
  const raw = await request(declarationPath(kind, invoiceId), { headers: headers(companyId) }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const data = decodeCancellationDeclaration(raw.body, invoiceId)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

export async function sendCancellationDeclaration(command: DeclarationCommand, context: { readonly companyId: string; readonly idempotencyKey: string }): Promise<OrderCommandOutcome<CancellationDeclaration>> {
  const body = command.action === 'enter' ? { cancelledOn: command.cancelledOn, documentReference: command.documentReference }
    : command.action === 'confirm' ? { expectedVersion: command.expectedVersion }
      : { expectedVersion: command.expectedVersion, reason: command.reason }
  const raw = await request(commandPath(command), { method: 'POST', headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey }, body: JSON.stringify(body) }, undefined)
  if ('failure' in raw) return raw.failure === 'aborted' ? { type: 'aborted' } : raw.failure === 'offline' ? { type: 'offline' } : { type: 'network-error' }
  if (raw.status !== 200) return raw.status >= 200 && raw.status < 300 ? { type: 'malformed' } : { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  const data = decodeCancellationDeclaration(raw.body, command.action === 'enter' ? command.invoiceId : undefined)
  return data === null || (command.action !== 'enter' && data.declarationId !== command.declarationId) ? { type: 'malformed' } : { type: 'succeeded', data }
}
