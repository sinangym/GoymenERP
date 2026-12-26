export const INCOMING_INVOICE_TEXT = {
  heading: 'Alış faturaları', detail: 'Alış faturası', number: 'Resmî fatura numarası', search: 'Ara', open: 'Aç',
  date: 'Fatura tarihi', status: 'Durum', previous: 'Önceki', next: 'Sonraki', back: 'Faturalara dön', refresh: 'Yeniden oku',
  line: 'Fatura satırı', quantity: 'Miktar', net: 'Vergi hariç tutar', vat: 'KDV', withholding: 'Tevkifat', payable: 'Ödenecek tutar',
  receipts: 'Mal kabulleri', chooseReceipts: 'Eşleştirilecek kabulleri seç', acceptedOn: 'Kabul zamanı', available: 'Faturalanabilir miktar',
  order: 'Alış siparişi', orderUnavailable: 'Sipariş numarası okunamadı', orderLine: 'Sipariş satırı', select: 'Seç', share: 'Bu faturaya ayrılan miktar',
  match: 'Fatura paylarını eşleştir', reason: 'Fark onayı gerekçesi', approve: 'Farkı onayla', finalize: 'Kesinleştir', retryFinance: 'Finans aktarımını dene',
  variances: 'Onay gerektiren farklar', expected: 'Beklenen', actual: 'Belgedeki', price: 'Fiyat', exchangeRate: 'Kur',
  invalidSelection: 'Her satır için gerçek kabul miktarı veya masraf net tutar payı seçin. Pozitif değerlerde en fazla altı ondalık basamak kullanılabilir.',
  ambiguousNumber: 'On iki bin beş yüz için 12500, on iki buçuk için 12,5 yazın.',
  invalidReason: 'Fark onayı için gerekçe girin.', approvalDone: 'Fark onayı kaydedildi.', sending: 'İşlem sürüyor…',
  unknown: 'İşlemin sonucu kesinleşmedi. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemin sonucunu yeniden doğrulayın. Böylece işlem iki kez kaydedilmez.', retry: 'Aynı işlemi doğrula',
  closureHeading: 'Borç yazılmama nedeni', closureReason: 'Gerekçe', closureQuantity: 'Bu faturaya sayılan iade miktarı', closurePrevious: 'Yerine geldiği önceki hatalı fatura',
  closeForm: 'Faturayı iadeyle işle', closeHint: 'Bu faturanın malı fatura gelmeden tedarikçiye geri gittiyse iadeyi seçin. Malın tamamı gittiyse fatura borç yazılmadan kapanır. Bir kısmı kaldıysa fatura kapanmaz, düzeltilmiş faturayı bekler. Faturayı kaydeden kişi bu işlemi yapamaz.',
  closeRestHint: 'Kalan mal da tedarikçiye geri gittiyse bu faturaya ait bütün iadeleri birlikte seçin; fatura borç yazılmadan kapanır.',
  closeOpen: 'Kullanılabilir iade miktarı', closeReturned: 'İade edilen miktar', closeReturnedOn: 'İade zamanı', closeReason: 'İşlem gerekçesi', closeSubmit: 'Seçilen iadeyi faturaya işle',
  closeInvalid: 'En az bir iade seçin ve gerekçe girin.', closeEmpty: 'Kullanılabilecek iade',
  saved: 'İşlem kaydedildi.', conflict: 'Kayıt veya kaynak değişti. Güncel bilgiyi okuyup yeniden değerlendirin.',
  rejected: 'İşlem kabul edilmedi. Belge durumunu, seçilen payları ve yetkinizi kontrol edin.',
  matchingHint: 'Kabul fiyatı, kur ve tolerans sunucuda okunur. Burada toplam veya fark hesaplanmaz.',
  ettn: 'ETTN', currencyUnavailable: 'Para birimi adı okunamadı',
  blockedQuantity: 'Faturası belirsiz en çok miktar', blockedReceipt: 'Bu kabul şu anda faturaya bağlanamaz.',
  chooseExpenses: 'Eşleştirilecek ek masrafları seç', expenseAvailable: 'Sunucuda kalan net masraf tutarı', expenseShare: 'Bu faturaya bağlanacak net tutar',
  expenseHint: 'Masraf aynı carinin faturalarına parça parça bağlanır. Toplam sınırını sunucu denetler; stok hareketi oluşmaz.',
  expenseTotal: 'Kaydedilmiş net masraf', expenseDescription: 'Masraf açıklaması',
  // AK-3b (SAT-D436, SAT-D439): kg price indicator in the invoice's own currency — information only, never converted or recomputed.
  kgPriceHeading: 'Fatura kg fiyatı (bilgi; maliyet değildir)', lineKgPriceHeading: 'Satır kg fiyatı (bilgi)',
  theoreticalKgPrice: 'Teorik kg fiyatı', realKgPrice: 'Gerçek kg fiyatı',
  kgPricePerKg: (amount: string, currency: string) => `${amount} ${currency}/kg`, kgPriceNone: '—',
} as const
/** AK-3b: invoice command refusals named in user words; any other code keeps the generic conflict / refusal text. */
export const INCOMING_INVOICE_PROBLEM_TEXT: Readonly<Record<string, string>> = {
  purchasing_invoice_piece_quantity_invalid: 'Adetli sipariş satırı yalnız tam adetle eşleştirilebilir. Paylaştırılan miktarı tam adet olarak girin.',
  // ALS-D18: the invoice stays recorded; it is matched after the price is approved on the order.
  purchasing_invoice_order_price_pending: 'Siparişte fiyat yok; fiyat girilip onaylanınca eşleşir.',
  purchasing_invoice_return_source_unknown: 'Bu kabulden yapılan iadenin faturalı mı faturasız mı maldan olduğu kayıtta yok; bu yüzden kalan mal faturaya bağlanamıyor. İadeyi hazırlayan kişiye sorun.',
  purchasing_invoice_returned_goods_billed: 'Fatura, tedarikçiye geri gönderilmiş malı da içeriyor; bu mal için borç yazılamaz. Faturayı iadeyle işleyin ve tedarikçiden düzeltilmiş fatura isteyin.',
}
// ALS-D157: refusals of closing an invoice for returned goods.
export const INCOMING_INVOICE_CLOSE_PROBLEM: Readonly<Record<string, string>> = {
  purchasing_invoice_state_conflict: 'Kalan malın tamamı iade edilmeden bu fatura kapatılamaz; düzeltilmiş faturayı beklemeye devam ediyor.',
  purchasing_invoice_return_already_used: 'Seçilen iade başka bir fatura için kullanılmış. Sayfayı yenileyip açık iadelerden seçin.',
  purchasing_invoice_return_of_other_receipt: 'Seçilen iade bu faturanın kabulünden yapılmamış.',
  purchasing_invoice_source_mismatch: 'Seçilen iade bu faturanın malına ait değil veya faturadakinden fazla iade seçildi.',
  purchasing_invoice_returned_goods_billed: 'Seçilen iade başka bir faturada faturalanmış maldan yapılmış; bu fatura için kullanılamaz.',
  purchasing_invoice_maker_checker: 'Faturayı kaydeden kişi bu işlemi yapamaz; başka bir yetkili yapmalı.',
}
/** YOL-D259: why Finance did not take a finalised invoice; any other code gets the generic text. */
export const INCOMING_INVOICE_FINANCE_REFUSAL: Readonly<Record<string, string>> = {
  finance_invoice_in_opening: 'Bu fatura açılışta zaten var; ERP’ye ikinci kez alınmaz.',
  finance_invoice_date_required_for_opening_cutoff: 'Fatura tarihi olmadan açılış kesimiyle karşılaştırılamaz.',
}
export const INCOMING_INVOICE_FINANCE_REFUSED = 'Finans bu faturayı kabul etmedi; borç yazılmadı. Muhasebe bölümüne bildirin.'
/** YOL-D259: why Finance cannot decide yet; the invoice stays waiting and may be sent again. Any other code gets the general text. */
export const INCOMING_INVOICE_FINANCE_WAITING: Readonly<Record<string, string>> = {
  finance_invoice_before_opening_cutoff: 'Açılış kesiminden önceki belge; bekliyor. ERP’ye yalnız ek açılış partisiyle girer. Muhasebe bölümüne bildirin.',
  finance_invoice_opening_cutoff_not_configured: 'Açılış kesim tarihi onaylanmadı. Tarih onaylanınca faturayı yeniden gönderin.',
  finance_invoice_opening_cutoff_unavailable: 'Açılış kesim tarihi şu anda okunamıyor. Daha sonra yeniden gönderin.',
  party_account_unavailable: 'Tedarikçinin cari hesabı şu anda okunamıyor. Daha sonra yeniden gönderin.',
  finance_invoice_admission_authority_unavailable: 'Finans yetkisi şu anda doğrulanamıyor. Daha sonra yeniden gönderin.',
}
export const INCOMING_INVOICE_FINANCE_WAITS = 'Finans bu fatura için şu anda karar veremedi; fatura bekliyor. Daha sonra yeniden gönderin, sürerse Muhasebe bölümüne bildirin.'
/** What Finance answered for one invoice, in words; null when it took the invoice or was not asked. */
export function incomingInvoiceFinanceText(outcome: string | null, reason: string | undefined): string | null {
  if (outcome === null || outcome === 'admitted') return null
  const [texts, general] = outcome === 'refused' ? [INCOMING_INVOICE_FINANCE_REFUSAL, INCOMING_INVOICE_FINANCE_REFUSED]
    : [INCOMING_INVOICE_FINANCE_WAITING, INCOMING_INVOICE_FINANCE_WAITS]
  return reason !== undefined && Object.hasOwn(texts, reason) ? texts[reason] : general
}
export const FINANCE_PENDING_TEXT = {
  heading: 'Finans aktarımı bekleyen faturalar', resend: 'Bekleyenleri yeniden gönder', reload: 'Güncel bekleyenleri oku',
  hint: 'Düğme bu sayfadaki faturaları sırayla gönderir. Her faturanın sonucu yanında yazar; biri alınmazsa ötekiler sürer.',
  admitted: 'Finansa aktarıldı.', sending: 'Gönderiliyor…', changed: 'Fatura bu arada değişti; listeyi yeniden okuyun.',
  failed: 'Gönderilemedi. Yetkinizi ve faturanın durumunu kontrol edin.',
  unknown: 'Sonuç alınamadı. Listeyi yeniden okuyup tekrar gönderin; aynı istek kullanılır, ikinci kayıt oluşmaz.',
  progress: (done: number, total: number) => `${total} faturadan ${done} tanesi gönderildi.`,
} as const
export const INCOMING_INVOICE_STATUS = { Recorded: 'Kaydedildi', Matched: 'Eşleştirildi', FinancePending: 'Finans aktarımı bekliyor', FinanceAccepted: 'Finansa aktarıldı',
  Closed: 'Borçsuz kapatıldı', AwaitingCorrection: 'Düzeltilmiş fatura bekleniyor' } as const
/** ALS-D157: what a closed invoice was closed for. */
export const INCOMING_INVOICE_CLOSURE = { GoodsReturned: 'Malın tamamı iade edildi; bu fatura için borç yok.',
  CorrectedInvoiceExpected: 'Malın bir kısmı iade edildi; bu fatura yerine düzeltilmiş fatura gerekir.' } as const
