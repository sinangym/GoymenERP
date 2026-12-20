/** İP-17 K1c — Mikro aktarım ekranının Türkçe metinleri (TEK-03: TSX içinde düz Türkçe metin yok). */

import type { MikroQueueReason, MikroResolution, MikroRowStatus } from './mikroExportContract'

export const MIKRO_TEXT = {
  title: 'Mikro aktarım',
  intro:
    'Kesinleşmiş fişlerin Mikro aktarım durumu. Fiş ve tutarlar burada değişmez; eksik bilgi kaynağında tamamlanır ve fiş yeniden değerlendirilir.',
  subject: 'Mikro aktarım satırları',
  singleCompany: 'Mikro aktarım için tek şirket bağlamı',
  tabsLabel: 'Aktarım durumları',
  tableCaption: (tab: string) => `${tab} durumundaki fişler`,
  columnDate: 'Muhasebe tarihi',
  columnJournal: 'Fiş',
  columnSource: 'Kaynak',
  columnReason: 'Eksik nedeni',
  columnRelated: 'İlgili hesap / cari',
  columnAction: 'İşlem',
  columnSelect: 'Seç',
  columnBatch: 'Paket',
  columnMikroNo: 'Mikro fiş no',
  columnRejection: 'Ret gerekçesi',
  journalKind: { Original: 'Asıl fiş', Reversal: 'Ters kayıt', Correction: 'Düzeltme' } as Record<string, string>,
  more: 'Daha fazla göster',
  moreFailed: 'Sonraki sayfa okunamadı.',
  retryMore: 'Aynı sayfayı yeniden dene',
  companyLabel: 'Şirket',
  partyHidden: 'Cari ayrıntısını görme yetkiniz yok (Cari okuma).',
  accountsHidden: 'Hesap ayrıntısını görme yetkiniz yok (hesap planı okuma).',
  partyLabel: (role: string | null) => (role === 'purchase' ? 'Cari (alış kodu)' : role === 'sales' ? 'Cari (satış kodu)' : 'Cari'),
  partyUnknown: 'Kaynağın carisi okunamadı.',
  accountNoCode: 'Mikro hesap planında kodu yok',
  openParty: 'Cari kartını aç',
  complete: 'Eksik bilgiyi tamamla',
  openSource: 'Kaynak belgeyi aç',
  sourceNoPermission: 'Kaynak tahsilatı görme yetkiniz yok.',
  sourceOwner: 'Carisi kaynak tahsilat belgesinde kontrol edilir; dönüşte fiş yeniden değerlendirilebilir.',
  reevaluate: 'Yeniden değerlendir',
  // Hazırla
  prepare: 'Hazırla',
  prepareContinue: 'Hazırlamaya devam et',
  prepared: (created: number, ready: number, queued: number, reevaluated: number) =>
    `Hazırlama adımı: ${created} yeni satır (${ready} hazır, ${queued} kuyrukta), ${reevaluated} satır yeniden değerlendirildi.`,
  prepareMore: 'Değerlendirilecek fiş kaldı; devam edin.',
  prepareDone: 'Tarama tamamlandı.',
  prepareForbidden:
    'Hazırla reddedildi (403). Bu adım Mikro aktarım yönetme yetkisini (accounting.mikro-export.manage) ister; pencerede cari satırlı fiş varsa Cari okuma (counterparty.parties.read), tahsilat fişi varsa Finance tahsilat okuma (finance.manual-receipt.draft.read) yetkisi de gerekir. Sunucu hangisinin eksik olduğunu söylemez; yetki ataması yöneticinizdedir.',
  // Paket
  createBatch: 'Paket oluştur',
  selectionCount: (count: number) => `${count} fiş seçili`,
  selectRow: (label: string) => `Seç: ${label}`,
  // #K1c review B P3-1: a selected journal this list does not show (it left Ready, or its page is not loaded) stays visible.
  hiddenSelectionCount: (count: number) => `${count} tanesi bu listede görünmüyor`,
  hiddenSelection: 'Seçili ama bu listede görünmeyen fişler',
  hiddenSelectedRow: (label: string) => `${label} (bu listede görünmüyor)`,
  unselect: 'Seçimden çıkar',
  unselectRow: (label: string) => `Seçimden çıkar: ${label}`,
  batchCreated: (entries: number) => `Paket oluşturuldu: ${entries} fiş dosyada.`,
  batchRefused:
    'Paket oluşturulmadı: seçtiğiniz fişlerden en az biri artık uygun değil. Yeni durum aşağıda; seçimi yeniden yapın. Kısmi paket oluşturulmaz.',
  droppedRow: 'Seçimden sonra uygunluğunu yitirdi',
  droppedNow: (status: string) => `Şimdiki durumu: ${status}`,
  // #K1c review A P3-3: the dropped row's way on, and a read-back that could not cover the whole selection.
  droppedGoTo: (status: string) => `${status} sekmesine git`,
  droppedGoToRow: (label: string, status: string) => `${status} sekmesine git: ${label}`,
  droppedReevaluateRow: (label: string) => `Yeniden değerlendir: ${label}`,
  droppedIncomplete: (read: number, total: number) =>
    `Seçimdeki ${total} fişin yalnız ${read} tanesi tek tek okunabildi; uygunluğunu yitiren fiş listesi eksik olabilir. Listeyi yenileyip seçimi yeniden yapın.`,
  viewBatch: 'Paketi görüntüle',
  hideBatch: 'Paketi gizle',
  batchHeading: 'Paket',
  batchSha: 'Kanonik SHA-256',
  batchEntries: (count: number) => `${count} fiş`,
  batchCaption: 'Paketteki fişler',
  // Dönüş
  returnHeading: 'Kaynaktan dönüş',
  returnOtherCompany:
    'Bu fiş başka bir şirketin. Fişe dönmek için üst çubuktan o şirketi seçin; şirket değiştirilmeden işlem yapılmaz.',
  returnNoCompany: 'Bağlantı şirketi belirtmiyor; fişe dönülmez ve işlem yapılmaz. Fişi listeden açın.',
  returnReading: 'Fiş yeniden okunuyor…',
  returnReevaluating: 'Fiş güncel bilgilerle yeniden değerlendiriliyor…',
  returnReady: 'Fiş artık hazır. Hazır sekmesinden seçip pakete ekleyebilirsiniz.',
  returnStillMissing: 'Eksik bilgi hâlâ tamamlanmadı; fiş gerekçesiyle bekliyor.',
  returnNoManage: 'Yeniden değerlendirme yetkiniz yok; fiş son değerlendirmesiyle gösteriliyor.',
  returnNotOpen: 'Bu fiş artık hazır ya da kuyrukta değil; yeniden değerlendirilmez.',
  returnClose: 'Dönüş bilgisini kapat',
  // Komut sonuçları
  forbidden: 'Bu işlem için yetkiniz yok (403).',
  notFound: 'Fiş bu şirkette bulunamadı.',
  versionConflict: 'Satır siz bakarken değişti; liste yeniden okundu.',
  concurrent: 'Aynı anda başka bir değişiklik oldu; liste yeniden okundu.',
  idempotencyConflict: 'Bu istek daha önce başka bir içerikle gönderilmiş; işlem yapılmadı.',
  stateConflict: 'Fiş bu işlem için uygun durumda değil.',
  validation: 'İstek geçersiz.',
  unknown: 'Sonuç bilinmiyor (bağlantı ya da sunucu). Aynı isteği yeniden gönderin; ikinci bir işlem oluşmaz.',
  resend: 'Aynı isteği yeniden gönder',
  // #K1c review B P3-3: the return panel's button reads the journal again; the re-evaluation then re-sends with the same key.
  returnUnknown:
    'Sonuç bilinmiyor (bağlantı ya da sunucu). Fişi yeniden okuyun; "Yeniden değerlendir" aynı isteği aynı anahtarla gönderir, ikinci bir işlem oluşmaz.',
  returnReread: 'Fişi yeniden oku',
  replayed: 'Bu istek daha önce işlenmişti; ilk sonucu gösteriliyor.',
} as const

export const MIKRO_STATUS_LABEL: Record<MikroRowStatus, string> = {
  Ready: 'Hazır',
  Queued: 'Kuyruk (eksik)',
  InFile: 'Dosyada',
  InMikro: "Mikro'da",
  Rejected: 'Reddedildi',
}

export const MIKRO_REASON_LABEL: Record<MikroQueueReason, string> = {
  source_kind_unclassified: 'Fişin kaynak türü adlandırılamıyor.',
  owner_undefined: 'Kaynak türünün kayıt sahibi tanımlı değil.',
  owner_is_mikro: "Bu tür olay Mikro'da tutuluyor; ERP fişi aktarılmaz.",
  owner_not_effective: 'Kayıt sahibi bu fişin tarihinde henüz yürürlükte değil.',
  account_plan_missing: 'Etkin onaylı Mikro hesap planı yok.',
  account_unmapped: 'Fişteki bir hesabın Mikro hesap planında kodu yok.',
  counterparty_code_missing: 'Carinin Mikro kodu boş.',
  counterparty_unresolved:
    'Cari satırı tanınamıyor ya da kaynağın carisi okunamıyor. Yeni eşleme geçmiş fişe uygulanmaz.',
  original_not_in_mikro: "Bağlı asıl fiş henüz Mikro'da değil.",
  counterparty_role_undetermined:
    'Cari rolü belirsiz: kaynağın türü onaylı pakette adlandırılamıyor ve ne kuralda ne eşlemede cari satırı yok. Fiş cari kodu olmadan aktarılmaz.',
}

/** Who completes it and, where no authorized path exists, why the action is not shown. */
export const MIKRO_RESOLUTION_TEXT: Record<MikroResolution, { readonly owner: string; readonly noPath: string | null }> = {
  'counterparty-code': {
    owner: 'Sorumlu: Cari kartında Mikro kodunu düzenleme yetkisi olan kişi.',
    noPath: 'Cari kartında kod düzenleme yetkiniz ya da Cari ayrıntısını görme yetkiniz yok; kodu yetkili kişi tamamlar.',
  },
  'account-plan': {
    owner: 'Sorumlu: muhasebe paket süreci (onaylı paketi hazırlayan ve başka bir kişinin onayı).',
    noPath:
      'Ekran yok, süreçte: eksik bilgi muhasebe paket sürecinde tamamlanır. Paket güncellenince fiş yeniden değerlendirilir; o zamana kadar gerekçesiyle bekler.',
  },
  'owner-table': {
    owner: 'Sorumlu: Mikro aktarım sahip tablosunu yönetme yetkisi olan kişi.',
    noPath: 'Sahip tablosu için ekran henüz yok; yetkili kişi API üzerinden tanımlar.',
  },
  'kept-in-mikro': { owner: "Bu olay Mikro'da tutulur; tamamlanacak bilgi yok.", noPath: null },
  'wait-original': { owner: "Asıl fiş Mikro'ya ulaşınca bu fiş hazır olur.", noPath: null },
  none: {
    owner: 'Sorumlu: muhasebe yöneticisi. Yetkili bir düzeltme yolu yok.',
    noPath:
      'Bu eksik geçmiş eşlemeden ya da kaynak sözleşmesinden gelir; yeni eşleme geçmiş fişe uygulanmaz. Fiş gerekçesiyle bekler (NEEDS-SINAN).',
  },
}
