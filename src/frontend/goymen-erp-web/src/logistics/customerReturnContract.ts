import { KG_TEXT } from './dispatchKilogramsContract';
import { isPositiveQuantityText, type WeighingDirection } from './contract';

export type CustomerReturnStatus = "Pending" | "Approved" | "Rejected";

export interface RecordCustomerReturnWeighingV1 {
  readonly expectedVersion: string;
  readonly weighingId: string;
  readonly direction: WeighingDirection;
  readonly firstWeighingKg: string;
  readonly secondWeighingKg: string;
}

export interface CustomerReturnWeighingViewV1 {
  readonly weighingId: string;
  readonly direction: WeighingDirection;
  readonly firstWeighingKg: string;
  readonly secondWeighingKg: string;
  readonly netKg: string;
  readonly recordedBy: string;
  readonly recordedAtUtc: string;
}

export interface RequestCustomerReturnV1 {
  customerReturnId: string;
  sourceDeliveryId: string;
  expectedInstructionVersion: string;
  quantity: string;
  reason: string;
  occurredAtUtc: string;
  /** KIM-D66: required on a kg line whose shipment carried pieces, refused otherwise. */
  pieceCount?: number;
}

export interface ApproveCustomerReturnV1 {
  expectedVersion: string;
  inventoryMovementId: string;
  note?: string | null;
}

export interface RejectCustomerReturnV1 {
  expectedVersion: string;
  note?: string | null;
  /** SAT-D545: where the refused goods are kept and who answers for them. */
  heldLocation?: string | null;
  heldResponsible?: string | null;
}

export interface CustomerReturnViewV1 {
  readonly pieceCount?: number;
  readonly heldLocation?: string;
  readonly heldResponsible?: string;
  customerReturnId: string;
  companyId: string;
  loadingInstructionId: string;
  loadingInstructionLineId: string;
  sourceDeliveryId: string;
  sourceShipmentId: string;
  sourceOrderId: string;
  sourceOrderLineId: string;
  unitId: string;
  quantity: string;
  sourceDeliveredQuantity: string;
  status: CustomerReturnStatus;
  version: string;
  reason: string;
  requestedBy: string;
  occurredAtUtc: string;
  requestedAtUtc: string;
  decidedBy: string | null;
  decidedAtUtc: string | null;
  decisionNote: string | null;
  inventoryMovementId: string | null;
  originalLabelId: string | null;
  originalShipmentMovementId: string | null;
  readonly weighing?: CustomerReturnWeighingViewV1;
}

export interface CustomerReturnResponseV1 {
  return: CustomerReturnViewV1;
  isReplay: boolean;
  originalCorrelationId: string;
}

export interface CustomerReturnDecodeExpectation {
  companyId?: string;
  loadingInstructionId?: string;
  loadingInstructionLineId?: string;
  quantityUnit?: "Kilogram" | "Piece";
}

export type CustomerReturnDecodeResult<T> =
  | { ok: true; value: T }
  | { ok: false; error: string };

const returnKeys = [
  "customerReturnId",
  "companyId",
  "loadingInstructionId",
  "loadingInstructionLineId",
  "sourceDeliveryId",
  "sourceShipmentId",
  "sourceOrderId",
  "sourceOrderLineId",
  "unitId",
  "quantity",
  "sourceDeliveredQuantity",
  "status",
  "version",
  "reason",
  "requestedBy",
  "occurredAtUtc",
  "requestedAtUtc",
  "decidedBy",
  "decidedAtUtc",
  "decisionNote",
  "inventoryMovementId",
  "originalLabelId",
  "originalShipmentMovementId",
] as const;

const responseKeys = ["return", "isReplay", "originalCorrelationId"] as const;
const correlationIdMaximumLength = 128;
const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const emptyGuid = "00000000-0000-0000-0000-000000000000";
const positiveDecimalPattern = /^(?:0*[1-9]\d*)(?:\.\d+)?$|^0*\.\d*[1-9]\d*$/;
const versionPattern = /^(?:0|[1-9]\d*)$/;

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function hasExactKeys(value: Record<string, unknown>, keys: readonly string[]): boolean {
  const actual = Object.keys(value).sort();
  const expected = [...keys].sort();
  return actual.length === expected.length && actual.every((key, index) => key === expected[index]);
}

function isUuid(value: unknown): value is string {
  return typeof value === "string" && value.length === 36 && guidPattern.test(value) && value.toLowerCase() !== emptyGuid;
}

const weighingKeys = ["weighingId", "direction", "firstWeighingKg", "secondWeighingKg", "netKg", "recordedBy", "recordedAtUtc"] as const;
const weighingRequestKeys = ["expectedVersion", "weighingId", "direction", "firstWeighingKg", "secondWeighingKg"] as const;
const direction = (value: unknown): value is WeighingDirection => value === "TareFirst" || value === "GrossFirst";
// Native Weight(0.###), decimal(18,3). Validate text only; no net, ratio or unit conversion is calculated here.
export const isCustomerReturnWeighingKg = (value: unknown): value is string => typeof value === "string"
  && value === value.trim() && KG_TEXT.test(value) && isPositiveQuantityText(value)
  && (!value.includes('.') || !value.endsWith('0'));

export function isCustomerReturnWeighingRequest(value: unknown): value is RecordCustomerReturnWeighingV1 {
  return isObject(value) && hasExactKeys(value, weighingRequestKeys) && value.expectedVersion === "1"
    && isUuid(value.weighingId) && direction(value.direction)
    && isCustomerReturnWeighingKg(value.firstWeighingKg) && isCustomerReturnWeighingKg(value.secondWeighingKg);
}

export function decodeCustomerReturnWeighing(value: unknown): CustomerReturnWeighingViewV1 | null {
  if (!isObject(value) || !hasExactKeys(value, weighingKeys) || !isUuid(value.weighingId) || !direction(value.direction)
    || ![value.firstWeighingKg, value.secondWeighingKg, value.netKg].every(isCustomerReturnWeighingKg)
    || !isBoundedText(value.recordedBy, 128) || value.recordedBy !== value.recordedBy.trim()
    || typeof value.recordedAtUtc !== 'string' || value.recordedAtUtc !== value.recordedAtUtc.trim()
    || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(value.recordedAtUtc)
    || !isInstant(value.recordedAtUtc) || new Date(value.recordedAtUtc).toISOString().slice(0, 19) !== value.recordedAtUtc.slice(0, 19)) return null;
  return value as unknown as CustomerReturnWeighingViewV1;
}

function isBoundedText(value: unknown, maximumLength: number): value is string {
  return typeof value === "string"
    && value.length > 0
    && value.length <= maximumLength
    && value.trim().length > 0;
}

function isVersion(value: unknown): value is string {
  return typeof value === "string" && versionPattern.test(value);
}

function isPositiveDecimal(value: unknown): value is string {
  return typeof value === "string" && positiveDecimalPattern.test(value);
}

function isInstant(value: unknown): value is string {
  return typeof value === "string" && !Number.isNaN(Date.parse(value));
}

function isNullableString(value: unknown): value is string | null {
  return value === null || typeof value === "string";
}

function isNullableUuid(value: unknown): value is string | null {
  return value === null || isUuid(value);
}

function isNullableInstant(value: unknown): value is string | null {
  return value === null || isInstant(value);
}

function statusShapeIsCoherent(value: CustomerReturnViewV1): boolean {
  if (value.status === "Pending") {
    return value.version === (value.weighing === undefined ? "1" : "2")
      && value.decidedBy === null
      && value.decidedAtUtc === null
      && value.decisionNote === null
      && value.inventoryMovementId === null
      && value.originalLabelId === null
      && value.originalShipmentMovementId === null;
  }

  if (value.status === "Rejected") {
    return value.version === (value.weighing === undefined ? "2" : "3")
      && value.decidedBy !== null
      && value.decidedAtUtc !== null
      && value.inventoryMovementId === null
      && value.originalLabelId === null
      && value.originalShipmentMovementId === null;
  }

  return value.version === (value.weighing === undefined ? "2" : "3")
    && value.decidedBy !== null
    && value.decidedAtUtc !== null
    && value.inventoryMovementId !== null
    && value.originalLabelId !== null
    && value.originalShipmentMovementId !== null;
}

export function decodeCustomerReturnViewV1(
  input: unknown,
  expected: CustomerReturnDecodeExpectation = {},
): CustomerReturnDecodeResult<CustomerReturnViewV1> {
  if (!isObject(input) || !hasExactKeys(input, [...returnKeys,
    ...['weighing', 'pieceCount', 'heldLocation', 'heldResponsible'].filter((key) => Object.hasOwn(input, key))])) {
    return { ok: false, error: "customer-return-shape" };
  }

  const status = input.status;
  if (status !== "Pending" && status !== "Approved" && status !== "Rejected") {
    return { ok: false, error: "customer-return-status" };
  }

  if (
    !isUuid(input.customerReturnId)
    || !isUuid(input.companyId)
    || !isUuid(input.loadingInstructionId)
    || !isUuid(input.loadingInstructionLineId)
    || !isUuid(input.sourceDeliveryId)
    || !isUuid(input.sourceShipmentId)
    || !isUuid(input.sourceOrderId)
    || !isUuid(input.sourceOrderLineId)
    || !isUuid(input.unitId)
    || !isPositiveDecimal(input.quantity)
    || !isPositiveDecimal(input.sourceDeliveredQuantity)
    || !isVersion(input.version)
    || typeof input.reason !== "string"
    || input.reason.trim().length === 0
    || typeof input.requestedBy !== "string"
    || input.requestedBy.trim().length === 0
    || !isInstant(input.occurredAtUtc)
    || !isInstant(input.requestedAtUtc)
    || !isNullableString(input.decidedBy)
    || !isNullableInstant(input.decidedAtUtc)
    || !isNullableString(input.decisionNote)
    || !isNullableUuid(input.inventoryMovementId)
    || !isNullableUuid(input.originalLabelId)
    || !isNullableUuid(input.originalShipmentMovementId)
  ) {
    return { ok: false, error: "customer-return-member" };
  }

  if (['heldLocation', 'heldResponsible'].some((key) => Object.hasOwn(input, key)
    && (status !== "Rejected" || typeof (input as Record<string, unknown>)[key] !== "string"))) {
    return { ok: false, error: "customer-return-member" };
  }

  if (Object.hasOwn(input, 'pieceCount') && (!Number.isInteger(input.pieceCount) || (input.pieceCount as number) <= 0
    || expected.quantityUnit === 'Piece')) return { ok: false, error: "customer-return-member" };

  if (Object.hasOwn(input, 'weighing') && (decodeCustomerReturnWeighing(input.weighing) === null || expected.quantityUnit === 'Kilogram'))
    return { ok: false, error: "customer-return-weighing" };
  const value = input as unknown as CustomerReturnViewV1;
  if (
    (expected.companyId !== undefined && value.companyId !== expected.companyId)
    || (expected.loadingInstructionId !== undefined && value.loadingInstructionId !== expected.loadingInstructionId)
    || (expected.loadingInstructionLineId !== undefined && value.loadingInstructionLineId !== expected.loadingInstructionLineId)
  ) {
    return { ok: false, error: "customer-return-context" };
  }

  if (!statusShapeIsCoherent(value)
    || expected.quantityUnit === 'Piece' && value.status === 'Approved' && value.weighing === undefined) {
    return { ok: false, error: "customer-return-state" };
  }

  return { ok: true, value };
}

export function decodeCustomerReturnResponseV1(
  input: unknown,
  expected: CustomerReturnDecodeExpectation = {},
): CustomerReturnDecodeResult<CustomerReturnResponseV1> {
  if (!isObject(input) || !hasExactKeys(input, responseKeys)) {
    return { ok: false, error: "customer-return-response-shape" };
  }

  const decodedReturn = decodeCustomerReturnViewV1(input.return, expected);
  if (
    !decodedReturn.ok
    || typeof input.isReplay !== "boolean"
    || !isBoundedText(input.originalCorrelationId, correlationIdMaximumLength)
  ) {
    return { ok: false, error: decodedReturn.ok ? "customer-return-response-member" : decodedReturn.error };
  }

  return {
    ok: true,
    value: {
      return: decodedReturn.value,
      isReplay: input.isReplay,
      originalCorrelationId: input.originalCorrelationId,
    },
  };
}

export function decodeCustomerReturnListV1(
  input: unknown,
  expected: CustomerReturnDecodeExpectation = {},
): CustomerReturnDecodeResult<readonly CustomerReturnViewV1[]> {
  if (!Array.isArray(input)) {
    return { ok: false, error: "customer-return-list-shape" };
  }

  const values: CustomerReturnViewV1[] = [];
  for (const item of input) {
    const decoded = decodeCustomerReturnViewV1(item, expected);
    if (!decoded.ok) {
      return decoded;
    }
    values.push(decoded.value);
  }

  return { ok: true, value: values };
}
