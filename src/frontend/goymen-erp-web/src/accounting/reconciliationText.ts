/** İP-08 / M2 — every Turkish text of the reconciliation screen (TEK-03: no literal text in the TSX). */

import type { ReconciliationStatus, StockPart, SubledgerKind, ValuationBasis } from './reconciliationContract'

export const RECONCILIATION_TEXT = {
  title: 'Mutabakat',
  intro: 'Kontrol hesaplarının mizan bakiyesi alt defterle karşılaştırılır. Tutarlar ve farklar sunucudan gelir; bu ekran hesap yapmaz ve kayıt üretmez.',
  subject: 'mutabakat raporu',
  mappingSubject: 'kontrol hesabı eşlemeleri',
  noCompany: 'mutabakat için tek şirket bağlamı',
  tabsLabel: 'Mutabakat bölümleri',
  reportTab: 'Fark raporu',
  mappingTab: 'Kontrol hesapları',
  asOf: 'Mutabakat tarihi',
  run: 'Raporu getir',
  invalidDate: 'Geçerli bir tarih seçin.',
  pickDate: 'Rapor için mutabakat tarihini seçin.',
  emptyReport: 'Onaylı ve etkin kontrol hesabı yok; karşılaştırılacak satır bulunmadı.',
  tableCaption: 'Mizan ile alt defter karşılaştırması',
  kind: 'Tür',
  accounts: 'Kontrol hesapları',
  scope: 'Banka/kasa hesabı',
  currency: 'Para birimi',
  trialBalance: 'Mizan',
  subledger: 'Alt defter',
  difference: 'Fark',
  status: 'Durum',
  reason: 'Açıklama',
  basis: 'Dayanak',
  noValue: 'Yok',
  summary: (equal: number, difference: number, unavailable: number) =>
    `Eşit: ${equal} · Fark var: ${difference} · Okunamadı: ${unavailable}`,
  evidence: 'Kanıt özeti',
  serverAsOf: 'Rapor anı (sunucu)',
  currencyNote: 'Para birimleri çevrilmez ve birbirine eklenmez; tolerans yoktur.',
  lateAcceptance: (asOf: string, count: number, amount: string) =>
    `${asOf} tarihinden sonra kabul edilen eski tarihli faturaların ${count} açık kalemi (fatura taksiti): ${amount}. Cari farkı bu tutardan kaynaklanabilir; fark düzeltilmez.`,
  currentWarning: (readAt: string) =>
    `Stok satırı seçilen tarihteki değil, stoğun güncel değeriyle karşılaştırıldı (okunma anı: ${readAt}). Tarihli stok değeri henüz yok.`,
  currentWithoutRead: 'Stok satırı güncel değer dayanağıyla okunmak istendi; stok değeri okunamadığı için okunma anı yok.',
  stockCaption: 'Stok değeri kırılımı',
  stockPart: 'Parça',
  stockAmount: 'Tutar',
  stockExact: 'Tam değer (yuvarlanmamış)',
  stockRounded: 'Karşılaştırılan değer',
  stockParallel: 'Paralel değerleme (yalnız bilgi, karşılaştırılmaz)',
  stockWhere: (location: string | null, product: string | null) =>
    `Sorunun bulunduğu yer: depo ${location ?? '—'}, ürün ${product ?? '—'}`,
  download: 'Dosya olarak indir',
  downloadCsv: 'CSV indir',
  downloadXlsx: 'Excel (XLSX) indir',
  downloading: 'Dosya hazırlanıyor…',
  downloaded: (name: string) => `${name} indirildi.`,
  downloadFailed: 'Dosya indirilemedi. Yetkinizi kontrol edip yeniden deneyin.',
  // Control accounts
  mappingIntro: 'Kontrol hesabı satırını yetkili kişi hazırlar; satır başka bir yetkili onaylayınca etkin olur. Hazırlayan kendi isteğini onaylayamaz; bu kararı sunucu verir.',
  mappingCaption: 'Kontrol hesabı eşlemeleri',
  emptyMappings: 'Henüz kontrol hesabı eşlemesi yok.',
  accountCode: 'Hesap kodu',
  state: 'Durum',
  pending: 'Bekleyen istek',
  actions: 'İşlemler',
  active: 'Etkin',
  passive: 'Pasif',
  pendingActivate: 'Etkinleştirme onay bekliyor',
  pendingDeactivate: 'Pasife alma onay bekliyor',
  noPending: 'Bekleyen istek yok',
  requestActivate: 'Etkinleştirilmesini iste',
  requestDeactivate: 'Pasife alınmasını iste',
  withdraw: 'Bekleyen isteği geri çek',
  approve: 'Onayla',
  ownRequest: 'Bu isteği siz hazırladınız; başka bir yetkili onaylar.',
  createLegend: 'Yeni kontrol hesabı satırı hazırla',
  accountId: 'Muhasebe hesabı kimliği',
  subledgerKind: 'Alt defter türü',
  scopeId: 'Banka/kasa hesabı kimliği (banka ve kasa için zorunlu)',
  currencyId: 'Para birimi kimliği (isteğe bağlı)',
  create: 'Hazırla',
  invalidCreate: 'Hesap kimliğini, türü ve banka/kasa hesabını kontrol edin.',
  sending: 'Gönderiliyor…',
  applied: 'İşlem kaydedildi.',
  replayed: 'Bu işlem daha önce kaydedilmişti; aynı sonuç gösteriliyor.',
  unknown: 'İşlemin sonucu belirsiz. Yeni işlem başlatmayın ve formu yeniden göndermeyin; aşağıdaki düğmeyle aynı işlemi tekrar gönderin. Böylece işlem iki kez kaydedilmez.',
  retry: 'Aynı işlemi tekrar gönder',
  failed: (status: number, message: string) => `İşlem uygulanmadı (${status}). ${message}`,
  refresh: 'Listeyi yenile',
} as const

export const KIND_LABEL: Record<SubledgerKind, string> = {
  Party: 'Cari',
  Bank: 'Banka',
  Cash: 'Kasa',
  Stock: 'Stok',
}

export const STATUS_LABEL: Record<ReconciliationStatus, string> = {
  Equal: 'Eşit',
  Difference: 'Fark var',
  Unavailable: 'Okunamadı',
}

export const BASIS_LABEL: Record<ValuationBasis, string> = {
  AsOf: 'Tarihli',
  Current: 'Güncel değer',
}

export const PART_LABEL: Record<StockPart, string> = {
  OnHand: 'Elde',
  HeldElsewhere: 'Dışarıda',
  InTransit: 'Yolda',
}

/** The Turkish explanation of a server reason code; an unknown code is shown as the server wrote it. */
export const REASON_LABEL: Record<string, string> = {
  subledger_read_not_connected: 'Alt defter okuması bu kurulumda bağlı değil.',
  subledger_read_denied: 'Alt defteri görme yetkiniz yok.',
  subledger_read_unavailable: 'Alt defter bu tarih için tutar veremedi.',
  subledger_scope_not_found: 'Eşlenen banka/kasa hesabı alt defterde bulunamadı.',
  stock_value_read_unavailable: 'Stok değeri okuması bu kurulumda bağlı değil.',
  stock_value_scale_unavailable: 'Para biriminin kuruş ölçeği okunamadı; stok değeri yuvarlanmadı.',
  stock_value_concurrent_change: 'Stok okunurken değişti; raporu yeniden alın.',
}

/** The server's refusal codes of the control-account commands, explained. */
export const COMMAND_CODE_LABEL: Record<string, string> = {
  accounting_subledger_control_account_scope_invalid: 'Banka ve kasa satırı bir banka/kasa hesabı ister; diğer türler istemez.',
  accounting_subledger_control_account_account_unknown: 'Hesap, etkin onaylı hesap planında yok.',
  accounting_subledger_control_account_account_plan_unavailable: 'Şirketin etkin onaylı hesap planı yok.',
  accounting_subledger_control_account_already_mapped: 'Bu hesabın etkin ya da onay bekleyen bir satırı zaten var.',
  accounting_subledger_control_account_state_unchanged: 'Satır zaten bu durumda ya da bu istek zaten onay bekliyor.',
  accounting_subledger_control_account_no_pending_change: 'Onaylanacak bekleyen istek yok.',
  accounting_version_conflict: 'Satır siz bakarken değişti; listeyi yenileyip yeniden deneyin.',
  accounting_concurrent_change: 'Satır aynı anda değişti; listeyi yenileyip yeniden deneyin.',
  idempotency_conflict: 'Bu işlem farklı içerikle zaten gönderilmiş.',
}

export const STATUS_FALLBACK: Record<number, string> = {
  400: 'İstek geçersiz.',
  401: 'Oturumunuz sona erdi; yeniden giriş yapın.',
  403: 'Bu işlem için yetkiniz yok ya da isteği siz hazırladınız (hazırlayan onaylayamaz).',
  404: 'Satır bulunamadı.',
  409: 'Satır güncel değil.',
  415: 'İstek biçimi kabul edilmedi.',
  422: 'İstek işlenemedi.',
}
