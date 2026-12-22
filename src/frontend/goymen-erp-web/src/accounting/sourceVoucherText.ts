import { isKnownSourceVoucherKind } from './sourceVoucherApi'

export const SOURCE_VOUCHER_TEXT = {
  title: 'Fatura fişleri', subject: 'kaynak fatura fişleri', intro: 'Faturanın kesinleşmiş tutarları ve hesap eşlemesi korunur. Onay, fatura tarihinin açık dönemine tek yevmiye kaydı oluşturur.',
  empty: 'Kaynak fatura fişi bulunmuyor.', refresh: 'Yeniden oku', select: 'Fişi aç', invoice: 'Resmî fatura', date: 'Fatura tarihi',
  amount: 'Ödenecek TL', status: 'Durum', source: 'Kaynak',
  kinds: { 'sales-invoice': 'Satış', 'purchase-invoice': 'Alış', 'sales-return-invoice': 'Satış iadesi', 'customer-instrument': 'Alınan çek/senet',
    'given-instrument': 'Verilen çek/senet', 'party-offset': 'Cari mahsup', 'party-offset-reversal': 'Cari mahsup ters kaydı',
    'party-cash-receipt': 'Kasa tahsilatı', 'party-payment': 'Cari ödeme', 'party-bank-receipt': 'Banka tahsilatının geri alınması',
    'company-card-spend': 'Şirket kartı harcaması', 'supplier-return-invoice': 'Tedarikçi iadesi' },
  unknownKind: 'Tanınmayan tür', unknownKindNote: 'Bu fişin kaynak türü bu ekranda tanınmıyor. Fiş yalnız okunur; onay için uygulamanın güncel sürümü gerekir.',
  missingNumber: 'Kaynakta fatura numarası yok',
  account: 'Hesap', accountMissing: 'Hesap planı kaynağı eksik', side: 'Yön', debit: 'Borç', credit: 'Alacak', lineAmount: 'TL tutarı',
  approve: 'Onayla ve yevmiyeye geçir', own: 'Kesinleştirdiğiniz faturanın fişini başka bir muhasebe yetkilisi onaylamalı.',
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
  waitingReasons: {
    mapping_pending: 'Hesap eşlemesi eksik.',
    mapping_ambiguous: 'Aynı satıra birden çok hesap eşlemesi uyuyor. Eşlemeyi düzeltin.',
    export_unknown_pending: 'Satışın ihracat olup olmadığı belgede belirtilmemiş.',
    withholding_counter_pending: 'Tevkif edilen KDV için karşı hesap eşlenmemiş. Hesabı mali müşavir belirler.',
    return_total_difference_pending: 'İade toplamı satırlardan hesaplanan toplamla uyuşmuyor.',
    return_lines_pending: 'İade belgesi satırları olmadan geldi.',
    finance_tl_pending: 'Hareketin belgeli TL tutarı yok; tutar tahmin edilmez.',
    finance_reversal_pending: 'Ret ya da ters kayıt. Ters fişi asıl fişin ters kayıt işlemi oluşturur; burada ikinci fiş açılmaz.',
    posting_rule_pending: 'Bu belge türünün fiş kuralı henüz belirlenmedi. Belge içeriğiyle saklanıyor.',
    return_residue_pending: 'Son iadede eksi yuvarlama farkı kaldı; kaydı için kural belirlenmedi.',
  } as Record<string, string>,
  originalVouchers: {
    none: 'Asıl tahsilat için fiş yok; ters fiş gerekmez, yeni fiş de hazırlanamaz.',
    draft: 'Asıl tahsilatın fişi taslakta açık. Tahsilat geri alındığı için bu taslak onaylanamaz.',
    posted: 'Asıl tahsilatın fişi yevmiyede duruyor ve henüz ters kaydı yok.',
    reversed: 'Asıl tahsilatın fişi için ters kayıt yevmiyeye işlendi.',
  } as Record<string, string>,
  originalVoucherUnknown: 'Asıl tahsilatın fiş durumu belirlenemedi.',
  refused: 'İşlem tamamlanamadı. Yetki, güncel sürüm, açık dönem ve hesap planını kontrol edin.',
} as const

export const waitingReasonLabel = (code: string) => Object.hasOwn(SOURCE_VOUCHER_TEXT.waitingReasons, code)
  ? SOURCE_VOUCHER_TEXT.waitingReasons[code] : `${SOURCE_VOUCHER_TEXT.waitingUnknown} (${code})`

export const originalVoucherLabel = (state: string) => Object.hasOwn(SOURCE_VOUCHER_TEXT.originalVouchers, state)
  ? SOURCE_VOUCHER_TEXT.originalVouchers[state] : SOURCE_VOUCHER_TEXT.originalVoucherUnknown

export const sourceVoucherKindLabel = (kind: string) => isKnownSourceVoucherKind(kind) ? SOURCE_VOUCHER_TEXT.kinds[kind]
  : `${SOURCE_VOUCHER_TEXT.unknownKind} (${kind})`
