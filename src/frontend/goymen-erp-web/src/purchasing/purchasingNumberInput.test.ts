import { describe, expect, it } from 'vitest'
import { receiptQuantityInput } from './goodsReceiptContract'
import { invoiceShareInput } from './incomingInvoiceContract'
import { batchKgInput, receiptCostInput, returnSourceKgInput } from './purchasingNumberInput'
import { parseMoneyInput, parseQuantityInput } from '../product/priceLists/contract'

/**
 * proje kuralı: every purchasing and price-list number field reads "12.000" as ambiguous (refused, never 12) and
 * Turkish "12.000,5" as written, each within its own wire bounds. One row per field.
 */
const FIELDS: readonly (readonly [string, (raw: string) => string | null, boolean])[] = [
  ['goods receipt quantity and kg (GoodsReceiptPanel, ReceiptAdjustment*, SupplierReturnSourceAllocation)', receiptQuantityInput, false],
  ['batch receipt label kg (goodsReceiptBatchContract)', batchKgInput, false],
  ['receipt adjustment / supplier return manual cost (ReceiptAdjustmentWorkspace, SupplierReturnLineagePanel)', receiptCostInput, false],
  ['supplier return kg from one source (SupplierReturnLineagePanel)', returnSourceKgInput, true],
  ['invoice share, expense amount and service quantity (IncomingInvoicePages, UnorderedServiceInvoiceMatchChoices, UnorderedCommercialReviewPanel)',
    invoiceShareInput, false],
  ['price list unit and floor price (product/priceLists)', parseMoneyInput, true],
  ['price list quantity tier (product/priceLists)', parseQuantityInput, true],
]

describe.each(FIELDS)('%s', (_, read, zero) => {
  it('refuses the ambiguous thousands dot instead of reading a thousand times less', () => {
    for (const typed of ['12.000', '1.250', '1.234.567']) expect(read(typed), typed).toBeNull()
  })

  it('reads Turkish writing and a plain decimal as written', () => {
    expect(read('12.000,5')).toBe('12000.5')
    expect(read('12000,5')).toBe('12000.5')
    expect(read('12000,50')).toBe('12000.5')
    expect(read('12000')).toBe('12000')
    expect(read('1234.5')).toBe('1234.5')
  })

  it('keeps its own zero rule and refuses what is not a number', () => {
    expect(read('0')).toBe(zero ? '0' : null)
    for (const typed of ['', '-1', '12,000.5', 'on iki']) expect(read(typed), typed).toBeNull()
  })
})
