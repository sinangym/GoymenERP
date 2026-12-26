import { headers, readFailure, request } from '../sales/api'
import { decodeProblem } from '../sales/contract'
import type { OrderCommandOutcome } from '../sales/orderAttempt'
import { isDateOnly, isReferenceId } from '../sales/wirePrimitives'
import type { ManufacturingProcess } from '../settings/manufacturingProfileContract'
import type { ViewOutcome } from '../shell/uiState'
import { decodeProductStockCandidates, type ProductStockCandidates } from './contract'
import { isKilogramText } from './subcontractShipmentApi'

/** URT-D127: goods that came back from a subcontractor as other goods. The server balances, judges and prices; the screen shows it. */
export const PROCESSINGS_PATH = '/inventory/subcontract-processings'
export const PROCESSING_WRITE_CAPABILITY = 'inventory.stock-transfer.write'
export const PROCESSING_APPROVE_CAPABILITY = 'manufacturing.orders.close-exception-approve'
export const PROCESSES = ['Paint', 'Slitting', 'ColdRolling', 'TubeProfile', 'CutToLength'] as const satisfies readonly ManufacturingProcess[]
export const PROCESSING_OUTPUT_CLASSES = ['GoodProduct', 'SecondQuality', 'Scrap'] as const
export type ProcessingOutputClass = typeof PROCESSING_OUTPUT_CLASSES[number]
export const PROCESSING_ACCOUNT_CLASSES = ['SemiFinished', 'FinishedProduced'] as const
export type ProcessingAccountClass = typeof PROCESSING_ACCOUNT_CLASSES[number]
const STATUSES = ['Pending', 'Recorded', 'Rejected', 'Reversed'] as const
export type ProcessingStatus = typeof STATUSES[number]
const COST_STATUSES = ['WaitingService', 'MaterialCostMissing', 'Recorded'] as const

export interface ProcessingMaterial {
  readonly labelId: string; readonly labelCode: string; readonly labelVersion: string; readonly productId: string
  readonly subcontractorPartyId: string; readonly quantityKg: string; readonly pieceCount: number | null
}
export interface ProcessingInputView { readonly labelId: string; readonly labelCode: string; readonly productId: string; readonly quantityKg: string; readonly pieceCount: number | null }
export interface ProcessingOutputView {
  readonly outputClass: ProcessingOutputClass; readonly labelId: string; readonly labelCode: string; readonly productId: string
  readonly productCode: string; readonly productName: string; readonly quantityKg: string; readonly pieceCount: number | null
}
/** What became of the goods the service was done on; the parts make the whole. */
export interface ProcessingServiceSplit { readonly inStockTl: string; readonly soldTl: string; readonly usedTl: string; readonly otherTl: string }
export interface ProcessingServiceCost { readonly tl: string; readonly tlPerKg: string; readonly split: ProcessingServiceSplit | null }
/** Null amounts are not known yet; they are never shown as zero. The stock holds the material alone (URT-D131). */
export interface ProcessingCost {
  readonly status: typeof COST_STATUSES[number]; readonly materialTl: string | null; readonly materialTlPerKg: string | null
  readonly stockTlPerKg: string | null; readonly service: ProcessingServiceCost | null; readonly tlPerKg: string | null
}
export interface Processing {
  readonly processingId: string; readonly subcontractOrderId: string; readonly subcontractorPartyId: string; readonly documentNumber: string
  readonly process: ManufacturingProcess; readonly status: ProcessingStatus; readonly receivedOn: string; readonly locationId: string
  readonly inputKg: string; readonly outputKg: string; readonly scrapKg: string; readonly lossKg: string; readonly lossPercent: string; readonly tolerancePercent: string
  readonly lossReason: string | null; readonly isOwnRecord: boolean; readonly recordedAtUtc: string; readonly closingReason: string | null
  readonly inputs: readonly ProcessingInputView[]; readonly outputs: readonly ProcessingOutputView[]; readonly cost: ProcessingCost | null
}
export interface ServiceInvoiceLine {
  readonly invoiceLineId: string; readonly invoiceId: string; readonly lineNo: number; readonly invoiceDate: string; readonly netTl: string
  readonly isShared: boolean; readonly isLinked: boolean
}
export interface Processings {
  readonly subcontractOrderId: string; readonly materials: readonly ProcessingMaterial[]; readonly hasOtherGoods: boolean
  readonly processings: readonly Processing[]; readonly serviceInvoices: readonly ServiceInvoiceLine[] | null
}

const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? value as Record<string, unknown> : null
const exact = (value: unknown, keys: readonly string[]): Record<string, unknown> | null => {
  const row = record(value)
  return row !== null && Object.keys(row).length === keys.length && keys.every((key) => Object.hasOwn(row, key)) ? row : null
}
const text = (value: unknown): value is string => typeof value === 'string' && value.trim() !== ''
const orNull = (value: unknown, valid: (item: unknown) => boolean) => value === null || valid(value)
const pieces = (value: unknown) => orNull(value, (item) => Number.isSafeInteger(item) && (item as number) > 0)
const decimal = (value: unknown): value is string => typeof value === 'string' && /^(?:0|[1-9]\d*)(?:\.\d+)?$/.test(value)
const same = (value: unknown, id: string) => typeof value === 'string' && value.toLowerCase() === id.toLowerCase()
const all = (value: unknown, valid: (item: unknown) => boolean): value is unknown[] => Array.isArray(value) && value.every(valid)

const material = (value: unknown) => {
  const row = exact(value, ['labelId', 'labelCode', 'labelVersion', 'productId', 'subcontractorPartyId', 'quantityKg', 'pieceCount'])
  return row !== null && isReferenceId(row.labelId) && text(row.labelCode) && typeof row.labelVersion === 'string' && /^[1-9]\d*$/.test(row.labelVersion)
    && isReferenceId(row.productId) && isReferenceId(row.subcontractorPartyId) && isKilogramText(row.quantityKg) && pieces(row.pieceCount)
}
const input = (value: unknown) => {
  const row = exact(value, ['labelId', 'labelCode', 'productId', 'quantityKg', 'pieceCount'])
  return row !== null && isReferenceId(row.labelId) && text(row.labelCode) && isReferenceId(row.productId) && isKilogramText(row.quantityKg) && pieces(row.pieceCount)
}
const output = (value: unknown) => {
  const row = exact(value, ['outputClass', 'labelId', 'labelCode', 'productId', 'productCode', 'productName', 'quantityKg', 'pieceCount'])
  return row !== null && PROCESSING_OUTPUT_CLASSES.includes(row.outputClass as ProcessingOutputClass) && isReferenceId(row.labelId) && text(row.labelCode)
    && isReferenceId(row.productId) && text(row.productCode) && text(row.productName) && isKilogramText(row.quantityKg) && pieces(row.pieceCount)
}
const service = (value: unknown) => {
  const row = exact(value, ['tl', 'tlPerKg', 'split'])
  return row !== null && decimal(row.tl) && decimal(row.tlPerKg) && orNull(row.split, (split) => {
    const parts = exact(split, ['inStockTl', 'soldTl', 'usedTl', 'otherTl'])
    return parts !== null && Object.values(parts).every(decimal)
  })
}
const cost = (value: unknown) => {
  const row = exact(value, ['status', 'materialTl', 'materialTlPerKg', 'stockTlPerKg', 'service', 'tlPerKg'])
  return row !== null && COST_STATUSES.includes(row.status as ProcessingCost['status'])
    && [row.materialTl, row.materialTlPerKg, row.stockTlPerKg, row.tlPerKg].every((item) => orNull(item, decimal)) && orNull(row.service, service)
    // The two together are told only once both are known.
    && (row.status === 'MaterialCostMissing') === (row.stockTlPerKg === null) && (row.status === 'Recorded') === (row.tlPerKg !== null)
    && (row.status !== 'WaitingService' || row.service === null) && (row.status !== 'Recorded' || row.service !== null)
}
const invoice = (value: unknown) => {
  const row = exact(value, ['invoiceLineId', 'invoiceId', 'lineNo', 'invoiceDate', 'netTl', 'isShared', 'isLinked'])
  return row !== null && isReferenceId(row.invoiceLineId) && isReferenceId(row.invoiceId) && Number.isSafeInteger(row.lineNo) && isDateOnly(row.invoiceDate)
    && decimal(row.netTl) && typeof row.isShared === 'boolean' && typeof row.isLinked === 'boolean'
}

export function decodeProcessing(value: unknown): Processing | null {
  const row = exact(value, ['processingId', 'subcontractOrderId', 'subcontractorPartyId', 'documentNumber', 'process', 'status', 'receivedOn', 'locationId',
    'inputKg', 'outputKg', 'scrapKg', 'lossKg', 'lossPercent', 'tolerancePercent', 'lossReason', 'isOwnRecord', 'recordedAtUtc', 'closingReason', 'inputs', 'outputs', 'cost'])
  return row !== null && isReferenceId(row.processingId) && isReferenceId(row.subcontractOrderId) && isReferenceId(row.subcontractorPartyId)
    && isReferenceId(row.locationId) && text(row.documentNumber) && PROCESSES.includes(row.process as typeof PROCESSES[number])
    && STATUSES.includes(row.status as ProcessingStatus) && isDateOnly(row.receivedOn)
    && [row.inputKg, row.outputKg, row.scrapKg, row.lossKg].every(isKilogramText) && decimal(row.lossPercent) && decimal(row.tolerancePercent)
    && orNull(row.lossReason, text) && orNull(row.closingReason, text) && typeof row.isOwnRecord === 'boolean'
    && typeof row.recordedAtUtc === 'string' && !Number.isNaN(Date.parse(row.recordedAtUtc))
    && all(row.inputs, input) && row.inputs.length > 0 && all(row.outputs, output) && row.outputs.length > 0 && orNull(row.cost, cost)
    ? row as unknown as Processing : null
}

export function decodeProcessings(value: unknown, orderId: string): Processings | null {
  const row = exact(value, ['subcontractOrderId', 'materials', 'hasOtherGoods', 'processings', 'serviceInvoices'])
  return row !== null && same(row.subcontractOrderId, orderId) && all(row.materials, material) && typeof row.hasOtherGoods === 'boolean'
    && all(row.processings, (item) => same(decodeProcessing(item)?.subcontractOrderId, orderId))
    && orNull(row.serviceInvoices, (items) => all(items, invoice)) ? row as unknown as Processings : null
}

async function read<T>(companyId: string, path: string, decode: (body: unknown) => T | null, signal?: AbortSignal): Promise<ViewOutcome<T>> {
  const raw = await request(path, { headers: headers(companyId), cache: 'no-store' }, signal)
  if ('failure' in raw) return readFailure(raw.failure)
  if (raw.status !== 200) return { type: 'http', status: raw.status, body: raw.body }
  const data = decode(raw.body)
  return data === null ? { type: 'malformed' } : { type: 'ok-single', data }
}

export const fetchProcessings = (companyId: string, orderId: string, signal?: AbortSignal) =>
  read(companyId, `${PROCESSINGS_PATH}?${new URLSearchParams({ subcontractOrderId: orderId })}`, (body) => decodeProcessings(body, orderId), signal)

export const fetchWaitingProcessings = (companyId: string, signal?: AbortSignal) =>
  read<readonly Processing[]>(companyId, `${PROCESSINGS_PATH}/waiting`, (body) => {
    const row = exact(body, ['items'])
    return row !== null && all(row.items, (item) => decodeProcessing(item)?.status === 'Pending') ? row.items as unknown as readonly Processing[] : null
  }, signal)

export const fetchProcessingProducts = (companyId: string, effectiveOn: string, q: string, signal?: AbortSignal) =>
  read<ProductStockCandidates>(companyId, `${PROCESSINGS_PATH}/references/products?${new URLSearchParams({ effectiveOn, limit: '25',
    ...(q.trim() === '' ? {} : { q: q.trim() }) })}`, decodeProductStockCandidates, signal)

export interface RecordProcessing {
  readonly processingId: string; readonly subcontractOrderId: string; readonly documentNumber: string; readonly process: ManufacturingProcess
  readonly receivedOn: string; readonly locationId: string
  readonly inputs: readonly { readonly labelId: string; readonly expectedLabelVersion: string; readonly quantityKg: string; readonly pieceCount: number | null }[]
  readonly outputs: readonly { readonly outputClass: ProcessingOutputClass; readonly productId: string; readonly productVersion: string; readonly labelCode: string
    readonly quantityKg: string; readonly pieceCount: number | null; readonly heatNumber: string | null; readonly coilNumber: string | null
    readonly accountClass: ProcessingAccountClass | null }[]
  readonly lossKg: string; readonly lossReason: string | null
}
/** Every command of the section; `name` is the return's document, for the message about an answer that was lost. */
export type ProcessingCommand =
  | { readonly kind: 'record'; readonly name: string; readonly body: RecordProcessing }
  | { readonly kind: 'decide'; readonly name: string; readonly processingId: string; readonly body: { readonly approve: boolean; readonly reason: string } }
  | { readonly kind: 'reverse'; readonly name: string; readonly processingId: string; readonly body: { readonly reason: string } }
  | { readonly kind: 'link'; readonly name: string; readonly body: { readonly subcontractOrderId: string; readonly invoiceLineIds: readonly string[]; readonly processingIds: readonly string[] } }
export interface ProcessingDone { readonly kind: ProcessingCommand['kind']; readonly status: ProcessingStatus | null; readonly isReplay: boolean }

export function processingCommandPath(command: ProcessingCommand): string {
  switch (command.kind) {
    case 'record': return PROCESSINGS_PATH
    case 'link': return `${PROCESSINGS_PATH}/service-costs`
    case 'decide': return `${PROCESSINGS_PATH}/${encodeURIComponent(command.processingId)}/decision`
    case 'reverse': return `${PROCESSINGS_PATH}/${encodeURIComponent(command.processingId)}/reverse`
  }
}

/** The stored return after a command, or null when the answer is not about this command. */
function statusOf(command: ProcessingCommand, body: unknown): { readonly status: ProcessingStatus | null } | null {
  if (command.kind === 'link') {
    const row = exact(body, ['subcontractOrderId', 'processingIds', 'isReplay', 'originalCorrelationId'])
    const ids = row?.processingIds
    return row !== null && same(row.subcontractOrderId, command.body.subcontractOrderId) && Array.isArray(ids)
      && command.body.processingIds.every((id) => ids.some((item) => same(item, id))) ? { status: null } : null
  }
  const view = decodeProcessing(body)
  return view !== null && same(view.processingId, command.kind === 'record' ? command.body.processingId : command.processingId) ? { status: view.status } : null
}

export async function sendProcessingCommand(command: ProcessingCommand,
  context: { readonly companyId: string; readonly idempotencyKey: string }): Promise<OrderCommandOutcome<ProcessingDone>> {
  const raw = await request(processingCommandPath(command), {
    method: 'POST',
    headers: { ...headers(context.companyId), 'Content-Type': 'application/json', 'Idempotency-Key': context.idempotencyKey },
    body: JSON.stringify(command.body),
  }, undefined)
  if ('failure' in raw) return raw.failure === 'aborted' ? { type: 'aborted' } : raw.failure === 'offline' ? { type: 'offline' } : { type: 'network-error' }
  if (raw.status !== 200 && raw.status !== 201) {
    return raw.status >= 200 && raw.status < 300 ? { type: 'malformed' } : { type: 'http', status: raw.status, problem: decodeProblem(raw.body, raw.status) }
  }
  const stored = statusOf(command, raw.body)
  if (stored === null || raw.replayed !== (raw.status === 200) || raw.replayed !== (raw.replayCorrelationId !== null)) return { type: 'malformed' }
  return { type: 'succeeded', data: { kind: command.kind, status: stored.status, isReplay: raw.replayed } }
}
