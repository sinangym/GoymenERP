import { describe, expect, it } from 'vitest'
import { decodeStockStatus } from './customerReturnStockStatusApi'
import { CUSTOMER_RETURN_STOCK_TEXT, stockStatusLines } from './customerReturnStockStatusText'

const RETURN = '11111111-1111-4111-8111-111111111111'
const PHYSICAL = '22222222-2222-4222-8222-222222222222'
const SHIPMENT = '33333333-3333-4333-8333-333333333333'

const answer = (goods: unknown[], readable = true) => ({ items: [{ customerReturnId: RETURN, readable, goods }] })

describe('returned goods stock status', () => {
  it('says accepted, rejected, waiting and sent back kilograms of goods in stock', () => {
    const [status] = decodeStockStatus(answer([{
      logisticsReturnId: PHYSICAL, shipmentId: SHIPMENT, state: 'in_stock',
      returnedKg: '100', acceptedKg: '60', rejectedKg: '30', waitingKg: '10', sentBackKg: '0',
    }])) ?? []

    expect(stockStatusLines(status)).toEqual(['Depoya giren 100 kg: kabul 60, ret 30, karar bekleyen 10, geri gönderilen 0'])
  })

  it('never turns an unreadable answer into "no goods"', () => {
    expect(stockStatusLines(null)).toEqual([CUSTOMER_RETURN_STOCK_TEXT.unreadable])
    expect(stockStatusLines(decodeStockStatus(answer([], false))?.[0])).toEqual([CUSTOMER_RETURN_STOCK_TEXT.unreadable])
    expect(stockStatusLines(decodeStockStatus(answer([]))?.[0])).toEqual([CUSTOMER_RETURN_STOCK_TEXT.none])
    expect(decodeStockStatus(answer([{ logisticsReturnId: PHYSICAL, shipmentId: SHIPMENT, state: 'in_stock' }]))).toBeNull()
  })
})
