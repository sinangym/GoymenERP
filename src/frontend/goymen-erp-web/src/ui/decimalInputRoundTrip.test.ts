import { describe, expect, it } from 'vitest'
import { decimalInputText, parseDecimalInput } from './decimalInput'
import { buildLines, rowsFromLines } from '../product/priceLists/priceListLines'
import { lineFromQuote, lineFromRequest } from '../sales/poolForm'
import { lineRevisionFromDetail } from '../sales/lineRevision'
import type { PriceListLine } from '../product/priceLists/contract'
import type { SalesQuoteLine, SalesRequestLine } from '../sales/poolContract'
import type { DraftDetail } from '../sales/contract'

/**
 * proje kuralı: a prefilled number field shows the server value the Turkish way, and saving it unchanged sends the
 * same value. The trap it closes: a server "12.125" (kg, three decimals) put into a field as it is would now be refused as
 * an ambiguous "12.125", or read by a person as twelve thousand.
 */
const WIRES = ['1.25', '12.125', '0.125', '1250', '1250.5', '12000', '0.5', '999.999', '1234567.891']
const canonical = (wire: string) => parseDecimalInput(wire.replace('.', ',')).ok ? (parseDecimalInput(wire.replace('.', ',')) as { value: string }).value : wire

describe('server value → field → unchanged save → same value', () => {
  it.each(WIRES)('%s keeps its value through the field', (wire) => {
    const field = decimalInputText(wire)
    expect(field).not.toContain('.')
    const back = parseDecimalInput(field)
    expect(back.ok).toBe(true)
    expect(back.ok && back.value).toBe(canonical(wire))
  })

  it('leaves what is not a plain decimal to the reader', () => {
    expect(decimalInputText('')).toBe('')
    expect(decimalInputText('abc')).toBe('abc')
  })

  it('price list lines: a stored 1.25 price and a 12.125 tier come back unchanged', () => {
    const line = { lineId: 'l1', productId: 'p1', productCode: 'SENTETIK', productName: 'Bant', priceUnitId: 'u1', unitPrice: '1.25',
      floorUnitPrice: '0.125', lowerQuantity: '12.125', upperQuantity: '999.999' } as unknown as PriceListLine
    const rows = rowsFromLines([line])
    expect(rows[0]).toMatchObject({ unitPrice: '1,25', floorUnitPrice: '0,125', lowerQuantity: '12,125', upperQuantity: '999,999' })
    const built = buildLines(rows)
    expect(built.ok && built.lines[0]).toMatchObject({ unitPrice: '1.25', floorUnitPrice: '0.125', lowerQuantity: '12.125', upperQuantity: '999.999' })
  })

  it('a sales request or quote line fills its quantity, price and discount fields the Turkish way', () => {
    const request = { productId: 'p1', productVersion: '1', productCode: 'S', productName: 'N', orderUnitId: 'u1', orderUnitCode: 'kg',
      quantity: '12.125', requestedDeliveryDate: null, note: null } as unknown as SalesRequestLine
    expect(lineFromRequest('l1', request).quantityText).toBe('12,125')
    const quote = { lineId: 'l2', productId: 'p1', productVersion: '1', productCode: 'S', productName: 'N', orderUnitId: 'u1', orderUnitCode: 'kg',
      priceUnitId: 'u1', priceDisclosure: 'Visible', quantity: '1.25', unitPrice: '42000.5', discountPercent: '2.5',
      requestedDeliveryDate: null, note: null } as unknown as SalesQuoteLine
    expect(lineFromQuote(quote)).toMatchObject({ quantityText: '1,25', unitPriceText: '42000,5', discountText: '2,5' })
    for (const text of ['12,125', '1,25', '42000,5', '2,5']) expect(parseDecimalInput(text).ok).toBe(true)
  })

  it('a sales draft line revision starts from the stored quantity the Turkish way', () => {
    const detail = { lines: [{ lineId: 'l1', lineNo: 1, productId: 'p1', productCode: 'S', productName: 'N', quantity: '12.125',
      requestedDeliveryDate: null }] } as unknown as DraftDetail
    const values = lineRevisionFromDetail(detail, () => 'new')
    expect(values.existing[0]!.replacement.quantityText).toBe('12,125')
    const back = parseDecimalInput(values.existing[0]!.replacement.quantityText)
    expect(back.ok && back.value).toBe('12.125')
  })
})
