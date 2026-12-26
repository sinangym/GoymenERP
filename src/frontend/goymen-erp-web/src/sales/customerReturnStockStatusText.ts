import type { ReturnedGoods, ReturnStockStatus } from './customerReturnStockStatusApi'

export const CUSTOMER_RETURN_STOCK_TEXT = {
  heading: 'Geri gelen malın depo durumu',
  column: 'Depo durumu',
  note: 'Bilgi amaçlıdır. Depoya gelen mal bu faturaya değil sevkiyata bağlıdır.',
  loading: 'Okunuyor…',
  unreadable: 'Stok durumu okunamadı',
  none: 'Bu sevkiyattan geri gelen mal kaydı yok',
  awaitingEntry: 'Depoya alınmayı bekliyor',
  notEntered: 'Depoya alınmadı (reddedildi)',
  noStockRecord: 'Depoda; stok kararı kaydı yok',
  inStock: (goods: ReturnedGoods) =>
    `Depoya giren ${goods.returnedKg} kg: kabul ${goods.acceptedKg}, ret ${goods.rejectedKg}, ` +
    `karar bekleyen ${goods.waitingKg}, geri gönderilen ${goods.sentBackKg}`,
} as const

const T = CUSTOMER_RETURN_STOCK_TEXT

export function returnedGoodsText(goods: ReturnedGoods): string {
  switch (goods.state) {
    case 'awaiting_entry': return T.awaitingEntry
    case 'not_entered': return T.notEntered
    case 'no_stock_record': return T.noStockRecord
    case 'unreadable': return T.unreadable
    case 'in_stock': return T.inStock(goods)
  }
}

export function stockStatusLines(status: ReturnStockStatus | null | undefined): readonly string[] {
  if (status === undefined) return [T.loading]
  if (status === null || !status.readable) return [T.unreadable]
  return status.goods.length === 0 ? [T.none] : status.goods.map(returnedGoodsText)
}
