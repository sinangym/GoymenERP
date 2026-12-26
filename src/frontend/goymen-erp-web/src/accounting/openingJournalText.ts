/** Q-19 Şekil B — every Turkish text of the opening journal label and its difference report (TEK-03). */

export const OPENING_JOURNAL_TEXT = {
  label: 'Açılış',
  sourceMode: 'Açılış fişi kaynakları',
  sourceLabel: (version: string, currency: string) => `Açılış partisi · mizan ${version} · ${currency}`,
  closed: 'Açılış fişi akışı kapalı.',
  checkTitle: 'Açılış fark raporu',
  checkHelp: 'Fişin muhasebe tarihine kadarki mizan ile bu taslağın toplamı, kontrol hesabı kapsamı başına alt defterle karşılaştırılır. Tolerans yoktur; rakamlar ve onay kararı sunucudandır.',
  checkSubject: 'açılış fark raporu',
  canApprove: 'Fark yok: taslak onaylanabilir.',
  cannotApprove: 'Bu taslak şimdi onaylanamaz:',
  stockMovement: (count: number) => `Stokta açılış dışı ${count} hareket var.`,
  postedJournal: 'Bu para biriminin açılış fişi zaten kayıtlı.',
  noLines: 'Bu para biriminde karşılaştırılan kontrol hesabı kapsamı yok.',
  refresh: 'Raporu yenile',
  gapsTitle: 'Karşılaştırma dışında kalan alt defterler',
  gapKind: 'Alt defter',
  gapScope: 'Banka/kasa hesabı',
  gapBalance: 'Alt defter bakiyesi',
  gapStatus: 'Durum',
  refusalTitle: 'Onayı durduranlar:',
  refusalHidden: 'Tutar ve hesap ayrıntısı için alt defter mutabakatı okuma yetkisi gerekir.',
  refusalItem: (kind: string, status: string) => `${kind}: ${status}`,
  stockSplitTitle: 'Stok hesabı başına karşılaştırma',
  stockSplitNote: 'Her Mikro stok kodu, seçilen amacın etkin muhasebe eşlemesindeki hesabına düşer; hesap başına 0,01 TL ve üstü fark onayı durdurur.',
  stockSplitAccount: 'Hesap',
  stockSplitAmount: 'Mizan + taslak',
  stockSplitExpected: 'Mikro kodları (stok)',
  stockSplitDifference: 'Fark',
  stockQuantity: 'Miktar (kg)',
  stockOtherUnits: (count: number) => `+ ${count} pozisyon başka birimde`,
  stockUnvalued: (code: string, product: string, location: string, amount: string, kilogram: boolean) =>
    `Mikro kodu ${code}: ürün ${product}, lokasyon ${location}, miktar ${amount}${kilogram ? ' kg' : ' (kendi birimi)'} var, değer sıfır.`,
  stockSplitStatus: 'Durum',
  stockSplitRemoval: 'Listeden çıkarma',
  stockRemoval: (by: string, approvedBy: string, at: string) => `Çıkaran ${by} · onaylayan ${approvedBy} · ${at}`,
  stockCodesTitle: 'Mikro stok kodları',
  stockCode: 'Mikro kodu',
  stockCodeAmount: 'Stok değeri',
  stockCodePurpose: 'Amaç',
  stockCodeAccount: 'Hesap',
  stockCodeStatus: 'Durum',
  stockUnattributed: (product: string, location: string) => `Mikro koduna yerleşmeyen stok: ürün ${product}, lokasyon ${location}`,
  stockChoosers: 'Amaç seçen veya değiştiren kişiler bu fişi onaylayamaz.',
  notComparedTitle: 'Taslak para birimi dışındaki bakiyeler (karşılaştırılmadı)',
  notComparedNote: 'Bu bakiyeler bu taslakla karşılaştırılmaz çünkü taslak TL değil. Açılış tek TL fişidir; bütün para birimleri o fişte karşılaştırılır.',
  notComparedCurrency: 'Para birimi',
  // A draft that is not in TL names what it leaves out.
  notEntered: (currency: string, amount: string | null) =>
    amount === null ? `${currency} para biriminde bir bakiye bu fişe girmedi` : `${currency} para biriminde ${amount} bu fişe girmedi`,
  afterPosting: (kind: string, difference: string | null) => difference === null
    ? `Açılış fişinden sonra ${kind} bakiyesi okunamadı.` : `Açılış fişinden sonra ${kind} bakiyesi değişmiş: fark ${difference}.`,
  afterPostingNote: 'Fiş kendiliğinden geri çevrilmez. Farkı mutabakat ekranından inceleyin; düzeltme kararı verilene kadar bu uyarı kalır.',
  notEnteredNote: 'Bu taslak onaylanamaz; bütün bakiyeler tek TL açılış fişinde yer alır.',
  foreignTitle: 'Dövizli açık kalemler',
  foreignHelp: 'Açılış tek TL fişidir. Her faturanın kendi kuru ve TL karşılığı Finans kaydından gelir; ortalama kur kullanılmaz. Satırı ekleyin ve hesabını seçin.',
  foreignSide: 'Taraf',
  foreignSides: { Debit: 'Borç', Credit: 'Alacak' },
  foreignRateHead: 'Kur',
  foreignAmount: 'Döviz tutarı',
  foreignTl: 'TL karşılığı',
  foreignAdd: 'Satır olarak ekle',
  foreignAddLabel: (amount: string, rate: string) => `${amount} tutarı ${rate} kuruyla satır olarak ekle`,
  foreignWritten: 'Fişte var.',
  foreignRate: (currency: string, rate: string) => `Para birimi ${currency} · Kur ${rate}`,
  foreignInvalid: 'Döviz tutarı pozitif olmalı; ondalık için virgül kullanın.',
  foreignWithoutRate: (count: number) => `${count} dövizli açık kalemin kendi kuru yok. Finans kuru tamamlayana kadar açılış fişi bekler.`,
  foreignDenied: 'Dövizli açık kalemleri görmek için alt defter mutabakatı okuma yetkisi gerekir.',
  foreignUnavailable: 'Dövizli açık kalemler okunamadı; döviz bakiyesi yok demek değildir. Sayfayı yenileyip tekrar deneyin.',
  pendingTitle: 'Deftere işlenmemiş açılış satırları',
  pendingBatch: 'Parti',
  pendingLine: 'Satır',
  pendingDocument: 'Belge no',
  pendingAmount: 'Tutar',
  pendingReason: 'Neden',
  pendingKinds: { openItems: 'Açık kalem', instruments: 'Çek/senet' } as Record<string, string>,
  pendingReasonText: (code: string) => code === 'opening_line_not_applied' ? 'Deftere işlenmedi' : `Parti durdu (${code})`,
  partySidesTitle: 'Uyarı: cari alacak ve borç toplamı Finans ile aynı değil',
  partySidesNote: 'Onay cari hesapların netine bakar; iki yönde aynı tutarda hata neti değiştirmez. Bu uyarı onayı durdurmaz, onaylamadan önce farkı kontrol edin.',
  partySide: 'Yön', partyReceivable: 'Alacak (cari borçlu)', partyPayable: 'Borç (cari alacaklı)',
  partyFinance: 'Finans (TL)', partyDraft: 'Fiş (TL)', partyDifference: 'Fark (TL)',
  foreignCheckTitle: 'Dövizli açık kalemler ile fiş satırları',
  foreignDraftAmount: 'Fişteki döviz',
  foreignDraftTl: 'Fişteki TL',
  unvalued: (product: string | null, location: string | null) =>
    `Değeri okunamayan ilk pozisyon: ürün ${product ?? '—'}, lokasyon ${location ?? '—'}`,
} as const

/** The status of a kind/scope that stops the approval (gaps and not-Equal lines on the 409). */
export const OPENING_ITEM_STATUS_TEXT: Record<string, string> = {
  Difference: 'Fark var',
  Unavailable: 'Okunamadı',
  ControlAccountMissing: 'Bakiyesi var, kontrol hesabı tanımlı değil',
  NotCompared: 'Karşılaştırılmadı (taslak para birimi dışında)',
  Equal: 'Eşit',
  NotInTrialBalance: 'Mizanda yok (listeden çıkarmak iki kişilik onaydır)',
  Unlisted: 'Stok kökünde bakiye var, stok listesinde değil',
  Removed: 'Listeden çıkarıldı',
  RemovedInUse: 'Listeden çıkarıldı ama bakiyesi veya amacı var',
}

/** YOL-D151: the two purchase purposes (FNS-D149); a person chooses a purpose, never an account. */
export const OPENING_STOCK_PURPOSE_TEXT: Record<string, string> = {
  'production-input': 'Üretim girdisi',
  resale: 'Aynen satış',
  // FNS-D271: defined, disabled on the server until the accountant's written mapping and reconciliation.
  'finished-goods': 'Mamul',
}

export const openingStockPurposeText = (purpose: string | null) =>
  purpose === null ? 'Seçilmedi' : OPENING_STOCK_PURPOSE_TEXT[purpose] ?? purpose

export const OPENING_STOCK_CODE_STATUS_TEXT: Record<string, string> = {
  Assigned: 'Hesaba yerleşti',
  PurposeMissing: 'Amaç seçilmedi',
  AccountUnresolved: 'Eşleme tek hesap vermiyor',
  NoStock: 'Bu kodda açılış stoku yok',
}

/** YOL-D151: the purpose screen (one purpose per Mikro stock code; the account is never chosen here). */
export const OPENING_STOCK_PURPOSE_SCREEN_TEXT = {
  title: 'Açılış stok amaçları (Mikro kodu başına)',
  help: 'Her Mikro stok kodu için bir amaç seçin; hesap, etkin muhasebe eşlemesinden gelir. Amaç seçen veya değiştiren kişi açılış fişini onaylayamaz; taslaktan sonra yapılan değişiklik taslağı eskitir.',
  subject: 'açılış stok amaçları',
  empty: 'Açılış stoku olan Mikro kodu yok.',
  code: 'Mikro kodu',
  amount: 'Stok değeri',
  purpose: 'Amaç',
  account: 'Hesap',
  status: 'Durum',
  choose: 'Amaç seçin',
  save: 'Seçilen amaçları kaydet',
  saving: 'Kaydediliyor…',
  nothingChanged: 'Değişen amaç yok.',
  saved: (count: number) => `${count} kodun amacı kaydedildi.`,
  replayed: 'Bu istek daha önce işlenmişti; ilk yanıt gösterildi.',
  conflict: 'Amaçlar bu arada değişti; liste yenilendi, seçiminizi yeniden yapın.',
  unchanged: 'Bir kod zaten bu amaçta.',
  unknown: 'Yanıt alınamadı; aynı istek tekrar gönderilebilir.',
  refused: (status: number) => `İstek reddedildi (${status}).`,
  unattributed: (product: string, location: string) => `Mikro koduna yerleşmeyen stok: ürün ${product}, lokasyon ${location}`,
} as const

export const openingStockCodeStatusText = (status: string) => OPENING_STOCK_CODE_STATUS_TEXT[status] ?? status

export const openingItemStatusText = (status: string) => OPENING_ITEM_STATUS_TEXT[status] ?? status

/** Why the opening flow is closed or the approval stops (server codes). */
export const OPENING_REFUSAL_TEXT: Record<string, string> = {
  accounting_opening_journal_mapping_missing: 'Onaylı eşleme paketinde bu kaynak ve para birimi için açılış satırı yok; akış kapalı.',
  accounting_opening_journal_purpose_mismatch: 'Bu taslak açılış kaynağına bağlı değil.',
  accounting_opening_journal_already_posted: 'Bu para biriminin açılış fişi zaten kaydedildi.',
  accounting_opening_journal_batch_lines_pending: 'Açılış partilerinde deftere işlenmemiş satır var; satırlar tamamlanmadan veya hariç tutulmadan fiş onaylanmaz.',
  accounting_opening_journal_batch_lines_unavailable: 'Açılış partilerinin eksik satırları okunamadı.',
  accounting_opening_journal_tl_equivalent_missing: 'Taslak TL değil. Açılış tek TL fişidir; dövizli satırlar kuruyla bu fişe yazılır.',
  accounting_opening_journal_foreign_cash_rate_pending: 'Dövizli banka veya kasa bakiyesi var. Açılışta hangi kurun kullanılacağı müşavir cevabını bekliyor; fiş o zamana kadar onaylanmaz.',
  accounting_opening_journal_foreign_rate_missing: 'Dövizli bir açık kalemin kendi kuru yok; Finans kuru tamamlamalı.',
  accounting_opening_journal_foreign_instrument_pending: 'Ciro edilmiş, karşılıksız veya protestolu dövizli çek/senet var. Açılışta hangi hesaba yazılacağı kararlaştırılmadı; fiş o zamana kadar onaylanmaz.',
  accounting_opening_journal_foreign_items_difference: 'Dövizli satırlar Finans açık kalemleriyle kur başına aynı değil (döviz tutarı veya TL). Toplam eşit görünüyorsa bir satırın TL tutarı kendi döviz × kuruyla aynı değildir.',
  accounting_opening_journal_foreign_items_unavailable: 'Dövizli açık kalemler okunamadı.',
  accounting_opening_journal_cutoff_missing: 'Açılış kesim tarihi iki kişiyle onaylanmadı; açılış fişi kapalı.',
  accounting_opening_journal_cutoff_mismatch: 'Fişin muhasebe tarihi onaylı açılış kesim tarihi değil.',
  accounting_opening_journal_cutoff_unavailable: 'Açılış kesim tarihi okunamadı.',
  accounting_opening_journal_subledger_difference: 'Kontrol hesabı kapsamlarından en az birinde alt defterle fark var.',
  accounting_opening_journal_subledger_unavailable: 'Kontrol hesabı kapsamlarından en az biri okunamadı.',
  accounting_opening_journal_control_accounts_missing: 'Onaylı ve etkin kontrol hesabı yok; karşılaştırma yapılamaz.',
  accounting_opening_journal_stock_movement_exists: 'Stokta açılış sayımı dışında hareket var.',
  accounting_opening_journal_stock_movement_unavailable: 'Stok hareketleri okunamadı.',
  accounting_opening_journal_rule_version_mismatch: 'Taslak, etkin onaylı paketteki açılış satırının kural sürümüyle hazırlanmamış; taslağı yeni sürümle yeniden hazırlayın.',
  accounting_opening_journal_control_account_missing: 'Bakiyesi olan bir alt defter türü veya banka/kasa hesabı için kontrol hesabı tanımlı değil.',
  accounting_opening_journal_stock_group_unavailable: 'Stok değeri Mikro koduna göre okunamadı.',
  accounting_opening_journal_stock_unattributed: 'Bir stok pozisyonu hiçbir Mikro stok koduna yerleşmiyor.',
  accounting_opening_journal_stock_purpose_missing: 'Açılış stoku olan bir Mikro kodu için amaç seçilmedi.',
  accounting_opening_journal_stock_purpose_account_unresolved: 'Seçilen amaç için etkin muhasebe eşlemesi tek hesap vermiyor.',
  accounting_opening_journal_stock_value_missing: 'Miktarı olan bir stok pozisyonunun değeri sıfır; açılış maliyetini girin.',
  accounting_opening_journal_stock_account_difference: 'Bir stok hesabında mizan ile Mikro kodlarının değeri arasında 0,01 TL veya üstü fark var.',
  accounting_opening_journal_account_roots_missing: 'Onaylı hesap kökü tablosu (stok kökleri) yok.',
  accounting_opening_journal_account_roots_unclassifiable: 'Mizan hesap köklerine göre sınıflanamadı (hesap planı okunamadı, ayırıcı belirsiz ya da bakiyeli hesap planda yok).',
  accounting_opening_journal_stock_account_unlisted: 'Stok kökünde bakiyesi olan bir hesap stok listesinde değil.',
  accounting_opening_journal_stock_account_not_in_trial_balance: 'Stok listesindeki bir hesap mizanda yok.',
  accounting_opening_journal_stock_removed_account_in_use: 'Listeden çıkarılan bir stok hesabının bakiyesi veya ona düşen bir amaç var.',
  accounting_opening_journal_stock_purposes_stale: 'Taslaktan sonra bir stok amacı değişti; taslağı yeniden hazırlayın.',
}

export const openingRefusalText = (code: string) => OPENING_REFUSAL_TEXT[code] ?? `Açılış onayı durdu (${code}).`
