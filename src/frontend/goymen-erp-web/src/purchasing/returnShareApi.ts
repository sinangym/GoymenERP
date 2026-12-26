import { PURCHASING_ORDERS_BASE } from './api'
import { read } from './incomingInvoiceApi'
import { post } from './receiptAdjustmentApi'
import { decodeReturnShareResponse, decodeReturnShares, type ReturnShareCommand } from './returnShareContract'

const base = (order: string) => `${PURCHASING_ORDERS_BASE}/${encodeURIComponent(order)}/return-shares`
export const fetchReturnShares = (company: string, order: string, signal: AbortSignal) =>
  read(company, base(order), signal, (body) => decodeReturnShares(body, order))
export const submitReturnShare = (company: string, order: string, command: ReturnShareCommand, key: string) =>
  post(company, command.action === 'request' ? base(order) : `${base(order)}/${encodeURIComponent(command.claimId)}/decision`, command.request, key, 200,
    (body, replay) => decodeReturnShareResponse(body, order, replay))
