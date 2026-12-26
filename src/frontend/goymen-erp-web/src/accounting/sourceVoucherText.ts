import { currencyFallback } from '../finance/bankAccountText'
import { isKnownSourceVoucherKind, type ForeignLineAmount } from './sourceVoucherApi'

export const SOURCE_VOUCHER_TEXT = {
  title: 'Fatura fişleri', subject: 'kaynak fatura fişleri', intro: 'Faturanın kesinleşmiş tutarları ve hesap eşlemesi korunur. Onay, fatura tarihinin açık dönemine tek yevmiye kaydı oluşturur.',
  empty: 'Kaynak fatura fişi bulunmuyor.', refresh: 'Yeniden oku', select: 'Fişi aç', invoice: 'Resmî fatura', date: 'Fatura tarihi',
  amount: 'Ödenecek TL', status: 'Durum', source: 'Kaynak',
  kinds: { 'sales-invoice': 'Satış', 'purchase-invoice': 'Alış', 'sales-return-invoice': 'Satış iadesi', 'customer-instrument': 'Alınan çek/senet',
    'given-instrument': 'Verilen çek/senet', 'party-offset': 'Cari mahsup', 'party-offset-reversal': 'Cari mahsup ters kaydı',
    'party-cash-receipt': 'Kasa tahsilatı', 'party-payment': 'Cari ödeme', 'party-bank-receipt': 'Banka tahsilatının geri alınması',
    'company-card-spend': 'Şirket kartı harcaması', 'supplier-return-invoice': 'Tedarikçi iadesi',
    'employee-advance': 'Çalışan avansı', 'expense-claim-offset': 'Masrafın avanstan mahsubu', 'expense-claim-payment': 'Masraf ödemesi',
    'advance-allocation': 'Avans kullanımı', 'rejected-expense-receivable': 'Reddedilen masraf alacağı',
    'weighing-difference': 'Kantar farkı', 'weighing-difference-reversal': 'Kantar farkı ters kaydı' },
  offsetDay: (day: string) => `Dayanak: ${day} tarihli mahsup. Fiş, mahsubun geri alındığı güne yazılır.`,
  advanceUnknown: 'Bu hareketin ne kadarının avans olduğu bildirilmemiş; fişte tutarın tamamı cari hesapta. Onaylamadan önce kontrol edin.',
  unknownKind: 'Tanınmayan tür', unknownKindNote: 'Bu fişin kaynak türü bu ekranda tanınmıyor. Fiş yalnız okunur; onay için uygulamanın güncel sürümü gerekir.',
  missingNumber: 'Kaynakta fatura numarası yok',
  account: 'Hesap', accountMissing: 'Hesap planı kaynağı eksik', side: 'Yön', debit: 'Borç', credit: 'Alacak', lineAmount: 'TL tutarı',
  approve: 'Onayla ve yevmiyeye geçir', own: 'Kesinleştirdiğiniz faturanın fişini başka bir muhasebe yetkilisi onaylamalı.',
  returnTitle: 'Fişi geri gönder', returnReason: 'Geri gönderme gerekçesi', returnAction: 'Geri gönder',
  returnNote: 'KDV yanlış ayrılmışsa fişi geri gönderin. Bu taslak kapanır, belge yeniden KDV ayrılmasını bekler; yevmiyeye kayıt düşmez.',
  returnDone: 'Fiş geri gönderildi. Belge, fişi bekleyen belgelerde yeniden KDV ayrılmasını bekliyor.',
  ownSplit: 'KDV\'sini ayırdığınız masrafın fişini başka bir muhasebe yetkilisi onaylamalı.',
  period: 'Fatura tarihine ait açık dönem bekleniyor. Başka bir dönem veya tarih kendiliğinden seçilmez.',
  reversal: 'Kaynak fatura iptali kaydedildi. Muhasebe yetkilisi açık dönemi ve tarihi seçerek ters kayıt önerir; farklı bir muhasebe yetkilisi onaylar. Önceki yevmiye korunur.',
  statuses: { AwaitingApproval: 'Onay bekliyor', PeriodWaiting: 'Dönem bekliyor', Posted: 'Muhasebeleştirildi', Cancelled: 'Taslak iptal edildi', CancellationReversalPending: 'Ters kayıt bekliyor', CancelledByReversal: 'Ters kayıt onaylandı' },
  reversalTitle: 'İptal için ters kayıt', reversalPropose: 'Ters kayıt önerisini kaydet', reversalDone: 'Ters kayıt önerisi kaydedildi; ayrı onay bekliyor.',
  reversalApproval: 'Ters kayıt onayını aç', reversalOwn: 'Hazırladığınız ters kayıt önerisini farklı bir muhasebe yetkilisi onaylamalı.',
  reversalMissingProof: 'Resmî iptal kaynak kanıtı eksik; ters kayıt önerisi hazırlanamaz.',
  reversalDenied: 'Ters kayıt hazırlama yetkisi bulunmuyor.', reversalTransactionDate: 'İşlem tarihi', reversalAccountingDate: 'Muhasebe tarihi',
  reversalValueDate: 'Valör tarihi (isteğe bağlı)', reversalReason: 'Ters kayıt gerekçesi', reversalInvalid: 'Açık dönem, geçerli tarihler ve gerekçeyi tamamlayın.',
  reversalPeriodRefused: 'Seçilen dönem açık değil veya muhasebe tarihini kapsamıyor. Dönem listesini yeniden okuyup seçiminizi düzeltin.',
  unknown: 'İşlemin sonucu doğrulanamadı. Aynı komut yeniden gönderilmeden yeni onay başlatılamaz.', resend: 'Aynı komutu yeniden gönder',
  done: 'Fiş onaylandı.', waitingTitle: 'Fişi bekleyen belgeler', waitingEmpty: 'Fişi bekleyen belge yok.',
  waitingMore: (count: number) => `Yalnız en eski ${count} belge gösteriliyor; bekleyen başka belgeler de var.`,
  waitingNote: 'Bu belgeler için henüz fiş yok. Hiçbir hesap veya tutar tahmin edilmez; eksik tamamlanınca belge yeniden işlenir.',
  waitingReason: 'Neden bekliyor', waitingSince: 'İlk deneme', waitingLast: 'Son deneme', waitingRecord: 'Kayıt', waitingUnknown: 'Tanınmayan bekleme nedeni',
  retry: 'Yeniden dene', retryAction: 'İşlem', retrying: 'Deneniyor…',
  retryDrafted: 'Belgenin fişi hazırlandı; ayrı bir muhasebe yetkilisinin onayını bekliyor.', retryWaiting: 'Belge hâlâ bekliyor:',
  retryCostProposed: 'Satış maliyeti önerisi hazırlandı; satış maliyeti ekranında hazırlanıp onaylanmayı bekliyor.',
  retryUnknown: 'Yeniden denemenin sonucu doğrulanamadı. Aynı isteği yeniden gönderin; ikinci fiş oluşmaz.', retryResend: 'Aynı isteği yeniden gönder',
  retryRefused: { 403: 'Yeniden deneme için fiş taslağı hazırlama yetkisi gerekir.', 404: 'Belge artık beklemiyor ya da içeriği henüz gelmemiş. Listeyi yeniden okuyun.',
    503: 'Muhasebe kabulü şu an kapalı ya da ulaşılamıyor. Belge kaybolmaz; daha sonra yeniden deneyin.' } as Record<number, string>,
  mikroDraft: 'Mikro\'da kayıtlı, ERP göndermez',
  mikroDraftNote: 'Bu türün fişi artık Mikro\'da oluşur. Taslak geçmiş olarak durur; burada onaylanamaz.',
  ownerUnknown: 'Sahibi belirsiz, bekliyor',
  ownerUnknownNote: 'Bu türün fişini Mikro\'nun mu ERP\'nin mi keseceği kayıtlı değil. Kayıt yapılana kadar taslak burada onaylanamaz.',
  periodClosed: 'Dönem kararı bekliyor',
  periodClosedNote: 'Belgenin ayı kapalı. Kapalı ay değişmez, fiş açık aya kendiliğinden yazılmaz. Hangi döneme yazılacağına karar verilene kadar bekler.',
  mikroTitle: 'Fişi Mikro\'da oluşan faturalar',
  mikroNote: 'Bu faturaların fişi Mikro\'da oluşur; burada ikinci fiş açılmaz. Mikro fişiyle eşleştirme henüz yapılmadığı için hepsi listede görünür.',
  mikroMore: (count: number) => `Yalnız en yeni ${count} fatura gösteriliyor; başka faturalar da var.`, mikroSince: 'Geliş',
  withoutRuleTitle: 'Kuralı bekleyen stok olayları',
  withoutRuleNote: 'Bu stok olaylarının muhasebe kuralı henüz belli değil. Yapılacak bir işlem yok; kayıtlar kaybolmaz, burada bekler.',
  withoutRuleMore: (count: number) => `Yalnız en eski ${count} olay gösteriliyor; bekleyen başka olaylar da var.`,
  ownerNotErp: 'Bu belgenin fişini ERP\'nin keseceği kayıtlı değil. İkinci fiş oluşmasın diye onaylanmadı.',
  waitingReasons: {
    voucher_owner_mikro: 'Fişi Mikro\'da oluşur.',
    voucher_owner_unknown: 'Sahibi belirsiz, bekliyor: bu belge türünün fişini Mikro\'nun mu ERP\'nin mi keseceği kayıtlı değil. Fiş üretilmez.',
    mapping_pending: 'Hesap eşlemesi eksik.',
    mapping_ambiguous: 'Aynı satıra birden çok hesap eşlemesi uyuyor. Eşlemeyi düzeltin.',
    mapping_accounts_not_distinct: 'Borç ve alacak için aynı hesap seçilmiş. Eşlemeyi düzeltin.',
    export_unknown_pending: 'Satışın ihracat olup olmadığı belgede belirtilmemiş.',
    withholding_counter_pending: 'Tevkif edilen KDV için karşı hesap eşlenmemiş. Hesabı mali müşavir belirler.',
    return_total_difference_pending: 'İade toplamı satırlardan hesaplanan toplamla uyuşmuyor.',
    return_lines_pending: 'İade belgesi satırları olmadan geldi.',
    payment_purpose_pending: 'Ödeme amacı bekliyor: ödemenin ya da tahsilatın amacı seçilmedi ya da kuralı henüz yok. Amacı bilinmeden fiş hazırlanmaz.',
    advance_amount_pending: 'Avans payı bekliyor: tutarın ne kadarının avans olduğu belli değil.',
    advance_rule_pending: 'Bekliyor: bu tahsilat ya da çek/senet avans içeriyor; avans payının kayıt kuralı henüz yok. Tamamı cari hesaba yazılmaz.',
    finance_advance_tl_pending: 'Dövizli tutarın avans payı için belgeli TL karşılığı bekleniyor; tahmin edilmez.',
    advance_offset_pending: 'Bekliyor: iki avansın birbirine mahsubu için kayıt kuralı belirlenmedi.',
    advance_source_pending: 'Bekliyor: avansın kendi fişi avans hesabına yazılmadı. O fiş oluşmadan avans kapatılmaz.',
    advance_refund_excess_pending: 'Bekliyor: tedarikçinin iade ettiği paranın avansı aşan kısmı müşteri faturasına bağlandı. Bu para alınan avans hesabına girmedi; kayıt kuralı belirlenmedi.',
    advance_direction_pending: 'Bekliyor: avans kapatmanın türü tanınmıyor. Kuralı belli olmadan fiş hazırlanmaz.',
    rejected_expense_original_pending: 'Bekliyor: ilk gider fişi yok. Reddedilen ödemenin gider fişi kaydedilmeden alacak fişi hazırlanmaz.',
    rejected_expense_original_mismatch: 'Reddedilen tutar, ödemenin kayıtlı gider fişiyle aynı değil. Fark bölüştürülmez; iki kaydı kontrol edin.',
    finance_foreign_split_pending: 'Dövizli belge birden çok satıra bölünüyor; her satırın döviz tutarı bildirilmedi, tahmin edilmez.',
    finance_rate_pending: 'Kur bilgisi eksik: hareketin kuru, kur tarihi, türü ya da kaynağı bildirilmedi; tahmin edilmez.',
    finance_tl_pending: 'Hareketin belgeli TL tutarı yok; tutar tahmin edilmez.',
    finance_reversal_pending: 'Ret ya da ters kayıt. Ters fişi asıl fişin ters kayıt işlemi oluşturur; burada ikinci fiş açılmaz.',
    posting_rule_pending: 'Bu belge türünün fiş kuralı henüz belirlenmedi. Belge içeriğiyle saklanıyor.',
    expense_total_mismatch: 'Masraf satırlarının toplamı belge toplamına eşit değil. Finans\'taki belge düzeltilmeli.',
    expense_vat_rates_missing: 'KDV oran listesi yok. Belge gününün KDV oranları Ayarlar\'a girilince KDV ayrılabilir.',
    expense_vat_pending: 'Masraf belgesinde KDV ayrı yazılmamış. KDV dahil tutar gidere yazılmaz.',
    expense_department_vat_pending: 'Bölüm bekliyor: masrafın bir satırında bölüm yazmıyor. Bölüm gelince KDV de ayrılır; gider hesabı tahmin edilmez.',
    expense_amount_unreadable: 'Masrafın bir satırında tutar okunamıyor. Finans\'taki masraf kaydını kontrol edin; tutar sıfır sayılmaz.',
    purchase_expense_department_pending: 'Bölüm bekliyor: faturada hizmet ya da gider satırı var, bölümü yazmıyor. Gider hesabı tahmin edilmez; faturanın tamamı bekler.',
    expense_department_pending: 'Bölüm bekliyor: masraf merkezinin bölümü belli değil, gider hesabı tahmin edilmez.',
    sales_cost_original_tl_unavailable: 'Satılan malın alış maliyeti henüz belli değil. Maliyet gelince satış maliyeti önerisi kendiliğinden hazırlanır.',
    weighing_difference_rule_pending: 'Sevkte kantar stoktakinden fazla tarttı. Bu farkın muhasebe fişi henüz hazırlanamıyor; belge kaybolmaz, burada bekler.',
    return_send_back_rule_pending: 'Reddedilen iade malı müşteriye geri gönderildi ya da bu gönderme iptal edildi. Muhasebe fişi henüz hazırlanamıyor; belge kaybolmaz, burada bekler.',
    return_residue_pending: 'Son iadede eksi yuvarlama farkı kaldı; kaydı için kural belirlenmedi.',
  } as Record<string, string>,
  originalVouchers: {
    none: 'Asıl tahsilat için fiş yok; ters fiş gerekmez, yeni fiş de hazırlanamaz.',
    draft: 'Asıl tahsilatın fişi taslakta açık. Tahsilat geri alındığı için bu taslak onaylanamaz.',
    posted: 'Asıl tahsilatın fişi yevmiyede duruyor ve henüz ters kaydı yok.',
    reversed: 'Asıl tahsilatın fişi için ters kayıt yevmiyeye işlendi.',
  } as Record<string, string>,
  originalAdvances: {
    none: 'Asıl avans hareketinin yevmiyede fişi yok; ters fiş gerekmez.',
    closed: 'Asıl avansın açık fiş taslağı ret gelince kapatıldı; ters fiş gerekmez.',
    posted: 'Asıl avansın fişi yevmiyede duruyor ve henüz ters kaydı yok.',
    reversed: 'Asıl avansın fişi için ters kayıt yevmiyeye işlendi.',
  } as Record<string, string>,
  originalPayments: {
    none: 'Asıl masraf ödemesinin yevmiyede fişi yok; ters fiş gerekmez.',
    closed: 'Asıl masraf ödemesinin açık fiş taslağı ret gelince kapatıldı; ters fiş gerekmez.',
    posted: 'Asıl masraf ödemesinin fişi yevmiyede duruyor ve henüz ters kaydı yok.',
    reversed: 'Asıl masraf ödemesinin fişi için ters kayıt yevmiyeye işlendi.',
  } as Record<string, string>,
  originalPaymentUnknown: 'Asıl masraf ödemesinin fiş durumu belirlenemedi.',
  originalAdvanceUnknown: 'Asıl avansın fiş durumu belirlenemedi.',
  originalVoucherUnknown: 'Asıl tahsilatın fiş durumu belirlenemedi.',
  originalNotStanding: 'Onaylanamadı: ilk gider fişi ters çevrilmiş ya da değişmiş. Bu fiş gideri ikinci kez geri alırdı.',
  refused: 'İşlem tamamlanamadı. Yetki, güncel sürüm, açık dönem ve hesap planını kontrol edin.',
} as const

export const EXPENSE_VAT_TEXT = {
  open: 'KDV ayır', title: 'Masrafın KDV\'sini ayır', subject: 'masraf belgesi',
  intro: 'Her satırın belgesine bakın. İndirilebilen KDV\'yi oranıyla yazın; KDV indirilemiyorsa satırın tamamı gider olur.',
  total: 'Belge toplamı', gross: '(KDV dahil)', line: (number: number, item: string) => `${number}. satır · ${item}`,
  rate: 'KDV oranı', choose: 'Seçin', none: 'KDV indirilmez, tamamı gider', amount: 'KDV tutarı', addRate: 'Başka oran ekle', removeRate: 'Oranı kaldır',
  expense: 'Gidere yazılacak', undecided: 'Bu satır için oranı ve tutarı girin ya da KDV indirilmez seçin.',
  noDepartment: 'Masraf merkezinin bölümü belli değil. Bölüm belli olmadan bu belgenin fişi hazırlanamaz.',
  noReceipt: 'Bu satıra belge eklenmemiş.', openReceipt: 'Belgeyi indir', receiptFailed: 'Belge indirilemedi. Belge görme yetkinizi kontrol edip yeniden deneyin.',
  receiptFile: (ref: string) => `masraf-belgesi-${ref}`,
  noRates: 'KDV oran listesi yok: belge gününün oranları Ayarlar\'da tanımlı değil. Liste girilene kadar belge bekler; tamamı gider de yazılamaz.',
  unusualVat: (vat: string) => `Bu satırın tamamı bu orandaysa KDV ${vat} TL olur. Yazdığınız tutar farklı; belgeyle karşılaştırın. Doğruysa gönderebilirsiniz.`,
  invalid: 'Her satırda oranı ve satır tutarından küçük bir KDV tutarı girin ya da KDV indirilmez seçin.',
  finalNote: 'Göndermeden önce tutarları belgeyle karşılaştırın; yanlış ayrımı yalnız fişi onaylayacak kişi gerekçeyle geri gönderebilir. Fişi sizden başka bir yetkili onaylar.',
  submit: 'Fişi hazırla', sending: 'Hazırlanıyor…', drafted: 'Masraf fişi hazırlandı; başka bir muhasebe yetkilisinin onayını bekliyor.',
  waiting: 'Fiş hazırlanmadı, girdiğiniz tutarlar kaydedilmedi:', unknown: 'Sonuç doğrulanamadı. Aynı isteği yeniden gönderin; ikinci fiş oluşmaz.',
  resend: 'Aynı isteği yeniden gönder', refusedOther: 'Fiş hazırlanamadı. Sayfayı yenileyip yeniden deneyin.',
  refused: { 400: 'Tutarlar ya da oranlar belgeyle uyuşmuyor. Kontrol edip yeniden gönderin.', 403: 'KDV ayırmak için fiş taslağı hazırlama yetkisi gerekir.',
    404: 'Belge artık beklemiyor. Listeyi yeniden okuyun.', 409: 'Bu belgenin fişini başka biri hazırladı, fiş geri gönderildi ya da istek değişti. Listeyi yeniden okuyun; belge hâlâ bekliyorsa yeniden gönderin.',
    422: 'KDV tutarında izin verilenden fazla ondalık basamak var.' } as Record<number, string>,
} as const

export const waitingReasonLabel = (code: string) => Object.hasOwn(SOURCE_VOUCHER_TEXT.waitingReasons, code)
  ? SOURCE_VOUCHER_TEXT.waitingReasons[code] : `${SOURCE_VOUCHER_TEXT.waitingUnknown} (${code})`

export const retryRefusedLabel = (status: number) => SOURCE_VOUCHER_TEXT.retryRefused[status] ?? `${SOURCE_VOUCHER_TEXT.refused} (${status})`

export const originalVoucherLabel = (state: string, kind: string) => kind === 'expense-claim-payment'
  ? Object.hasOwn(SOURCE_VOUCHER_TEXT.originalPayments, state) ? SOURCE_VOUCHER_TEXT.originalPayments[state] : SOURCE_VOUCHER_TEXT.originalPaymentUnknown
  : kind === 'employee-advance'
  ? Object.hasOwn(SOURCE_VOUCHER_TEXT.originalAdvances, state) ? SOURCE_VOUCHER_TEXT.originalAdvances[state] : SOURCE_VOUCHER_TEXT.originalAdvanceUnknown
  : Object.hasOwn(SOURCE_VOUCHER_TEXT.originalVouchers, state)
  ? SOURCE_VOUCHER_TEXT.originalVouchers[state] : SOURCE_VOUCHER_TEXT.originalVoucherUnknown

/** A held sales cost or return sent back waits in the same list but never becomes a voucher of this page, so it is no voucher kind. */
export const sourceVoucherKindLabel = (kind: string) => kind === 'sales-cost' ? 'Satış maliyeti'
  : kind === 'return-send-back' ? 'İade malının geri gönderilmesi' : kind === 'return-send-back-cancellation' ? 'Geri gönderme iptali' : isKnownSourceVoucherKind(kind) ? SOURCE_VOUCHER_TEXT.kinds[kind]
  : `${SOURCE_VOUCHER_TEXT.unknownKind} (${kind})`

/** A bank receipt waits here when it is taken back, or for its advance part; only the first is a taking back. */
export const waitingKindLabel = (kind: string, reason: string) =>
  kind === 'party-bank-receipt' && reason !== 'finance_reversal_pending' ? 'Banka tahsilatı' : sourceVoucherKindLabel(kind)

const RATE_SOURCES: Record<string, string> = { 'settings-rate': 'Ayarlar kur kaydı', 'source-document': 'Kaynak belge', manual: 'Elle' }
export const foreignLineText = (line: ForeignLineAmount): string =>
  `Döviz: ${line.amount} (${currencyFallback(line.currencyId)}) · Kur: ${line.rate} · Kur tarihi: ${line.rateDate} · Tür: ${line.rateType} · Kaynak: ${RATE_SOURCES[line.rateSource]}`
