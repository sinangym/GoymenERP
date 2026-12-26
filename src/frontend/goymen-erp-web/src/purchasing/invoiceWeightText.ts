import type { InvoiceWeightShare, InvoiceWeightSource, InvoiceWeightStep } from './invoiceWeightContract'

const kg = (value: string) => `${value.replace('.', ',')} kg`
/** ALS-D162: the weight question of a partly invoiced weighed receipt. */
export const INVOICE_WEIGHT_TEXT = {
  heading: 'Kısmi faturanın kilosu', subject: 'Fatura kilosu',
  intro: 'Fatura, birlikte tartılan malın bir kısmını içeriyor. Bu kısmın kilosu belli olmadan maliyet ve iade tutarı hesaplanmaz.',
  share: (line: number | undefined, quantity: string, accepted: string) => `Fatura satırı ${line ?? '—'}: kabul edilen miktar ${accepted}, bu faturadaki miktar ${quantity}`,
  receiptKg: (value: string) => `Kabulde tartılan toplam: ${kg(value)}`, receiptUnknown: 'Kabulde tartı kaydı yok.',
  shareKg: (value: string) => `Bu faturanın kilosu: ${kg(value)}`, equalKg: (value: string) => `Mallar aynı ağırlıkta olsaydı: ${kg(value)}`,
  question: 'Bu mallar aynı ağırlıkta mı?', same: 'Evet, aynı ağırlıkta', different: 'Hayır, ağırlıkları farklı',
  coilHint: 'Rulo ve bobinlerin kilosu genellikle farklıdır; bu yüzden “farklı” seçili gelir.',
  figuresHint: 'Bu faturadaki malın bildiğiniz kilolarını yazın. Kilolar birbirini tutmuyorsa hepsini yazın; fark başka bir kişinin incelemesine gider.',
  documentKg: 'Belgedeki kilo', scaleKg: 'Kantar kilosu', labelKg: 'Etiket kilosu',
  source: 'Geçerli kilo hangisi?', choose: 'Seçin', reason: 'Gerekçe', save: 'Kaydet', correct: 'Kiloyu düzelt', cancel: 'Vazgeç',
  approve: 'Kiloyu onayla', reject: 'Reddet', decisionNote: 'Onay notu veya ret gerekçesi', ownEntry: 'Kiloyu siz girdiniz; başka bir kişi onaylamalı.',
  noApproval: 'Kiloyu onaylama yetkiniz yok; fark onayı yetkisi olan başka bir kişi onaylamalı.',
  approvalNeeded: 'Belgeyle girilen kilo, uyuşmayan veya henüz karşılaştırılamayan kilolar, onay bekleyen ya da onaylanmış kiloyu değiştiren cevaplar ve kesinleşmiş faturadaki düzeltmeler başka bir kişinin onayını bekler. Onaya kadar eski kilo geçerlidir.',
  invalidAnswer: 'Malların aynı ağırlıkta olup olmadığını seçin.', invalidWeight: 'Kiloyu sıfırdan büyük ve en çok üç ondalıkla yazın. On iki bin beş yüz için 12500, on iki buçuk için 12,5 yazın.',
  invalidSource: 'Yazdığınız kilolardan hangisinin geçerli olduğunu seçin.', invalidReason: 'Gerekçe yazın.',
  sending: 'Kaydediliyor…', unknown: 'İşlemin sonucu kesinleşmedi. Yeni işlem başlatmayın; aynı işlemin sonucunu yeniden doğrulayın.', retry: 'Aynı işlemi doğrula',
  saved: 'Kilo bilgisi kaydedildi.', rejected: 'İşlem kabul edilmedi. Yazdığınız kiloları, gerekçeyi ve yetkinizi kontrol edin.',
  conflict: 'Kayıt değişti. Güncel bilgiyi okuyup yeniden deneyin.',
  blocked: 'Kilo şimdi onaylanamıyor. Kaydı yeniden okuyun; sürerse sistem yöneticinize bildirin.',
  returnHeading: (quantity: string) => `Faturadan önce iade edilen ${quantity} birim malın kilosu`,
  returnIntro: 'Bu iadenin kilosu kayıtta yok. Yalnız iade edilen malın belgeli kilosunu yazın; faturanın veya kabulün toplam kilosunu yazmayın. Kilo belli olana kadar kalan malın kilosuna bağlı tutarlar bekler. Stoktaki kilo değişmez.',
  returnedKg: (value: string) => `İade edilen malın kullanılan kilosu: ${kg(value)}`, returnFigures: 'Bildiğiniz kiloları yazın. Girilen kilo her zaman başka bir kişinin onayını bekler.',
  pendingReturn: 'iade edilen malın kilosu',
  pendingHeading: 'Onay bekleyen kilolar', pendingLine: (line: number) => `fatura satırı ${line}`, pendingOwn: 'Siz girdiniz; başka bir kişi onaylamalı.',
  pendingMore: 'Liste devam ediyor; önce en eski kayıtlar gösteriliyor.',
  history: 'Kilo kaydının geçmişi', difference: 'Kilolar birbirini tutmuyor.', time: (value: string) => new Date(value).toLocaleString('tr-TR'),
} as const
export const INVOICE_WEIGHT_STATE: Readonly<Record<InvoiceWeightShare['state'], string>> = {
  NotAsked: 'Kilo sorulmaz.', AnswerMissing: 'Ağırlık cevabı bekliyor.', WeightMissing: 'Mallar farklı ağırlıkta; belgeli kilo bekliyor.',
  ApprovalPending: 'Girilen kilo başka bir kişinin onayını bekliyor.', Decided: 'Kilo belirlendi.',
}
export const INVOICE_WEIGHT_BASIS: Readonly<Record<InvoiceWeightShare['basis'], string>> = {
  WholeReceipt: 'Fatura kabulün tamamını içeriyor; tartılan kilo kullanılıyor.', RemainingWeight: 'Fatura kalan malın hepsini içeriyor; kalan kilo kullanılıyor.',
  EqualWeight: 'Mallar aynı ağırlıkta; kilo miktara göre paylaştırılıyor.', DocumentedWeight: 'Belgeyle girilen ve onaylanan kilo kullanılıyor.',
  Waiting: 'Kilo belli değil; bu faturanın maliyeti ve kiloya bağlı iadesi bekliyor.',
}
export const INVOICE_WEIGHT_SOURCE: Readonly<Record<InvoiceWeightSource, string>> = { Document: 'Belge', Scale: 'Kantar', Label: 'Etiket' }
export const invoiceWeightStepText = (step: InvoiceWeightStep, returned = false): string => {
  if (step.kind === 'Approve') return 'Onaylandı'
  if (step.kind === 'Reject') return 'Reddedildi'
  const figures = ([['Belge', step.documentKg], ['Kantar', step.scaleKg], ['Etiket', step.labelKg]] as const)
    .flatMap(([name, value]) => value === null ? [] : [`${name.toLocaleLowerCase('tr-TR')} ${kg(value)}`])
  return [returned ? 'Girilen kilo' : step.sameWeight ? 'Aynı ağırlıkta' : 'Farklı ağırlıkta', ...figures, ...(step.source === null ? [] : [`geçerli: ${INVOICE_WEIGHT_SOURCE[step.source].toLocaleLowerCase('tr-TR')}`])].join(', ')
}
/** The reason of a weight that cannot be approved now, never the code itself. */
export const invoiceWeightBlockedText = (code: string): string => Object.hasOwn(INVOICE_WEIGHT_PROBLEM, code) ? INVOICE_WEIGHT_PROBLEM[code] : INVOICE_WEIGHT_TEXT.blocked
export const INVOICE_WEIGHT_PROBLEM: Readonly<Record<string, string>> = {
  purchasing_invoice_weight_not_asked: 'Fatura kabulden kalanın hepsini içeriyor; kilo sorulmaz.',
  purchasing_invoice_weight_approval_not_pending: 'Onay bekleyen kilo kalmamış. Güncel bilgiyi okuyun.',
  purchasing_invoice_weight_exceeds_receipt: 'Bu kilo, kabulde tartılan kilodan geriye kalanı aşıyor ya da kalan mala kilo bırakmıyor. Kiloları kontrol edin.',
  purchasing_invoice_weight_used_by_return_invoice: 'Bu kiloyla onaylanmış bir iade faturası var. Önce o iade faturasını iptal edin veya düzeltin, sonra kiloyu yeniden onaylayın.',
  purchasing_invoice_weight_used_by_final_return_invoice: 'Bu kiloyla kesinleşmiş bir iade faturası var. Kesinleşmiş iade faturası şimdilik iptal edilemiyor; iptal akışı gelene kadar kilo düzeltmesi bekler. Şu an yapabileceğiniz bir işlem yok.',
  purchasing_invoice_weight_equal_share_unknown: 'Bu faturanın eşit ağırlıktaki payı henüz bilinmiyor; yazılan kilo karşılaştırılamıyor. Önce aynı kabule ait önceki faturanın kilosunu ve tartılmamış iadeleri tamamlayın, sonra onaylayın.',
  purchasing_invoice_weight_contradicts_equal_share: 'Yazılan kilo, malların eşit ağırlıktaki payıyla uyuşmuyor. Kilo cevabını gerekçesiyle yeniden girin; farkı başka bir kişi onaylar.',
  purchasing_invoice_maker_checker: 'Kiloyu giren kişi onaylayamaz; başka bir kişi onaylamalı.',
}
