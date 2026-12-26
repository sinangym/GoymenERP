/** URT-D113: a cancelled sales order and the production linked to it, in Turkish and in its own file. */
export const SALES_CANCELLATION_TEXT = {
  heading: 'Siparişi iptal edilen üretim: karar bekleyenler',
  subject: 'Karar bekleyen üretim',
  caption: 'Satış siparişi iptal edildi; bu planlar için ne yapılacağına üretim planlayıcısı karar verir.',
  plan: 'Plan',
  state: 'Durum',
  cancelledAt: 'Sipariş iptali',
  started: 'Üretim başladı; kendiliğinden durdurulmaz',
  notStarted: 'Üretim başlamadı; karar verilene kadar bekletiliyor',
  open: (reference: string) => `Planı aç (${reference})`,
  more: 'Liste sınırına ulaşıldı; bunlar en eski kayıtlar. Karar verdikçe diğerleri görünür.',
  noticeHeading: 'Bu planın satış siparişi iptal edildi',
  noticeStarted: 'Başlamış üretim kendiliğinden durdurulmaz ve kaydına devam edilebilir. Karar verin:',
  noticeNotStarted: 'Üretim başlamadığı için plan bekletiliyor: onaylanmaz, emri açılmaz ve emrine ilk malzeme çıkılmaz. Karar verin:',
  transfer: 'Başka siparişe aktar: aşağıdan “Sipariş bağını değiştir” ile yeni sipariş satırını seçin.',
  keep: 'Stok için üretmeye devam: aşağıdan “Sipariş bağını kaldır” ile planı siparişten ayırın.',
  release: 'Serbest bırak: planı iptal edin; ayrılan malzeme serbest kalır.',
  releaseOpenOrder: 'Serbest bırak: önce açılmış üretim emrini, sonra planı iptal edin; ayrılan malzeme serbest kalır.',
  releaseStarted: 'Serbest bırak: üretim emrini kapatın; çıkan mal stokta serbest kalır.',
} as const

export const SALES_CANCELLATION_UNDECIDED_CODE = 'manufacturing_plan_sales_cancellation_undecided'
/** The refusal every held step shares. */
export const SALES_CANCELLATION_UNDECIDED_TEXT =
  'Planın satış siparişi iptal edildi ve karar bekliyor. Önce planı başka siparişe aktarın, siparişten ayırın veya iptal edin.'
