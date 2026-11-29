import { decodeInventoryLabelGenealogy, type InventoryLabelGenealogy } from './labelDetailContract'

export interface InventoryLabelPhysicalBalanceV2 {
  readonly ownerKind: 'Company' | 'Counterparty'
  readonly ownerId: string
  readonly custodianKind: 'Company' | 'Counterparty'
  readonly custodianId: string
  readonly locationId: string
  readonly block: 'Free' | 'Blocked'
  readonly quantity: string
  readonly quantityKg: string | null
  readonly pieceCount: number | null
}
export interface InventoryLabelBaseUnitCostV2 {
  readonly locationId: string; readonly currencyId: string; readonly poolVersion: string; readonly unitId: string;
  readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number;
  readonly poolQuantity: string; readonly averageCostPerBaseUnit: string
}
export interface InventoryLabelBaseUnitInvoiceShareV2 {
  readonly invoiceId: string; readonly invoiceLineId: string; readonly invoiceLineNo: number; readonly sourceEventId: string; readonly receiptId: string;
  readonly locationId: string; readonly unitId: string; readonly unitProfileId: string; readonly unitProfileVersion: string; readonly quantityScale: number;
  readonly acceptedQuantity: string; readonly matchedQuantity: string; readonly currencyId: string;
  readonly invoiceValue: { readonly numerator: string; readonly denominator: string }; readonly exactInvoiceValue: string | null
}
export interface InventoryLabelPhysicalV2 {
  readonly companyId: string
  readonly labelId: string
  readonly labelVersion: string
  readonly labelCode: string
  readonly productId: string
  readonly productVersion: string | null
  readonly lotId: string
  readonly quantityKind: 'Kilogram' | 'BaseUnit'
  readonly unitId: string
  readonly unitProfileId: string | null
  readonly unitProfileVersion: number | null
  readonly quantityScale: number | null
  readonly physicalQuantity: string
  readonly freePhysicalQuantity: string
  readonly blockedPhysicalQuantity: string
  readonly quantityKg: string | null
  readonly costStatus: 'NotProjected' | 'Hidden' | 'Unavailable' | 'Known'
  readonly baseUnitGenealogy?: InventoryLabelGenealogy
  readonly baseUnitInvoiceShares?: readonly InventoryLabelBaseUnitInvoiceShareV2[]
  readonly baseUnitCosts?: readonly InventoryLabelBaseUnitCostV2[]
  readonly balances: readonly InventoryLabelPhysicalBalanceV2[]
}
type ObjectValue = Record<string, unknown>
const object = (value: unknown): value is ObjectValue => typeof value === 'object' && value !== null && !Array.isArray(value)
const exact = (value: ObjectValue, keys: readonly string[]) => Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const guid = (value: unknown): value is string => typeof value === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) && value !== '00000000-0000-0000-0000-000000000000'
const text = (value: unknown): value is string => typeof value === 'string' && value.length > 0 && value === value.trim() && !/[\u0000-\u001f\u007f]/.test(value)
const quantity = (value: unknown): value is string => typeof value === 'string' && /^(0|[1-9]\d*)(\.\d{0,17}[1-9])?$/.test(value) && value.replace('.', '').length <= 29
const keys = ['companyId', 'labelId', 'labelVersion', 'labelCode', 'productId', 'productVersion', 'lotId', 'quantityKind', 'unitId', 'unitProfileId', 'unitProfileVersion', 'quantityScale', 'physicalQuantity', 'freePhysicalQuantity', 'blockedPhysicalQuantity', 'quantityKg', 'costStatus', 'balances'] as const
const balanceKeys = ['ownerKind', 'ownerId', 'custodianKind', 'custodianId', 'locationId', 'block', 'quantity', 'quantityKg', 'pieceCount'] as const
const KG = 'c5ef643e-a6e8-51f3-89f2-8e68b00cb983'
/** Exact frozen owner contract. No arithmetic, quantity conversion, guessed profile or tolerance. */
export function decodeInventoryLabelPhysicalV2(value: unknown, companyId: string, labelId: string): InventoryLabelPhysicalV2 | null {
  if (!object(value) || !exact(value, [...keys, ...(Object.hasOwn(value, 'baseUnitCosts') ? ['baseUnitCosts'] : []), ...(Object.hasOwn(value, 'baseUnitInvoiceShares') ? ['baseUnitInvoiceShares'] : []), ...(Object.hasOwn(value, 'baseUnitGenealogy') ? ['baseUnitGenealogy'] : [])]) || value.companyId !== companyId || value.labelId !== labelId || !guid(value.companyId) || !guid(value.labelId)
    || !text(value.labelVersion) || !/^[1-9]\d{0,18}$/.test(value.labelVersion) || BigInt(value.labelVersion) > 9223372036854775807n
    || !text(value.labelCode) || value.labelCode.length > 64 || !guid(value.productId) || !guid(value.lotId) || !guid(value.unitId)
    || value.productVersion !== null && (!text(value.productVersion) || value.productVersion.length > 128)
    || !quantity(value.physicalQuantity) || !quantity(value.freePhysicalQuantity) || !quantity(value.blockedPhysicalQuantity)
    || !['NotProjected', 'Hidden', 'Unavailable', 'Known'].includes(value.costStatus as string) || !Array.isArray(value.balances) || value.balances.length > 1000) return null
  if (value.quantityKind === 'BaseUnit') {
    if (value.productVersion === null || !guid(value.unitProfileId) || !Number.isSafeInteger(value.unitProfileVersion) || (value.unitProfileVersion as number) < 1
      || !Number.isInteger(value.quantityScale) || (value.quantityScale as number) < 0 || (value.quantityScale as number) > 28 || value.quantityKg !== null) return null
  } else if (value.quantityKind === 'Kilogram') {
    if (value.unitId !== KG || value.unitProfileId !== null || value.unitProfileVersion !== null || value.quantityScale !== null || value.quantityKg !== value.physicalQuantity) return null
  } else return null
  if (value.quantityKind === 'BaseUnit' && [value.physicalQuantity, value.freePhysicalQuantity, value.blockedPhysicalQuantity]
    .some((amount) => (amount.split('.')[1]?.length ?? 0) > (value.quantityScale as number))) return null
  if (value.quantityKind === 'Kilogram' && [value.physicalQuantity, value.freePhysicalQuantity, value.blockedPhysicalQuantity]
    .some((amount) => (amount.split('.')[1]?.length ?? 0) > 3)) return null
  const positions = new Set<string>()
  for (const row of value.balances) {
    if (!object(row) || !exact(row, balanceKeys) || !['Company', 'Counterparty'].some((kind) => kind === row.ownerKind) || !guid(row.ownerId)
      || !['Company', 'Counterparty'].some((kind) => kind === row.custodianKind) || !guid(row.custodianId) || !guid(row.locationId)
      || !['Free', 'Blocked'].some((block) => block === row.block) || !quantity(row.quantity) || row.quantity === '0'
      || row.pieceCount !== null && (!Number.isSafeInteger(row.pieceCount) || (row.pieceCount as number) < 1)) return null
    if (value.quantityKind === 'BaseUnit' && (row.quantity.split('.')[1]?.length ?? 0) > (value.quantityScale as number)) return null
    if (value.quantityKind === 'Kilogram' && (row.quantity.split('.')[1]?.length ?? 0) > 3) return null
    if (value.quantityKind === 'BaseUnit' ? row.quantityKg !== null || row.pieceCount !== null : row.quantityKg !== row.quantity) return null
    const key = [row.ownerKind, row.ownerId, row.custodianKind, row.custodianId, row.locationId, row.block].join(':')
    if (positions.has(key)) return null
    positions.add(key)
  }
  if (value.costStatus !== 'Known') {
    if (Object.hasOwn(value, 'baseUnitCosts')) return null
  } else {
    if (value.quantityKind !== 'BaseUnit' || !Array.isArray(value.baseUnitCosts) || value.baseUnitCosts.length === 0) return null
    const costLocations = new Set<string>()
    const eligible = new Set((value.balances as ObjectValue[]).filter(row => row.ownerKind === 'Company' && row.ownerId === companyId
      && row.custodianKind === 'Company' && row.custodianId === companyId).map(row => row.locationId))
    for (const cost of value.baseUnitCosts) {
      if (!object(cost) || !exact(cost, ['locationId','currencyId','poolVersion','unitId','unitProfileId','unitProfileVersion','quantityScale','poolQuantity','averageCostPerBaseUnit'])
        || !guid(cost.locationId) || !guid(cost.currencyId) || !eligible.has(cost.locationId) || costLocations.has(cost.locationId)
        || cost.unitId !== value.unitId || cost.unitProfileId !== value.unitProfileId || cost.unitProfileVersion !== String(value.unitProfileVersion)
        || cost.quantityScale !== value.quantityScale || !text(cost.poolVersion) || !/^[1-9]\d{0,18}$/.test(cost.poolVersion)
        || BigInt(cost.poolVersion) > 9223372036854775807n || !quantity(cost.poolQuantity) || cost.poolQuantity === '0'
        || !quantity(cost.averageCostPerBaseUnit) || cost.averageCostPerBaseUnit === '0'
        || (cost.averageCostPerBaseUnit.split('.')[1]?.length ?? 0) > 4) return null
      costLocations.add(cost.locationId)
    }
    if (costLocations.size !== eligible.size) return null
  }
  if (Object.hasOwn(value, 'baseUnitInvoiceShares')) {
    if (value.quantityKind !== 'BaseUnit' || !['Known','Unavailable'].includes(value.costStatus as string)
      || !Array.isArray(value.baseUnitInvoiceShares) || value.baseUnitInvoiceShares.length === 0 || value.baseUnitInvoiceShares.length > 100) return null
    const shares = new Set<string>()
    for (const share of value.baseUnitInvoiceShares) {
      if (!object(share) || !exact(share, ['invoiceId','invoiceLineId','invoiceLineNo','sourceEventId','receiptId','locationId','unitId','unitProfileId','unitProfileVersion','quantityScale','acceptedQuantity','matchedQuantity','currencyId','invoiceValue','exactInvoiceValue'])
        || !guid(share.invoiceId) || !guid(share.invoiceLineId) || !guid(share.sourceEventId) || !guid(share.receiptId) || !guid(share.locationId)
        || !Number.isSafeInteger(share.invoiceLineNo) || (share.invoiceLineNo as number) < 1 || !guid(share.currencyId)
        || share.unitId !== value.unitId || share.unitProfileId !== value.unitProfileId || share.unitProfileVersion !== String(value.unitProfileVersion) || share.quantityScale !== value.quantityScale
        || !quantity(share.acceptedQuantity) || share.acceptedQuantity === '0' || !quantity(share.matchedQuantity) || share.matchedQuantity === '0'
        || [share.acceptedQuantity,share.matchedQuantity].some(q => (q.split('.')[1]?.length ?? 0) > (value.quantityScale as number))
        || !object(share.invoiceValue) || !exact(share.invoiceValue, ['numerator','denominator'])
        || typeof share.invoiceValue.numerator !== 'string' || !/^[1-9][0-9]*$/.test(share.invoiceValue.numerator)
        || typeof share.invoiceValue.denominator !== 'string' || !/^[1-9][0-9]*$/.test(share.invoiceValue.denominator)
        || share.exactInvoiceValue !== null && (typeof share.exactInvoiceValue !== 'string' || !/^(0|[1-9][0-9]*)(\.[0-9]{0,27}[1-9])?$/.test(share.exactInvoiceValue) || share.exactInvoiceValue === '0' || share.exactInvoiceValue.replace('.', '').length > 29)) return null
      const identity = `${share.sourceEventId}:${share.invoiceLineId}:${share.receiptId}`
      if (shares.has(identity)) return null
      shares.add(identity)
    }
  }
  if (Object.hasOwn(value, 'baseUnitGenealogy')) {
    const genealogy = decodeInventoryLabelGenealogy(value.baseUnitGenealogy, labelId, value.labelCode)
    if (value.quantityKind !== 'BaseUnit' || genealogy === null || genealogy.edges.some(edge =>
      edge.baseQuantity === undefined || edge.baseQuantity.unitId !== value.unitId
      || edge.baseQuantity.unitProfileId !== value.unitProfileId
      || edge.baseQuantity.unitProfileVersion !== String(value.unitProfileVersion)
      || edge.baseQuantity.quantityScale !== value.quantityScale)) return null
  }
  return value as unknown as InventoryLabelPhysicalV2
}
