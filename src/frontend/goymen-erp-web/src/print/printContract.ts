/**
 * AG-112 print queue contract (backend `PrintJobContractsV1`). Strict: exact keys, fail-closed `null`. Kept in sync with
 * the OpenAPI pin when the train regenerates it (the routes are not mapped yet; see the hand-off).
 */

/** Proposed capability ids (the shell registry belongs to another lane; the hand-off lists them). */
export const PRINT_CAPABILITY = {
  read: 'printing.jobs.read',
  retry: 'printing.jobs.retry',
  reprint: 'printing.jobs.reprint',
  confirm: 'printing.jobs.confirm',
  printFirst: 'printing.documents.print-first',
} as const

export const PRINT_STATUSES = ['Queued', 'Sent', 'Printed', 'Failed', 'Cancelled'] as const
export type PrintStatus = (typeof PRINT_STATUSES)[number]
export const PRINT_ORIGINS = ['Automatic', 'ManualReprint', 'ManualFirstPrint'] as const
export type PrintOrigin = (typeof PRINT_ORIGINS)[number]
export const PRINT_EVENT_KINDS = ['Queued', 'Sent', 'Printed', 'Failed', 'RetryRequested', 'ReprintRequested', 'Cancelled',
  'FirstPrintRequested'] as const
export type PrintEventKind = (typeof PRINT_EVENT_KINDS)[number]
export const PRINT_COMMAND_OUTCOMES = ['Succeeded', 'Denied', 'NotFound', 'ValidationFailed', 'VersionConflict',
  'IdempotencyConflict', 'Unavailable'] as const

export interface PrintJob {
  readonly id: string
  readonly companyId: string
  readonly status: PrintStatus
  readonly origin: PrintOrigin
  readonly trigger: string
  readonly sourceKind: string
  readonly sourceId: string
  readonly documentId: string
  readonly documentVersion: string
  readonly printerKey: string | null
  readonly attemptCount: number
  readonly dispatchPending: boolean
  readonly failureCode: string | null
  readonly reprintOfJobId: string | null
  readonly reprintReason: string | null
  readonly requestedBy: string
  readonly queuedAtUtc: string
  readonly sentAtUtc: string | null
  readonly printedAtUtc: string | null
  readonly failedAtUtc: string | null
  readonly cancelledAtUtc: string | null
  readonly version: string
}

export interface PrintJobEvent {
  readonly sequence: number
  readonly kind: PrintEventKind
  readonly statusAfter: PrintStatus
  readonly actorType: string
  readonly actorId: string
  readonly atUtc: string
  readonly detail: string | null
}

export interface PrintJobPage { readonly companyId: string; readonly items: readonly PrintJob[]; readonly nextCursor: string | null }
export interface PrintJobDetail { readonly job: PrintJob; readonly history: readonly PrintJobEvent[] }
export interface PrintCommandResult {
  readonly outcome: (typeof PRINT_COMMAND_OUTCOMES)[number]
  readonly job: PrintJob | null
  readonly isReplay: boolean
  readonly originalCorrelationId: string
  readonly code: string | null
}

const JOB_KEYS = ['id', 'companyId', 'status', 'origin', 'trigger', 'sourceKind', 'sourceId', 'documentId', 'documentVersion',
  'printerKey', 'attemptCount', 'dispatchPending', 'failureCode', 'reprintOfJobId', 'reprintReason', 'requestedBy', 'queuedAtUtc',
  'sentAtUtc', 'printedAtUtc', 'failedAtUtc', 'cancelledAtUtc', 'version'] as const
const EVENT_KEYS = ['sequence', 'kind', 'statusAfter', 'actorType', 'actorId', 'atUtc', 'detail'] as const
const PAGE_KEYS = ['companyId', 'items', 'nextCursor'] as const
const DETAIL_KEYS = ['job', 'history'] as const
const RESULT_KEYS = ['outcome', 'job', 'isReplay', 'originalCorrelationId', 'code'] as const

const record = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === 'object' && !Array.isArray(v)
const exact = (v: Record<string, unknown>, keys: readonly string[]) =>
  Object.keys(v).length === keys.length && keys.every((key) => Object.hasOwn(v, key))
const text = (v: unknown, max: number): v is string =>
  typeof v === 'string' && v.length <= max && v.trim() !== '' && !/[\u0000-\u001f\u007f-\u009f]/.test(v)
const optionalText = (v: unknown, max: number): v is string | null => v === null || text(v, max)
export const printGuid = (v: unknown): v is string => typeof v === 'string'
  && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(v)
const sameGuid = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()
export const printVersion = (v: unknown): v is string =>
  typeof v === 'string' && /^[1-9]\d{0,18}$/.test(v) && BigInt(v) <= 9223372036854775807n
const instant = (v: unknown): v is string => typeof v === 'string' && v.length <= 64
  && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/.test(v) && !Number.isNaN(Date.parse(v))
const optionalInstant = (v: unknown): v is string | null => v === null || instant(v)
const count = (v: unknown): v is number => typeof v === 'number' && Number.isSafeInteger(v) && v >= 0
const oneOf = <T extends string>(values: readonly T[], v: unknown): v is T => typeof v === 'string' && (values as readonly string[]).includes(v)

export function decodePrintJob(v: unknown, company: string): PrintJob | null {
  if (!record(v) || !exact(v, JOB_KEYS)) return null
  if (!printGuid(v.id) || !printGuid(v.companyId) || !sameGuid(v.companyId, company) || !oneOf(PRINT_STATUSES, v.status)
    || !oneOf(PRINT_ORIGINS, v.origin) || !text(v.trigger, 100) || !text(v.sourceKind, 100) || !printGuid(v.sourceId)
    || !printGuid(v.documentId) || !text(v.documentVersion, 40) || !optionalText(v.printerKey, 100) || !count(v.attemptCount)
    || typeof v.dispatchPending !== 'boolean' || !optionalText(v.failureCode, 64)
    || !(v.reprintOfJobId === null || printGuid(v.reprintOfJobId)) || !optionalText(v.reprintReason, 500)
    || !text(v.requestedBy, 128) || !instant(v.queuedAtUtc) || !optionalInstant(v.sentAtUtc) || !optionalInstant(v.printedAtUtc)
    || !optionalInstant(v.failedAtUtc) || !optionalInstant(v.cancelledAtUtc) || !printVersion(v.version)) return null
  // The server's own invariants: an automatic job has no reprint data; a reprint names its job and reason; a sent or
  // printed job has its moment; a failed job has its code. Anything else is not this contract.
  if (v.origin === 'Automatic' ? v.reprintOfJobId !== null || v.reprintReason !== null
    : v.origin === 'ManualReprint' ? v.reprintOfJobId === null || v.reprintReason === null
      : v.reprintOfJobId !== null || v.reprintReason === null) return null
  if ((v.status === 'Sent' || v.status === 'Printed') && v.sentAtUtc === null) return null
  if (v.status === 'Printed' && v.printedAtUtc === null) return null
  if (v.status === 'Failed' && (v.failedAtUtc === null || v.failureCode === null)) return null
  if (v.status === 'Cancelled' && (v.cancelledAtUtc === null || v.failureCode === null || v.sentAtUtc !== null)) return null
  return v as unknown as PrintJob
}

export function decodePrintJobEvent(v: unknown): PrintJobEvent | null {
  if (!record(v) || !exact(v, EVENT_KEYS)) return null
  if (typeof v.sequence !== 'number' || !Number.isSafeInteger(v.sequence) || v.sequence < 1 || !oneOf(PRINT_EVENT_KINDS, v.kind)
    || !oneOf(PRINT_STATUSES, v.statusAfter) || !text(v.actorType, 16) || !text(v.actorId, 128) || !instant(v.atUtc)
    || !optionalText(v.detail, 500)) return null
  return v as unknown as PrintJobEvent
}

export function decodePrintJobPage(v: unknown, company: string): PrintJobPage | null {
  if (!record(v) || !exact(v, PAGE_KEYS) || !printGuid(v.companyId) || !sameGuid(v.companyId, company) || !Array.isArray(v.items)
    || !(v.nextCursor === null || printVersion(v.nextCursor))) return null
  const items: PrintJob[] = []
  for (const item of v.items) {
    const job = decodePrintJob(item, company)
    if (job === null || items.some((known) => sameGuid(known.id, job.id))) return null
    items.push(job)
  }
  return { companyId: v.companyId as string, items, nextCursor: v.nextCursor as string | null }
}

export function decodePrintJobDetail(v: unknown, company: string, jobId: string): PrintJobDetail | null {
  if (!record(v) || !exact(v, DETAIL_KEYS) || !Array.isArray(v.history)) return null
  const job = decodePrintJob(v.job, company)
  if (job === null || !sameGuid(job.id, jobId)) return null
  const history: PrintJobEvent[] = []
  for (const step of v.history) {
    const event = decodePrintJobEvent(step)
    if (event === null || event.sequence !== history.length + 1) return null
    history.push(event)
  }
  return { job, history }
}

export function decodePrintCommandResult(v: unknown, company: string): PrintCommandResult | null {
  if (!record(v) || !exact(v, RESULT_KEYS) || !oneOf(PRINT_COMMAND_OUTCOMES, v.outcome) || typeof v.isReplay !== 'boolean'
    || typeof v.originalCorrelationId !== 'string' || v.originalCorrelationId.length > 128 || !optionalText(v.code, 64)) return null
  const job = v.job === null ? null : decodePrintJob(v.job, company)
  if (v.job !== null && job === null) return null
  if (v.outcome === 'Succeeded' && (job === null || v.code !== null)) return null
  return { outcome: v.outcome as PrintCommandResult['outcome'], job, isReplay: v.isReplay as boolean,
    originalCorrelationId: v.originalCorrelationId as string, code: v.code as string | null }
}
