import { INVENTORY_COST_TEXT } from './inventoryCostText'

export const STOCK_CLASS_TRANSFER_TEXT = {
  title: 'Stok hesapları arası virman (amacı değişen mal)', show: 'Virmanları göster', refresh: 'Yenile', subject: 'Stok virmanları',
  note: 'ERP bu listeden fiş üretmez, Mikro’ya bir şey göndermez. Resmî fişi Mikro’da olan virman, buradaki miktar ve tutarla Mikro’ya elle bir kez girilir.',
  empty: 'Amacı değişen mal yok.', more: (count: number) => `Yalnız son ${count} kayıt gösteriliyor.`,
  day: 'Tarih', product: 'Ürün', change: 'Değişiklik', classes: 'Eski sınıf → yeni sınıf', kg: 'Miktar (kg)', out: 'Eski hesaptan çıkan (TL)', in: 'Yeni hesaba giren (TL)',
  sales: 'Satılan malın maliyet düzeltmesi (TL)', moved: 'Satılmış malın sınıf değiştiren maliyeti (TL)', rounding: 'Yuvarlama farkı (TL)', reasons: 'Fiş durumu',
  waiting: 'Bekliyor', saleDays: (first: string, last: string) => first === last ? `Satış günü ${first}` : `Satış günleri ${first} – ${last}`, unknown: 'Tanınmayan bekleme nedeni',
  kinds: { PurposeChange: 'Amaç değişti', Correction: 'Yanlış sınıf düzeltildi', FirstClass: 'Sınıf ilk kez seçildi' } as Readonly<Record<string, string>>, kindUnknown: 'Tanınmayan değişiklik',
  reason: {
    voucher_owner_mikro: 'Resmî fişi Mikro’da; elle bir kez girilir.',
    voucher_owner_unknown: 'Resmî defter sahibi tanımlı değil.',
    stock_class_transfer_rule_pending: 'Müşavir teyidi bekleniyor; ERP fişi henüz açık değil.',
    stock_class_transfer_class_unknown: 'Sınıflardan biri bilinmiyor; hangi hesaptan hangisine geçeceği belli değil, bekliyor.',
    stock_class_transfer_kind_unknown: 'Değişikliğin türü tanınmadı, bekliyor.',
    stock_class_transfer_cost_pending: 'Maliyeti henüz bilinmiyor.',
    stock_class_transfer_sale_period_closed: 'Kapanmış aya geç maliyet: müşavir kuralı bekleniyor.',
    stock_class_transfer_unbalanced: 'Tutarlar birbirini tutmuyor; fark yuvarlamadan büyük, stok kaydı incelenmeli.',
  } as Readonly<Record<string, string>>,
} as const

const T = STOCK_CLASS_TRANSFER_TEXT
export const stockClassTransferReason = (code: string) => Object.hasOwn(T.reason, code) ? T.reason[code] : `${T.unknown} (${code})`
export const stockClassName = (code: string) => Object.hasOwn(INVENTORY_COST_TEXT.costClasses, code) ? INVENTORY_COST_TEXT.costClasses[code]
  : code === 'Unknown' ? 'Sınıf seçilmemişti' : `Tanınmayan sınıf (${code})`
export const stockClassChange = (kind: string) => Object.hasOwn(T.kinds, kind) ? T.kinds[kind] : `${T.kindUnknown} (${kind})`
