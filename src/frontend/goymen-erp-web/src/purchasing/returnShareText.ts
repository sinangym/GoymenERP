import type { ReturnShareClaim, ReturnShareInvoice, ReturnShareReturn } from './returnShareContract'

const amount = (value: string) => value.replace('.', ',')
const day = (value: string) => value.split('-').reverse().join('.')
/** ALS-D170: which part of a supplier return was invoiced goods, written from the documents by one person and approved by another. */
export const RETURN_SHARE_TEXT = {
  heading: 'İadenin faturalı ve faturasız payı', subject: 'İade payı',
  intro: 'Kayıtlar, iade edilen malın faturası gelmiş maldan mı gelmemiş maldan mı çıktığını söylemiyor. İrsaliye, kabul ve faturaya bakarak iki miktarı yazın; başka bir kişi onaylar. Yeni stok hareketi oluşmaz.',
  waits: 'Pay onaylanana kadar bu siparişin avansından yalnız bu iadenin tutarı bekler.',
  title: (item: ReturnShareReturn) => `Satır ${item.lineNo}: ${amount(item.quantity)} iade`,
  time: (value: string) => new Date(value).toLocaleString('tr-TR'),
  limits: (item: ReturnShareReturn) => `Belgelere göre en çok ${amount(item.maximumInvoiced)} faturalı, en çok ${amount(item.maximumUninvoiced)} faturasız olabilir.`,
  invoiced: 'Faturalı miktar', uninvoiced: 'Faturasız miktar', dispatchNo: 'İade irsaliyesi numarası', invoices: 'Faturalı payın faturası',
  invoice: (item: ReturnShareInvoice) => `${item.documentNo === '' ? 'Numarası okunamayan fatura' : item.documentNo} (${day(item.invoiceDate)}), ${amount(item.quantity)}`,
  noInvoice: 'Bu payı taşıyabilecek kesinleşmiş fatura yok.', reason: 'Gerekçe', request: 'Onaya gönder',
  parts: (item: ReturnShareClaim) => `${amount(item.invoicedQuantity)} faturalı, ${amount(item.uninvoicedQuantity)} faturasız. İrsaliye: ${item.dispatchNo}.`,
  note: 'Onay notu veya ret gerekçesi', approve: 'Payı onayla', refuse: 'Reddet veya geri çek',
  invalidQuantity: 'İki miktarı da sayı olarak girin; olmayan pay için 0 yazın.', invalidDispatch: 'İade irsaliyesinin numarasını yazın.',
  invalidInvoice: 'Faturalı pay varsa faturasını seçin; yoksa fatura seçmeyin.', invalidReason: 'Gerekçe yazın.',
  changed: 'Bu pay yazıldıktan sonra kabulün faturası ya da iadesi değişti; onaylanamaz. Reddedip gerekiyorsa yeniden yazın.',
  otherPerson: 'Payı yazan kişi onaylayamaz; sipariş onaylama yetkisi olan başka biri onaylar.',
  sending: 'Kaydediliyor…', unknown: 'İşlemin sonucu kesinleşmedi. Yeni işlem başlatmayın; aynı işlemin sonucunu yeniden doğrulayın.', retry: 'Aynı işlemi doğrula',
  requested: 'Pay onaya gönderildi.', approved: 'Pay onaylandı; siparişin avansı buna göre yeniden hesaplanır.', refused: 'Pay reddedildi; iadenin kaynağı belirsiz kalır.',
  conflict: 'Kayıt değişti. Güncel bilgiyi okuyup yeniden deneyin.', rejected: 'İşlem kabul edilmedi. Yazdıklarınızı ve yetkinizi kontrol edin.',
} as const
export const RETURN_SHARE_STATE: Readonly<Record<ReturnShareReturn['state'], string>> = {
  Unknown: 'Kaynağı belirsiz', Waiting: 'Onay bekliyor', Approved: 'Onaylandı', Known: 'Kayıtlardan belli' }
export const RETURN_SHARE_CLAIM_STATE: Readonly<Record<ReturnShareClaim['state'], string>> = { Requested: 'Onay bekliyor', Approved: 'Onaylandı', Refused: 'Reddedildi' }
export const RETURN_SHARE_PROBLEM: Readonly<Record<string, string>> = {
  purchasing_return_share_already_known: 'Bu iadenin faturalı ve faturasız payı kayıtlardan belli; yazmaya gerek yok.',
  purchasing_return_share_exceeds: 'İki miktarın toplamı iadeye eşit olmalı; ikisi de belgelerdeki miktarı ve seçilen faturayı aşmamalı.',
  purchasing_return_share_evidence_missing: 'İade irsaliyesini yazın; faturalı pay varsa faturasını seçin, yoksa fatura seçmeyin.',
  purchasing_return_share_pending: 'Bu iadenin onay bekleyen bir payı var. Önce o sonuçlanmalı.',
  purchasing_return_share_not_pending: 'Bu pay daha önce sonuçlandı.',
  purchasing_return_share_changed: RETURN_SHARE_TEXT.changed,
  purchasing_return_share_same_person: RETURN_SHARE_TEXT.otherPerson,
  purchasing_return_share_return_invoiced: 'Bu iadeye, yazılan faturalı paydan fazla iade faturası hazırlanmış. Önce iade faturasını düzeltin ya da payı yeniden yazın.',
}
