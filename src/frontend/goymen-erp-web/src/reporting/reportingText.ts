/** WP14 report centre texts (Turkish). Wire ids stay in the contract; every label lives here. */
import { CUSTOMER_RETURN_STATE_TEXT, CUSTOMER_RETURN_TEXT } from '../sales/customerReturnText'

const RETURN = CUSTOMER_RETURN_TEXT.common

/** YOL-D143: the party balance list's balance / TL figure sides (wire value → text; the export uses the same texts). */
const PARTY_BALANCE_SIDE_TEXT: Record<string, string> = {
  Debit: 'Borç',
  Credit: 'Alacak',
  Zero: 'Sıfır',
}

export const REPORTING_TEXT = {
  heading: 'Rapor merkezi',
  subject: 'raporlar',
  scope: 'Yalnız okuma yetkiniz olan raporlar listelenir. Sayılar sunucuda hesaplanır; ekran yeniden hesaplamaz.',
  open: 'Raporu aç',
  owner: 'Sahip modül',
  noReports: 'Bu şirkette açabileceğiniz rapor yok.',
  back: 'Rapor merkezine dön',
  parameters: 'Ölçütler',
  required: 'zorunlu',
  run: 'Raporu çalıştır',
  columns: 'Sütunlar',
  page: 'Sayfa',
  previous: 'Önceki sayfa',
  next: 'Sonraki sayfa',
  pageOnly: 'Özet yalnız bu sayfanın satırlarıdır; tüm raporun toplamı değildir.',
  summary: 'Özet',
  sourceStatus: 'Kaynak durumu',
  unknownCell: 'bilinmiyor',
  flagTrue: 'Evet',
  flagFalse: 'Hayır',
  generatedAt: 'Hazırlanma zamanı',
  exportCsv: 'CSV indir',
  exportXlsx: 'Excel indir',
  exportNote: 'Her indirme denetim kaydına yazılır.',
  exporting: 'Dosya hazırlanıyor…',
  exported: 'Dosya indirildi.',
  exportFailed: 'Dosya indirilemedi. Bağlantıyı kontrol edip yeniden deneyin.',
  savedViews: 'Kayıtlı görünümlerim',
  savedViewsNone: 'Bu rapor için kayıtlı görünümünüz yok.',
  savedViewName: 'Görünüm adı',
  saveView: 'Görünümü kaydet',
  updateView: 'Seçili görünümü güncelle',
  applyView: 'Uygula',
  passivateView: 'Pasifleştir',
  viewSaved: 'Görünüm kaydedildi.',
  viewPassivated: 'Görünüm pasifleştirildi.',
  viewUnknown: 'Sonuç bilinmiyor; aynı işlemi yeniden deneyin (çift kayıt oluşmaz).',
  auditorHeading: 'Denetçi paketi',
  auditorScope: 'Seçili dönem için okuyabildiğiniz bölümler salt okuma dosyası olarak paketlenir. Denetçiye sistem erişimi verilmez.',
  auditorOpen: 'Denetçi paketini hazırla',
  auditorFrom: 'Dönem başı',
  auditorTo: 'Dönem sonu',
  auditorBuild: 'Paketi indir',
  reports: {
    'stock-aging': 'Yaşlanan stok',
    otif: 'Zamanında ve tam teslim (OTIF)',
    recall: 'Geri çağırma / izlenebilirlik',
    intercompany: 'Grup içi işlem dökümü',
    'party-aging': 'Alacak / borç yaşlandırma',
    'customer-returns': 'Müşteri iadeleri',
    'receivable-aging-summary': 'Müşteri alacak yaşlandırması (para birimine göre)',
    'party-balances': 'Cari bakiye listesi',
    'ready-stock': 'Hazır stok',
    shipments: 'Sevkiyat raporu',
    'dispatch-difference': 'İrsaliye satış/alış/fark',
  } as Record<string, string>,
  /** A report's one-line note under its title (where the decision gives one). */
  descriptions: {
    'customer-returns': 'Salt okunur: tüm müşteri iadeleri görüntülenir ve dışa aktarılır. Yeni iade yalnız ilgili satış faturasının içinden başlatılır.',
    'receivable-aging-summary': 'Açık müşteri alacakları her para birimi için ayrı toplanır; para birimleri birbirine çevrilmez ve toplanmaz.',
    'party-balances': 'Salt okunur: şirketin tüm cari hesapları (hareketi olmayanlar dahil) listelenir; tüm kayıtlı hareketlerin toplam borcu, toplam alacağı ve bakiyesi her para birimi için ayrı satırdadır. Para birimleri birbirine çevrilmez ve toplanmaz. TL karşılığı yalnız bilgi amaçlıdır: kur tarihindeki TCMB döviz satış kuruyla hesaplanır, kur yoksa boş kalır.',
    'ready-stock': 'Salt okunur: stoğu olan tüm etiketler stok pozisyon ekranının aynı kuralıyla listelenir (biten etiketler listelenmez). Her etiketin altında etkin tahsisleri ayrı satırdadır; tahsisli satırlar vurgulanır ve siparişe bağlantı verir. Adet yalnız adedi kayıtlı etiketlerde gösterilir; kilogramdan adede çevrilmez.',
    shipments: 'Salt okunur: açık satış siparişlerinin her satırı için sipariş (onaylı) miktarı, sevk edilen ve kalan miktar açık sipariş raporunun aynı kuralıyla gösterilir; tamamen sevk edilen satırlar listelenmez. Hazır, siparişe ayrılan (tahsisli) stoktur ve kilogram olarak ayrı sütundadır; sipariş birimine çevrilmez.',
    'dispatch-difference': 'Salt okunur: seçilen dönemde onaylanan (iptal edilmemiş) satış irsaliyeleri ile mal kabul tarihine göre alış (mal kabul) miktarları her birim için ayrı satırda gösterilir. KG, Adet ve Metre her zaman ayrı satırdır; birimler birbirine çevrilmez ve toplanmaz. İadeler ayrı sütundadır: müşteri iadeleri onay tarihine göre (yalnız onaylı iadeler), tedarikçiye iadeler kayıt tarihine göre (stoktan çıkmış iadeler) sayılır; bekleyen ve reddedilen iadeler girmez. Satış tarafında fason teslim irsaliyeleri (karşı tarafın kendi malı; satış değildir) bu rapora girmez; fason teslimlerin iadeleri de müşteri iadesi sayılmaz. Net satış = Satış − Müşteri iadesi. Net alış = Alış − Mal kabul düzeltmesi − Tedarikçiye iade; düzeltmeler kaydedildikleri dönemde düşülür. Fark = Net alış − Net satış. Satır biriminde miktarı kayıtlı olmayan tedarikçiye iade (yalnız kg ile kaydedilmiş adet/metre satırı iadesi) birim satırlarından sonra ayrı satırda kayıtlı kg\'si ile görünür ve net alıştan düşülmez; tahminle birim çevrimi yapılmaz. Kayıtlı kg yalnız bilgi amaçlıdır ve brüttür (kg satırında miktarın kendisi, adet satırında tartılan kg): düzeltmeler ve iadeler kayıtlı kg\'den düşülmez; kg kaydı olmayan satırlar ayrıca sayılır. Siparişsiz mal kabuller henüz bu rapora dahil değildir.',
  } as Record<string, string>,
  parameterLabels: {
    asOf: 'Ölçüm tarihi', productId: 'Ürün kimliği',
    locationId: 'Lokasyon kimliği', from: 'Başlangıç', to: 'Bitiş',
    labelId: 'Etiket kimliği', direction: 'Yön',
  } as Record<string, string>,
  choiceLabels: {
    receivable: 'Alacak', payable: 'Borç', forward: 'İleri (nereye gitti)', backward: 'Geri (nereden geldi)',
  } as Record<string, string>,
  columnLabels: {
    labelCode: 'Etiket', labelId: 'Etiket kimliği', productId: 'Ürün', locationId: 'Lokasyon', heatNumber: 'Döküm no', coilNumber: 'Bobin no',
    physicalKg: 'Fiziksel kg', entryDate: 'Giriş tarihi', ageDays: 'Yaş (gün)', bucket: 'Yaş aralığı', orderNumber: 'Sipariş no', orderId: 'Sipariş',
    lineNumber: 'Satır', customerId: 'Müşteri', unitCode: 'Birim', promisedDate: 'Söz verilen termin', orderedQuantity: 'Sipariş miktarı',
    shippedByPromisedDate: 'Termine kadar sevk', shippedQuantity: 'Sevk miktarı', inFullDate: 'Tam sevk tarihi', otif: 'Zamanında ve tam', step: 'Adım',
    entryInherited: 'Giriş tarihi devralındı', partyId: 'Cari', companyAccountId: 'Cari hesap', currencyId: 'Para birimi', notDue: 'Vadesi gelmemiş',
    dueToday: 'Vadesi bugün', overdue1To30: '1-30 gün', overdue31To60: '31-60 gün', overdue61To90: '61-90 gün', overdue90Plus: '90+ gün', dueUnknown: 'Vadesi bilinmeyen',
    total: 'Toplam açık', itemCount: 'Açık kalem', dishonouredInstrument: 'Karşılıksız evrak', dishonouredAmount: 'Karşılıksız evrak tutarı',
    occurredAt: 'Zaman', quantityKg: 'Miktar kg', partyRole: 'Taraf rolü', partyCode: 'Cari kodu', partyName: 'Cari unvanı', sourceKind: 'Kaynak türü',
    sourceId: 'Kaynak', documentDate: 'Belge tarihi', documentKind: 'Belge türü', documentNumber: 'Belge no',
    counterpartyCompanyId: 'Karşı grup şirketi', initialAmount: 'İlk tutar', outstandingAmount: 'Açık tutar', status: 'Durum',
    customerDocumentNo: RETURN.customerDocumentNo, customerDocumentDate: RETURN.customerDocumentDate, originalDocumentNo: RETURN.originalInvoice,
    state: RETURN.state, lineTotalAmount: RETURN.lineTotal, isShipmentLinked: RETURN.shipmentLinked, needsReview: RETURN.needsReview,
    lineCount: RETURN.lineCount, createdAt: RETURN.createdAt, customerReturnId: 'İade kimliği',
    debitTotal: 'Toplam borç', creditTotal: 'Toplam alacak', balance: 'Bakiye', balanceSide: 'Bakiye yönü', tryEquivalent: 'TL karşılığı',
    tryEquivalentSide: 'TL karşılığı yönü', tryEquivalentState: 'TL karşılığı durumu', tryRateDay: 'Kur tarihi', calculation: 'Hesaplama',
    rowKind: 'Satır türü', allocated: 'Tahsisli', allocatedKg: 'Tahsisli kg', availableKg: 'Kullanılabilir kg', blockedKg: 'Bloklu kg',
    pieceState: 'Adet bilgisi', physicalPieces: 'Fiziksel adet', allocatedPieces: 'Tahsisli adet', availablePieces: 'Kullanılabilir adet',
    blockedPieces: 'Bloklu adet', demandKind: 'Tahsis türü', salesOrderId: 'Sipariş', salesOrderLineId: 'Sipariş satırı', allocationId: 'Tahsis kimliği',
    orderDate: 'Sipariş tarihi', requestedDeliveryDate: 'İstenen teslim tarihi', productCode: 'Ürün kodu', productName: 'Ürün adı',
    remainingQuantity: 'Kalan miktar', readyKg: 'Hazır (tahsisli) kg', readyAllocationCount: 'Tahsis sayısı', readyState: 'Hazır bilgisi',
    awaitingAcceptanceQuantity: 'Müşteri onayı bekleyen miktar', completedWithinTolerance: 'Tolerans içinde tamamlandı', measureState: 'Ölçüm durumu',
    unitKind: 'Birim türü', unitId: 'Birim kimliği', salesQuantity: 'Satış irsaliyesi miktarı', purchaseAcceptedQuantity: 'Alış (mal kabul) miktarı',
    purchaseCorrectedQuantity: 'Mal kabul düzeltmesi (geri alınan)', purchaseNetQuantity: 'Net alış miktarı (iade düşülmüş)',
    customerReturnQuantity: 'Müşteri iadesi miktarı', salesNetQuantity: 'Net satış miktarı (iade düşülmüş)', supplierReturnQuantity: 'Tedarikçiye iade miktarı',
    customerReturnLines: 'Müşteri iadesi satırı', supplierReturnLines: 'Tedarikçiye iade satırı',
    differenceQuantity: 'Fark (Net alış − Net satış)',
    salesLines: 'Satış irsaliyesi satırı', purchaseReceiptLines: 'Mal kabul satırı', purchaseCorrectionLines: 'Düzeltme satırı',
    salesRecordedKg: 'Satış kayıtlı kg (brüt)', salesKgMissingLines: "Satış kg'si kayıtlı olmayan satır", purchaseRecordedKg: 'Mal kabul kayıtlı kg (brüt)',
    purchaseKgMissingLines: "Mal kabul kg'si kayıtlı olmayan satır",
  } as Record<string, string>,
  /** Display texts of a report's wire enum cells (report id → column id → wire value → text); unknown values show as sent. */
  cellValueLabels: {
    'customer-returns': { state: CUSTOMER_RETURN_STATE_TEXT as Record<string, string> },
    'party-balances': {
      balanceSide: PARTY_BALANCE_SIDE_TEXT,
      tryEquivalentSide: PARTY_BALANCE_SIDE_TEXT,
      tryEquivalentState: {
        Calculated: 'Hesaplandı',
        Unavailable: 'Hesaplanamadı (kur tarihinde TCMB döviz satış kuru bulunamadı)',
      },
      calculation: {
        Calculated: 'Hesaplandı',
        TooManyFacts: 'Hesaplanamadı (hareket sayısı okuma sınırını aşıyor)',
      },
    },
    // YOL-D144: the ready-stock row kinds, piece states and allocation kinds (the export uses the same texts).
    'ready-stock': {
      rowKind: { Label: 'Etiket', Allocation: 'Tahsis' },
      pieceState: { NotTracked: 'Adet izlenmiyor', Tracked: 'Adet izleniyor', Incomplete: 'Adet eksik (bir kısmı kayıtlı değil)' },
      demandKind: {
        'sales.order-line': 'Satış siparişi',
        'sales.subcontract-service-order-line': 'Fason hizmet siparişi',
        'manufacturing.plan-input': 'Üretim planı girdisi',
      },
    },
    // YOL-D143: the shipment report's allocation and measurement states (the export uses the same texts).
    shipments: {
      readyState: { Allocated: 'Tahsisli stok var', None: 'Tahsisli stok yok', Unreadable: 'Okunamadı (tahsis bilgisi alınamadı)' },
      measureState: {
        Measured: 'Ölçüldü',
        PendingReapproval: 'Ölçülemedi (revizyon karşılaştırılamıyor)',
        TolerancePolicyUnavailable: 'Ölçülemedi (teslim toleransı okunamadı)',
        DeliveryAnswerInvalid: 'Ölçülemedi (sevk bilgisi okunamadı)',
      },
    },
    // YOL-D143: the dispatch matrix's unit kinds (the export uses the same texts).
    'dispatch-difference': {
      unitKind: {
        Kilogram: 'KG', Piece: 'Adet', Metre: 'Metre', Other: 'Diğer birim',
        // #1189 7875190992: the supplier returns without a quantity in their line's unit, in kilograms.
        UnmeasuredSupplierReturn: 'Birim miktarı olmayan tedarikçiye iade (kg)',
      },
    },
  } as Record<string, Record<string, Record<string, string>>>,
  /**
   * A report's text for an empty cell where "bilinmiyor" would mislead (report id → text). YOL-D143: a party balance row without a
   * currency (an account with no movement, or one not calculated) or without a TL figure is empty by design, not unknown.
   */
  emptyCellLabels: {
    'party-balances': '—',
    // YOL-D144: a label row has no order and an allocation row no label total; a kg-only label has no piece figure.
    'ready-stock': '—',
    // YOL-D143: an unmeasured line has no quantity and an unreadable allocation no figure (the state column says why).
    shipments: '—',
    // #1189 7875190992: the unmeasured supplier returns' kg row has no sales, receipt, net or difference figure.
    'dispatch-difference': '—',
  } as Record<string, string>,
  /**
   * YOL-D144: summary items a report shows as cards (report id → summary ids in card order); the rest stay a list. The values are
   * the server's; the screen only lays them out.
   */
  summaryCards: {
    'ready-stock': ['readyPhysicalKg', 'readyAllocatedKg', 'readyAvailableKg', 'readyBlockedKg',
      'readyPhysicalPieces', 'readyAllocatedPieces', 'readyAvailablePieces', 'readyBlockedPieces'],
  } as Record<string, readonly string[]>,
  /** A report whose summary is the whole report's, not the page's (report id → note shown instead of `pageOnly`). */
  summaryScope: {
    'ready-stock': 'Kartlar ve sayılar tüm raporun toplamıdır; yalnız bu sayfanın değil.',
    shipments: 'Sayılar tüm raporun toplamıdır; yalnız bu sayfanın değil. Sipariş miktarları farklı birimlerde olabileceği için toplanmaz.',
    'dispatch-difference': 'Sayılar seçilen dönemin tamamıdır; yalnız bu sayfanın değil. Farklı birimlerin miktarları toplanmaz; kayıtlı kg toplamları yalnız bilgi amaçlıdır.',
  } as Record<string, string>,
  /**
   * YOL-D144: a flag column that marks a row to highlight (report id → column and the text shown in that cell, so the mark is
   * never colour only).
   */
  rowHighlights: {
    'ready-stock': { column: 'allocated', text: 'Tahsisli' },
  } as Record<string, { readonly column: string; readonly text: string }>,
  /** YOL-D144: an identifier cell shown as a link to its record (report id → column id → link text). */
  cellLinks: {
    'ready-stock': { salesOrderId: 'Siparişi aç' },
    shipments: { orderId: 'Siparişi aç' },
  } as Record<string, Record<string, string>>,
  summaryLabels: {
    pageTotalKg: 'Sayfa toplamı kg', unknownAgeKg: 'Yaşı bilinmeyen kg', pageLines: 'Sayfadaki satır', groups: 'Cari hesap / para birimi grubu', currencies: 'Para birimi', unmeasuredLines: 'Miktarı belirlenemeyen satır', otifLines: 'Zamanında ve tam satır', otifPercent: 'OTIF oranı (%)', events: 'Hareket', labels: 'Etiket',
    customers: 'Müşteri', pageRows: 'Sayfadaki satır', accounts: 'Cari hesap', accountsNotCalculated: 'Hesaplanamayan cari hesap', windowFull: 'İz sınırı doldu', productionStatus: 'Üretim bilgisi',
    partyStatus: 'Cari bilgisi', partyNameStatus: 'Cari unvanı bilgisi',
    baseUnitPositionsNotAged: 'Yaşlandırmaya dahil edilmeyen temel birimli (adet, metre vb.) stok pozisyonu',
    readyPhysicalKg: 'Fiziksel (kg)', readyAllocatedKg: 'Tahsisli (kg)', readyAvailableKg: 'Kullanılabilir (kg)', readyBlockedKg: 'Bloklu (kg)',
    readyPhysicalPieces: 'Fiziksel (adet)', readyAllocatedPieces: 'Tahsisli (adet)', readyAvailablePieces: 'Kullanılabilir (adet)',
    readyBlockedPieces: 'Bloklu (adet)', allocatedLabels: 'Tahsisli etiket', pieceTrackedLabels: 'Adedi kayıtlı etiket (adet kartlarına dahil)',
    pieceIncompleteLabels: 'Adet bilgisi eksik etiket (adet kartlarına dahil değil)',
    baseUnitLabelsNotListed: 'Listeye alınmayan temel birimli (adet, metre vb.) stok etiketi',
    shipmentOrders: 'Açık sipariş', shipmentLines: 'Açık sipariş satırı', readyLines: 'Tahsisli stoğu olan satır',
    readyKgTotal: 'Hazır (tahsisli) toplam kg', readyUnreadableLines: 'Tahsis bilgisi okunamayan satır',
    salesNotes: 'Satış irsaliyesi (dönem)', salesLines: 'Satış irsaliyesi satırı (dönem)', purchaseReceiptLines: 'Mal kabul satırı (dönem)',
    purchaseCorrectionLines: 'Mal kabul düzeltme satırı (dönem)', salesRecordedKgTotal: 'Satış kayıtlı toplam kg (brüt, dönem)',
    salesKgMissingLines: "Satış kg'si kayıtlı olmayan satır (dönem)", purchaseRecordedKgTotal: 'Mal kabul kayıtlı toplam kg (brüt, dönem)',
    customerReturnLines: 'Müşteri iadesi satırı (dönem)', supplierReturnLines: 'Tedarikçiye iade satırı (dönem)',
    supplierReturnUnmeasuredLines: 'Birim miktarı olmayan tedarikçiye iade satırı (dönem)',
    purchaseKgMissingLines: "Mal kabul kg'si kayıtlı olmayan satır (dönem)",
  } as Record<string, string>,
  bucketPrefix: 'Yaş aralığı kg: ',
  problems: {
    reporting_parameter_required: 'Zorunlu ölçüt eksik.',
    reporting_parameter_invalid: 'Ölçüt geçersiz.',
    reporting_parameter_unknown: 'Tanınmayan ölçüt gönderildi.',
    reporting_page_invalid: 'Sayfa bilgisi geçersiz.',
    reporting_format_invalid: 'Dosya biçimi geçersiz.',
    reporting_source_not_connected: 'Bu raporun kaynağı henüz bağlı değil; sayı gösterilmez.',
    reporting_source_unavailable: 'Kaynak modül şu anda yanıt veremiyor.',
    reporting_source_window_full: 'Açık kalem sayısı okuma sınırını aştı; eksik liste bütün gibi gösterilmez.',
    reporting_source_too_many_accounts: 'Cari hesap sayısı bir raporun okuyabileceği sınırı aştı; eksik liste bütün gibi gösterilmez.',
    reporting_source_too_many_labels: 'Stoklu etiket sayısı bir raporun okuyabileceği sınırı aştı; eksik liste bütün gibi gösterilmez.',
    reporting_source_too_many_lines: 'Satır sayısı (açık sipariş satırı veya dönemin irsaliye / mal kabul satırı) bir raporun okuyabileceği sınırı aştı; eksik liste bütün gibi gösterilmez.',
    reporting_time_zone_unavailable: 'İş günü saat dilimi okunamadı.',
    reporting_saved_view_invalid: 'Görünüm bilgisi geçersiz.',
    reporting_saved_view_name_taken: 'Bu adla etkin bir görünümünüz var.',
    reporting_saved_view_limit: 'Bu rapor için görünüm sınırına ulaştınız.',
    reporting_saved_view_passive: 'Görünüm pasif.',
    reporting_version_mismatch: 'Görünüm başka bir yerde değişti; listeyi yenileyin.',
    reporting_same_key_payload_mismatch: 'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
    reporting_concurrent_change: 'Eşzamanlı değişiklik oldu; yeniden deneyin.',
    reporting_command_metadata_invalid: 'İstek bilgisi eksik.',
  } as Record<string, string>,
  problemFallback: 'İstek reddedildi.',
  forbidden: 'Bu işlem için yetkiniz yok.',
} as const
