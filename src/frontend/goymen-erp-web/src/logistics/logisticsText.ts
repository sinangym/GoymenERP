import { AMBIGUOUS_NUMBER_HINT } from '../ui/numberInputText'
/**
 * User-facing Logistics texts. Turkish, in one place, so they stay localizable. No price, currency
 * or finance word appears on these screens (Business 5743412166, the Sevkiyatçı rule).
 */

import {
  INSTRUCTION_STATUS,
  LOGISTICS_PROBLEM_CODE,
  MEASUREMENT,
  SHARE_KIND,
  type InstructionStatus,
  type LogisticsProblemCode,
  type Measurement,
  type ShareKind,
} from './contract'

/**
 * AG-006: rows outside the actor's own records are left out after the source page is read, so a page may be empty while a cursor
 * goes on. That is not "no record": the list has not ended. It says nothing about what was left out.
 */
export const NOTHING_YET_TEXT = 'Buraya kadar gösterilecek satır çıkmadı. Listenin sonuna henüz gelinmedi, devam edebilirsiniz.'

export const INSTRUCTION_STATUS_TEXT: Record<InstructionStatus, string> = {
  [INSTRUCTION_STATUS.draft]: 'Taslak',
  [INSTRUCTION_STATUS.issued]: 'Yükleme talimatı verildi',
  [INSTRUCTION_STATUS.cancelled]: 'İptal edildi',
}

/** An issued instruction whose goods physically left and are not all delivered yet. */
export const INSTRUCTION_ON_THE_ROAD = 'Araç yolda'

export const MEASUREMENT_TEXT: Record<Measurement, string> = {
  [MEASUREMENT.measured]: 'Tartıldı',
  [MEASUREMENT.allocatedFromVehicleWeight]: 'Araç tartısından pay edildi',
}

export const SHARE_KIND_TEXT: Record<ShareKind, string> = {
  [SHARE_KIND.loaded]: 'Yüklendi',
  [SHARE_KIND.shipped]: 'Sevk edildi',
  [SHARE_KIND.delivered]: 'Teslim edildi',
  [SHARE_KIND.shipmentCancelled]: 'Sevk iptal edildi',
}

export const INSTRUCTION_LIST_TEXT = {
  heading: 'Yükleme talimatları',
  newInstruction: 'Yeni yükleme talimatı',
  caption: 'Seçili şirketteki yükleme talimatları, en yeni önce',
  filter: 'Durum',
  filterAll: 'Tümü',
  instruction: 'Talimat',
  status: 'Durum',
  effectiveOn: 'İş tarihi',
  customer: 'Müşteri kimliği',
  lineCount: 'Satır',
  createdAt: 'Oluşturulma',
  loadMore: 'Daha fazla göster',
  loadingMore: 'Yükleniyor…',
  end: 'Listenin sonu.',
  nextPageFailed: 'Sonraki sayfa alınamadı. Gösterilen satırlar geçerli.',
  /** LOJ-D17 (3): a cancelled instruction whose loaded goods have no unload weighing. */
  unloadMissing: 'İndirme kaydı yok',
} as const

export const INSTRUCTION_CREATE_TEXT = {
  heading: 'Yeni yükleme talimatı',
  backToList: 'Yükleme talimatları',
  /** KLN-D117: opened from a stock label row. */
  labelContext: (labelCode: string) =>
    `${labelCode} etiketinden açıldı: yalnız bu etiketin ürününe ait onaylı sipariş satırları listeleniyor.`,
  labelContextClear: 'Tüm onaylı satırları göster',
  singleCompanyOnly: 'Yükleme talimatı yalnız tek bir şirket seçiliyken oluşturulabilir.',
  field: {
    effectiveOn: 'İş tarihi',
    customer: 'Müşteri (onaylı siparişlerden)',
    lines: 'Onaylı sipariş satırları',
    instructed: 'Talimat miktarı',
  },
  choose: 'Seçin',
  sourcesLoading: 'Onaylı sipariş satırları okunuyor…',
  moreLines: 'Daha fazla satır göster',
  moreLinesFailed: 'Sonraki satırlar alınamadı. Gösterilen satırlar geçerli.',
  noApprovedDrafts: 'Bu şirkette onaylı sipariş satırı yok. Talimat yalnız onaylı bir satıra açılır.',
  noApprovedDraftsYet: 'Okunan satırlarda onaylı sipariş satırı çıkmadı. Listenin sonuna henüz gelinmedi, daha fazla satır gösterebilirsiniz.',
  noLinesForCustomer: 'Seçilen müşterinin onaylı siparişinde satır bulunamadı.',
  /** KLN-D117: the label narrowing found nothing in the lines read so far (more may follow) or at all. */
  noLabelProductLinesLoaded:
    'Okunan satırlarda bu etiketin ürününe ait onaylı sipariş satırı yok. Daha fazla satır gösterebilir veya tüm satırları açabilirsiniz.',
  noLabelProductLines: 'Bu etiketin ürününe ait onaylı sipariş satırı yok. Tüm satırları açarak başka bir satır seçebilirsiniz.',
  sourcesFailed: 'Onaylı sipariş satırları okunamadı. Seçenek olmadan talimat oluşturulamaz.',
  sourcesForbidden: 'Onaylı sipariş satırlarını okuma yetkiniz yok; talimat için satır seçilemez.',
  picker: {
    pick: 'Seç',
    document: 'Sipariş',
    lineNo: 'Satır',
    product: 'Ürün',
    ordered: 'Sipariş miktarı',
    unit: 'Birim',
    requestedDeliveryDate: 'Termin',
    instructed: 'Talimat miktarı',
    note: 'Satır kaynağı Sipariş modülünün onaylı satırıdır; ürün ve müşteri sunucuda Sipariş sahibinden okunur. Bu okuma yalnız kimlik, ad, birim ve miktar taşır.',
    shipmentRequest: 'Sevk talebi',
    shipmentRequestNote: 'Bu satırda açık sevk talebi var. Talimatın hangi talebi karşıladığını seçin ya da bağımsız sevk olarak işaretleyin; seçim sonradan değişmez.',
    chooseRequest: 'Seçin…',
    independentShipment: 'Bağımsız sevk (hiçbir talebi karşılamaz)',
    requestExcess: (open: string, excess: string, unitCode: string) =>
      `Talebin açık kalanı ${open} ${unitCode}; talimat bunu ${excess} ${unitCode} aşıyor. Talep en çok ${open} ${unitCode} ile karşılanır, fazlası bağımsız sevk sayılır.`,
    requestOption: (revision: number, openQuantity: string, unitCode: string, date: string, address: string | null) =>
      `Talep (rev. ${revision}) — açık ${openQuantity} ${unitCode}, ${date}${address === null ? '' : `, ${address}`}`,
  },
  /** S29: the server's field answers on the request link. */
  requestLinkCode: {
    shipment_request_required: 'Bu satırda açık sevk talebi var; bir talep seçin ya da bağımsız sevk olarak işaretleyin.',
    shipment_request_mismatch: 'Seçilen sevk talebi bu sipariş satırına ait değil ya da artık açık değil; listeyi yenileyin.',
  } as Record<string, string>,
  save: 'Talimatı oluştur',
  errorSummary: 'Talimat gönderilmedi. Şu alanları düzeltin:',
  errorSummaryUnresolved:
    'Şu alanları düzeltin. Önceki gönderimin sonucu hâlâ bilinmiyor; talimat oluşturulmuş olabilir.',
  validation: {
    requestChoiceRequired: 'Bu satırda açık sevk talebi var; bir talep seçin ya da bağımsız sevk olarak işaretleyin.',
    effectiveOnRequired: 'İş tarihini girin.',
    dateInvalid: 'Takvimde var olan bir tarih girin.',
    customerRequired: 'Müşteriyi seçin.',
    customerNotOffered: 'Seçilen müşteri artık seçilebilir değil. Listeden yeniden seçin.',
    linesRequired: 'En az bir onaylı sipariş satırı seçin.',
    tooManyLines: 'Bir talimatta en fazla 500 satır olabilir.',
    quantityRequired: 'Talimat miktarını girin.',
    quantityInvalid: 'Miktar yalnız rakam ve tek ondalık ayırıcı içerebilir.',
    quantityAmbiguous: `Nokta binlik ayırıcı mı ondalık mı anlaşılmıyor. ${AMBIGUOUS_NUMBER_HINT}`,
    quantityNotPositive: 'Miktar sıfırdan büyük olmalı.',
    quantityScale: 'Kilogram en fazla 3 ondalık taşıyabilir.',
    quantityTooWide: 'Miktar en fazla 15 tam sayı basamağı taşıyabilir.',
  },
  attempt: {
    submitting: 'Yükleme talimatı oluşturuluyor…',
    unknown:
      'Kaydın sonucu alınamadı; talimat oluşturulmuş olabilir. Aynı işlemi tekrar göndermek ikinci talimat oluşturmaz.',
    unknownChangedBlocked:
      'Önceki gönderimin sonucu hâlâ bilinmiyor. Değişikliklerinizi göndermeden önce önceki işlemi tekrar deneyin ya da bırakın.',
    abandoned:
      'Önceki gönderim bırakıldı ama sonucu bilinmiyor; oluşturulmuş olabilir. Yükleme talimatları listesinden kontrol edin.',
    refusedAfterUnknown: 'Tekrar deneme reddedildi. Bu, önceki gönderimin kaydedilmediğini göstermez.',
    validation: 'Talimat oluşturulmadı. İşaretli alanları düzeltin.',
    unauthenticated: 'Oturumunuz sona erdi; talimat oluşturulmadı.',
    forbidden: 'Bu şirkette yükleme talimatı oluşturma yetkiniz yok; talimat oluşturulmadı.',
    notFound: 'Seçilen kayıtlardan biri bulunamadı; talimat oluşturulmadı.',
    conflict: 'İşlem mevcut kayıtla çakıştı; talimat oluşturulmadı.',
    unexpected: 'Talimat oluşturulmadı. Beklenmeyen bir yanıt alındı.',
    completed: 'Yükleme talimatı oluşturuldu.',
    replayed: 'Bu işlem daha önce kaydedilmişti; aynı talimat gösteriliyor.',
    retry: 'Aynı işlemi tekrar dene',
    abandon: 'Bu işlemi bırak',
    openInstruction: 'Talimatı aç',
  },
  summary: {
    heading: 'Oluşturmadan önce',
    company: 'Kaydedilecek şirket',
    draft: 'Taslak olarak açılır; yayımlama ayrı bir işlemdir.',
    noEffects: 'Talimat stok, tahsis, sevk, irsaliye veya fatura oluşturmaz; yükleme payları fiziksel etki yazmaz.',
  },
} as const

export const INSTRUCTION_DETAIL_TEXT = {
  backToList: 'Yükleme talimatları',
  heading: 'Yükleme talimatı',
  status: 'Durum',
  cancelledNotice: 'Bu talimat iptal edildi. Kayıtlar yalnız görüntülenir; yeni işlem yapılamaz.',
  /** F-020: the stored cancel facts of a Cancelled instruction (the canceller is a user id; no name lookup). */
  cancelledBy: 'İptal eden',
  cancelledAt: 'İptal zamanı',
  cancelReason: 'İptal nedeni',
  version: 'Kayıt sürümü',
  effectiveOn: 'İş tarihi',
  createdAt: 'Oluşturulma',
  updatedAt: 'Güncelleme',
  party: 'Müşteri kimliği',
  account: 'Şirket hesabı kimliği',
  referenceNote:
    'Müşteri, ürün ve birim adları bu sözleşmede yok; kimlikler gösteriliyor. Talimat stok, tahsis, sevk veya finans etkisi oluşturmaz.',
  linesHeading: 'Satırlar',
  lineNo: '#',
  sourceOrder: 'Kaynak sipariş satırı',
  revision: 'Revizyon',
  product: 'Ürün kimliği',
  unit: 'Birim kimliği',
  instructed: 'Talimat',
  loaded: 'Yüklenen',
  shipped: 'Sevk edilen',
  delivered: 'Teslim edilen',
  remainingToLoad: 'Yüklenecek kalan',
  loadedNotShipped: 'Yüklenmiş, sevk bekleyen',
  shippedNotDelivered: 'Sevk edilmiş, teslim bekleyen',
  /** AK-4 (KLN-D119): a piece line's physical kilograms beside its piece figure; the kg is the server's. */
  physicalKg: (kg: string) => ` (${kg} kg)`,
  toleratedWeighing: (kg: string) => ` (kantar farkı toleransı: ${kg} kg, onay istemedi)`,
  pieces: (count: number) => ` (${count} adet)`,
  blocked: 'Bloklu',
  sharesHeading: 'Paylar',
  noShares: 'Henüz pay kaydedilmedi.',
  shareKind: 'Tür',
  shareLine: 'Satır',
  shareQuantity: 'Miktar',
  shareMeasurement: 'Ölçüm',
  shareRecordedAt: 'Kayıt zamanı',
  /** F-020: the user id that recorded the share; for a shipped share, the person who made the shipment (ShippedBy). */
  shareRecordedBy: 'Kaydeden',
  issue: {
    heading: 'Yayımlama',
    note: 'Taslak talimat yayımlanınca yükleme payı kaydedilebilir. Yayımlama fiziksel etki yazmaz.',
    issue: 'Yayımla',
  },
  load: {
    heading: 'Yükleme payı kaydet',
    note: 'Yükleme payı talimat kalanını aşamaz; bloklu satıra pay kaydedilmez. Sunucu yetkiyi her gönderimde yeniden ölçer.',
    line: 'Satır',
    quantity: 'Yüklenen miktar',
    /** AK-4: on a piece line the quantity is whole pieces and the physical kg is entered beside it. */
    quantityPieces: 'Yüklenen miktar (adet)',
    quantityKg: 'Yüklenen adetlerin fiziksel ağırlığı (kg)',
    measurement: 'Ölçüm',
    record: 'Payı kaydet',
    draftOnly: 'Yükleme payı yalnız yayımlanmış talimata kaydedilir.',
    blockedLine: 'Bu satır bloklu; yeni pay kaydedilmez.',
  },
  command: {
    submitting: 'İşlem gönderiliyor…',
    unknown:
      'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci bir pay veya geçiş oluşturmaz.',
    refusedAfterUnknown: 'Tekrar deneme reddedildi. Bu, önceki gönderimin uygulanmadığını göstermez.',
    unauthenticated: 'Oturumunuz sona erdi; işlem uygulanmadı.',
    forbidden: 'Bu şirkette bu işlem için yetkiniz yok; işlem uygulanmadı.',
    notFound: 'Talimat veya satır bulunamadı; işlem uygulanmadı.',
    conflict: 'İşlem talimatın güncel durumuyla çakıştı; talimat yeniden okundu.',
    validation: 'İşlem uygulanmadı; gönderilen bilgi geçerli değil.',
    unexpected: 'İşlem uygulanmadı. Beklenmeyen bir yanıt alındı.',
    completed: 'İşlem kaydedildi.',
    replayed: 'Bu işlem daha önce kaydedilmişti; güncel durum gösteriliyor.',
    retry: 'Aynı işlemi tekrar dene',
    abandon: 'Bu işlemi bırak',
  },
  unknown: 'Bilinmiyor',
} as const

/** F-020 — cancelling the instruction itself on L-02-DETAIL (LOJ-D6/D7/D8, LOJ-D15). */
export const INSTRUCTION_CANCEL_TEXT = {
  heading: 'Talimat iptali',
  note:
    'Kesin sevk kaydı olmayan talimat gerekçeyle iptal edilir. İptal, talimatın sevk edilmemiş miktarını (yüklenmiş ama ' +
    'sevk edilmemiş kısım dahil) serbest bırakır; bu miktar sipariş satırının talimat ve yükleme sınırlarında artık sayılmaz. ' +
    'Kayıtlar silinmez: paylar ve kantar tartımı iptal işaretiyle görünür kalır. Sunucu iptal yetkisini her gönderimde yeniden ölçer.',
  undecided:
    'Yüklenmiş malın araçtan indirilmesi bu işlemle kaydedilmez: iptalden sonra indirme tartısı ayrıca elle kaydedilir (stok ' +
    'hareketi oluşmaz); kaydedilmezse talimat "İndirme kaydı yok" olarak işaretlenir.',
  shipped: 'Bu talimatta kesin sevk kaydı var; sevk kesinleştikten sonra talimat iptal edilemez.',
  cancel: 'Talimatı iptal et',
  reasonLabel: 'İptal gerekçesi (zorunlu)',
  reasonRequired: 'İptal gerekçesi girin (en fazla 500 karakter).',
  confirm: 'İptali kaydet',
  dismiss: 'Vazgeç',
} as const

export const INSTRUCTION_CLOSE_TEXT = {
  heading: 'Kalanı kapatma',
  note:
    'Kısmen sevk edilmiş talimatın sevk edilmeyen kalanı gerekçeyle kapatılır. Sevk edilen mal ve belgeleri değişmez; bu talimatta ' +
    'artık yükleme ve sevk yapılamaz, siparişin açık miktarı yeni talimata yazılabilir. İşlem geri alınmaz. Araca yüklenmiş mal varsa indirip yerine koyun; rezerv siparişte kalır.',
  cancel: 'Kalanı kapat',
  reasonLabel: 'Kapatma gerekçesi (zorunlu)',
  reasonRequired: 'Kapatma gerekçesi girin (en fazla 500 karakter).',
  confirm: 'Kapatmayı kaydet',
  dismiss: 'Vazgeç',
  closedNotice: 'Bu talimatın sevk edilmeyen kalanı kapatıldı; yükleme ve sevk yapılamaz.',
  closedBy: 'Kalanı kapatan kullanıcı',
  closedAt: 'Kapatma zamanı',
  closeReason: 'Kapatma gerekçesi',
} as const

/** Messages for the stable codes the routes answer (`LogisticsProblemCodesV1`). Never parsed from `title`. */
export const PROBLEM_CODE_TEXT: Record<LogisticsProblemCode, string> = {
  [LOGISTICS_PROBLEM_CODE.validationFailed]: 'Gönderilen bilgi geçerli değil.',
  [LOGISTICS_PROBLEM_CODE.commandMetadataInvalid]: 'İşlem bilgileri eksik ya da geçersiz; gönderim yapılmadı.',
  [LOGISTICS_PROBLEM_CODE.invalidCursor]: 'Liste sayfası imleci geçersiz; listeyi baştan açın.',
  [LOGISTICS_PROBLEM_CODE.accountState]: 'Seçilen müşteri hesabı bu carinin değil, bu şirkette değil ya da pasif.',
  [LOGISTICS_PROBLEM_CODE.orderLineState]:
    'Sipariş satırı onaylı değil, iptal edilmiş ya da kapanmış, talimat hazırlandıktan sonra değişmiş veya bu müşterinin değil.',
  [LOGISTICS_PROBLEM_CODE.versionConflict]: 'Talimat siz okuduktan sonra değişti; güncel durum gösteriliyor.',
  [LOGISTICS_PROBLEM_CODE.instructionState]:
    'Bu işlem talimatın şu anki durumunda yapılamaz (taslak pay almaz; yayımlanmış talimat yeniden yayımlanmaz).',
  [LOGISTICS_PROBLEM_CODE.instructionShipped]:
    'Bu talimatta kesin sevk kaydı var; sevk kesinleştikten sonra talimat iptal edilemez. Talimat değişmedi.',
  [LOGISTICS_PROBLEM_CODE.loadExceedsInstructed]: 'Yükleme payı talimat kalanını aşıyor; pay kaydedilmedi.',
  [LOGISTICS_PROBLEM_CODE.planExcessApprovalRequired]:
    'Plan üstü sevk için bu satırın onaylı ve yeterli ek miktarı bulunmuyor. Onay durumunu ve seçilen istisnayı kontrol edin.',
  [LOGISTICS_PROBLEM_CODE.lineBlocked]: 'Satır bloklu; yeni yükleme payı kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.duplicateShare]: 'Bu yükleme kaydı daha önce işlendi; ikinci kez kaydedilmedi.',
  [LOGISTICS_PROBLEM_CODE.weighingAlreadyRecorded]:
    'Bu talimatın kantar tartımı zaten kayıtlı; düzeltme kuralı karara bağlanmadığı için ikinci tartım kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.unloadWeighingAlreadyRecorded]:
    'Bu talimatın indirme tartısı zaten kayıtlı; düzeltme kuralı karara bağlanmadığı için ikinci tartı kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.weighingDirectionInconsistent]:
    'Tartımlar seçilen yönle tutarsız: brüt (dolu araç) tartımı daradan (boş araç) ağır olmalıdır.',
  [LOGISTICS_PROBLEM_CODE.shipmentAlreadyDispatched]:
    'Seçilen sevklerden biri zaten bir irsaliyeye bağlı; bir sevk ikinci kez irsaliyeye bağlanamaz. Taslak oluşturulmadı.',
  [LOGISTICS_PROBLEM_CODE.duplicateDispatchNote]: 'Bu irsaliye taslağı kimliği daha önce kullanıldı; ikinci taslak oluşturulmadı.',
  [LOGISTICS_PROBLEM_CODE.shipmentNotFound]: 'Seçilen kayıt bu talimatın kesin sevki değil; taslak oluşturulmadı.',
  [LOGISTICS_PROBLEM_CODE.dispatchNoteState]:
    'İrsaliyenin durumu bu işleme uygun değil (ör. zaten onaylanmış, iptal edilmiş ya da e-İrsaliye numarası zaten kayıtlı); hiçbir şey değişmedi.',
  [LOGISTICS_PROBLEM_CODE.dispatchNoteSelfApproval]:
    'İrsaliye taslağını siz hazırladınız; hazırlayan kendi irsaliyesini onaylayamaz. Başka bir onaycı onaylamalıdır; hiçbir şey değişmedi.',
  [LOGISTICS_PROBLEM_CODE.eDispatchNumberInUse]: 'Bu e-İrsaliye numarası şirketin başka bir irsaliyesinde kayıtlı; numara kaydedilmedi.',
  [LOGISTICS_PROBLEM_CODE.shipmentRiskOverLimit]:
    'Müşteri risk limiti aşıldı; geçerli tek sevk istisnası olmadan kesin sevk kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.shipmentRiskCreditLimitNotSet]:
    'Müşterinin geçerli kredi limiti tanımlı değil; geçerli tek sevk istisnası olmadan kesin sevk kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.shipmentRiskUnavailable]:
    'Müşteri riski okunamadı; geçerli tek sevk istisnası olmadan kesin sevk kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.shipmentRiskExceptionUsed]:
    'Bu siparişin tek sevk istisnası başka bir kesin sevkte kullanıldı; yeni istisna talebi ve onayı gerekir.',
  [LOGISTICS_PROBLEM_CODE.overDeliveryApprovalPending]:
    'Bu sevk sipariş satırını toleransın onay bandına taşıyor; fazla teslim onay talebi açıldı ve iş kutusunda bekliyor. Talep onaylanınca sevki yeniden kaydedin.',
  [LOGISTICS_PROBLEM_CODE.overDeliveryBlocked]:
    'Bu sevk sipariş satırını toleransın blok bandına taşıyor; fazla teslim onaylanamaz ve kesin sevk kaydedilmez.',
  [LOGISTICS_PROBLEM_CODE.sameKeyPayloadMismatch]:
    'Bu işlem daha önce farklı içerikle gönderilmiş; bu gönderim uygulanmadı.',
  [LOGISTICS_PROBLEM_CODE.salesOrderLineBusy]: 'Sipariş satırında başka bir işlem sürüyor; aynı gönderimi tekrar deneyin.',
  [LOGISTICS_PROBLEM_CODE.concurrentChange]: 'Aynı anda başka bir kayıt öne geçti; aynı gönderimi tekrar deneyin.',
  [LOGISTICS_PROBLEM_CODE.physicalStockInsufficient]:
    'Tartılan miktar bu bağdaki stoktan fazla ve fazlası bu bağa eklenemiyor. Bağ birden çok yerde, sahipte ya da blokede ise sevki bağ bazında ayırın veya depoya kontrol ettirin.',
  [LOGISTICS_PROBLEM_CODE.unsupportedUnit]:
    'Bu birim bu şirkette iş tarihinde onaylı bir kilogram profili değil ya da miktar ondalığı profili aşıyor.',
  [LOGISTICS_PROBLEM_CODE.serviceUnavailable]: 'Sunucu şu anda yanıt veremiyor; işlem uygulanmış olabilir.',
}

export function problemCodeText(code: string | null): string | null {
  if (code === null) return null
  return Object.hasOwn(PROBLEM_CODE_TEXT, code) ? PROBLEM_CODE_TEXT[code as LogisticsProblemCode] : null
}

export const REALIZATION_TEXT = {
  shipment: 'Kesin sevk kaydet',
  delivery: 'Teslim kaydet',
  shipmentNote: 'Seçilen tahsis tüketilir ve tek fiziksel çıkış kaydedilir. Yükleme tek başına bu işlemi yapmaz.',
  deliveryNote: 'Teslim, seçilen sevke bağlanır. Yeni stok çıkışı oluşturmaz; sevkin kalan miktarını aşamaz.',
  allocation: 'Tahsis edilmiş etiket',
  sourceShipment: 'Kaynak sevk',
  quantity: 'Miktar (kg)',
  /** AK-4 (KLN-D119): a piece line ships whole pieces with their physical kg (the label kg leaving). */
  quantityPieces: 'Miktar (adet)',
  quantityKg: 'Sevk edilen adetlerin fiziksel ağırlığı (kg)',
  pieceUnit: 'adet',
  kgUnit: 'kg',
  invalidPieces: 'Listeden geçerli bir kaynak seçin; pozitif adet ve pozitif fiziksel ağırlık (kg) girin.',
  remaining: 'Kalan',
  line: 'Satır',
  labelReference: 'Etiket ref.',
  allocationReference: 'Tahsis ref.',
  /** KLN-D119: the pieces a piece-line allocation still holds, beside its remaining kg; the count is the server's. */
  remainingPieces: (count: number) => ` · ${count} adet`,
  shippedPieces: 'Sevk edilen adet',
  invalidShippedPieces: 'Kaynak, pozitif miktar (kg) ve kaynakta kalandan fazla olmayan tam sayı adet girin.',
  shipmentReference: 'Sevk ref.',
  choose: 'Seçin',
  invalid: 'Listeden geçerli bir kaynak seçin ve pozitif miktar girin.',
  noAllocation: 'Bu sipariş satırında sevk edilebilir aktif tahsis bulunamadı.',
  windowFull: 'Arama sınırına ulaşıldı; listede olmayan bir tahsisin bulunmadığı sonucuna varılamaz.',
  noShipment: 'Bu satırda teslim bekleyen bir sevk yok.',
  refresh: 'Kaynakları yenile',
} as const

/** AT-053 — the manual weighbridge record (master v3 §27.8 L-06 "Kantar Oturumu": brüt, dara, net ve fark). */
export const WEIGHING_TEXT = {
  heading: 'Kantar tartımı',
  note:
    'Aracın iki tartımını kantar fişindeki sırayla elle girin. Net ve fark sunucuda hesaplanır. Fark yalnız bir olgudur: ' +
    'tolerans eşikleri henüz karara bağlanmadığı için kabul/ret değerlendirmesi yapılmaz. Stok hareketi oluşmaz.',
  none: 'Bu talimat için kantar tartımı kaydedilmedi.',
  issuedOnly: 'Kantar tartımı yalnız yayımlanmış talimata kaydedilir.',
  direction: 'Tartım yönü',
  directionOption: {
    TareFirst: 'Önce dara (boş araç), sonra brüt (dolu araç)',
    GrossFirst: 'Önce brüt (dolu araç), sonra dara (boş araç)',
  },
  directionShort: { TareFirst: 'Önce dara', GrossFirst: 'Önce brüt' },
  first: '1. tartım (kg)',
  second: '2. tartım (kg)',
  tare: 'Dara (kg)',
  gross: 'Brüt (kg)',
  net: 'Net (kg)',
  loadedAtWeighing: 'Tartım anında yüklenen (kg)',
  difference: 'Fark: net − yüklenen (kg)',
  differenceNote: 'Eksi değer tartımın yüklenenden hafif, artı değer ağır olduğunu gösterir. Tolerans değerlendirmesi yoktur.',
  recordedBy: 'Kaydeden kullanıcı',
  recordedAt: 'Kayıt zamanı',
  record: 'Tartımı kaydet',
  onlyOnce: 'Bir talimata tek kantar tartımı kaydedilir; hatalı bir kaydın nasıl düzeltileceği henüz karara bağlanmadı.',
  invalidDirection: 'Brüt (dolu araç) tartımı daradan (boş araç) ağır olmalıdır; yönü ve tartımları kontrol edin.',
  /** F-020 (LOJ-D7): the record of a cancelled instruction is kept, never deleted, and shown with this mark. */
  cancelledMark: 'İptal edildi',
  cancelledNote: 'Talimat iptal edildi; kantar tartımı silinmez, iptal işaretiyle saklanır.',
} as const

/**
 * LOJ-D17 — the manual unload weighing (indirme tartısı) after a loading instruction is cancelled. No stock movement; a
 * difference is a warning with an audit record, never a refusal. No threshold is configured, so every difference warns.
 */
export const UNLOAD_WEIGHING_TEXT = {
  heading: 'İndirme tartısı',
  note:
    'Talimat iptal edildikten sonra yüklenmiş mal araçtan indirildiğinde aracın iki tartımını kantar fişindeki sırayla elle ' +
    'girin. Net ve fark sunucuda hesaplanır. Stok hareketi oluşmaz; fark kaydı engellemez, uyarı olarak denetim kaydına yazılır. ' +
    'Sipariş satırındaki tahsis iptal ile serbest kalmaz.',
  missing: 'İndirme kaydı yok',
  missingNote: 'Bu iptal edilen talimatta yüklenmiş mal vardı ve indirme tartısı kaydedilmedi. İptal geçerlidir.',
  none: 'İndirme tartısı kaydedilmedi.',
  direction: 'Tartım yönü',
  directionOption: {
    TareFirst: 'Önce dara (boş araç), sonra brüt (dolu araç)',
    GrossFirst: 'Önce brüt (dolu araç), sonra dara (boş araç)',
  },
  directionShort: { TareFirst: 'Önce dara', GrossFirst: 'Önce brüt' },
  first: '1. tartım (kg)',
  second: '2. tartım (kg)',
  tare: 'Dara (kg)',
  gross: 'Brüt (kg)',
  net: 'İndirilen net (kg)',
  loadedAtCancel: 'İptal anında yüklenen (kg)',
  difference: 'Fark: net − yüklenen (kg)',
  differenceNote: 'Eksi değer indirilenin yüklenenden hafif, artı değer ağır olduğunu gösterir.',
  warning: 'Uyarı: indirilen net yüklenen miktardan farklı. Fark denetim kaydına yazıldı; kayıt geçerlidir.',
  noThreshold: 'Fark eşiği ayarlanmadığı için her fark uyarı verir.',
  recordedBy: 'Kaydeden kullanıcı',
  recordedAt: 'Kayıt zamanı',
  record: 'İndirme tartısını kaydet',
  onlyOnce: 'Bir talimata tek indirme tartısı kaydedilir; hatalı bir kaydın nasıl düzeltileceği henüz karara bağlanmadı.',
  invalidDirection: 'Brüt (dolu araç) tartımı daradan (boş araç) ağır olmalıdır; yönü ve tartımları kontrol edin.',
} as const

/** AT-055 — the dispatch-note (irsaliye) DRAFT from definite shipments (L-08 Satış İrsaliyesi Hazırlığı). */
export const DISPATCH_NOTE_TEXT = {
  heading: 'İrsaliye taslakları',
  note:
    'İrsaliye taslağı yalnız kesin sevklerden hazırlanır; her satır, seçilen sevkin sevk edilen miktarıdır. ' +
    'Bir sevk yalnız bir irsaliyeye bağlanabilir.',
  undecided:
    'Onaylanan irsaliyeye şirket serisinden sistem numarası verilir; onaylı irsaliye silinmez, yalnız iptal edilir ve iptal ' +
    'sevkleri yeni taslak için serbest bırakır (düzeltme = iptal + yeni taslak). Yazdırma şablonu, resmî e-İrsaliye ' +
    'gönderimi (e-İrsaliye numarası elle girilir) ve birden çok talimatı tek irsaliyede birleştirme henüz yok.',
  none: 'Bu talimattan henüz irsaliye taslağı hazırlanmadı.',
  draft: 'Taslak',
  approved: 'Onaylandı',
  cancelled: 'İptal edildi',
  number: 'İrsaliye no',
  eDispatchNumber: 'e-İrsaliye no',
  approvedBy: 'Onaylayan kullanıcı',
  approvedAt: 'Onay zamanı',
  cancelledBy: 'İptal eden kullanıcı',
  cancelledAt: 'İptal zamanı',
  cancelReason: 'İptal gerekçesi',
  approve: 'Onayla (numara ver)',
  cancel: 'İptal et',
  cancelConfirm: 'İptali kaydet',
  cancelExternalNotice:
    'Bu işlem yalnız ERP kaydını iptal eder; GİB’e e-İrsaliye iptal isteği gönderilmez.',
  cancelReasonLabel: 'İptal gerekçesi (zorunlu)',
  cancelReasonRequired: 'İptal gerekçesi girin (en fazla 500 karakter).',
  eDispatchNumberLabel: 'e-İrsaliye numarası (16 karakter, ör. GYM2026000000001)',
  eDispatchNumberSave: 'e-İrsaliye no kaydet',
  eDispatchNumberInvalid: 'e-İrsaliye numarası 3 harf/rakam ve 13 rakamdan oluşur (ör. GYM2026000000001).',
  actionsLabel: 'İrsaliye işlemleri',
  cancelDismiss: 'Vazgeç',
  reference: 'Taslak kimliği',
  createdBy: 'Hazırlayan kullanıcı',
  createdAt: 'Hazırlanma zamanı',
  caption: 'İrsaliye taslağı satırları — sevk edilen miktarlar',
  lineNo: 'Sıra',
  instructionLine: 'Talimat satırı',
  shipment: 'Sevk ref.',
  order: 'Sipariş / satır',
  quantity: 'Sevk edilen miktar',
  formHeading: 'İrsaliye taslağı hazırla',
  choose: 'İrsaliyeye bağlanacak sevkler',
  linked: 'İrsaliyeye bağlı',
  free: 'İrsaliyesiz',
  noFreeShipment: 'İrsaliyeye bağlanmamış kesin sevk yok.',
  issuedOnly: 'İrsaliye taslağı yalnız yayımlanmış talimatın kesin sevklerinden hazırlanır.',
  create: 'İrsaliye taslağı oluştur',
  chooseOne: 'En az bir sevk seçin.',
  shipmentsHeading: 'Kesin sevkler ve irsaliye bağlantısı',
} as const

/** AT-025 — the operations work list (L-01 sales section, L-09 purchase section). */
export const OPERATIONS_WORK_TEXT = {
  heading: 'Operasyon işleri',
  sections: 'Bölüm',
  salesTab: 'Satış işleri',
  purchaseTab: 'Satın alma işleri',
  salesIntro: 'Onaylı satış siparişlerinin yükleme, sevk ve teslim bekleyen satırları. Satın alma belgeleri bu listede yer almaz.',
  purchaseIntro: 'Onaylı satın alma siparişlerinin mal kabulü bekleyen satırları. Satış belgeleri bu listede yer almaz.',
  salesCaption: 'Satış işleri — onaylı satış siparişi satırları, en yeni sipariş önce',
  purchaseCaption: 'Satın alma işleri — mal kabulü bekleyen onaylı satın alma siparişi satırları, en yeni sipariş önce',
  filter: 'Gösterilen satırlarda ara',
  filterHint: 'Arama yalnız yüklenmiş satırlarda yapılır; kalan sayfalar için “Daha fazla göster”i kullanın.',
  salesSubject: 'satış işleri',
  purchaseSubject: 'satın alma işleri',
  order: 'Sipariş',
  line: 'Satır',
  customer: 'Müşteri',
  supplier: 'Tedarikçi',
  product: 'Ürün',
  unit: 'Birim',
  ordered: 'Sipariş miktarı',
  instructed: 'Talimat verilen',
  loaded: 'Yüklenen',
  shipped: 'Sevk edilen',
  delivered: 'Teslim edilen',
  requestedDelivery: 'İstenen teslim',
  effectiveOn: 'Sipariş tarihi',
  kind: 'Tür',
  committed: 'Taahhüt',
  accepted: 'Kabul edilen',
  remaining: 'Kabul bekleyen',
  purchaseOrder: 'Satın alma siparişi',
  noDate: '—',
  loadMore: 'Daha fazla göster',
  loadingMore: 'Yükleniyor…',
  end: 'Listenin sonu.',
  nextPageFailed: 'Sonraki sayfa alınamadı. Gösterilen satırlar geçerli.',
  noSection: 'Bu şirkette operasyon işleri için yetkiniz yok.',
} as const

export const PURCHASE_LINE_KIND_TEXT: Readonly<Record<string, string>> = {
  General: 'Genel',
  Technical: 'Teknik',
}

export const UNCREDITED_RETURNS_TEXT = {
  heldHeading: 'Stokta olmayan iadeler (karar bekleyen veya reddedilen)',
  heldStatus: 'Durum',
  heldStatuses: { Pending: 'Karar bekliyor', Rejected: 'Reddedildi; akıbeti açık' },
  location: 'Konum',
  reason: 'Ret nedeni',
  responsible: 'Sorumlu',
  waitingDays: 'Bekleme (gün)',
  sendBack: 'Geri gönderme',
  notEntered: 'Girilmedi',
  heading: 'Alacağı düşmemiş iade girişleri',
  note: 'Malı geri gelen ama müşterinin alacağından henüz düşülmeyen girişler. Satış iadesi durumu okunamazsa "Bilinmiyor" yazar.',
  load: 'Listeyi getir',
  loading: 'Liste okunuyor…',
  failed: 'Liste şu anda okunamadı. Yeniden deneyin.',
  forbidden: 'Bu listeyi görme yetkiniz yok.',
  empty: 'Alacağı düşmemiş iade girişi yok.',
  entry: 'Giriş no',
  customer: 'Müşteri',
  product: 'Ürün',
  quantity: 'Miktar',
  enteredAt: 'Giriş tarihi',
  status: 'Satış iadesi',
  kilogram: 'kg',
  piece: 'adet',
  hasMore: 'Yalnız en yeni 200 giriş gösteriliyor.',
  statuses: {
    NoDocument: 'İade belgesi yok',
    AwaitingInspection: 'Depo kararı bekliyor',
    SubcontractDelivery: 'Fason teslimden dönen mal; iade faturası burada izlenmez',
    RejectedGoods: 'Depo kabul etmedi, geri gönderilecek',
    Unknown: 'Bilinmiyor',
    Draft: 'Taslak',
    PendingApproval: 'Onay bekliyor',
    Approved: 'Onaylandı, finansa işlenmedi',
    Finalized: 'Kesinleşti, tamamı düşülmedi',
    Rejected: 'Reddedildi',
    Cancelled: 'İptal edildi',
  },
} as const

export const CUSTOMER_RETURN_SEND_BACK_TEXT = {
  open: 'Geri gönderme belgeleri',
  loading: 'Geri gönderme belgeleri yükleniyor…',
  failed: 'Geri gönderme belgeleri okunamadı.',
  forbidden: 'Bu işlem için yetkiniz yok.',
  empty: 'Geri gönderme belgesi yok.',
  kilogram: 'kg',
  piece: 'adet',
  totals: (returned: string, sent: string, unit: string) => `İade: ${returned} ${unit} · Geri gönderilen: ${sent} ${unit}`,
  financeNote: 'Bu belge yalnız malın fiziksel çıkışını kaydeder. Müşterinin cari hesabını ve iade faturasını değiştirmez.',
  recorded: 'Gönderildi',
  cancelled: 'İptal edildi',
  cancelledBecause: (reason: string) => `İptal nedeni: ${reason}`,
  cancelReason: 'İptal nedeni',
  cancel: 'Geri göndermeyi iptal et',
  quantity: (unit: string) => `Geri gönderilen miktar (${unit})`,
  pieces: 'Parça sayısı',
  measuredKg: 'Tartılan kg',
  numberAmbiguous: `Nokta binlik ayırıcı mı ondalık mı anlaşılmıyor. ${AMBIGUOUS_NUMBER_HINT}`,
  numberInvalid: 'Sıfırdan büyük bir sayı yazın.',
  reason: 'Geri gönderme nedeni',
  occurredAt: 'Çıkış tarihi ve saati',
  submit: 'Geri göndermeyi kaydet',
  saved: 'Kaydedildi.',
  refused: 'İşlem kabul edilmedi; bilgileri kontrol edip belgeleri yeniden açın.',
  unknown: 'Sonuç doğrulanamadı. Aynı işlemi yeniden deneyin; ikinci bir çıkış yazılmaz.',
  retry: 'Aynı işlemi yeniden dene',
  refusals: {
    logistics_customer_return_send_back_not_rejected: 'Yalnız reddedilmiş iade malı geri gönderilebilir.',
    logistics_customer_return_send_back_exceeds_rejected: 'Miktar, reddedilen ve henüz gönderilmemiş miktarı aşıyor.',
    logistics_customer_return_send_back_already_cancelled: 'Bu belge zaten iptal edilmiş.',
    logistics_customer_return_version_conflict: 'Belge değişmiş; belgeleri yeniden açın.',
    inventory_customer_return_send_back_not_rejected: 'Bu iadenin stokta reddedilmiş malı yok.',
    inventory_customer_return_send_back_exceeds_rejected: 'Miktar, stokta reddedilmiş olarak bekleyen maldan fazla.',
    inventory_customer_return_send_back_stock_missing: 'Sayım sonrası bekleyen mal eksik; bu miktar gönderilemez.',
    inventory_customer_return_send_back_returned_again: 'Gönderilen mal yeniden iade gelmiş; bu belge iptal edilemez.',
  } as Readonly<Record<string, string>>,
} as const

export const DISPATCH_TRANSPORT_TEXT = {
  open: 'Araç, şoför ve nakliyeci',
  loading: 'Taşıma bilgisi yükleniyor…',
  failed: 'Taşıma bilgisi okunamadı.',
  forbidden: 'Bu işlem için yetkiniz yok.',
  empty: 'Taşıma bilgisi girilmemiş.',
  missing: (labels: readonly string[]) => `Eksik taşıma bilgisi: ${labels.join(', ')}. İrsaliye onaylandıktan sonra eklenemez.`,
  closed: 'Taşıma bilgisi yalnız irsaliye taslakken değiştirilebilir. Düzeltmek için irsaliyeyi iptal edip yeniden hazırlayın.',
  note: 'Kaydettikten sonra telefon ve TC kimlik numarasının yalnız son dört hanesi görünür.',
  fields: {
    vehiclePlate: 'Araç plakası',
    trailerPlate: 'Dorse plakası',
    carrierName: 'Nakliyeci',
    driverName: 'Şoför adı soyadı',
    driverPhone: 'Şoför telefonu',
    driverNationalId: 'Şoför TC kimlik numarası',
  },
  keep: (label: string, masked: string) => `${label}: kayıtlı değeri koru (${masked})`,
  recordedBy: 'Kaydeden',
  recordedAt: 'Kayıt zamanı',
  submit: 'Taşıma bilgisini kaydet',
  saved: 'Kaydedildi.',
  refused: 'Bilgi kabul edilmedi; kontrol edip yeniden deneyin.',
  unknown: 'Sonuç doğrulanamadı. Aynı kaydı yeniden deneyin; ikinci bir kayıt yazılmaz.',
  retry: 'Aynı kaydı yeniden dene',
  refusals: {
    logistics_dispatch_transport_empty: 'En az bir bilgi girin.',
    logistics_dispatch_transport_plate_invalid: 'Plaka yalnız harf ve rakamdan oluşur (2-15 karakter).',
    logistics_dispatch_transport_phone_invalid: 'Telefon numarası geçerli değil.',
    logistics_dispatch_transport_national_id_invalid: 'TC kimlik numarası geçerli değil.',
    logistics_dispatch_transport_identity_number_in_text: 'Plaka ve ad alanlarına TC kimlik numarası yazılamaz; numarayı kendi alanına girin.',
    logistics_dispatch_transport_name_invalid: 'Ad en çok 200 karakter olabilir.',
    logistics_dispatch_transport_note_not_draft: 'İrsaliye artık taslak değil; taşıma bilgisi değiştirilemez.',
    logistics_dispatch_transport_version_conflict: 'Bilgi başka biri tarafından değiştirilmiş; yeniden açın.',
  } as Readonly<Record<string, string>>,
} as const
