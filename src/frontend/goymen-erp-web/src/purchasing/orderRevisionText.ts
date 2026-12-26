import type { PurchaseOrderLinePrice } from './contract'
import type { OrderRevisionItem, RevisableLine, RevisionRate } from './orderRevisionContract'

const amount = (value: string) => value.replace('.', ',')
/** ALS-D9, ALS-D18: the price of an approved order, entered by one person and approved by another. */
export const ORDER_REVISION_TEXT = {
  heading: 'Sipariş revizyonu', subject: 'Sipariş revizyonu',
  inForce: (no: number) => `Yürürlükteki sürüm: Rev ${no}`, waiting: (no: number) => `Rev ${no} onay bekliyor`,
  intro: 'Fiyat, istenen sertifika ve kur değişikliğini başka bir kişi onaylar. Onaya kadar yürürlükteki sürüm geçerlidir ve mal kabulü durmaz.',
  line: (no: number) => `Satır ${no}`, lineFacts: (line: RevisableLine) => `Satır ${line.lineNo}: sipariş ${amount(line.ordered)}, kabul edilen ${amount(line.accepted)}`,
  noPrice: 'Fiyat yok', hiddenPrice: 'Fiyat gizli', withheld: 'Fiyatları görme yetkiniz olmadığı için fiyat giremez ve onaylayamazsınız.',
  form: 'Değişiklik', pick: (line: RevisableLine) => `Satır ${line.lineNo} için ${line.pricePending ? 'fiyat gir' : 'fiyatı değiştir'}`,
  replaces: 'Yazdığınız fiyat eskisinin yerine geçer; iskonto ve vade farkı varsa yeniden girin.',
  unitPrice: 'Birim fiyat', discountKind: 'İskonto türü', discount: 'İskonto', deferralKind: 'Vade farkı türü', deferral: 'Vade farkı',
  none: 'Yok', percent: 'Yüzde', perUnit: 'Birim başına tutar',
  currency: 'Para birimi', choose: 'Seçiniz', currencyNote: 'Bu sipariş para birimi seçilmeden açılmış. Fiyatla birlikte seçin; sonradan değişmez.',
  currencyLoading: 'Para birimleri yükleniyor…', currencyFailed: 'Para birimleri okunamadı; fiyat şu anda girilemez.',
  certificate: (line: RevisableLine) => `Satır ${line.lineNo} için istenen sertifika`, certificateNote: 'Daha önce kabul edilen mal eski istekle kalır; yeni istek onaydan sonraki kabullerde geçerlidir.',
  certificates: 'Değişen sertifika istekleri', receipts: 'Kabuller ve istenen sertifika',
  rate: 'Yeni kur (1 birim dövizin TL karşılığı)', rateDate: 'Kur tarihi', rateInForce: (rate: RevisionRate) => `Siparişin kuru: ${orderRevisionRate(rate)}`,
  rateFirst: 'Dövizli para birimi seçerseniz kuru ve tarihini de yazın.', rateInvoiced: 'Sipariş bir faturayla eşleşti; kuru artık değişmez.',
  rateNeedsLineApproval: 'Siparişte satır satır onaylanan masraf var; kuru buradan değişmez.',
  rateChange: (previous: RevisionRate | null, current: RevisionRate) => `Kur: ${previous === null ? 'yok' : orderRevisionRate(previous)} → ${orderRevisionRate(current)}`,
  invalidRate: 'Kuru sayı olarak ve tarihiyle birlikte girin.',
  reason: 'Gerekçe', request: 'Onaya gönder', note: 'Onay notu veya ret gerekçesi', approve: 'Revizyonu onayla', refuse: 'Reddet veya geri çek',
  invalidLines: 'Bir değişiklik seçin.', invalidPrice: 'Fiyatı, iskontoyu ve vade farkını sayı olarak girin.', invalidCurrency: 'Para birimini seçin.', invalidReason: 'Gerekçe yazın.',
  lines: 'Satırlar', changes: 'Değişen fiyatlar', columns: { line: 'Satır', before: 'Önce', after: 'Sonra', total: 'Yeni satır tutarı' },
  changed: 'İstekten sonra sipariş değişti ya da faturalandı; bu istek onaylanamaz. Reddedip gerekiyorsa yeniden isteyin.',
  otherPerson: 'Siparişi hazırlayan, fiyatı ya da kuru giren kişi onaylayamaz; sipariş onaylama yetkisi olan başka biri onaylar.',
  history: 'Önceki revizyonlar', time: (value: string) => new Date(value).toLocaleString('tr-TR'),
  sending: 'Kaydediliyor…', unknown: 'İşlemin sonucu kesinleşmedi. Yeni işlem başlatmayın; aynı işlemin sonucunu yeniden doğrulayın.', retry: 'Aynı işlemi doğrula',
  requested: 'Revizyon onaya gönderildi.', approved: 'Revizyon yürürlüğe girdi. Fiyat bekleyen fatura varsa artık eşleştirilebilir.', refused: 'Revizyon reddedildi; önceki sürüm geçerli.',
  conflict: 'Kayıt değişti. Güncel bilgiyi okuyup yeniden deneyin.', rejected: 'İşlem kabul edilmedi. Yazdıklarınızı ve yetkinizi kontrol edin.',
} as const
export const ORDER_REVISION_STATE: Readonly<Record<OrderRevisionItem['state'], string>> = { Requested: 'Onay bekliyor', Approved: 'Onaylandı', Refused: 'Reddedildi' }
export const ORDER_REVISION_LINE_STATE: Readonly<Record<Exclude<RevisableLine['state'], 'Open'>, string>> = {
  Invoiced: 'Satır bir faturayla eşleşti; fiyatı artık değişmez.',
  NeedsLineApproval: 'Bu satır bölüm ya da yatırım onayı ister; fiyatı bu ekrandan değiştirilemez.',
}
function orderRevisionRate(rate: RevisionRate): string { return `${amount(rate.rate)} (${rate.rateDate.split('-').reverse().join('.')})` }
export function orderRevisionPrice(price: PurchaseOrderLinePrice | null, pending: boolean, currency: string | null): string {
  if (price === null) return pending ? ORDER_REVISION_TEXT.noPrice : ORDER_REVISION_TEXT.hiddenPrice
  const code = currency === null ? '' : ` ${currency}`
  const parts = [price.discountPercent == null ? null : `iskonto %${amount(price.discountPercent)}`, price.discountAmount == null ? null : `iskonto ${amount(price.discountAmount)}${code}`,
    price.deferralPercent == null ? null : `vade farkı %${amount(price.deferralPercent)}`, price.deferralAmount == null ? null : `vade farkı ${amount(price.deferralAmount)}${code}`]
    .filter((part) => part !== null)
  return `${amount(price.unitPrice)}${code}${parts.length === 0 ? '' : ` (${parts.join(', ')}; net ${amount(price.netUnitPrice)}${code})`}`
}
export const orderRevisionTotal = (price: PurchaseOrderLinePrice | null, currency: string | null): string =>
  price === null ? ORDER_REVISION_TEXT.hiddenPrice : `${amount(price.lineAmount)}${currency === null ? '' : ` ${currency}`}`
export const ORDER_REVISION_PROBLEM: Readonly<Record<string, string>> = {
  purchasing_order_revision_nothing_changed: 'Yazılan değer siparişte zaten geçerli olanla aynı.',
  purchasing_order_revision_line_not_open: 'Bu satır iptal edilmiş ya da reddedilmiş; değiştirilemez.',
  purchasing_order_revision_line_invoiced: ORDER_REVISION_LINE_STATE.Invoiced,
  purchasing_order_revision_pending: 'Bu siparişte onay bekleyen bir revizyon var. Önce o sonuçlanmalı.',
  purchasing_order_revision_not_pending: 'Bu revizyon daha önce sonuçlandı.',
  purchasing_order_revision_order_changed: ORDER_REVISION_TEXT.changed,
  purchasing_order_revision_same_person: ORDER_REVISION_TEXT.otherPerson,
  purchasing_order_revision_needs_line_approval: ORDER_REVISION_LINE_STATE.NeedsLineApproval,
  purchasing_order_revision_currency_required: ORDER_REVISION_TEXT.invalidCurrency,
  purchasing_order_revision_rate_required: 'Dövizli fiyat için kuru ve tarihini de yazın.',
  purchasing_order_revision_rate_invoiced: ORDER_REVISION_TEXT.rateInvoiced,
  purchasing_order_exchange_rate_invalid: 'Kur sıfırdan büyük olmalı ve en fazla 10 ondalık taşımalı.',
  purchasing_order_exchange_rate_not_applicable: 'TL siparişe kur yazılmaz. Kuru silip yeniden gönderin.',
  unsupported_currency: 'Bu para birimi satın almada kullanılamıyor. Başka bir para birimi seçin.',
}
