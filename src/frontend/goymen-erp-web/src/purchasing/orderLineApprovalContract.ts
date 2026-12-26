import { isPurchasingGuid, isPurchasingInstant, isPurchasingVersion } from './contract'

/** AG-031 (ALS-D140): what a line buys decides who approves it. */
export type OrderLineApprovalKind = 'Stock' | 'Department' | 'Investment'
export type OrderLineApprovalStep = 'Owner' | 'GeneralManager' | 'SecondManager'
export type OrderLineApprovalStatus = 'Waiting' | 'Approved' | 'Rejected' | 'Blocked'

export interface OrderLineDecision {
  readonly orderVersion: string
  readonly step: OrderLineApprovalStep
  readonly approved: boolean
  readonly decidedBy: string
  readonly decidedAtUtc: string
  readonly reason: string | null
  /** False once a later change of the order voided the decision; it stays in the history. */
  readonly current: boolean
  /** ALS-D158: this refusal dropped the whole subcontract document; absent when it did not. */
  readonly droppedWholeDocument?: boolean
}

export interface OrderLineApproval {
  readonly lineId: string
  readonly kind: OrderLineApprovalKind | null
  readonly departmentId: string | null
  readonly status: OrderLineApprovalStatus
  readonly nextStep: OrderLineApprovalStep | null
  /** The reason's code; the screen shows only its text. Beside `Waiting` it is a wait, not an error (ALS-D160). */
  readonly blockedBy: string | null
  readonly decisions: readonly OrderLineDecision[]
  /** The bound service order the line belongs to; absent on the order's own lines. */
  readonly serviceOrderId?: string
}

export interface OrderApprovalDepartment {
  readonly departmentId: string
  readonly name: string
}

/** GET …/orders/{id}/line-approvals. Not enabled: the lines are only recorded history. */
export interface OrderLineApprovals {
  readonly companyId: string
  readonly orderId: string
  readonly orderVersion: string
  readonly enabled: boolean
  readonly lines: readonly OrderLineApproval[]
  /** Absent while some line still waits. */
  readonly readyToComplete?: boolean
  /** Absent while the setting is off. */
  readonly departments?: readonly OrderApprovalDepartment[]
}

const KINDS: readonly unknown[] = ['Stock', 'Department', 'Investment']
const STEPS: readonly unknown[] = ['Owner', 'GeneralManager', 'SecondManager']
const STATUSES: readonly unknown[] = ['Waiting', 'Approved', 'Rejected', 'Blocked']

const VIEW_FIELDS = ['companyId', 'orderId', 'orderVersion', 'enabled', 'lines'] as const
const LINE_FIELDS = ['lineId', 'kind', 'departmentId', 'status', 'nextStep', 'blockedBy', 'decisions'] as const
const DECISION_FIELDS = ['orderVersion', 'step', 'approved', 'decidedBy', 'decidedAtUtc', 'reason', 'current'] as const

type JsonObject = Record<string, unknown>

/** Every required key, any of the optional ones (the server leaves them out instead of writing null), nothing else. */
function shaped(value: unknown, required: readonly string[], optional: readonly string[] = []): JsonObject | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  return required.every((name) => Object.hasOwn(value, name)) &&
    Object.keys(value).every((name) => required.includes(name) || optional.includes(name))
    ? value as JsonObject
    : null
}

const nonBlank = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0
const optionalBoolean = (source: JsonObject, name: string) => !Object.hasOwn(source, name) || typeof source[name] === 'boolean'

function unique<T>(values: readonly T[], key: (value: T) => string): boolean {
  return new Set(values.map((value) => key(value).toLowerCase())).size === values.length
}

function decodeDecision(value: unknown): OrderLineDecision | null {
  const source = shaped(value, DECISION_FIELDS, ['droppedWholeDocument'])
  return source !== null && isPurchasingVersion(source.orderVersion) && STEPS.includes(source.step) &&
    typeof source.approved === 'boolean' && nonBlank(source.decidedBy) && isPurchasingInstant(source.decidedAtUtc) &&
    (source.approved ? source.reason === null : nonBlank(source.reason)) && typeof source.current === 'boolean' &&
    optionalBoolean(source, 'droppedWholeDocument')
    ? source as unknown as OrderLineDecision
    : null
}

function decodeLine(value: unknown): OrderLineApproval | null {
  const source = shaped(value, LINE_FIELDS, ['serviceOrderId'])
  if (
    source === null || !isPurchasingGuid(source.lineId) || !(source.kind === null || KINDS.includes(source.kind)) ||
    !(source.departmentId === null || isPurchasingGuid(source.departmentId)) || !STATUSES.includes(source.status) ||
    !(source.nextStep === null || STEPS.includes(source.nextStep)) || !(source.blockedBy === null || nonBlank(source.blockedBy)) ||
    (Object.hasOwn(source, 'serviceOrderId') && !isPurchasingGuid(source.serviceOrderId)) || !Array.isArray(source.decisions) ||
    // A waiting line names its kind and step (both are sent back with the decision); a stopped one names its reason.
    (source.status === 'Waiting' && (source.kind === null || source.nextStep === null)) ||
    (source.status === 'Blocked' && source.blockedBy === null)
  ) return null
  return source.decisions.every((item) => decodeDecision(item) !== null) ? source as unknown as OrderLineApproval : null
}

function decodeDepartment(value: unknown): OrderApprovalDepartment | null {
  const source = shaped(value, ['departmentId', 'name'])
  return source !== null && isPurchasingGuid(source.departmentId) && nonBlank(source.name)
    ? source as unknown as OrderApprovalDepartment
    : null
}

export function decodeOrderLineApprovals(value: unknown): OrderLineApprovals | null {
  const source = shaped(value, VIEW_FIELDS, ['readyToComplete', 'departments'])
  if (
    source === null || !isPurchasingGuid(source.companyId) || !isPurchasingGuid(source.orderId) ||
    !isPurchasingVersion(source.orderVersion) || typeof source.enabled !== 'boolean' || !optionalBoolean(source, 'readyToComplete') ||
    !Array.isArray(source.lines) || source.lines.some((line) => decodeLine(line) === null) ||
    (Object.hasOwn(source, 'departments') &&
      (!Array.isArray(source.departments) || source.departments.some((item) => decodeDepartment(item) === null)))
  ) return null
  const view = source as unknown as OrderLineApprovals
  return unique(view.lines, (line) => line.lineId) && unique(view.departments ?? [], (item) => item.departmentId) ? view : null
}
