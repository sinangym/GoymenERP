import { PURCHASING_ORDERS_BASE } from './api'
import { read } from './incomingInvoiceApi'
import { decodeOrderRevisionResponse, decodeOrderRevisions, type OrderRevisionCommand } from './orderRevisionContract'
import { post } from './receiptAdjustmentApi'

const base = (order: string) => `${PURCHASING_ORDERS_BASE}/${encodeURIComponent(order)}/revisions`
export const fetchOrderRevisions = (company: string, order: string, signal: AbortSignal) =>
  read(company, base(order), signal, (body) => decodeOrderRevisions(body, order))
export const submitOrderRevision = (company: string, order: string, command: OrderRevisionCommand, key: string) =>
  post(company, command.action === 'request' ? base(order) : `${base(order)}/${encodeURIComponent(command.revisionId)}/decision`, command.request, key, 200,
    (body, replay) => decodeOrderRevisionResponse(body, order, replay))
