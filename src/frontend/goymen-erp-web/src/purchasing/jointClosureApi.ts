import { PURCHASING_ORDERS_BASE } from './api'
import { read } from './incomingInvoiceApi'
import { decodeJointClosure, decodeJointClosureResponse, type JointClosureCommand } from './jointClosureContract'
import { post } from './receiptAdjustmentApi'

const base = (order: string) => `${PURCHASING_ORDERS_BASE}/${encodeURIComponent(order)}/joint-closures`
export const fetchJointClosure = (company: string, order: string, signal: AbortSignal) =>
  read(company, base(order), signal, (body) => decodeJointClosure(body, order))
export const submitJointClosure = (company: string, order: string, command: JointClosureCommand, key: string) =>
  post(company, command.action === 'request' ? base(order) : `${base(order)}/${encodeURIComponent(command.closureId)}/decision`, command.request, key, 200,
    (body, replay) => decodeJointClosureResponse(body, order, replay))
