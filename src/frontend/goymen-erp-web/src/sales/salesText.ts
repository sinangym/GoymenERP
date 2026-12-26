import { AMBIGUOUS_NUMBER_HINT } from '../ui/numberInputText'
/**
 * User-facing Sales texts. Turkish, in one place, so they stay localizable.
 */

import { UNSUPPORTED_ORDER_UNIT_CODE, UNSUPPORTED_ORDER_UNIT_TEXT } from './pieceUnitText'
import type {
  AcceptanceAxisState,
  InvoicingGate,
  LifecycleAxisState,
  OwnerlessAxis,
  OwnerlessAxisState,
  RealizationBand,
  RealizationState,
} from './orderStatus'
import type { LineTotalState, TaxState } from './orderTotals'
import type { RemainderState } from './remainderChange'
import type { DueBasis } from './headerRevision'
import { APPROVAL_STATE, COMMERCIAL_STAGE, SALES_PROBLEM_CODE, type ApprovalState, type CancellationStatus, type CommercialStage, type SalesProblemCode } from './contract'

export const ORDER_DRAFT_TEXT = {
  heading: 'Satış siparişi',
  /** Personel kullanımı (e): the new order's status beside the heading, in words. */
  statusNew: 'Taslak',
  newCustomer: 'Yeni müşteri',
  singleCompanyOnly: 'Taslak yalnız tek bir şirket seçiliyken oluşturulabilir.',
  field: {
    customer: 'Müşteri',
    businessDate: 'Sipariş tarihi',
    currency: 'Para birimi',
    requestedDeliveryDate: 'Üst termin',
    note: 'İç açıklama',
    lines: 'Sipariş satırları',
    product: 'Ürün',
    quantity: 'Miktar',
    orderUnit: 'Sipariş birimi',
    lineDeliveryDate: 'Satır termini',
    lineNote: 'Satır açıklaması',
    legacyOrderNo: 'Eski sipariş no (31 Aralık devri)',
    legacyOrderNoHelp: 'Yalnız eski sistemden devreden açık sipariş için doldurun. Girdiğiniz miktar eski siparişin SEVK EDİLMEMİŞ kısmı olmalıdır; program bunu bilemez, siparişin onayında ikinci kişi kontrol eder. Bir eski sipariş satırı aynı anda yalnız bir açık siparişe bağlanır.',
    legacyLineNo: 'Eski satır no',
    legacyOrderNoShown: 'Eski sipariş no',
    slices: 'Termin dilimleri',
    sliceQuantity: 'Dilim miktarı',
    sliceDate: 'Dilim termini',
    /** SALES-A2a: chosen from the Cari owner's contact information of the chosen account; optional. */
    deliveryAddress: 'Teslimat adresi',
    deliveryContact: 'Teslimat kişisi',
    /** UI-14: the line's own price fields, shown only with the shell's price-write control (`sales.orders.price.write`). */
    unitPrice: 'Birim fiyat',
    priceUnit: 'Fiyat birimi',
    discountPercent: 'İskonto %',
  },
  /** UI-14: the price group of a line. Texts only — every amount, the scale and the ranges are the server's (SAT-D11). */
  pricing: {
    legend: 'Fiyat',
    help: 'Siparişin para biriminde, isteğe bağlı. Ondalık basamak sınırını ve iskonto aralığını sunucu denetler; satır tutarını ve toplamı yalnız sunucu hesaplar.',
    /** Shown beside a line's price fields: a list-price reference is chosen on the saved order, not here. */
    referenceLater: 'Liste fiyatı referansı ve taban fiyat kontrolü kaydedilen siparişin fiyat revizyonunda seçilir.',
    /** SAT-D195 (EK29): the price rule of a subcontract service line, shown on a "fason" order's price fields. */
    subcontractFree:
      'Fason hizmet: fiyat listesi kullanılmaz. Fiyatı kg başına elle yazın (fiyat birimi kg); fiyat siparişin iç onayına gider, ayrıca iskonto onayı istenmez.',
  },
  /** SAT-D175/D176 (EK25): the incoming subcontract service ("fason hizmet") order flag at create. */
  subcontract: {
    toggle: 'Fason hizmet siparişi',
    help: 'Müşterinin malını biz işleriz, işçiliği faturalarız. Yalnız kalem tipi "Hizmet" olan ürün satırı eklenebilir; mal satışı ayrı, normal siparişle yapılır. İşaret sipariş açılırken verilir, sonradan değiştirilmez.',
    lockedByLines: 'Satırlarda ürün seçiliyken fason işareti değiştirilemez; önce satırlardaki ürünleri kaldırın.',
    pickerNote: 'Fason siparişte ürün listesi yalnız kalem tipi "Hizmet" olan ürünleri gösterir.',
    summary: 'Fason hizmet siparişi',
  },
  choose: 'Seçin',
  /** SALES-A2a: the empty choice of an optional reference — nothing is sent, never a default. */
  notChosen: '— seçilmedi —',
  /** SALES-A2a: the header selects' own read states (each real answer, never a guessed option). */
  references: {
    /**
     * Screen review C4: the one search-and-choose box for the customer (ui/SearchPicker). #361: the list is one page of
     * the Cari owner's list; the search and the continuation are the server's own.
     */
    accountPicker: {
      listLabel: 'Müşteriler',
      empty: 'Aramaya uyan müşteri yok.',
      loading: 'Müşteriler okunuyor…',
      count: (count: number) => `${count} müşteri listelendi`,
    },
    accountPickerHint: 'Kod ya da ada göre yazın; listeyi sunucu süzer. Ok tuşlarıyla seçip Enter ile onaylayın.',
    accountsMore: 'Daha fazla müşteri',
    accountsMoreLoading: 'Yükleniyor…',
    // Personel kullanımı (e): the reason (HTTP status) is the folded support detail, not part of the sentence.
    accountsMoreFailed: 'Sonraki müşteriler okunamadı; listelenenler yerinde kaldı.',
    accountsEnd: 'Aramaya uyan tüm müşteriler listelendi.',
    /** #1294 review N3: the new term's read failed; the last list read stays and can be searched again. */
    accountsSearchFailed: 'Aranan müşteriler okunamadı; son okunan liste gösteriliyor.',
    accountsSearchRetry: 'Aramayı yeniden dene',
    currencyIdle: 'Para birimleri sipariş tarihine göre listelenir; önce sipariş tarihini girin.',
    currencyLoading: 'Para birimleri okunuyor…',
    currencyEmpty: 'Bu sipariş tarihinde onaylı para birimi yok.',
    currencyUnavailable: (reason: string) => `Para birimleri okunamadı (${reason}).`,
    /** #1189 7657376509 item 7: why the currency was preselected; the person may change it. */
    currencyFromCustomer: 'Carinin para biriminden geldi; değiştirebilirsiniz.',
    currencyFromCompany: 'Şirket para biriminden geldi; değiştirebilirsiniz.',
    productSearch: 'Ürün ara',
    productSearchHint: 'Ürün kodu ya da adına göre; eşleştirmeyi ürün servisi yapar.',
    productSearchSubmit: 'Ürünleri getir',
    productIdle: 'Satışa uygun ürünler sipariş tarihine göre listelenir; önce sipariş tarihini girin.',
    productLoading: 'Satışa uygun ürünler okunuyor…',
    productEmpty: 'Bu aramada uygun ürün adayı dönmedi; bu sonuç tüm katalogda uygun ürün olmadığı anlamına gelmez.',
    productUnavailable: (reason: string) => `Satışa uygun ürünler okunamadı (${reason}).`,
    productWindowFull: 'İlk 25 aday gösteriliyor; aradığınız ürün yoksa kod veya adla aramayı daraltın.',
    deliveryIdle: 'Teslimat adresi ve kişisi müşteri seçildikten sonra listelenir.',
    deliveryLoading: 'Yükleniyor…',
    noAddress: 'Kayıtlı adres yok',
    noContact: 'Kayıtlı kişi yok',
    deliveryUnavailable: (reason: string) => `Cari iletişim bilgileri okunamadı (${reason}).`,
    retry: 'Tekrar dene',
    /** 409 `version_conflict` on `deliveryAddress` / `contact`: the Cari owner's item moved after the list was read (not the product sentence). */
    versionConflict: 'Cari adres/kişi kaydı siz seçtikten sonra değişti; listeyi yenileyip yeniden seçin.',
    /** Product/date read is not ready; the header stays usable while lines and submit remain withheld. */
    linesWithheld: 'Satışa uygun ürün adayları hazır olana kadar satırlar ve gönderim kapalı.',
  },
  addLine: 'Ürün ekle',
  removeLine: 'Satırı kaldır',
  addSlice: 'Termin dilimi ekle',
  removeSlice: 'Dilimi kaldır',
  unplanned: (quantity: string) => `Planlanmamış miktar: ${quantity}`,
  unplannedNote: 'Planlanmamış miktar teslim edilmiş miktar değildir.',
  save: 'Taslağı kaydet',
  errorSummary: 'Taslak gönderilmedi. Şu alanları düzeltin:',
  /**
   * The same summary while an earlier send is still unresolved. "Gönderilmedi" would be
   * true of this click and false about the draft: the earlier send may already be saved.
   */
  errorSummaryUnresolved:
    'Şu alanları düzeltin. Önceki gönderimin sonucu hâlâ bilinmiyor; taslak kaydedilmiş olabilir.',
  referencesUnavailable:
    'Cari hesabı, satışa uygun ürün, birim ve para birimi seçenekleri şu anda okunamıyor. Seçenekler olmadan taslak oluşturulamaz.',
  /** Which reference source is missing and why, from the real answers — no source is guessed. */
  /** The statuses behind `referencesMissing`, for the folded support detail. */
  referencesMissingDetail: (missing: readonly { readonly source: string; readonly reason: string }[]) =>
    missing.filter((m) => m.reason !== 'no-list-route').map((m) => `${m.source}: ${m.reason}`).join('; '),
  referencesMissing: (missing: readonly { readonly source: string; readonly reason: string }[]) =>
    'Sunulmayan kaynaklar: ' +
    missing
      .map((m) => {
        const name =
          m.source === 'accounts' ? 'cari hesapları' : m.source === 'currencies' ? 'para birimleri' : 'satışa uygun ürünler ve birimler'
        // The HTTP status of a failed read goes to the support detail (`referencesMissingDetail`), not into the sentence.
        return m.reason === 'no-list-route' ? `${name} (bu ekrana henüz bağlanmadı)` : name
      })
      .join('; ') +
    '.',
  validation: {
    customerRequired: 'Müşteriyi seçin.',
    customerNotOffered: 'Seçilen müşteri artık seçilemiyor. Listeden yeniden seçin.',
    businessDateRequired: 'Sipariş tarihini girin.',
    dateInvalid: 'Takvimde var olan bir tarih girin.',
    legacyOrderNoTooLong: 'Eski sipariş numarası en fazla 64 karakter olur.',
    legacyLineNoRequired: 'Eski siparişten devreden her satıra eski satır numarasını yazın.',
    legacyLineNoTooLong: 'Eski satır numarası en fazla 32 karakter olur.',
    legacyLineNoRepeated: 'Aynı eski satır numarası iki satıra verilemez.',
    currencyRequired: 'Para birimini seçin.',
    currencyNotOffered: 'Seçilen para birimi artık seçilebilir değil.',
    deliveryAddressNotOffered: 'Seçilen teslimat adresi bu cari hesabında artık sunulmuyor. Listeden yeniden seçin.',
    contactNotOffered: 'Seçilen teslimat kişisi bu cari hesabında artık sunulmuyor. Listeden yeniden seçin.',
    noteTooLong: 'Açıklama en fazla 4000 karakter olabilir.',
    linesRequired: 'En az bir sipariş satırı ekleyin.',
    tooManyLines: 'Bir taslakta en fazla 500 satır olabilir.',
    productRequired: 'Ürünü seçin.',
    productNotOffered: 'Seçilen ürün satışa kullanılabilir değil. Listeden yeniden seçin.',
    quantityRequired: 'Miktarı girin.',
    quantityInvalid: 'Miktar yalnız rakam ve tek ondalık ayırıcı içerebilir.',
    quantityAmbiguous:
      `Nokta binlik ayırıcı mı ondalık mı anlaşılmıyor. ${AMBIGUOUS_NUMBER_HINT}`,
    quantityNotPositive: 'Miktar sıfırdan büyük olmalı.',
    orderUnitRequired: 'Sipariş birimini seçin.',
    orderUnitNotOffered: 'Seçilen birim bu ürün için kullanılamıyor.',
    sliceDateRequired: 'Dilimin terminini girin.',
    tooManySlices: 'Bir satırda en fazla 500 termin dilimi olabilir.',
    slicesExceedOrder: 'Termin dilimlerinin toplamı satır miktarını aşıyor.',
    priceInvalid: 'Birim fiyat yalnız rakam ve tek ondalık ayırıcı içerebilir.',
    priceAmbiguous: `Nokta binlik ayırıcı mı ondalık mı anlaşılmıyor. ${AMBIGUOUS_NUMBER_HINT}`,
    priceUnitRequired: 'Birim fiyatın hangi birim için olduğunu seçin.',
    priceUnitWithoutPrice: 'Fiyat birimi seçildi ama birim fiyat boş. Fiyatı girin ya da fiyat birimini boşaltın.',
    priceUnitNotOffered: 'Seçilen fiyat birimi bu ürün için sunulmuyor.',
    discountInvalid: 'İskonto yüzdesi yalnız rakam ve tek ondalık ayırıcı içerebilir.',
    discountAmbiguous: 'Nokta binlik ayırıcı mı ondalık mı anlaşılmıyor. 12,5 biçiminde yazın.',
    discountWithoutPrice: 'İskonto için önce birim fiyatı girin.',
  },
  attempt: {
    submitting: 'Sipariş taslağı kaydediliyor…',
    unknown:
      'Kaydın sonucu alınamadı; taslak kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci sipariş oluşturmaz.',
    unknownChangedBlocked:
      'Önceki gönderimin sonucu hâlâ bilinmiyor. Değişikliklerinizi göndermeden önce önceki işlemi tekrar deneyin ya da bırakın.',
    abandoned:
      'Önceki gönderim bırakıldı ama sonucu bilinmiyor; kaydedilmiş olabilir. Siparişler listesinden kontrol edin.',
    refusedAfterUnknown:
      'Tekrar deneme reddedildi. Bu, önceki gönderimin kaydedilmediğini göstermez.',
    validation: 'Taslak kaydedilmedi. İşaretli alanları düzeltin.',
    unauthenticated: 'Oturumunuz sona erdi; taslak kaydedilmedi.',
    forbidden: 'Bu şirkette sipariş taslağı oluşturma yetkiniz yok; taslak kaydedilmedi.',
    /**
     * UI-14: a 403 answering a send that carried a price. The wire's 403 is a bare problem (no code), so the screen cannot
     * tell the create permission from the separate price-write permission — it names both, never only one.
     */
    forbiddenPriced:
      'Taslak kaydedilmedi: bu şirkette sipariş taslağı oluşturma ya da sipariş satırına fiyat yazma yetkiniz yok. Fiyat yazma yetkiniz yoksa fiyat alanlarını boşaltıp yeniden kaydedebilirsiniz.',
    notFound: 'Seçilen kayıtlardan biri bulunamadı; taslak kaydedilmedi.',
    conflict: 'İşlem mevcut kayıtla çakıştı; taslak kaydedilmedi.',
    unexpected: 'Taslak kaydedilmedi. Beklenmeyen bir yanıt alındı.',
    completed: 'Sipariş taslağı kaydedildi.',
    replayed: 'Bu işlem daha önce kaydedilmişti; aynı taslak gösteriliyor.',
    retry: 'Aynı işlemi tekrar dene',
    abandon: 'Bu işlemi bırak',
  },
  summary: {
    heading: 'Kaydetmeden önce',
    company: 'Kaydedilecek şirket',
    notPriced: 'Henüz fiyatlandırılmadı',
    /** UI-14: every line carries a typed price; the amounts are the server's. */
    pricesEntered: 'Birim fiyatlar girildi; tutarları sunucu hesaplar',
    partlyPriced: 'Bazı satırlar fiyatsız',
    priceFact: (price: string, unit: string) => `birim fiyat ${price} / ${unit}`,
    discountFact: (percent: string) => `iskonto %${percent}`,
    notApproved: 'Onaysız taslak',
    noEffects: 'Taslak kaydı onay, tahsis, stok, irsaliye, fatura veya tahsilat oluşturmaz.',
  },
} as const

/**
 * S-03: words that belong to the create page's layout only: short section names, the toggles of the optional details and what a
 * closed toggle says is already filled in. Every field label and message is ORDER_DRAFT_TEXT's.
 */
export const ORDER_CREATE_LAYOUT_TEXT = {
  list: 'Sipariş taslakları',
  openDraft: 'Taslağı aç',
  sections: { customer: 'Müşteri', order: 'Sipariş ve teslimat' },
  headerMore: 'Termin ve not',
  lineMore: 'Termin ve açıklama',
  line: (lineNo: number) => `${lineNo}. satır`,
  noteFilled: 'not var',
  lineNoteFilled: 'açıklama var',
  slicesFilled: (count: number) => `${count} termin dilimi`,
} as const

/** Messages for the stable codes in `SalesDraftFieldCodesV1`. Never parsed from `title`. */
export const PROBLEM_CODE_TEXT: Record<SalesProblemCode, string> = {
  // SAT-D540 (temporary): foreign customers wait for the invoice scenario field.
  sales_invoice_export_customer_blocked: 'Yurt dışı müşteri faturası şimdilik kesilemiyor: fatura senaryosu alanı henüz yok. Türkiye içi teslimde de geçerlidir.',
  sales_invoice_customer_country_missing: 'Cari kartında ülke bilgisi yok; müşterinin yurt dışı olup olmadığı bilinmiyor. Cari kartına ülkeli bir adres ekleyin.',
  sales_invoice_customer_country_unreadable: 'Cari kartındaki ülke bilgisi okunamadı. Cari okuma yetkinizi kontrol edip yeniden deneyin.',
  [SALES_PROBLEM_CODE.validationFailed]: 'Gönderilen bilgi geçerli değil.',
  [SALES_PROBLEM_CODE.companyMismatch]: 'Seçilen cari hesabı bu şirkete ait değil.',
  [SALES_PROBLEM_CODE.passiveCompanyAccount]: 'Seçilen cari hesabı pasif; yeni işlemde kullanılamaz.',
  [SALES_PROBLEM_CODE.unsupportedProduct]: 'Bu ürün satışa kullanılabilir değil.',
  [SALES_PROBLEM_CODE.unsupportedUnit]: 'Bu birim bu ürün için kullanılamıyor.',
  [SALES_PROBLEM_CODE.invalidQuantity]: 'Miktar geçerli değil.',
  [SALES_PROBLEM_CODE.invalidDecimalText]: 'Sayı biçimi geçerli değil.',
  [SALES_PROBLEM_CODE.sameKeyPayloadMismatch]:
    'Bu işlem daha önce farklı içerikle gönderilmiş; bu istek kaydedilmedi.',
  [SALES_PROBLEM_CODE.settingsProviderUnavailable]:
    'Birim veya para birimi ayarlarına şu anda ulaşılamıyor.',
  [SALES_PROBLEM_CODE.settingsAccessDenied]: 'Birim veya para birimi ayarlarını okuma yetkiniz yok.',
  [SALES_PROBLEM_CODE.unsupportedCurrency]: 'Bu para birimi için iş tarihinde onaylı bir para profili yok.',
  [SALES_PROBLEM_CODE.accountState]: 'Seçilen cari hesabı bu carinin değil, bu şirkette değil ya da pasif.',
  [SALES_PROBLEM_CODE.versionConflict]: 'Ürün bilgisi bu seçimden sonra değişti; ürünü yeniden seçin.',
  [SALES_PROBLEM_CODE.concurrentChange]: 'Aynı anda başka bir kayıt öne geçti; aynı gönderimi tekrar deneyin.',
  [SALES_PROBLEM_CODE.commercialNotAvailable]: 'Fiyat ve iskonto bu sürümde kaydedilmez; alanları boş bırakın.',
  [SALES_PROBLEM_CODE.ownerReferenceUnavailable]: 'Sorumlu, vade, kaynak ve paket referansları bu sürümde kaydedilmez; alanları boş bırakın.',
  [SALES_PROBLEM_CODE.ownerReferenceInvalid]:
    'Seçilen teslimat adresi ya da kişisi bu cari hesabında kayıtlı değil ya da pasif; listeden yeniden seçin.',
  [SALES_PROBLEM_CODE.commandMetadataInvalid]: 'İşlem bilgileri eksik ya da geçersiz; gönderim yapılmadı.',
  [SALES_PROBLEM_CODE.invalidCursor]: 'Liste sayfası imleci geçersiz; listeyi baştan açın.',
  [SALES_PROBLEM_CODE.stateConflict]: 'Bu işlem taslağın şu anki onay durumunda yapılamaz; taslağı yeniden açın.',
  [SALES_PROBLEM_CODE.approvalReasonTooLong]: 'Ret nedeni en fazla 4000 karakter olabilir.',
  [SALES_PROBLEM_CODE.cancellationBlocked]:
    'Siparişe bağlı kayıtlar var (tahsis ya da yükleme); iptal yapılmadı. Kayıtlar kendi ekranlarında kapatıldıktan sonra etkiyi yeniden okuyun.',
  [SALES_PROBLEM_CODE.cancellationImpactChanged]:
    'İptal etkisi siz gördükten sonra değişti; iptal yapılmadı. Güncel etkiyi yeniden okuyun.',
  [SALES_PROBLEM_CODE.revisionBlocked]:
    'Siparişe bağlı kayıtlar var (tahsis, yükleme, satın alma ya da üretim); işlem yapılmadı. Kayıtlar kendi ekranlarında kapatıldıktan sonra yeniden deneyin.',
  [SALES_PROBLEM_CODE.revisionFutureAllocationPresent]:
    'Siparişe bağlı aktif ileri tarihli tahsis (gelecek tedarik ayırması) var; başlık değiştirilmedi. Tahsis kendi ekranında kaldırıldıktan sonra yeniden deneyin.',
  [SALES_PROBLEM_CODE.forceCloseBlocked]:
    'Siparişte açık tahsis ya da sevk edilmemiş yükleme var; sipariş kapatılmadı. Bunlar kendi ekranlarında kapatıldıktan sonra etkiyi yeniden okuyun.',
  [SALES_PROBLEM_CODE.forceCloseImpactChanged]:
    'Kapatma etkisi siz gördükten sonra değişti; sipariş kapatılmadı. Güncel etkiyi yeniden okuyun.',
  [SALES_PROBLEM_CODE.orderNotReadyToClose]:
    'Sipariş kapanmaya hazır değil; kapatılmadı. Bütün durum eksenleri tamamlandığında yeniden deneyin.',
  [SALES_PROBLEM_CODE.cashConversionVehicleInTransit]:
    'Bu sipariş için yükleme talimatı verildi; talimat verilmiş sipariş peşine çevrilemez. Araç çıktıktan ya da talimat iptal edildikten sonra yeniden deneyin.',
  [SALES_PROBLEM_CODE.cashConversionVehicleStateUnavailable]:
    'Siparişin yükleme talimatı şu an okunamadı; sipariş peşine çevrilmedi. Biraz sonra yeniden deneyin.',
  [SALES_PROBLEM_CODE.cashConversionTermsUnavailable]:
    'Müşterinin çalışma şartı (peşin/vadeli) şu an okunamadı; sipariş peşine çevrilmedi. Biraz sonra yeniden deneyin.',
  [SALES_PROBLEM_CODE.legacyOrderLineTaken]:
    'Bu eski sipariş satırı başka bir açık siparişe bağlı; sipariş kaydedilmedi. Önce o siparişi iptal edin ya da numarayı düzeltin.',
  [SALES_PROBLEM_CODE.cashConversionAlreadyCash]:
    'Bu müşterinin ödeme şartı zaten peşin; sipariş peşine çevrilmedi (çevirecek bir şey yok).',
  [SALES_PROBLEM_CODE.overDeliveryNotAwaitingApproval]:
    'Bu satır artık onay bekleyen bir fazla teslim değil; fazla teslim onaylanmadı. Güncel durum gösteriliyor.',
  [SALES_PROBLEM_CODE.overDeliveryBlocked]:
    'Fazla teslim blok eşiğini aşıyor; bu fazla teslim onaylanamaz.',
  [SALES_PROBLEM_CODE.overDeliveryShippedChanged]:
    'Satırın sevk toplamı siz gördükten sonra değişti; fazla teslim onaylanmadı. Güncel toplamı okuyup yeniden onaylayın.',
  [SALES_PROBLEM_CODE.overDeliveryShipperUnverified]:
    'Sevki kimin yaptığı Lojistik kaydından okunamıyor; sevki yapanın kendi fazla teslimini onaylamaması kuralı ' +
    'doğrulanamadığı için onay verilmedi.',
  [SALES_PROBLEM_CODE.overDeliverySelfApproval]:
    'Bu satırın sevkini siz yaptınız; kendi fazla tesliminizi onaylayamazsınız. Başka bir yetkili onaylamalı.',
  [SALES_PROBLEM_CODE.lineClosureNotApplicable]:
    'Bu satırda kapatılacak bir eksik yok (eksik sevk yok, hiç sevk yapılmamış ya da satır zaten kapatılmış); satır kapatılmadı.',
  [SALES_PROBLEM_CODE.lineClosureBlocked]:
    'Eksik, teslim toleransının blok bandında; bu satır eksik kapatılamaz (blok bandında kapatma yapılmaz).',
  [SALES_PROBLEM_CODE.lineClosureShippedChanged]:
    'Satırın sevk toplamı siz gördükten sonra değişti; satır kapatılmadı. Güncel toplamı okuyup yeniden deneyin.',
  [SALES_PROBLEM_CODE.lineClosureShipperUnverified]:
    'Sevki kimin yaptığı Lojistik kaydından okunamıyor; sevki yapanın kendi satırını kapatmaması kuralı ' +
    'doğrulanamadığı için satır kapatılmadı.',
  [SALES_PROBLEM_CODE.lineClosureSelfClosure]:
    'Bu satırın sevkini siz yaptınız; kendi satırınızı kapatamazsınız. Başka bir yetkili kapatmalı.',
  [SALES_PROBLEM_CODE.lineClosureOpenCommitments]:
    'Satırda sevk edilmemiş yükleme ya da açık stok tahsisi var; satır kapatılmadı. Bunlar kendi ekranlarında kapatıldıktan ' +
    'sonra yeniden deneyin.',
  [SALES_PROBLEM_CODE.sourcePlanSumMismatch]:
    'Üretim, satın alma ve fason toplamı; satırın kalan miktarından stok kısmı düşüldükten sonra kalana eşit değil. Plan kaydedilmedi.',
  [SALES_PROBLEM_CODE.sourcePlanUnitUnsupported]:
    'Bu satırın birimi için kaynak planı henüz kaydedilemiyor (yalnız kilogram); birim dönüşümü kararı bekleniyor.',
  [SALES_PROBLEM_CODE.sourcePlanLineLocked]:
    'Satır teslim edilmiş, kapatılmış ya da sipariş bu durumda planlanamıyor; plan kaydedilmedi.',
  [SALES_PROBLEM_CODE.sourcePlanLinkedSupplyUnconfirmed]:
    'Siparişe bağlı açık bir üretim ya da satın alma belgesi var; uyarıyı onaylamadan plan kaydedilmez.',
  [SALES_PROBLEM_CODE.businessDateBeforeBusinessDay]:
    'Sipariş tarihi bugünden önce olamaz; bugünü ya da ileri bir tarihi seçin. Bugün, sunucunun İstanbul saatine göre iş günüdür.',
  [SALES_PROBLEM_CODE.invoiceMatchRequired]:
    'Resmî e-fatura eşleşmesi kaydedilmeden fatura kesinleştirilemez.',
  [SALES_PROBLEM_CODE.invoiceMatchSourceProofRequired]: 'Resmî fatura tarihi ve onaylı kaynak kanıtı eksik; bu eşleşmeyle kesinleştirme yapılamaz.',
  [SALES_PROBLEM_CODE.invoiceMatchDifferenceOpen]:
    'Resmî e-fatura ile ERP tutarı arasında fark açıkken fatura kesinleştirilemez.',
  [SALES_PROBLEM_CODE.invoiceInstalmentFunctionalInvalid]:
    'Sunucu vade taksitlerinin TL karşılığını doğrulayamadı; fatura kesinleştirilmedi.',
  [SALES_PROBLEM_CODE.companyContextInvalid]:
    'İstekteki şirket bağlamı geçerli değil; işlem yapılmadı. Şirket seçimini kontrol edip yeniden deneyin.',
  [SALES_PROBLEM_CODE.correlationMetadataInvalid]:
    'İstekteki izleme bilgisi geçerli değil; işlem yapılmadı.',
  [SALES_PROBLEM_CODE.kilogramsPerUnitUnavailable]:
    'Adetli satırın ürün kartında teorik kg/adet kaynağı yok (ölçü, ağırlık tablosu ya da yoğunluk eksik); sipariş onaylanmadı. '
    + 'Kartı tamamlayıp yeniden onaylayın.',
}

export function problemCodeText(code: string | null): string | null {
  if (code === null) return null
  if (code === UNSUPPORTED_ORDER_UNIT_CODE) return UNSUPPORTED_ORDER_UNIT_TEXT
  return Object.hasOwn(PROBLEM_CODE_TEXT, code) ? PROBLEM_CODE_TEXT[code as SalesProblemCode] : null
}

/**
 * UI-14: the line-price rule codes the create answers on `lines[i].unitPrice` / `priceUnitId` / `discountPercent` (or on
 * `draft` when the domain refuses). The same codes as the commercial revision; the texts describe the server's rule.
 */
const CREATE_PRICE_FIELD_TEXT: Readonly<Record<string, string>> = {
  // SAT-D195 (EK29): a subcontract service is priced and sold per kg, never from the price list.
  sales_subcontract_unit_not_kilogram: 'Fason hizmet satırının birimi ve fiyat birimi kg olmalıdır; fiyat kg başına yazılır.',
  sales_subcontract_price_list_not_used: 'Fason hizmet satırında fiyat listesi kullanılmaz; fiyatı kg başına elle yazın.',
  // SAT-D176 (EK25): a subcontract service order's line must be a service product (the Product owner's item type).
  sales_subcontract_line_not_service:
    'Fason hizmet siparişinde yalnız kalem tipi "Hizmet" olan ürün seçilebilir; mal satışı ayrı, normal siparişle yapılır.',
  sales_price_scale_exceeded: 'Birim fiyat para biriminin onaylı ondalık basamak sayısını aşıyor; fiyat yuvarlanmaz.',
  sales_price_unit_unsupported: 'Fiyat birimi ürünün stok, satış ya da sipariş birimi olmalı.',
  // SAT-D541 guard: until the kg-priced piece order lands, a price is written in the line's own order unit.
  sales_price_unit_not_order_unit: 'Fiyat birimi satırın sipariş birimiyle aynı olmalı; başka birimde fiyat henüz desteklenmiyor.',
  sales_price_unit_pairing: 'Birim fiyat ve fiyat birimi birlikte verilir.',
  // YOL-D259 (A8): the old order / line numbers of an order carried over from the old system.
  sales_legacy_order_no_invalid: 'Eski sipariş numarası boş olamaz ve en fazla 64 karakter olur.',
  sales_legacy_line_no_invalid: 'Eski siparişten devreden her satır farklı bir eski satır numarası taşır (en fazla 32 karakter).',
  sales_legacy_order_line_taken: 'Bu eski sipariş satırı başka bir açık siparişe bağlı; sipariş kaydedilmedi. Önce o siparişi iptal edin ya da numarayı düzeltin.',
  sales_discount_out_of_range: 'İskonto yüzdesi 0 ile 100 arasında olmalıdır.',
  sales_discount_without_price: 'İskonto için birim fiyat gerekir.',
}

/**
 * SAT-D211 (EK36): a quantity, price or header revision refused because the customer-rejected revision's removed lines wait to be
 * reinstated (422 `sales_revision_reinstatement_pending`); the way forward is the line revision's empty request.
 */
export const REINSTATEMENT_PENDING_CODE = 'sales_revision_reinstatement_pending'
export const REINSTATEMENT_PENDING_TEXT =
  'Müşterinin reddettiği revizyonda çıkarılan satır geri gelmeden miktar, fiyat ya da başlık revizyonu yapılamaz. Önce "Satır revizyonu" ile (satır değiştirmeden) yeni revizyonu açın; satır geri gelir.'
export const reinstatementPendingText = (errors: readonly { readonly code: string }[]): string =>
  errors.some((error) => error.code === REINSTATEMENT_PENDING_CODE) ? REINSTATEMENT_PENDING_TEXT : ''

/** A server field error's text on the create form: the stable problem codes first, then the line-price rule codes. */
export function createFieldErrorText(code: string | null): string | null {
  const known = problemCodeText(code)
  if (known !== null || code === null) return known
  if (Object.hasOwn(CREATE_PRICE_FIELD_TEXT, code)) return CREATE_PRICE_FIELD_TEXT[code]
  return Object.hasOwn(LINE_PRICING_TEXT.fieldError, code) ? LINE_PRICING_TEXT.fieldError[code] : null
}

/** SALES-A1: the internal approval axis, one label per `InternalApprovalState`. */
export const APPROVAL_STATE_TEXT: Record<ApprovalState, string> = {
  [APPROVAL_STATE.preparing]: 'Hazırlanıyor',
  [APPROVAL_STATE.pendingApproval]: 'Onay bekliyor',
  [APPROVAL_STATE.approved]: 'Onaylı',
  [APPROVAL_STATE.rejected]: 'Reddedildi',
  [APPROVAL_STATE.withdrawn]: 'Geri çekildi',
}

export const COMMERCIAL_STAGE_TEXT: Record<CommercialStage, string> = {
  [COMMERCIAL_STAGE.quote]: 'Teklif',
  [COMMERCIAL_STAGE.order]: 'Sipariş',
  [COMMERCIAL_STAGE.unavailable]: 'Aşama bilgisi kullanılamıyor',
}

export const ORDER_LIST_TEXT = {
  /** SAT-D175 (EK25): the list's short mark of an incoming subcontract service ("fason hizmet") order. */
  subcontract: 'Fason',
  heading: 'Satış siparişleri',
  newDraft: 'Yeni taslak',
  /** KLN-D117: the list was opened from a stock label row to allocate that label. */
  allocationLabelContext: (labelCode: string) =>
    `${labelCode} etiketini tahsis etmek için onaylı bir sipariş açın; siparişin tahsis bölümünde etiket kodu aranmaya hazır gelir.`,
  caption: 'Seçili şirketteki satış siparişleri ve taslakları, en yeni önce',
  documentNo: 'Belge no',
  /** The record-bound Cari, as the Cari owner publishes it for this Sales record. */
  party: 'Cari',
  businessDate: 'Sipariş tarihi',
  commercialStage: 'Ticari aşama',
  state: 'İç onay',
  filter: 'İç onay durumu',
  filterAll: 'Tümü',
  revision: 'Revizyon',
  lineCount: 'Satır',
  createdAt: 'Oluşturulma',
  loadMore: 'Daha fazla göster',
  loadingMore: 'Yükleniyor…',
  end: 'Listenin sonu.',
  nextPageFailed: 'Sonraki sayfa alınamadı. Gösterilen satırlar geçerli.',
  stateSubject: 'sipariş taslakları',
} as const

export const ORDER_DETAIL_TEXT = {
  pageLabel: 'Satış siparişi',
  stateSubject: 'satış siparişi',
  backToList: 'Sipariş taslakları',
  commercialStage: 'Ticari aşama',
  state: 'Durum',
  stateDraft: 'Taslak',
  /** DEC-SAL-005: the lifecycle of an approved order cancelled after its impact preview. */
  stateCancelled: 'İptal edildi',
  stateClosed: 'Kapalı',
  /** SALES-A1: the approval facts and the commands on the detail. */
  approval: {
    heading: 'İç onay',
    state: 'İç onay durumu',
    submittedBy: 'Onaya gönderen',
    submittedAt: 'Gönderim zamanı',
    decidedBy: 'Karar veren',
    decidedAt: 'Karar zamanı',
    rejectionReason: 'Ret nedeni',
    customerAcceptance: 'Müşteri kabulü',
    customerAcceptanceLegacy: 'Bu sipariş için ayrıca aranmıyor',
    customerAcceptancePending: 'Güncel revizyon için bekleniyor',
    customerAcceptanceRecorded: 'Güncel revizyon kabul edildi',
    customerAcceptedBy: 'Müşteri kabulünü kaydeden',
    customerAcceptedAt: 'Müşteri kabul zamanı',
    recordCustomerAcceptance: 'Müşteri kabulünü kaydet',
    // SAT-D115 (EK14): the customer rejects the revision awaiting its acceptance; nothing is deleted.
    customerRejected: 'Güncel revizyon müşteri tarafından reddedildi',
    recordCustomerRejection: 'Müşteri reddini kaydet',
    customerRejectionReasonLabel: 'Müşteri ret gerekçesi (zorunlu)',
    customerRejectionReasonRequired: 'Müşteri reddi için gerekçe yazın; gerekçesiz ret kaydedilmez.',
    customerRejectedBy: 'Müşteri reddini kaydeden',
    customerRejectedAt: 'Müşteri ret zamanı',
    customerRejectionReason: 'Müşteri ret gerekçesi',
    customerRejectionNote: (accepted: string) =>
      `Müşteri bu revizyonu reddetti. Sevkiyat ve fatura müşterinin kabul ettiği son revizyonla (${accepted}; miktar ve fiyat) ` +
      'sürer. Reddedilen revizyon kayıtta kalır, silinmez; değişiklik gerekiyorsa yeni bir revizyon açılır.',
    customerRejectionHint:
      'Müşteri yeni revizyonu kabul etmiyorsa reddi gerekçesiyle kaydedin; sipariş müşterinin kabul ettiği son revizyonla devam eder.',
    notYet: 'Henüz yok',
    /** MOD-08: beside the name of a person who is no longer an active member of the record's company. */
    formerMember: 'artık bu şirkette aktif değil',
    noReason: 'Neden belirtilmedi',
    // DEC-SAL-001/005, Business 5737989917 item 4: the linked effects are read from their owners, never assumed.
    // Allocation is Inventory's server truth; a count is shown only after a successful read, never a default 0.
    linkedEffects: {
      heading: 'Bağlı etkiler',
      allocationTitle: 'Fiziksel tahsis (Stok)',
      allocationNoAccess: 'Tahsis etkisi bu yetkiyle okunamıyor; stok tahsis yetkisi gerekir. Sayı gösterilmedi.',
      noLines: 'Taslakta satır yok; bağlı tahsis okunacak satır bulunmuyor.',
      lineLabel: (lineNo: number) => `Satır ${lineNo}`,
      loading: 'okunuyor…',
      active: (count: number) => `aktif tahsis ${count}`,
      activeAtLeast: (count: number) =>
        `en az ${count} aktif tahsis (sunucu yalnız ilk 100 kaydı döndürdü; tam sayı okunamadı)`,
      forbidden: 'tahsis okuma yetkisi yok; sayı gösterilmedi',
      unavailable: 'tahsis şu anda okunamıyor; sayı gösterilmedi',
      malformed: 'tahsis yanıtı doğrulanamadı; sayı gösterilmedi',
      retry: 'Tekrar oku',
      loadingTitle: 'Yükleme talimatı (Lojistik)',
      /** Shown only where the page has no bound company: nothing is read there. */
      loadingNotReadable: 'Yükleme bilgisi bu bağlamda okunamıyor. Sayı gösterilmedi.',
      loadingNoLines: 'Taslakta satır yok; yükleme bilgisi okunacak satır bulunmuyor.',
      loadingReading: 'Yükleme bilgisi okunuyor…',
      loadingCaption: 'Satır bazında yükleme ilerlemesi',
      loadingNote: 'Miktarlar her satırın kendi sipariş birimindedir; Lojistik kayıtlarından okunur, dönüştürülmez.',
      loadingLine: 'Satır',
      loadingOrdered: 'Sipariş',
      loadingInstructed: 'Talimat',
      loadingLoaded: 'Yüklendi',
      loadingShipped: 'Sevk edildi',
      loadingDelivered: 'Teslim edildi',
      loadingForbidden: 'Yükleme bilgisini okuma yetkisi yok; sayı gösterilmedi.',
      loadingNotFound: 'Sipariş bu şirkette bulunamadı; yükleme bilgisi gösterilmedi.',
      loadingUnavailable: 'Yükleme bilgisi şu anda okunamıyor; sayı gösterilmedi.',
      loadingMalformed: 'Yükleme yanıtı bu siparişle doğrulanamadı; sayı gösterilmedi.',
    },
    approvedNote: 'Onaylı siparişin satırları doğrudan değişmez; değişiklik yeni bir revizyonla yapılır ve yeniden onaya gider.',
    rejectedNote: 'Reddedilen sipariş düzeltilip yeniden onaya gönderilebilir.',
    /** SAT-D103 / SAT-D104 / SAT-D111 (EK13): a newer revision of an approved order waits for its decision. */
    reapprovalNote: (lastApproved: string) =>
      `Yeni revizyon onay bekliyor. Bu sürede fiziksel sevkiyat son onaylı revizyonla (${lastApproved}) sürer: artan miktar ` +
      'ancak onaydan sonra sevk edilir, azaltılan miktarda sevk yeni miktarda durur. Siparişin faturası onay gelene kadar ' +
      'bekler. Yeni değerler onaydan önce Lojistik, Stok ve faturaya gitmez. İstisnalar: müşteri onayı gereken siparişte ' +
      'son onaylı revizyon müşteri tarafından onaylanmamışsa sevk edilmez; yeni revizyonda eklenen satırlar onaydan önce sevk edilmez.',
    reapprovalRejectedNote: (lastApproved: string) =>
      `Revizyon reddedildi. Sevkiyat ve fatura son onaylı revizyonla (${lastApproved}; miktar ve fiyat) sürer. Revizyon ` +
      'düzeltilip yeniden onaya gönderilebilir; yeniden düzenlenen azaltmada sevk yeni miktarda durur. Müşteri onayı ' +
      'gereken siparişte son onaylı revizyon müşteri tarafından onaylanmamışsa sevk ve fatura beklemede kalır.',
    /** SAT-D111 / SAT-D112: the submission / approval of a revised order measures the quantities against Logistics again. */
    belowShipped: 'Bir satırın sipariş miktarı Lojistik\'te sevk edilmiş miktarın altında; miktar sevk edilenin altına inemez.',
    belowLoaded:
      'Bir satırın sipariş miktarı Lojistik\'te yüklenmiş miktarın altında; önce miktar revize edilmeli ya da yükleme düzeltilmelidir.',
    /** B2c-3: a service line below (or a removed one holding) its active invoiced quantity. */
    belowInvoiced: 'Bir hizmet satırının sipariş miktarı faturalanmış miktarın altında ya da faturalı hizmet satırı çıkarılmış; faturalanmış miktarın altına inilmez.',
    /** SAT-D123 (EK18): the approval refuses an order without due terms. */
    dueTermsRequired: 'Siparişin vadesi girilmemiş; vade girilmeden sipariş onaylanamaz. Vadeyi "Başlığı revize et" ile girin.',
    /** Soru 11: the server names the first line without a unit price (its position on the order). */
    linePriceRequired: (position: number | null) =>
      `${position === null ? 'Bir satırın' : `${position}. satırın`} birim fiyatı girilmemiş; fiyatı boş satır varken sipariş onaya gönderilemez. Fiyatı "Fiyat revizyonu" ile girin.`,
    /** SAT-D201 (EK31). */
    subcontractPriceRequired:
      'Fason siparişte kg fiyatı girilmemiş hizmet satırı var; sipariş onaya gönderilemez. Fiyatı "Fiyat revizyonu" ile kg başına girin.',
    /** SAT-D167 / SAT-D219: a line this revision removed got a link after the revision was recorded (409 `sales_revision_blocked`). */
    lineShipped:
      'Bu revizyonda çıkarılan bir satıra sonradan tahsis ya da yükleme bağlanmış; işlem yapılmadı. Bağ kendi ekranında kapatıldıktan sonra yeniden deneyin.',
    lineLinked:
      'Bu revizyonda çıkarılan bir satıra sonradan açık satın alma ya da üretim bağlanmış; işlem yapılmadı. Bağ satın alma/üretim tarafında kapatılsın ya da çözülsün, sonra yeniden deneyin.',
    submit: 'Onaya gönder',
    approve: 'Onayla',
    reject: 'Reddet',
    reasonLabel: 'Ret nedeni (isteğe bağlı)',
    // D2 (Sinan 5749046401): the creator's own withdrawal — its own command and trail, nothing deleted.
    withdraw: 'Geri çek',
    withdrawReasonLabel: 'Geri çekme nedeni (isteğe bağlı)',
    withdrawnBy: 'Geri çeken',
    withdrawnAt: 'Geri çekme zamanı',
    withdrawalReason: 'Geri çekme nedeni',
    withdrawnNote: 'Geri çekilen taslak kapalıdır; kayıt ve satırlar silinmez. Yeni sipariş yeni bir taslakla açılır.',
    // D2: the order one PREPARED is decided by someone else; the server refuses regardless of this screen.
    ownDecisionNote: 'Kendi hazırladığınız taslağı onaylayamaz veya reddedemezsiniz; karar başka bir yetkiliye aittir.',
    submitting: 'İşlem gönderiliyor…',
    unknown:
      'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci bir geçiş oluşturmaz.',
    refusedAfterUnknown: 'Tekrar deneme reddedildi. Bu, önceki gönderimin uygulanmadığını göstermez.',
    unauthenticated: 'Oturumunuz sona erdi; işlem uygulanmadı.',
    forbidden: 'Bu şirkette bu işlem için yetkiniz yok; işlem uygulanmadı.',
    notFound: 'Taslak bulunamadı; işlem uygulanmadı.',
    conflict: 'İşlem taslağın güncel durumuyla çakıştı; taslak yeniden okundu.',
    /** SALES-A1 409 `version_conflict` on a command: the DRAFT moved after this screen read it (not the S-03 product-version sentence). */
    versionConflict: 'Taslak siz okuduktan sonra değişti; güncel durum gösteriliyor.',
    validation: 'İşlem uygulanmadı; gönderilen bilgi geçerli değil.',
    unexpected: 'İşlem uygulanmadı. Beklenmeyen bir yanıt alındı.',
    completed: 'İşlem kaydedildi.',
    replayed: 'Bu işlem daha önce kaydedilmişti; güncel durum gösteriliyor.',
    retry: 'Aynı işlemi tekrar dene',
    abandon: 'Bu işlemi bırak',
  },
  priceRevision: {
    heading: 'Fiyat ve iskonto revizyonu',
    description: 'Her satırın fiyatını ve iskonto yüzdesini birlikte kaydedin. Boş fiyat ücretsiz anlamına gelmez.',
    approvedWarning:
      'Onaylı fiyat değişikliği önceki onayı silmez; eski revizyon arşivlenir ve sipariş yeniden onaya girer. Yeniden onay ' +
      'sürerken sevkiyat son onaylı revizyonla sürer, fatura onayı bekler; reddedilirse son onaylı fiyatla faturalanır.',
    withheld: 'Fiyatları görme yetkisi olmadan mevcut ticari değerler güvenle değiştirilemez.',
    stateUnavailable: 'Onay bekleyen, geri çekilmiş veya iptal edilmiş siparişte fiyat revizyonu yapılamaz.',
    pricingUnavailable: 'Güncel satır fiyatları eksiksiz okunmadan yeni fiyat revizyonu kaydedilemez.',
    unitPrice: 'Birim fiyat',
    priceUnit: 'Fiyat birimi',
    discount: 'İskonto %',
    orderUnit: 'Sipariş birimi',
    currentPriceUnit: 'Mevcut fiyat birimi',
    submit: 'Fiyat ve iskontoyu kaydet',
    submitting: 'Fiyat revizyonu gönderiliyor…',
    unknown: 'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
    completed: 'Fiyat revizyonu kaydedildi.',
    replayed: 'Bu fiyat revizyonu daha önce kaydedilmişti; güncel sipariş gösteriliyor.',
    retry: 'Aynı revizyonu tekrar dene',
    abandon: 'Bu denemeyi bırak',
    unauthenticated: 'Oturumunuz sona erdi; fiyat revizyonu uygulanmadı.',
    forbidden: 'Bu şirkette fiyat yazma yetkiniz yok; işlem uygulanmadı.',
    notFound: 'Sipariş taslağı bulunamadı; işlem uygulanmadı.',
    conflict: 'Sipariş siz çalışırken değişti; güncel kayıt yeniden okunuyor.',
    versionConflict: 'Kayıt sürümü değişti; güncel değerleri yeniden inceleyin.',
    validation: 'Fiyat revizyonu uygulanmadı; satır değerlerini kontrol edin.',
    unexpected: 'Fiyat revizyonu uygulanmadı. Beklenmeyen bir yanıt alındı.',
    localError: (lineNo: number, reason: 'discount-without-price' | 'price-unit-required' | 'tax-situation-required' | 'tax-reason-required') =>
      reason === 'discount-without-price'
        ? `${lineNo}. satırda iskonto için birim fiyat gerekir.`
        : reason === 'price-unit-required'
          ? `${lineNo}. satırda birim fiyat için fiyat birimi gerekir.`
          : `${lineNo}. satır: ${ORDER_TAX_TEXT.buildError[reason]}`,
  },
  /** DEC-SAL-002 / AT-023: the quantity revision ("Revizyon oluştur"). Texts only; the rules are the server's. */
  quantityRevision: {
    heading: 'Revizyon oluştur',
    open: 'Revizyon oluştur',
    close: 'Revizyondan vazgeç',
    description:
      'Satır miktarlarını ya da istenen sertifikayı gerekçeyle değiştirin. Birim, ürün, fiyat ve termin dilimleri bu revizyonda değişmez; yeni miktar planlanan dilimlerin toplamından küçük olamaz.',
    // SAT-D556: the stored request beside a changed choice (the approved revision keeps it until the new one is approved).
    certificateWas: (stored: string) => `Kayıtlı sertifika talebi: ${stored}. Yeni seçim revizyon onaylanınca geçerli olur.`,
    approvedWarning:
      'Onaylı siparişte miktar değişikliği önceki onayı silmez; mevcut revizyon gerekçesiyle arşivlenir ve sipariş yeni revizyonla ' +
      'yeniden onaya girer. Onay beklerken sevkiyat son onaylı miktara kadar sürer: artış ancak onaydan sonra sevk edilir, ' +
      'azaltmada sevk yeni miktarda durur; reddedilirse son onaylı miktar geçerli kalır. Fatura onay gelene kadar bekler.',
    linkedWarning:
      'Bağlı tahsis ya da yükleme talimatı revizyonu engellemez. Yeni miktar sevk edilmiş miktarın, azaltmada yüklenmiş ' +
      'miktarın altına inemez. Azaltılan miktarın üstünde kalan aktif tahsis Stok ekranında düzenlenir; Satış tahsisi serbest bırakmaz.',
    stateUnavailable: 'Onay bekleyen, geri çekilmiş veya iptal edilmiş siparişte miktar revizyonu yapılamaz.',
    quantity: (unitId: string) => `Yeni miktar (sipariş birimi ${unitId})`,
    current: (quantity: string) => `Mevcut: ${quantity}`,
    reason: 'Revizyon gerekçesi',
    reasonHint: 'Zorunlu; en fazla 4000 karakter.',
    submit: 'Revizyonu kaydet',
    submitting: 'Miktar revizyonu gönderiliyor…',
    unknown: 'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
    completed: 'Miktar revizyonu kaydedildi. Sipariş yeniden onaya gönderilmelidir.',
    completedUnapproved: 'Miktar revizyonu kaydedildi.',
    replayed: 'Bu miktar revizyonu daha önce kaydedilmişti; güncel sipariş gösteriliyor.',
    retry: 'Aynı revizyonu tekrar dene',
    abandon: 'Bu denemeyi bırak',
    unauthenticated: 'Oturumunuz sona erdi; miktar revizyonu uygulanmadı.',
    forbidden: 'Bu şirkette miktar revizyonu yetkiniz yok; işlem uygulanmadı.',
    notFound: 'Sipariş taslağı bulunamadı; işlem uygulanmadı.',
    conflict: 'Miktar revizyonu uygulanmadı; güncel kayıt yeniden okunuyor.',
    versionConflict: 'Kayıt sürümü değişti; güncel miktarları yeniden inceleyin.',
    validation: 'Miktar revizyonu uygulanmadı; satır miktarlarını ve gerekçeyi kontrol edin.',
    unavailable: 'Bağlı kayıt sahiplerine (stok, sevkiyat) şu anda ulaşılamıyor; miktar değiştirilmedi. Daha sonra tekrar deneyin.',
    unexpected: 'Miktar revizyonu uygulanmadı. Beklenmeyen bir yanıt alındı.',
    /** SAT-D104 (and the fail-closed SAT-D111 reading): the line floor refusals on `lines[i].quantity`. */
    belowShipped: (lineNo: number | null) =>
      `${lineNo === null ? 'Bir' : `${lineNo}.`} satırda yeni miktar sevk edilmiş miktarın altında; sevk edilmiş miktarın altına inilmez.`,
    belowLoaded: (lineNo: number | null) =>
      `${lineNo === null ? 'Bir' : `${lineNo}.`} satırda yeni miktar yüklenmiş miktarın altında; önce Lojistik ekranında yükleme düzeltilmelidir.`,
    /** B2c-3: a service line is never revised below what active invoices hold of it. */
    belowInvoiced: (lineNo: number | null) =>
      `${lineNo === null ? 'Bir' : `${lineNo}.`} hizmet satırında yeni miktar faturalanmış miktarın altında; faturalanmış miktarın altına inilmez.`,
    blockedSource: (source: string) =>
      source === 'inventory.active-allocations' ? 'Aktif stok tahsisi var.'
        : source === 'logistics.loading-without-dispatch-note' ? 'Yükleme talimatı satırı var.'
          : `Bağlı kayıt: ${source}`,
    localError: (lineNo: number | null, reason: 'reason-required' | 'quantity-format' | 'no-change') =>
      reason === 'reason-required' ? 'Revizyon gerekçesi zorunludur.'
        : reason === 'no-change' ? 'Hiçbir satırın miktarı değişmedi; onay boşuna düşürülmez.'
          : `${lineNo ?? ''}. satırın miktarı sıfırdan büyük, noktayla yazılmış bir sayı olmalıdır.`,
  },
  /**
   * SAT-D167 (EK24): the line revision — add a line, remove an unshipped line (it goes passive), change an unshipped line's
   * product. Texts only; every rule is the server's.
   */
  lineRevision: {
    heading: 'Satır revizyonu',
    legacyAddedLineNote:
      'Bu sipariş eski sistemden devraldı. Burada eklediğiniz yeni satıra eski satır numarası girilemez; eski numara yalnız siparişin ilk kaydındaki satırlarda tutulur.',
    legacyRemovedLineNote: "Silinen satırın eski satır no'su sipariş kapanana kadar tutulur.",
    open: 'Satır ekle / çıkar / ürün değiştir',
    close: 'Satır revizyonundan vazgeç',
    description:
      'Siparişe yeni satır ekleyin, sevk edilmemiş bir satırı çıkarın ya da sevk edilmemiş bir satırın ürününü değiştirin. ' +
      'Çıkarılan satır silinmez, pasif olur; tutar, risk ve sevkiyatın dışında kalır (çıkarma onay beklerken sevk edilmez; reddedilirse satır geri gelir ve son onaylı revizyonla sevk edilir). Vergi, satırın ürününe göre Ayarlar listelerinden belirlenir.',
    approvedWarning:
      'Onaylı siparişte satır değişikliği mevcut revizyonu gerekçesiyle arşivler; sipariş yeni revizyonla iç onaya, gerekiyorsa yeniden müşteri kabulüne girer.',
    linkedWarning:
      'Stok tahsisi ya da yükleme talimatı olan (sevki başlamış) ya da açık satın alma siparişi / üretim emri bağlı satır çıkarılamaz ve ürünü değiştirilemez.',
    reinstatementNote:
      'Müşteri, çıkarılan satır(lar) içeren revizyonu reddetti. Satır değiştirmeden gönderirseniz yeni revizyon açılır ve çıkarılan satır(lar) geri gelir; miktar, fiyat ve başlık revizyonu bundan sonra yapılır.',
    subcontractNote: 'Fason hizmet siparişinde yalnız "Hizmet" kalemli ürün eklenir; birim ve fiyat birimi kg, fiyat kg başına elle yazılır.',
    stateUnavailable: 'Onay bekleyen, geri çekilmiş, iptal edilmiş veya kapanmış siparişte satır revizyonu yapılamaz.',
    revisionDay: (day: string) => `Yeni satırın ürünü, birimi ve vergisi revizyon gününün (${day}) değerleriyle okunur; mevcut satırlar değişmez.`,
    action: 'Bu satır',
    actions: { keep: 'Değişmesin', remove: 'Satırı çıkar (pasif)', replace: 'Ürününü değiştir' } as const,
    replacementHeading: 'Yerine gelecek satır',
    addedHeading: (n: number) => `Yeni satır +${n}`,
    addLine: 'Yeni satır ekle',
    removeAdded: 'Bu yeni satırı kaldır',
    noAdded: 'Henüz yeni satır eklenmedi.',
    product: 'Ürün',
    productChoose: 'Ürün seçin',
    productSearch: 'Ürün ara',
    productSearchSubmit: 'Ara',
    productsLoading: 'Ürün listesi okunuyor…',
    productsUnavailable: 'Ürün listesi okunamadı; yeni satır ve ürün değişikliği şu anda yapılamaz.',
    productsRetry: 'Ürün listesini yeniden oku',
    productsEmpty: 'Bu tarih için satılabilir ürün listelenmiyor.',
    unit: 'Sipariş birimi',
    unitChoose: 'Birim seçin',
    quantity: 'Miktar',
    unitPrice: 'Birim fiyat (boş bırakılabilir)',
    priceUnit: 'Fiyat birimi',
    reason: 'Revizyon gerekçesi',
    reasonHint: 'Zorunlu; en fazla 4000 karakter.',
    submit: 'Satır revizyonunu kaydet',
    submitting: 'Satır revizyonu gönderiliyor…',
    unknown: 'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
    completed: 'Satır revizyonu kaydedildi. Sipariş yeniden onaya gönderilmelidir.',
    completedUnapproved: 'Satır revizyonu kaydedildi.',
    replayed: 'Bu satır revizyonu daha önce kaydedilmişti; güncel sipariş gösteriliyor.',
    retry: 'Aynı revizyonu tekrar dene',
    abandon: 'Bu denemeyi bırak',
    unauthenticated: 'Oturumunuz sona erdi; satır revizyonu uygulanmadı.',
    forbidden: 'Bu şirkette satır revizyonu ya da fiyat yazma yetkiniz yok; işlem uygulanmadı.',
    notFound: 'Sipariş taslağı bulunamadı; işlem uygulanmadı.',
    conflict: 'Satır revizyonu uygulanmadı; güncel kayıt yeniden okunuyor.',
    versionConflict: 'Kayıt sürümü değişti; güncel satırları yeniden inceleyin.',
    validation: 'Satır revizyonu uygulanmadı; satırları ve gerekçeyi kontrol edin.',
    unavailable: 'Bağlı kayıt sahiplerine (stok, sevkiyat, ürün, ayarlar) şu anda ulaşılamıyor; satırlar değiştirilmedi. Daha sonra tekrar deneyin.',
    unexpected: 'Satır revizyonu uygulanmadı. Beklenmeyen bir yanıt alındı.',
    /** The server's rule codes on `added[i]…` / `removed[i]…`, named for their row. */
    ruleCode: {
      sales_line_revision_line_shipped: 'Satırın stok tahsisi ya da yükleme talimatı var (sevki başladı); çıkarılamaz, ürünü değiştirilemez.',
      // B2c-3: a service line an active invoice holds.
      sales_revision_below_invoiced: 'Hizmet satırının faturalanmış miktarı var; faturası iptal edilmeden ya da reddedilmeden çıkarılamaz.',
      // SAT-D219 (EK38): an open linked purchase order or production order, as the owner answers it (Sales does not interpret it).
      sales_line_revision_line_linked:
        'Satıra açık bir satın alma siparişi ya da üretim emri bağlı; çıkarılamaz, ürünü değiştirilemez. Önce satın alma/üretim tarafında kapatılsın ya da bağı çözülsün.',
      sales_line_replacement_same_product: 'Ürün değişikliği başka bir ürün ister; aynı ürünün miktarı miktar revizyonuyla değişir.',
      sales_line_replacement_invalid: 'Ürünü değişen satırın yerine aynı revizyonda eklenen tek bir satır gelir.',
      sales_line_revision_no_lines_left: 'Siparişte en az bir etkin satır kalmalıdır.',
      sales_revision_lines_mismatch: 'Çıkarılan satır siparişin etkin bir satırı değil; güncel siparişi yeniden okuyun.',
      sales_duplicate_line_id: 'Aynı satır kimliği ikinci kez gönderildi.',
      sales_subcontract_line_not_service: 'Fason hizmet siparişine yalnız kalem tipi "Hizmet" olan ürün eklenir.',
      sales_subcontract_unit_not_kilogram: 'Fason hizmet satırının birimi ve fiyat birimi kg olmalıdır.',
      sales_subcontract_price_list_not_used: 'Fason hizmet satırında fiyat listesi kullanılmaz; fiyatı kg başına elle yazın.',
    } as Readonly<Record<string, string>>,
    rowError: (row: string | null, text: string) => (row === null ? text : `${row}: ${text}`),
    localError: (row: string | null, problem: string) => {
      const text = problem === 'reason-required' ? 'Revizyon gerekçesi zorunludur.'
        : problem === 'no-change' ? 'Hiçbir satır eklenmedi, çıkarılmadı ya da ürünü değişmedi; onay boşuna düşürülmez.'
          : problem === 'no-lines-left' ? 'Siparişte en az bir etkin satır kalmalıdır.'
            : problem === 'product-required' ? 'Listeden bir ürün seçin.'
              : problem === 'unit-required' ? 'Ürünün sunduğu birimlerden birini seçin.'
                : problem === 'quantity-format' ? 'Miktar sıfırdan büyük bir sayı olmalıdır.'
                  : problem === 'price-format' ? 'Birim fiyat geçerli bir sayı olmalıdır.'
                    : problem === 'price-unit-required' ? 'Birim fiyat için ürünün birimlerinden bir fiyat birimi seçin.'
                      : problem === 'same-product' ? 'Ürün değişikliği için mevcut üründen farklı bir ürün seçin.'
                        : 'Satır revizyonu gönderilemedi.'
      return row === null ? text : `${row}: ${text}`
    },
  },
  /**
   * DEC-SAL-003: the planner's delivery-date update (dates only, no re-approval, audited). Texts only; the rules are the
   * server's.
   */
  deliverySchedule: {
    heading: 'Termin güncelle',
    description:
      'Üst termin, satır terminleri ve mevcut dilimlerin tarihleri güncellenir. Dilim miktarları değişmez; dilim eklenmez veya silinmez. Onay durumu değişmez, değişiklik kayıt altına alınır.',
    stateUnavailable: 'Geri çekilmiş veya iptal edilmiş siparişin termini güncellenemez.',
    headerLegend: 'Üst termin',
    headerDate: 'Üst termin tarihi',
    lineDate: 'Satır termini',
    sliceDate: (sliceNo: number, quantity: string) => `${sliceNo}. dilim (${quantity}) termini`,
    submit: 'Terminleri kaydet',
    submitting: 'Termin güncellemesi gönderiliyor…',
    unknown: 'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
    completed: 'Termin güncellemesi kaydedildi; sipariş yeniden onaya girmedi.',
    replayed: 'Bu termin güncellemesi daha önce kaydedilmişti; güncel sipariş gösteriliyor.',
    retry: 'Aynı güncellemeyi tekrar dene',
    abandon: 'Bu denemeyi bırak',
    unauthenticated: 'Oturumunuz sona erdi; termin güncellenmedi.',
    forbidden: 'Bu şirkette termin güncelleme yetkiniz yok; işlem uygulanmadı.',
    notFound: 'Sipariş taslağı bulunamadı; işlem uygulanmadı.',
    conflict: 'Sipariş siz çalışırken değişti; güncel kayıt yeniden okunuyor.',
    versionConflict: 'Kayıt sürümü değişti; güncel terminleri yeniden inceleyin.',
    validation: 'Termin güncellenmedi; satır ve dilim tarihlerini kontrol edin.',
    unexpected: 'Termin güncellenmedi. Beklenmeyen bir yanıt alındı.',
    invalidHeaderDate: 'Üst termin geçerli bir tarih olmalıdır ya da boş bırakılmalıdır.',
    invalidLineDate: (lineNo: number) => `${lineNo}. satırın termini geçerli bir tarih olmalıdır ya da boş bırakılmalıdır.`,
    sliceDateRequired: (lineNo: number) => `${lineNo}. satırın her diliminin geçerli bir termini olmalıdır.`,
    noChange: 'Hiçbir termin değişmedi; kaydedilecek bir değişiklik yok.',
  },
  /** DEC-SAL-003 ("auditlidir"): the schedule history as the server answers it. */
  deliveryScheduleHistory: {
    heading: 'Termin geçmişi',
    note: 'İlk kayıt siparişin oluşturulduğu terminlerdir; sonraki her kayıt kimin ne zaman değiştirdiğini gösterir.',
    subject: 'termin geçmişi',
    original: 'Oluşturulduğundaki terminler',
    change: (scheduleNo: number) => `${scheduleNo}. termin güncellemesi`,
    changedBy: 'Değiştiren',
    changedAt: 'Değiştirme zamanı',
    notChanged: 'Değişiklik yok (ilk kayıt)',
    headerDate: 'Üst termin',
    none: 'Yok',
    caption: (scheduleNo: number) => (scheduleNo === 0 ? 'İlk terminler' : `${scheduleNo}. güncellemeden sonraki terminler`),
    lineNo: 'Satır',
    lineDate: 'Satır termini',
    slices: 'Dilimler (miktar → termin)',
    noSlices: 'Dilim yok',
  },
  /**
   * DEC-SAL-005 / AT-007: the impact preview and the cancellation of an approved order. Each category is read from its
   * owner; "kaynak yok" is not zero; nothing of another module is released by Sales.
   */
  cancellation: {
    heading: 'Sipariş iptali',
    description:
      'İptal etkisi her kategori için kendi sahibinden okunur. Engelleyen bir kayıt varken ya da bir sahip okunamazken ' +
      'iptal yapılmaz; Satış başka modülün kaydını serbest bırakmaz veya geri almaz. İptal geçmişi silmez. ' +
      'Sipariş bir tekliften dönüştürüldüyse iptal sonrası teklifin karşıladığı satış talepleri açık kalır; bu talepler için yeni ' +
      'teklif hazırlanıp yeniden siparişe dönüştürülebilir. Dönüşmüş teklif ikinci kez siparişe dönüştürülmez.',
    showImpact: 'İptal etkisini göster',
    refresh: 'Etkiyi yeniden oku',
    subject: 'iptal etkisi',
    sourcesCaption: 'İptal etki kategorileri',
    category: 'Kategori',
    status: 'Durum',
    source: {
      'inventory.active-allocations': 'Aktif tahsis (Stok)',
      'purchasing.linked-orders': 'Bağlı satın alma',
      'manufacturing.linked-orders': 'Bağlı üretim',
      'logistics.loading-without-dispatch-note': 'İrsaliyesiz yükleme (Lojistik)',
      'invoicing.uninvoiced-dispatch-notes': 'Faturalanmamış irsaliye',
      'finance.unmatched-advances': 'Eşleşmemiş avans/dekont',
    } as Record<string, string>,
    statusText: {
      None: 'Kayıt yok (sahibi okundu)',
      Present: 'Kayıt var — iptali engeller',
      Unreadable: 'Okunamadı — iptali engeller; sıfır varsayılmaz',
      NoSource: 'Kaynak yok — bu bağı tutan modül henüz yok; sıfır değildir',
    } as Record<string, string>,
    /** URT-D113: linked production on an order that can be cancelled. */
    productionDecision:
      'Kayıt var; iptali engellemez. Üretim durmaz, ne yapılacağına üretim planlayıcısı karar verir ' +
      '(serbest bırak, başka siparişe aktar, stok için üretmeye devam).',
    productionPresent: 'Kayıt var',
    linesCaption: 'Satır bazında sahiplerin kayıtları',
    lineNo: 'Satır',
    ordered: 'Sipariş',
    activeAllocations: 'Aktif tahsis',
    allocatedKg: 'Tahsisli kg',
    loadingLines: 'Yükleme satırı',
    instructed: 'Talimat',
    loaded: 'Yüklenen',
    shipped: 'Sevk edilen',
    delivered: 'Teslim edilen',
    futureSupplyAllocations: 'Gelecek tedarik ayırması (iptalde bırakılır)',
    futureSupplyNote:
      'Satırlara bağlı gelecek tedarik ayırmaları fiziksel tahsis değildir; iptal onaylandığında aynı işlemde bırakılır.',
    unreadable: 'okunamadı',
    blocked: 'Bu sipariş şu anda iptal edilemez. Engelleyen kayıtları kendi ekranlarında kapatın, sonra etkiyi yeniden okuyun.',
    reasonLabel: 'İptal nedeni (zorunlu)',
    reasonRequired: 'İptal nedeni zorunludur.',
    submit: 'Siparişi iptal et',
    submitting: 'İptal gönderiliyor…',
    unknown: 'İptalin sonucu alınamadı; kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci bir iptal oluşturmaz.',
    completed: 'Sipariş iptal edildi.',
    replayed: 'Bu iptal daha önce kaydedilmişti; güncel durum gösteriliyor.',
    retry: 'Aynı iptali tekrar dene',
    abandon: 'Bu işlemi bırak',
    unauthenticated: 'Oturumunuz sona erdi; iptal uygulanmadı.',
    forbidden: 'Bu şirkette sipariş iptal yetkiniz yok; iptal uygulanmadı.',
    notFound: 'Sipariş bulunamadı; iptal uygulanmadı.',
    conflict: 'İptal uygulanmadı; sipariş ve etki yeniden okundu.',
    versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel durum gösteriliyor.',
    validation: 'İptal uygulanmadı; gönderilen bilgi geçerli değil.',
    unexpected: 'İptal uygulanmadı. Beklenmeyen bir yanıt alındı.',
    recordHeading: 'İptal kaydı',
    recordSubject: 'iptal kaydı',
    cancelledBy: 'İptal eden',
    cancelledAt: 'İptal zamanı',
    reason: 'İptal nedeni',
    revision: 'İptal edilen revizyon',
    recordNote: 'İptal edilen siparişin onay bilgileri, satırları ve geçmişi silinmez; sipariş başka işlem kabul etmez.',
    recordSources: 'İptal anındaki etki',
    recordMissing: 'İptal kaydı okunamadı.',
  },
  /** AT-024: delivered / remaining per line, read from Logistics' recorded deliveries; no tolerance is judged (OPEN-004). */
  deliveryProgress: {
    heading: 'Teslimat durumu',
    note:
      'Sevk ve teslim miktarları Lojistik modülünde kaydedilen kesin sevk ve teslimlerden okunur; sipariş her açıldığında yeniden okunur. ' +
      'Onaylı fiziksel iadeler teslim edilen miktarı düzeltir. Faturalanan ve teslim edilmiş fakat faturalanmamış miktarlar kesinleşmiş fatura kaynağından okunur; kaynak okunamazsa sayı gösterilmez. ' +
      'Kalan = sipariş − net teslim edilen. Eksik/fazla teslim toleransı henüz karara bağlanmadığı için satır kapanışı ya da uyarı gösterilmez.',
    subject: 'teslimat durumu',
    caption: 'Satır bazında sipariş, sevk, teslim ve kalan miktar, sevk eden, açık kalan ve hazır (tahsis)',
    lineNo: 'Satır',
    ordered: 'Sipariş',
    shipped: 'Sevk edilen',
    delivered: 'Teslim edilen',
    remaining: 'Kalan',
    excess: 'Fazla teslim',
    invoiced: 'Faturalanan',
    deliveredNotInvoiced: 'Teslim edilmiş, faturalanmamış',
    invoiceUnknown: 'Bilinmiyor',
    /** SAT-S11 (B-33): who recorded the line's shipments, as Logistics names them. */
    shippedBy: 'Sevk eden',
    /** Something is shipped but not every shipment names its shipper. */
    shippedByUnknown: 'Bilinmiyor',
    /** Nothing is shipped on the line yet. */
    shippedByNone: '—',
    /**
     * H-8 / YOL-D143: the two columns of the Sevkiyat raporu, read separately (a failed read leaves the rest of
     * the table as it is and never shows 0).
     */
    shipmentNote:
      'Açık kalan ve Hazır sütunları Raporlar → Sevkiyat raporu ile aynı rakamlardır ve sunucuda hesaplanır. Açık kalan (sevk edilecek): ' +
      'açık sipariş raporunun satır için verdiği, sipariş biriminde sevk edilecek miktar; raporda açık görünmeyen satırda 0. ' +
      'Hazır (tahsis): siparişe ayrılan aktif fiziksel stok tahsisi, tahsisin kendi biriminde; kg, adet ve metre ayrı gösterilir, ' +
      'birbirine çevrilmez ve toplanmaz. Soldaki Kalan sütunu ise sipariş − net teslim edilendir.',
    openRemaining: 'Açık kalan (sevk edilecek)',
    /** S17: hazır is shown in the allocation's own unit — the header names no unit. */
    ready: 'Hazır (tahsis)',
    /** A measured open remainder with the line's order unit (never converted). */
    openRemainingValue: (quantity: string, unitCode: string) => `${quantity} ${unitCode}`,
    /** API-41 could not measure the line: no number, never 0. */
    unmeasured: {
      PendingReapproval: 'Ölçülemedi (revizyon karşılaştırılamadı)',
      TolerancePolicyUnavailable: 'Ölçülemedi (tolerans okunamadı)',
      DeliveryAnswerInvalid: 'Ölçülemedi (sevk bilgisi okunamadı)',
    },
    /** The order is outside the open-order report (not open, or never approved): nothing to ship. */
    notOpen: '—',
    /**
     * S17: "Hazır miktar tahsisin kendi birimiyle
     * gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." One unit's quantity (the server's decimal text, as every
     * quantity cell here and the shipment report show it) with its code; the units stand side by side ("250.5 kg · 12 adet") — listed, never added.
     */
    readyQuantity: (quantity: string, unitCode: string) => `${quantity} ${unitCode}`,
    readySeparator: ' · ',
    readyNone: '0',
    /** The allocation owner could not state this order's allocations per unit (or a unit is unknown): unknown, never 0. */
    readyUnreadable: 'Okunamadı (tahsis birimi okunamadı)',
    /** The shipment status read failed, was refused, or its answer was malformed: unknown, never 0. */
    shipmentUnreadable: 'Okunamadı',
    shipmentLoading: 'Okunuyor…',
  },
  /** AT-055: the dispatch-note drafts of this order's shipments (Logistics owns them; linked, never copied). */
  dispatchNotes: {
    heading: 'İrsaliye taslakları',
    note:
      'Bu siparişin kesin sevklerinden Lojistik modülünde hazırlanan irsaliyeler ve durumları. Her sevk yalnız bir iptal edilmemiş ' +
      'irsaliyeye bağlanır; onaylanan irsaliye şirket serisinden numara alır, iptal edilen irsaliye görünür kalır.',
    none: 'Bu siparişin sevklerinden henüz irsaliye taslağı hazırlanmadı.',
    draft: 'İrsaliye taslağı',
    status: { Draft: 'Taslak', Approved: 'Onaylandı', Cancelled: 'İptal edildi' },
    number: 'İrsaliye no',
    eDispatchNumber: 'e-İrsaliye no',
    line: 'Satır',
    lineQuantity: (lineNo: number | string, quantity: string, unit: string) => `Satır ${lineNo}: ${quantity} ${unit}`,
    more: 'Daha fazla taslak var; tamamı yükleme talimatlarında görünür.',
    subject: 'irsaliye taslakları',
  },
  /**
   * SAT-D8 / UI-70a: per line the APPROVED customer-return total, read from Logistics through API-10. Returns have no menu
   * of their own; they are shown on the order. The owner gives only the total per line (no return number, date or status).
   */
  customerReturns: {
    heading: 'Müşteri iadeleri',
    note:
      'Lojistik modülünde onaylanan müşteri iadelerinin satır bazında toplamıdır; bekleyen ve reddedilen iade talepleri sayılmaz. ' +
      'Sipariş her açıldığında yeniden okunur. Tek tek iade numarası, tarihi ve durumu bu görünümde henüz yer almaz.',
    subject: 'müşteri iadeleri',
    /** SAT-D8: the return list opens from the order's return view (no sidebar entry). */
    allReturns: 'Tüm müşteri iadeleri',
    empty: 'Bu siparişte onaylı müşteri iadesi yok.',
    unreadable: 'İade bilgisi okunamadığı için miktar gösterilmiyor.',
    caption: 'Satır bazında sipariş miktarı ve onaylı iade miktarı',
    lineNo: 'Satır',
    product: 'Ürün',
    ordered: 'Sipariş',
    approvedReturned: 'Onaylı iade',
    unit: 'Birim',
  },
  revision: 'Ticari revizyon',
  version: 'Kayıt sürümü',
  businessDate: 'Sipariş tarihi',
  createdAt: 'Oluşturulma',
  /** The record-bound Cari code and name (no longer the bare id). */
  party: 'Cari',
  /** TEK-11: the stored ids stay reachable for support, folded away below the names the user reads. */
  technicalIds: 'Teknik kimlikler',
  /** E-06: the document number's copy control beside the heading. */
  copyDocumentNo: 'Kopyala',
  copyDocumentNoLabel: (documentNo: string) => `${documentNo} belge numarasını kopyala`,
  copiedDocumentNo: 'Belge numarası kopyalandı.',
  copyDocumentNoFailed: 'Belge numarası kopyalanamadı; numarayı seçerek elle kopyalayın.',
  /** E-06: the order-level cards (status, totals, risk, delivery, approval, cancellation and closing) under the tabs. */
  orderCards: 'Sipariş durumu, tutarlar, risk, onay ve kapatma',
  account: 'Şirket hesabı kimliği',
  currency: 'Para birimi kimliği',
  requestedDeliveryDate: 'Üst termin',
  note: 'İç açıklama',
  commercialHeading: 'Ticari bilgiler',
  linesHeading: 'Sipariş satırları',
  /** H-9 (hubvogal, S-3): every line's quantity in its own unit's column; units are never converted or added here. */
  unitColumns: {
    caption: 'Satır miktarları birime göre',
    note: 'Her birim ayrı sütundadır; miktarlar birbirine çevrilmez. Birim toplamları sunucunun hesabıdır.',
    totalRow: 'Birime göre toplam',
    line: 'Satır',
    product: 'Ürün',
    empty: '—',
  },
  /** SAT-D167 (EK24): a line a line revision added, and the passive (removed) lines kept as history. */
  addedInRevision: (revision: string) => `${revision} ile eklendi`,
  removedLines: {
    heading: 'Pasif satırlar',
    description: 'Satır revizyonuyla çıkarılan satırlar silinmez; tutar, risk, vergi ve sevkiyatın dışında kalır, geçmiş olarak görünür.',
    removedIn: (revision: string) => `${revision} ile çıkarıldı`,
    replacedBy: (lineNo: number | null) => (lineNo === null ? 'Ürün değişikliğiyle yerine yeni satır geldi' : `Ürün değişikliği: yerine ${lineNo}. satır geldi`),
  },
  lineNo: '#',
  product: 'Ürün',
  productVersion: 'Ürün sürümü',
  quantity: 'Miktar',
  orderUnit: 'Sipariş birimi',
  lineDeliveryDate: 'Satır termini',
  price: 'Birim fiyat',
  discount: 'İskonto %',
  slicesHeading: 'Termin dilimleri',
  sliceDate: 'Termin',
  sliceQuantity: 'Miktar',
  unplanned: 'Planlanmamış',
  planUnknown: 'Termin planı girilmedi',
  planEmpty: 'Planlanmış dilim yok',
  unknown: 'Bilinmiyor',
  notPriced: 'Fiyatlandırılmadı',
  /** K3 P2: the server withheld the price from this caller — not "no price", not "unknown". */
  priceWithheld: 'Fiyat bu yetkiyle görüntülenmez',
  referenceNote:
    'Cari gösterimi güncel sahip projeksiyonundan gelir; diğer referansların etiket ve kimlikleri mevcut sözleşme anlamıyla gösterilir. Taslak onay, stok veya finans etkisi oluşturmaz.',
  /** SALES-A2a: the delivery block — the owner's texts for the stored references, read afresh; never a guessed name. */
  delivery: {
    heading: 'Teslimat',
    currency: 'Para birimi',
    address: 'Teslimat adresi',
    contact: 'Teslimat kişisi',
    notChosen: 'Teslimat adresi/kişisi seçilmedi',
    addressNotChosen: 'Teslimat adresi seçilmedi',
    contactNotChosen: 'Teslimat kişisi seçilmedi',
    reading: 'Okunuyor…',
    notListed: 'Kayıt bulunamadı',
    unreadable: (reason: string) => `Ad okunamadı (${reason})`,
    noGrant: 'Ad okunamıyor (referans okuma yetkisi yok)',
    currencyNotListed: 'Kod okunamadı',
    versionChanged: 'Kayıt sürümü taslaktan sonra değişti.',
  },
  ownerReference: {
    deliveryAddress: 'Teslim adresi',
    contact: 'Muhatap',
    responsible: 'Sorumlu',
    paymentTerms: 'Ödeme koşulu kaydı',
    sourceStrategy: 'Kaynak stratejisi',
    package: 'Paket',
  },
} as const

/** S-04: immutable approved snapshots, separate from the editable current revision. */
export const REVISION_HISTORY_TEXT = {
  heading: 'Onaylı ticari revizyon geçmişi',
  subject: 'ticari revizyon geçmişi',
  empty: 'Henüz arşivlenmiş onaylı ticari revizyon yok.',
  reason: 'Revizyon gerekçesi',
  noReason: 'Gerekçe kaydedilmemiş (fiyat revizyonu)',
  nextQuantity: 'Sonraki revizyonda miktar',
  changed: 'değişti',
  note: 'Önceki onaylı revizyonlar, arşivlendikleri bilgilerle ve en eskisi önce gösterilir. Güncel sipariş değiştirilmez.',
  unknown: 'Kayıtlı bilgi yok',
  submittedBy: 'Onaya gönderen',
  submittedAt: 'Onaya gönderilme zamanı',
  approvedBy: 'Onaylayan',
  approvedAt: 'Onay zamanı',
  archivedBy: 'Arşivleyen',
  archivedAt: 'Arşiv zamanı',
  moneyProfile: 'Para profili',
  moneyVersion: 'Para profili sürümü',
  moneyScale: 'Para profili ondalık basamağı',
  caption: (revision: string) => `${revision} — arşivlenmiş sipariş satırları`,
  lineNo: 'Satır',
  lineId: 'Satır kimliği',
  product: 'Ürün kimliği',
  productVersion: 'Ürün sürümü',
  orderUnit: 'Sipariş birimi',
  quantity: 'Miktar',
  unitPrice: 'Birim fiyat',
  priceUnit: 'Fiyat birimi',
  discount: 'İskonto %',
  withheld: 'Yetki nedeniyle gizli',
  notPriced: 'Fiyat girilmemiş',
  notSpecified: 'Belirtilmemiş',
} as const

/**
 * AT-018 / AT-021 on the order line: the list-price reference and the visible adjustments. Texts only — the net and every
 * rule are the server's (the screen never computes a price).
 */
export const LINE_PRICING_TEXT = {
  heading: 'Satır fiyatları',
  note: 'Liste fiyatı KDV hariç net referanstır ve değiştirilene kadar varsayılan fiyattır; iskonto ve vade farkı ayrı gösterilir. Net fiyatı sunucu hesaplar.',
  withheld: 'Fiyat ayrıntılarını görme yetkiniz yok.',
  unreadable: 'Satır fiyat ayrıntıları okunamadı.',
  reference: 'Referans liste fiyatı',
  noReference: 'Referans yok (elle fiyat)',
  referenceText: (name: string, versionNo: number, price: string, currency: string) => `${name} · Sürüm ${versionNo}: ${price} ${currency}`,
  floorText: (floor: string) => `alt fiyat ${floor}`,
  vatExclusive: 'KDV hariç net',
  floorException: 'Taban fiyat istisnası',
  floorExceptionPending: 'Farklı yetkilinin gerekçeli onayı bekleniyor',
  floorExceptionApproved: (reason: string) => `Onaylandı: ${reason}`,
  floorApproval: {
    heading: 'Taban fiyat istisna onayı',
    note: 'Görünen satırlar mevcut fiyat listesi sürümüne ve sunucunun net fiyatına bağlıdır. Talep eden aktör bu onayı veremez.',
    reason: (lineNo: number) => `${lineNo}. satır onay gerekçesi`,
    approve: 'İstisnaları onayla',
    submitting: 'İstisna onayı gönderiliyor…',
    unknown: 'Sonuç alınamadı. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
    failed: 'İstisna onaylanmadı. Güncel kaydı okuyup gerekçeleri düzeltin.',
    sameActor: 'Bu siparişi hazırladığınız, bu satırın (ya da aynı ürünün önceki satırının) fiyatını veya iskontosunu girdiğiniz ya da miktarını artırdığınız için onaylayamazsınız. Başka bir yetkili onaylamalı.',
    forbidden: 'Bu şirkette taban fiyat istisnasını onaylama yetkiniz yok; onay kaydedilmedi.',
    conflict: 'Fiyatlar siz baktıktan sonra değişti; onay kaydedilmedi. Güncel sipariş yeniden okunuyor.',
    unavailable: 'Servis şu anda yanıt vermiyor; onay kaydedilmiş olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece onay iki kez kaydedilmez.',
    retry: 'Aynı onayı yeniden dene',
    abandon: 'Bu denemeyi bırak',
    correct: 'Gerekçeleri düzelt',
  },
  tierText: (lower: string, upper: string | null) => upper === null
    ? `miktar ${lower} ve üzeri`
    : `miktar ${lower} dahil, ${upper} hariç`,
  source: 'Fiyat kaynağı',
  sourceReference: 'Liste fiyatı',
  sourceManual: 'Elle girildi',
  unitPrice: 'Birim fiyat',
  discount: 'İskonto',
  surcharge: 'Vade farkı',
  net: 'Net birim fiyat',
  none: '—',
  percent: (value: string) => `%${value}`,
  amount: (value: string) => `${value} tutar`,
  fetchReferences: 'Liste fiyatını getir',
  fetchingReferences: 'Liste fiyatları okunuyor…',
  noReferences: 'Hiçbir fiyat kademesinde (anlaşma, cari özel, cari grubu, şirket) bu ürün için siparişin tarihinde ve para biriminde geçerli liste fiyatı yok.',
  /** MOD-02 (SAT-D9): the tier a list price answered at. */
  priceTier: {
    Agreement: 'Anlaşma fiyatı',
    Customer: 'Cari özel fiyat',
    CustomerGroup: 'Cari grubu fiyatı',
    Company: 'Şirket fiyatı',
  } as Record<string, string>,
  tierSuffix: (label: string) => ` · ${label}`,
  resolvedTier: (label: string) => `Fiyat kademesi: ${label}.`,
  ambiguousTier: (label: string) => `${label} kademesinde birden fazla liste bu ürünü fiyatlıyor; hangisinin kullanılacağını seçin.`,
  referencesUnavailable: 'Liste fiyatları okunamadı.',
  useReference: 'Bu fiyatı kullan',
  removeReference: 'Referansı kaldır',
  overwriteHint: 'Liste fiyatını değiştirmek için birim fiyatı elle yazın; referans görünür kalır.',
  discountKind: 'İskonto türü',
  surchargeKind: 'Vade farkı türü',
  kindPercent: 'Yüzde (%)',
  kindAmount: 'Tutar',
  surchargeValue: 'Vade farkı',
  fieldError: {
    sales_price_below_floor: 'Net fiyat liste alt fiyatının altında; istisna onayı tanımlı olmadığından kaydedilmedi.',
    sales_adjustment_kind_conflict: 'İskonto ve vade farkı ya yüzde ya tutar olarak verilir.',
    sales_adjustment_scale_exceeded: 'Tutar para biriminin ondalık basamağını aşıyor.',
    sales_surcharge_out_of_range: 'Vade farkı yüzdesi 0 ile 100 arasında olmalıdır.',
    sales_adjustment_without_price: 'Referans, iskonto ve vade farkı için birim fiyat gerekir.',
    sales_discount_exceeds_price: 'İskonto tutarı birim fiyatı aşamaz.',
    sales_price_reference_mismatch: 'Referans liste fiyatı satırın fiyat biriminde olmalıdır.',
    sales_price_reference_quantity_mismatch: 'Miktar seçili liste fiyatı kademesinin dışında; fiyat referansını yeniden seçin.',
    sales_price_value_unrepresentable: 'Birim fiyat kayıpsız hesaplanabilir bir sayı değil.',
    sales_discount_percent_unrepresentable: 'İskonto yüzdesi kayıpsız hesaplanabilir bir sayı değil.',
    sales_discount_amount_unrepresentable: 'İskonto tutarı kayıpsız hesaplanabilir bir sayı değil.',
    sales_surcharge_percent_unrepresentable: 'Vade farkı yüzdesi kayıpsız hesaplanabilir bir sayı değil.',
    sales_surcharge_amount_unrepresentable: 'Vade farkı tutarı kayıpsız hesaplanabilir bir sayı değil.',
    sales_price_calculation_overflow: 'Fiyat hesabı desteklenen sayı sınırını aşıyor.',
    price_reference_unavailable: 'Seçilen liste fiyatı artık bu satırı fiyatlamıyor; yeniden getirin.',
    price_reference_currency_mismatch: 'Liste fiyatı siparişin para biriminde değil.',
    // MOD-03 → Sales (SAT-D93/D97/D140/D147/D158): the tax choices' rule codes.
    sales_tax_buyer_situation_invalid: 'Alıcı durumu kodu geçersiz.',
    sales_tax_buyer_situation_unknown: "Alıcı durumu Ayarlar'daki geçerli listede yok.",
    sales_tax_exemption_code_invalid: 'İstisna kodu geçersiz.',
    sales_tax_exemption_code_unknown: "İstisna kodu Ayarlar'daki geçerli listede yok.",
    sales_tax_exemption_code_not_applicable: 'İstisna kodu yalnız KDV %0 uygulanan alıcı durumunda seçilir.',
    sales_tax_buyer_document_incomplete: 'Belge numarası ve tarihi birlikte girilir.',
    sales_tax_buyer_document_not_applicable: 'Bu alıcı durumu belge istemiyor; belge bilgisi girilmez.',
    sales_tax_item_type_unknown: 'Kalem tipi Ayarlar listesinde yok.',
    sales_tax_override_reason_required: 'Satır vergisi değişikliği için gerekçe zorunludur.',
    sales_tax_override_reason_too_long: 'Gerekçe en fazla 4000 karakter olabilir.',
    sales_tax_vat_rate_unknown: "KDV oranı Ayarlar'daki geçerli listede yok.",
    sales_tax_withholding_ratio_unknown: "Tevkifat oranı Ayarlar'daki geçerli listede yok.",
    sales_tax_withholding_not_applicable: '%0 KDV ya da KDV yok olan satırda tevkifat seçilmez.',
    sales_tax_exemption_code_required: '%0 KDV seçimi istisna kodu ister.',
  } as Record<string, string>,
  lineError: (lineNo: number, text: string) => `${lineNo}. satır: ${text}`,
} as const

/**
 * The record-bound Cari as one line: "code — legal name", with the trade name in brackets when the party has one (the
 * same reading as the Finance draft's party label). Only the texts the Cari owner published for this record.
 */
export function partyDisplayText(party: { readonly code: string; readonly legalName: string; readonly tradeName: string | null }): string {
  return party.tradeName === null ? `${party.code} — ${party.legalName}` : `${party.code} — ${party.legalName} (${party.tradeName})`
}

/** SAT-D30 / SAT-D213 / SAT-D216: the over-delivery approval on S-04 (inside the realization detail of the status card). */
export const OVER_DELIVERY_TEXT = {
  heading: 'Onay bekleyen fazla teslim',
  description:
    'Bu satırlarda sevk edilen miktar, tolerans onay eşiğini aşıyor ama blok eşiğinin altında. Onay, şu anki sevk toplamını ' +
    'kapsar; sonradan fazlalık artarsa yeniden onay gerekir. Sevki yapan kişi kendi fazla teslimini onaylayamaz.',
  caption: 'Onay bekleyen fazla teslim satırları',
  lineNo: 'Satır',
  ordered: 'Sipariş',
  shipped: 'Sevk edilen',
  excess: 'Fazlalık',
  action: 'İşlem',
  approve: 'Fazla teslimi onayla',
  approveLabel: (lineNo: number) => `${lineNo}. satırın fazla teslimini onayla`,
  empty: 'Onay bekleyen fazla teslim yok.',
  submitting: 'Onay gönderiliyor…',
  unknown: 'Onayın sonucu alınamadı; kaydedilmiş olabilir. Aynı onayı tekrar göndermek ikinci bir onay oluşturmaz.',
  completed: 'Fazla teslim onaylandı; satır "Tamamlandı + onaylı fazla teslim" olarak gösterilir.',
  replayed: 'Bu onay daha önce kaydedilmişti; güncel durum gösteriliyor.',
  retry: 'Aynı onayı tekrar dene',
  abandon: 'Bu işlemi bırak',
  unauthenticated: 'Oturumunuz sona erdi; onay verilmedi.',
  forbidden: 'Bu şirkette fazla teslim onaylama yetkiniz yok; onay verilmedi.',
  notFound: 'Sipariş bulunamadı; onay verilmedi.',
  conflict: 'Onay verilmedi; sipariş ve durum yeniden okundu.',
  versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel durum gösteriliyor.',
  validation: 'Onay verilmedi; gönderilen bilgi geçerli değil.',
  unexpected: 'Onay verilmedi. Beklenmeyen bir yanıt alındı.',
} as const

/** SAT-D17 / SAT-D115 / SAT-D215 / SAT-D216 / SAT-D222: closing one order line short on S-04 (under the realization detail). */
export const LINE_CLOSURE_TEXT = {
  heading: 'Satırı eksik kapat',
  description:
    'Sevk edilen miktarı sipariş miktarının altında kalan bir satır kapatılabilir. Teslim edilmeyen kalan "iptal edilen kalan" ' +
    'sayılır ve satıra bir daha sevk yapılamaz. Eksiğin tolerans bandını kapatma anında sunucu ölçer: ' +
    'tolerans içi, uyarı ya da onay bandında satır "Tamamlandı" olur; blok bandında kapatma yapılmaz. Sevki yapan kişi kendi ' +
    'satırını kapatamaz. Stok ve para hareketi oluşmaz.',
  caption: 'Eksik kapatılabilecek satırlar',
  lineNo: 'Satır',
  ordered: 'Esas miktar',
  shipped: 'Sevk edilen',
  remainder: 'Kapatılacak kalan',
  state: 'Durum',
  action: 'İşlem',
  close: 'Eksik kapat',
  closeLabel: (lineNo: number) => `${lineNo}. satırı eksik kapat`,
  confirmHeading: (lineNo: number) => `${lineNo}. satırı eksik kapat`,
  confirmNote:
    'Kapatma, aşağıdaki sevk toplamıyla gönderilir. Toplam Lojistik\'te değiştiyse sunucu kapatmayı yapmaz ve güncel durum ' +
    'yeniden okunur. Kapatılan satır, onaylı bir yeniden açma olmadan değiştirilemez.',
  tolerance: 'Teslim toleransı (sipariş tarihine göre)',
  toleranceBand: (warn: string, approval: string, block: string) => `Uyarı %${warn} · Onay %${approval} · Blok %${block}`,
  toleranceMeasured: 'Bant kapatma anında sunucuda ölçülür; bu ekran bant hesaplamaz.',
  toleranceMissing: 'Onaylı tolerans bu okumada yok; kapatmayı sunucu değerlendirir.',
  currentBand: 'Şu anki bant',
  bandNotMeasured: 'Açık satırda ölçülmez (kapatma anında ölçülür)',
  confirm: 'Kapatmayı onayla',
  cancel: 'Vazgeç',
  submitting: 'Kapatma gönderiliyor…',
  completed: 'Satır eksik kapatıldı; kalan iptal edildi. Satır durum tablosunda kapatılmış olarak gösterilir.',
  replayed: 'Bu kapatma daha önce kaydedilmişti; güncel durum gösteriliyor.',
  unknown: 'Kapatmanın sonucu alınamadı; kaydedilmiş olabilir. Aynı kapatmayı tekrar göndermek ikinci bir kapatma oluşturmaz.',
  unknownOffline:
    'Bağlantı yok; kapatmanın sonucu alınamadı, kaydedilmiş olabilir. Bağlantı gelince aynı kapatmayı tekrar gönderin; ' +
    'ikinci bir kapatma oluşmaz.',
  unknownNetwork:
    'Sunucuya ulaşılamadı; kapatmanın sonucu alınamadı, kaydedilmiş olabilir. Aynı kapatmayı tekrar göndermek ikinci bir ' +
    'kapatma oluşturmaz.',
  unknownServiceUnavailable:
    'Kapatma şu anda değerlendirilemedi: Satış servisi ya da bağlı kaynaklar (teslim toleransı, Lojistik sevk ve yükleme, ' +
    'stok tahsisi) yanıt vermiyor. Biraz sonra aynı kapatmayı tekrar gönderin; ikinci bir kapatma oluşmaz.',
  unknownMalformed:
    'Sunucudan beklenmeyen bir yanıt alındı; kapatma kaydedilmiş olabilir. Aynı kapatmayı tekrar göndermek ikinci bir ' +
    'kapatma oluşturmaz.',
  abandoned: 'Bu işlemi bıraktınız; kapatmanın sonucu hâlâ bilinmiyor. Sipariş yeniden açıldığında güncel durum okunur.',
  retry: 'Aynı kapatmayı tekrar dene',
  abandon: 'Bu işlemi bırak',
  unauthenticated: 'Oturumunuz sona erdi; satır kapatılmadı.',
  forbidden: 'Bu şirkette satır kapatma yetkiniz yok; satır kapatılmadı.',
  notFound: 'Sipariş bulunamadı; satır kapatılmadı.',
  conflict: 'Satır kapatılmadı; sipariş ve durum yeniden okundu.',
  versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel durum gösteriliyor.',
  stateConflict:
    'Sipariş şu anda satır kapatmaya uygun değil. Satır yalnız onaylı ve aktif siparişte, onay bekleyen bir revizyon yokken ' +
    've güncel revizyon müşteri tarafından onaylanmışken kapatılabilir. Revizyon müşteri onayı beklerken satır kapatılamaz; ' +
    'iptal edilmiş ya da kapatılmış siparişte de kapatma yapılmaz.',
  validation: 'Satır kapatılmadı; gönderilen bilgi geçerli değil.',
  unexpected: 'Satır kapatılmadı. Beklenmeyen bir yanıt alındı.',
} as const

/**
 * SAT-D251..SAT-D255 (EK50) / API-11: the order source plan ("Kaynak planı") on S-04. Every figure is the server's; the screen
 * sums nothing and derives no stock or locked part.
 */
export const SOURCE_PLAN_TEXT = {
  heading: 'Kaynak planı',
  subject: 'kaynak planı',
  description:
    'Her satırın kalan miktarının nereden karşılanacağı: stok, üretim, satın alma ya da fason. Stok kısmı satıra yapılan ' +
    'tahsisten kendiliğinden gelir; ayrıca girilmez. Teslim edilen miktar kilitlidir; plan teslime kadar ' +
    'değiştirilebilir. Plan stok ayırmaz, belge oluşturmaz.',
  sumRule:
    'Kaydedilen her satırda üretim + satın alma + fason, kalan miktardan stok kısmı düşüldükten sonra kalana eşit olmalıdır. ' +
    'Toplamı sunucu denetler; bu ekran hesaplamaz.',
  caption: 'Satırların kaynak planı',
  lineNo: 'Satır',
  quantity: 'Satır miktarı',
  locked: 'Teslim edilen (kilitli)',
  remaining: 'Kalan',
  stock: 'Stok (tahsisten)',
  suggestion: 'Öneri',
  recorded: 'Kayıtlı plan',
  production: 'Üretim',
  purchasing: 'Satın alma',
  subcontract: 'Fason',
  warnings: 'Uyarılar',
  unreadable: 'okunamadı',
  noRecorded: 'Plan yok',
  recordedParts: (stock: string, production: string, purchasing: string, subcontract: string) =>
    `Stok ${stock} · Üretim ${production} · Satın alma ${purchasing} · Fason ${subcontract}`,
  recordedBy: (by: string, at: string, version: string) => `${by} · ${at} · sürüm ${version}`,
  recordedConfirmed: 'Bağlı belge uyarısı onaylanarak kaydedildi.',
  inputLabel: (part: string, lineNo: number) => `${lineNo}. satır ${part}`,
  suggestionValue: {
    Stock: 'Stok',
    Production: 'Üretim',
    Purchasing: 'Satın alma',
    Unavailable: 'kullanılamıyor',
  },
  suggestionReason: {
    AllocationCoversRemainder: 'Tahsis kalan miktarı karşılıyor.',
    FreeStockEnough: 'Serbest stok yeterli.',
    FreeStockUnavailable: 'Serbest stok bilgisi bu sürümde okunamıyor; öneri verilmiyor.',
    SupplyTypeUnmapped: 'Ürün tipinden üretim/satın alma eşlemesi henüz kararlaştırılmadı.',
    LineDelivered: 'Satır teslim edildi.',
    DeliveryUnreadable: 'Teslim bilgisi okunamadı.',
    AllocationUnreadable: 'Tahsis bilgisi okunamadı.',
    UnitUnsupported: 'Satır birimi için henüz desteklenmiyor (yalnız kilogram).',
  },
  lockReason: {
    OrderState: 'Sipariş bu durumda planlanamaz (onay bekleyen revizyon, geri çekilmiş, iptal ya da kapatılmış).',
    LineClosed: 'Satır kapatıldı.',
    LineDelivered: 'Satır tamamen teslim edildi.',
    DeliveryUnreadable: 'Teslim bilgisi okunamadığı için kaydedilemez.',
    AllocationUnreadable: 'Tahsis bilgisi okunamadığı için kaydedilemez.',
    UnitUnsupported: 'Satır birimi için kaydedilemez (yalnız kilogram).',
  },
  lockedNoReason: 'Bağlı belge bilgisi okunamadığı için şu anda kaydedilemez.',
  warning: {
    PlanAllocationMismatch: 'Plan ile tahsis uyumsuz: tahsis, plan kaydedildikten sonra değişti.',
    PlanDeliveryMismatch: 'Teslim edilen miktar, plan kaydedildikten sonra değişti.',
    PlanQuantityMismatch: 'Satır miktarı, plan kaydedildikten sonra değişti.',
    LinkedSupplyOpen: 'Bu satıra ya da siparişe bağlı açık bir üretim/satın alma belgesi var.',
    LinkedSupplyUnreadable: 'Bağlı üretim/satın alma belgeleri okunamadı.',
    DeliveryUnreadable: 'Teslim bilgisi okunamadı.',
    AllocationUnreadable: 'Tahsis bilgisi okunamadı.',
    UnitUnsupported: 'Birim dönüşümü henüz kararlaştırılmadı.',
    NoPlan: 'Henüz plan kaydedilmedi.',
  },
  linkedHeading: 'Bağlı belgeler',
  cancelledProductionOrder: 'İptal edilen üretim emri:',
  linkedKind: { Production: 'Üretim', Purchasing: 'Satın alma' },
  linkedStatus: { None: 'yok', Present: 'açık belge var', Unreadable: 'okunamadı' },
  linkedUnreadable: 'Bağlı üretim ya da satın alma belgeleri okunamıyor; okunana kadar plan kaydedilemez.',
  linkedPresent: 'Siparişe bağlı açık üretim ya da satın alma belgesi var; kaydetmeden önce uyarıyı onaylamanız istenir.',
  orderLocked: 'Sipariş şu anda kaynak planına açık değil; plan yalnız gösterilir.',
  readOnly: 'Kaynak planını kaydetme yetkiniz yok; plan yalnız gösterilir.',
  save: 'Kaynak planını kaydet',
  nothingToSave: 'Kaydedilecek bir satır yok: en az bir yazılabilir satırda üretim, satın alma ya da fason girin.',
  invalidInput: (lineNo: number) =>
    `${lineNo}. satırda üretim, satın alma ve fason sıfır ya da pozitif bir sayı olmalı (örnek: 1500 ya da 12,5).`,
  confirmHeading: 'Bağlı belge uyarısı',
  confirmNote:
    'Siparişe bağlı açık bir üretim ya da satın alma belgesi var. Plan bu belgeleri değiştirmez; kayıt, uyarıyı onayladığınız ' +
    'bilgisiyle denetim kaydına yazılır.',
  confirm: 'Uyarıyı onayla ve kaydet',
  cancel: 'Vazgeç',
  submitting: 'Kaynak planı gönderiliyor…',
  completed: 'Kaynak planı kaydedildi.',
  replayed: 'Bu plan daha önce kaydedilmişti; güncel plan gösteriliyor.',
  unknown: 'Kaydın sonucu alınamadı; kaydedilmiş olabilir. Aynı planı tekrar göndermek ikinci bir kayıt oluşturmaz.',
  unknownOffline:
    'Bağlantı yok; planın sonucu alınamadı, kaydedilmiş olabilir. Bağlantı gelince aynı planı tekrar gönderin; ikinci bir ' +
    'kayıt oluşmaz.',
  unknownNetwork:
    'Sunucuya ulaşılamadı; planın sonucu alınamadı, kaydedilmiş olabilir. Aynı planı tekrar göndermek ikinci bir kayıt oluşturmaz.',
  unknownServiceUnavailable:
    'Plan şu anda değerlendirilemedi: Satış servisi ya da bağlı kaynaklar (teslim, stok tahsisi, bağlı üretim/satın alma) ' +
    'yanıt vermiyor. Biraz sonra aynı planı tekrar gönderin; ikinci bir kayıt oluşmaz.',
  unknownMalformed:
    'Sunucudan beklenmeyen bir yanıt alındı; plan kaydedilmiş olabilir. Aynı planı tekrar göndermek ikinci bir kayıt oluşturmaz.',
  abandoned: 'Bu işlemi bıraktınız; planın sonucu hâlâ bilinmiyor. Sipariş yeniden açıldığında güncel plan okunur.',
  retry: 'Aynı planı tekrar gönder',
  abandon: 'Bu işlemi bırak',
  unauthenticated: 'Oturumunuz sona erdi; plan kaydedilmedi.',
  forbidden: 'Bu şirkette kaynak planı kaydetme yetkiniz yok; plan kaydedilmedi.',
  notFound: 'Sipariş bulunamadı; plan kaydedilmedi.',
  conflict: 'Plan kaydedilmedi; sipariş ve plan yeniden okundu.',
  versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel plan gösteriliyor.',
  stateConflict: 'Sipariş şu anda kaynak planına açık değil; plan kaydedilmedi.',
  validation: 'Plan kaydedilmedi; gönderilen bilgi geçerli değil.',
  unexpected: 'Plan kaydedilmedi. Beklenmeyen bir yanıt alındı.',
} as const

/** No 30 / SAT-D12: force-close of an approved order ("Siparişi zorla kapat") and its recorded closure. */
export const FORCE_CLOSE_TEXT = {
  heading: 'Siparişi zorla kapat',
  description:
    'Teslim edilmeyen kalan "iptal edilen kalan" olarak kapatılır; teslim edilen bölüm, satırlar ve geçmiş değişmez. ' +
    'Açık tahsis, sevk edilmemiş yükleme ya da okunamayan bir kaynak varken kapatma yapılmaz. Faturalanmamış irsaliye ' +
    'kapatmayı engellemez, fatura işi açık kalır. Stok ve para hareketi oluşmaz.',
  showImpact: 'Kapatma etkisini göster',
  refresh: 'Etkiyi yeniden oku',
  subject: 'kapatma etkisi',
  sourcesCaption: 'Kapatma etkisi kategorileri',
  category: 'Kategori',
  status: 'Durum',
  effect: 'Etkisi',
  blocks: 'Kapatmayı engeller',
  warns: 'Uyarı; engellemez',
  noEffect: '—',
  linesCaption: 'Satır bazında kapatılacak kalan',
  closedRemainder: 'Kapatılacak kalan',
  blocked: 'Bu sipariş şu anda kapatılamaz. Engelleyen kayıtları kendi ekranlarında kapatın, sonra etkiyi yeniden okuyun.',
  warning: 'Faturalanmamış irsaliye var. Kapatma bunu engellemez; fatura işi açık kalır.',
  reasonLabel: 'Kapatma nedeni (zorunlu)',
  reasonRequired: 'Kapatma nedeni zorunludur.',
  submit: 'Siparişi zorla kapat',
  submitting: 'Kapatma gönderiliyor…',
  unknown: 'Kapatmanın sonucu alınamadı; kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci bir kapatma oluşturmaz.',
  completed: 'Sipariş kapatıldı; kalan iptal edilen kalan olarak kaydedildi.',
  replayed: 'Bu kapatma daha önce kaydedilmişti; güncel durum gösteriliyor.',
  retry: 'Aynı kapatmayı tekrar dene',
  abandon: 'Bu işlemi bırak',
  unauthenticated: 'Oturumunuz sona erdi; kapatma uygulanmadı.',
  forbidden: 'Bu şirkette sipariş kapatma yetkiniz yok; kapatma uygulanmadı.',
  notFound: 'Sipariş bulunamadı; kapatma uygulanmadı.',
  conflict: 'Kapatma uygulanmadı; sipariş ve etki yeniden okundu.',
  versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel durum gösteriliyor.',
  validation: 'Kapatma uygulanmadı; gönderilen bilgi geçerli değil.',
  unexpected: 'Kapatma uygulanmadı. Beklenmeyen bir yanıt alındı.',
  recordHeading: 'Zorla kapatma kaydı',
  recordSubject: 'kapatma kaydı',
  closedBy: 'Kapatan',
  closedAt: 'Kapatma zamanı',
  reason: 'Kapatma nedeni',
  revision: 'Kapatılan revizyon',
  recordNote: 'Kapatılan siparişin onay bilgileri, satırları ve geçmişi silinmez; sipariş başka işlem kabul etmez.',
  recordSources: 'Kapatma anındaki etki',
  recordLines: 'Kapatılan kalan',
  recordMissing: 'Kapatma kaydı okunamadı.',
  /** The status in neutral words: whether it blocks is the third column's (it differs from the cancellation's). */
  sourceStatus: {
    None: 'Kayıt yok (sahibi okundu)',
    Present: 'Kayıt var',
    Unreadable: 'Okunamadı; sıfır varsayılmaz',
    NoSource: 'Kaynak yok; bu bağı tutan modül henüz yok',
  } satisfies Record<CancellationStatus, string>,
} as const

/**
 * SAT-D32 / SAT-D168 / SAT-D215: the user closure of a "kapanmaya hazır" order ("Siparişi kapat") and its record. The same
 * "Kapalı" lifecycle as a force-closure; the record's own label tells them apart.
 */
export const USER_CLOSE_TEXT = {
  heading: 'Siparişi kapat',
  description:
    'Sipariş kapanmaya hazır: bütün durum eksenleri tamamlandı. Sipariş kendiliğinden kapanmaz; kapatmak sizin işleminizdir. ' +
    'Gerekçe istenmez. Kapatılan siparişe yeni sevk yapılmaz; satırlar ve geçmiş değişmez, stok ve para hareketi oluşmaz.',
  submit: 'Siparişi kapat',
  submitting: 'Kapatma gönderiliyor…',
  unknown: 'Kapatmanın sonucu alınamadı; kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci bir kapatma oluşturmaz.',
  completed: 'Sipariş kapatıldı.',
  replayed: 'Bu kapatma daha önce kaydedilmişti; güncel durum gösteriliyor.',
  retry: 'Aynı kapatmayı tekrar dene',
  abandon: 'Bu işlemi bırak',
  unauthenticated: 'Oturumunuz sona erdi; kapatma uygulanmadı.',
  forbidden: 'Bu şirkette sipariş kapatma yetkiniz yok; kapatma uygulanmadı.',
  notFound: 'Sipariş bulunamadı; kapatma uygulanmadı.',
  conflict: 'Kapatma uygulanmadı; sipariş ve durumu yeniden okundu.',
  versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel durum gösteriliyor.',
  validation: 'Kapatma uygulanmadı; gönderilen bilgi geçerli değil.',
  unexpected: 'Kapatma uygulanmadı. Beklenmeyen bir yanıt alındı.',
  statusSubject: 'kapanmaya hazır bilgisi',
  /** E-12: the control stays visible but passive until the server answers `readyToClose`. */
  reading: 'Kapanmaya hazır bilgisi okunuyor; kapatma şimdilik kullanılamaz.',
  notReady: 'Sipariş henüz kapanmaya hazır değil; kapatma, sunucu bütün durum eksenlerini tamamlanmış saydığında açılır.',
  missing: (items: string) => `Eksik: ${items}.`,
  missingItem: (axis: string, state: string) => `${axis} (${state})`,
  missingUnknown:
    'Sunucu siparişi kapanmaya hazır saymıyor, ancak hangi koşulun eksik olduğunu bu yanıtta bildirmedi. Ayrıntı için sipariş ' +
    'durumu kartına bakın.',
  readFailed: 'Kapanmaya hazır bilgisi okunamadığı için kapatma şimdilik kullanılamaz.',
  recordHeading: 'Kapatma kaydı (kullanıcı kapattı)',
  /** While the record is loading or could not be read: which closure it was is not known yet. */
  recordPendingHeading: 'Kapatma kaydı',
  recordSubject: 'kapatma kaydı',
  recordNote:
    'Sipariş kapanmaya hazırken kullanıcı tarafından kapatıldı (zorla kapatma değil). Onay bilgileri, satırlar ve geçmiş ' +
    'silinmez; sipariş başka işlem kabul etmez.',
  closedBy: 'Kapatan',
  closedAt: 'Kapatma zamanı',
  revision: 'Kapatılan revizyon',
} as const

/** SAT-D538 (Soru 12): "Peşine çevir" on S-04 (`SalesDraftCashConversion`). */
export const CASH_CONVERSION_TEXT = {
  heading: 'Peşine çevir',
  description:
    'Vadeli siparişin sevk edilmemiş kısmı bundan sonra peşin sevk edilir: her araç ödeme kapsamına bakılarak çıkar ve bu kısım ' +
    'kredi limitini doldurmaz. Bu siparişi taşıyan araç, başka sipariş taşısa da bütünüyle peşin sayılır. Geri dönüş yoktur. ' +
    'Yolda aracı olan sipariş çevrilemez. Değişikliği reddedilmiş onaylı sipariş, son onaylı sürümü üzerinden çevrilir.',
  reasonLabel: 'Gerekçe (zorunlu)',
  reasonRequired: 'Gerekçe yazın; gerekçesiz çevirme gönderilmez.',
  submit: 'Peşine çevir',
  submitting: 'Peşine çevirme gönderiliyor…',
  unknown: 'Peşine çevirmenin sonucu alınamadı; kaydedilmiş olabilir. Aynı işlemi tekrar göndermek ikinci bir çevirme oluşturmaz.',
  completed: 'Sipariş peşine çevrildi.',
  replayed: 'Bu çevirme daha önce kaydedilmişti; güncel durum gösteriliyor.',
  retry: 'Aynı çevirmeyi tekrar dene',
  abandon: 'Bu işlemi bırak',
  unauthenticated: 'Oturumunuz sona erdi; sipariş peşine çevrilmedi.',
  forbidden: 'Bu şirkette siparişi peşine çevirme yetkiniz yok; çevrilmedi.',
  notFound: 'Sipariş bulunamadı; peşine çevrilmedi.',
  conflict: 'Sipariş peşine çevrilmedi; sipariş yeniden okundu.',
  versionConflict: 'Sipariş siz okuduktan sonra değişti; güncel durum gösteriliyor.',
  validation: 'Sipariş peşine çevrilmedi; gerekçe boş ya da çok uzun.',
  unexpected: 'Sipariş peşine çevrilmedi. Beklenmeyen bir yanıt alındı.',
  recordHeading: 'Peşine çevrildi',
  recordSubject: 'peşine çevirme kaydı',
  recordNote: 'Bu sipariş vadeliden peşine çevrildi; geri dönüş yoktur. Sevk edilmemiş kısmı peşin sevk edilir.',
  convertedBy: 'Çeviren',
  convertedAt: 'Çevirme zamanı',
  reason: 'Gerekçe',
  revision: 'Çevrildiği revizyon',
} as const

/** AT-024: the partly delivered remainder panel (`SalesDraftRemainderChangePanel`). */
export const REMAINDER_CHANGE_TEXT = {
  heading: 'Kısmi teslimat kalanı',
  note: 'Teslim edilen ve yüklenen bölüm korunur. Yalnız kalan miktar onayla iptal edilir veya revize edilir.',
  unreadable: 'Lojistik miktarları şu anda okunamıyor; sıfır varsayılmadı ve değişiklik gönderilemez.',
  empty: 'Kalan değişikliği kaydı yok.',
  line: 'Sipariş satırı', kind: 'İşlem', cancel: 'Kalanı iptal et', revise: 'Kalan miktarı revize et',
  quantity: 'Yeni sipariş miktarı', reason: 'Gerekçe', request: 'Onaya gönder',
  approve: 'Onayla', reject: 'Reddet', decisionReason: 'Ret nedeni',
  retry: 'Aynı işlemi tekrar dene', submitting: 'İşlem kaydediliyor…', completed: 'İşlem kaydedildi; güncel sipariş yeniden okunuyor.',
  unknown: 'Sonuç alınamadı; kayıt yapılmış olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece kayıt iki kez yapılmaz.',
  failed: 'İşlem uygulanmadı.', invalid: 'Satır, miktar ve gerekçeyi kontrol edin.',
  failedWithCode: (code: string) => `İşlem uygulanmadı (${code}).`,
  exceedsExceptionScope: 'Bu satırın iskonto ya da taban fiyat onayı mevcut miktar içindir. Artış için miktar revizyonu açın; onay yeni miktar için yeniden istenir. O zamana kadar onaylı miktar geçerli kalır.',
  unauthenticated: 'Oturumunuz sona erdi; işlem uygulanmadı.',
  forbidden: 'Bu işlem için yetkiniz yok; işlem uygulanmadı.',
  conflict: 'Sipariş siz baktıktan sonra değişti; işlem uygulanmadı. Güncel kayıt yeniden okunuyor.',
  serviceUnavailable: 'Servis ya da Lojistik kaynağı şu anda yanıt vermiyor; işlem uygulanmadı. Biraz sonra yeniden deneyin.',
  authorityLost: 'Bu işlem için güncel yetki bulunmuyor; kayıt gönderilmedi.',
  /** The selected line's Logistics quantities; an unreadable one is named, never shown as zero. */
  lineFacts: (line: {
    readonly loaded: string | null
    readonly shipped: string | null
    readonly delivered: string | null
    readonly minimumQuantity: string | null
  }, unit: string) => {
    const q = (value: string | null) => (value === null ? 'okunamadı' : `${value} ${unit}`)
    return `Yüklenen: ${q(line.loaded)} · Sevk: ${q(line.shipped)} · Teslim: ${q(line.delivered)} · Alt sınır: ${q(line.minimumQuantity)}`
  },
  stateUnavailable: 'Yalnız onaylı ve iptal edilmemiş siparişin kısmi teslimat kalanı değiştirilebilir.',
  /** The recorded change's state (`Pending` / `Approved` / `Rejected`), in words — never the wire spelling. */
  state: { Pending: 'Onay bekliyor', Approved: 'Onaylandı', Rejected: 'Reddedildi' } satisfies Record<RemainderState, string>,
  changeHeading: (changeNo: number) => `${changeNo}. değişiklik`,
  lineNo: (lineNo: number) => `${lineNo}. satır`,
  lineOption: (lineNo: number, quantity: string, unit: string) => `${lineNo}. satır · ${quantity} ${unit}`,
  requestedBy: (person: string, at: string) => `Talep eden: ${person} · ${at}`,
  decidedBy: (person: string, at: string) => `Karar veren: ${person} · ${at}`,
  formerMember: (name: string) => `${name} (${ORDER_DETAIL_TEXT.approval.formerMember})`,
} as const

/** S-04 Sipariş 360: the six locked order-detail tabs (Master §7.2) and their empty states. */
export const ORDER_TABS_TEXT = {
  label: 'Sipariş bölümleri',
  tab: {
    satirlar: 'Satırlar',
    tahsis: 'Tahsis / Kaynak',
    gerceklesme: 'Gerçekleşme / İrsaliye',
    faturalar: 'Faturalar',
    belgeler: 'Sözleşme / Belgeler',
    gecmis: 'Revizyon / Geçmiş',
  },
  allocationNote: 'Kaynak stratejisi (stok, satın alma, üretim) henüz bu ekrandan seçilmiyor; tahsisler Stok sahibinden okunur.',
  realizationNotApproved: 'Teslimat ve irsaliye bilgisi sipariş onaylandıktan sonra gösterilir.',
  invoicesEmpty: 'Faturalar yalnız tek bir şirket seçiliyken gösterilir.',
  documentsUnavailable: 'Belgeler yalnız tek bir şirket seçiliyken gösterilir.',
} as const

/**
 * UI-71 — S-11 Satış İletişimi ve Sözleşmeler, drawn in the S-04 "Sözleşme / Belgeler" tab (the S-11 visual is that tab).
 * The order's own documents and the customer's Cari-card documents (where contracts valid across orders are kept), with
 * one timeline over both. Document categories, a contract record and a communication log have no backend source yet;
 * nothing here pretends they exist.
 */
export const SALES_DOCUMENTS_TEXT = {
  note:
    'Siparişe özel belgeler siparişe, siparişler arasında geçerli sözleşme gibi müşteri belgeleri müşterinin cari kartına eklenir. Zaman çizgisi ikisini birlikte gösterir.',
  timelineHeading: 'Belge zaman çizgisi',
  timelineCaption: 'Sipariş ve müşteri kartı belgeleri, en yeni üstte',
  filterLabel: 'Bağlı kayda göre göster',
  filter: {
    all: (count: number) => `Tümü (${count})`,
    order: (count: number) => `Sipariş (${count})`,
    customer: (count: number) => `Müşteri kartı (${count})`,
  },
  columnDate: 'Tarih',
  columnFile: 'Belge',
  columnRelation: 'Bağlı kayıt',
  columnVersion: 'Sürüm',
  columnType: 'Tür',
  columnScan: 'Güvenlik taraması',
  relationOrder: (documentNo: string) => `Sipariş ${documentNo}`,
  relationCustomer: (party: string) => `Müşteri kartı ${party}`,
  loading: 'Belgeler getiriliyor…',
  readFailed: 'Belgelerin bir kısmı getirilemedi. Gösterilenler eksik olabilir.',
  readAgain: 'Belgeleri yeniden getir',
  forbidden: 'Bu siparişin belgelerini görüntüleme yetkiniz yok.',
  empty: 'Bu siparişe ve müşterinin cari kartına henüz belge eklenmedi.',
  filterEmpty: 'Bu seçimde gösterilecek belge yok.',
  customerHidden: 'Müşterinin cari kartı belgeleri sizin için görüntülenemiyor; zaman çizgisi yalnız sipariş belgelerini gösteriyor.',
  orderHidden: 'Siparişin kendi belgeleri sizin için görüntülenemiyor; zaman çizgisi yalnız müşteri kartı belgelerini gösteriyor.',
  orderPanelHeading: 'Sipariş belgeleri',
  customerPanelHeading: 'Müşteri kartı belgeleri (sözleşmeler)',
} as const

/**
 * MOD-07 — "PDF indir" on the order detail: the server renders the order's current revision; prices are printed only for a
 * caller who may see them (otherwise the PDF itself says it carries no prices). Totals and VAT are not printed yet.
 */
export const SALES_ORDER_PDF_TEXT = {
  download: 'PDF indir',
  preparing: 'PDF hazırlanıyor…',
  saved: (fileName: string) => `PDF indirildi: ${fileName}`,
  note: 'Siparişin güncel revizyonu indirilir. Fiyatlar yalnız fiyat görme yetkiniz varsa yer alır; toplam ve KDV henüz yazdırılmaz.',
  forbidden: "Bu siparişin PDF'ini indirme yetkiniz yok.",
  notFound: 'Sipariş bu şirkette bulunamadı; PDF indirilemedi.',
  changed: "Sipariş bu sırada değişti. PDF'i yeniden indirin.",
  tooLarge: "Sipariş tek bir PDF'e sığmayacak kadar uzun (sayfa sınırı aşılıyor). Yeniden denemek sonucu değiştirmez; destek ekibine bildirin.",
  customerRevisionPending:
    "Müşteri güncel revizyonu reddetti ve kabul ettiği revizyon başka bir cari ya da para birimiyle. Cari/para birimi revizyonu sonuçlanana kadar sipariş PDF'i yazdırılamaz.",
  failed: 'PDF oluşturulamadı. Bağlantınızı kontrol edip yeniden deneyin.',
  retry: 'Yeniden dene',
} as const

/**
 * DEC-SAL-001 / API-08 / UI-15: the order's seven status axes card on S-04. Every state the contract answers has its own
 * text here; a state without a text is refused by the decoder, so no wire name ever reaches the screen. SAT-D29…D33: the
 * realization ladder, the warning and approved-over-delivery marks, "Aktif" and "kapanmaya hazır", returns shown apart.
 */
export const ORDER_STATUS_TEXT = {
  heading: 'Sipariş durumu',
  note:
    'Yaşam döngüsü, iç onay, müşteri onayı, kaynak, gerçekleşme, faturalama ve finansal kapanış ayrı eksenlerdir; ' +
    'sipariş her açıldığında sahiplerinden yeniden okunur.',
  subject: 'sipariş durumu',
  axesLabel: 'Durum eksenleri',
  unreadable: 'Durum okunamadığı için hiçbir eksen gösterilmiyor; hiçbir eksen tamamlanmış ya da başlamamış sayılmaz.',
  serviceUnavailable:
    'Durum servisi şu anda yanıt veremiyor (Satış kaydı ya da yetki tanımı okunamadı). Eksenler gösterilmiyor; biraz sonra yeniden deneyin.',
  supportCode: (correlationId: string) => `Destek kodu: ${correlationId}`,
  axis: {
    lifecycle: 'Yaşam döngüsü',
    internalApproval: 'İç onay',
    customerAcceptance: 'Müşteri onayı',
    source: 'Kaynak / tahsis',
    realization: 'Gerçekleşme',
    invoicing: 'Faturalama',
    financialClosure: 'Finansal kapanış',
  },
  lifecycle: {
    Draft: 'Taslak',
    Active: 'Aktif',
    Cancelled: 'İptal edildi',
    Closed: 'Kapalı',
  } satisfies Record<LifecycleAxisState, string>,
  acceptance: {
    NotRequired: 'Gerekmiyor (müşteri onayı kuralından önceki sipariş)',
    Pending: 'Bekleniyor',
    Accepted: 'Alındı',
    Rejected: 'Vazgeçildi (müşteri güncel revizyonu reddetti)',
  } satisfies Record<AcceptanceAxisState, string>,
  acceptedRevision: (revision: string) => `Son kayıtlı müşteri onayı: ${revision}`,
  ownerless: {
    NoSource: 'Kaynak yok',
    Unreadable: 'Okunamadı',
    Partial: 'Kısmi',
    Completed: 'Tamamlandı',
  } satisfies Record<OwnerlessAxisState, string>,
  /** SAT-D103 (EK13): the Sales-owned invoicing gate. */
  invoicingGate: {
    NotApproved: 'Faturaya kapalı (onaylı revizyon yok)',
    Open: 'Faturaya açık',
    AwaitingReapproval: 'Fatura yeniden onayı bekliyor',
    AwaitingCustomerAcceptance: 'Fatura müşteri onayını bekliyor',
  } satisfies Record<InvoicingGate, string>,
  invoicingGateNote: {
    NotApproved: () => 'Sipariş henüz onaylanmadığı için faturalanamaz.',
    Open: (revision: string) => `Fatura ${revision} revizyonunun onaylı fiyatlarıyla hazırlanır.`,
    AwaitingReapproval: () =>
      'Yeni revizyon (fiyat, iskonto, kur ya da miktar değişikliği) onay bekliyor. Bu sürede fiziksel sevkiyat son onaylı ' +
      'revizyonla sürer; siparişin faturası onay gelene kadar bekler. Onaylanırsa yeni fiyatla, reddedilirse son onaylı ' +
      'fiyatla faturalanır.',
    AwaitingCustomerAcceptance: () =>
      'Faturanın esas alacağı revizyon iç onaylı ama müşteri onayı henüz kaydedilmedi. Müşteri onayı gelene kadar sipariş ' +
      'faturalanmaz (sevk edilmiş mallar dahil). Bu, revizyon türünden bağımsızdır: fiyat, miktar ya da KDV/tevkifat ' +
      'revizyonu için aynı şekilde geçerlidir.',
  } as Readonly<Record<InvoicingGate, (revision: string) => string>>,
  /** Shown beside a `NoSource` owner axis: the server composed no source for it on this order. */
  ownerlessNote: {
    source: 'Sunucu bu sipariş için kaynak/tahsis durumunu bildirmedi; eksen tamamlanmış ya da sıfır sayılmaz.',
    invoicing: 'Sunucu bu sipariş için faturalama durumunu bildirmedi; eksen tamamlanmış ya da sıfır sayılmaz.',
    financialClosure: 'Sunucu bu sipariş için finansal kapanış (tahsilat) durumunu bildirmedi; eksen tamamlanmış ya da sıfır sayılmaz.',
  } satisfies Record<OwnerlessAxis, string>,
  /** Shown beside an `Unreadable` owner axis. */
  ownerlessUnreadableNote: 'Eksenin sahibinden gelen bilgi okunamadı; eksen tamamlanmış ya da sıfır sayılmaz.',
  realization: {
    NotStarted: 'Başlamadı',
    Partial: 'Kısmi',
    Completed: 'Tamamlandı',
    OutsideTolerance: 'Tolerans dışı',
    ClosedWithRemainder: 'Kalanla kapatıldı',
    AwaitingApproval: 'Onay bekliyor',
    PendingReapproval: 'Yeniden onay bekleniyor',
    PolicyUnavailable: 'Tolerans politikası yok',
    Unreadable: 'Okunamadı',
  } satisfies Record<RealizationState, string>,
  /** SAT-D29 / SAT-D31: "Tamamlandı + uyarı işareti". */
  warningMark: 'Tolerans uyarısı',
  /** SAT-D30: "Tamamlandı + onaylı fazla teslim". */
  approvedOverDeliveryMark: 'Onaylı fazla teslim',
  /** SAT-D17: a line a user closed short (its cancelled remainder is in the "Kapatılan kalan" column). */
  lineClosedMark: 'Eksik kapatıldı',
  lineClosedNote:
    '"Eksik kapatıldı" işaretli satırlar kullanıcı tarafından kapatıldı; teslim edilmeyen kalan "Kapatılan kalan" sütununda ' +
    'iptal edilen kalan olarak gösterilir ve bu satırlara yeniden sevk yapılmaz.',
  readyToClose: {
    label: 'Kapanmaya hazır',
    yes: 'Evet',
    no: 'Hayır',
    yesNote: 'Tüm eksenler tamamlandı. Sipariş kendiliğinden kapanmaz; kapatma kullanıcı işlemidir.',
    noSourceNote: (axes: string) =>
      `Durumu bildirilmeyen ya da okunamayan eksenler var (${axes}). Bu eksenler tamamlanmış sayılmadığından sipariş ` +
      'kapanmaya hazır görünmez. Sipariş hiçbir durumda kendiliğinden kapanmaz.',
    openNote: 'Tüm eksenler tamamlanmadı. Sipariş hiçbir durumda kendiliğinden kapanmaz; kapatma kullanıcı işlemidir.',
  },
  realizationHeading: 'Gerçekleşme ve teslim toleransı',
  basis: 'Ölçüm esası',
  basisEarlier: (basis: string, current: string) =>
    `Yeni ticari revizyon (${current}) onay bekliyor; gerçekleşme son onaylı revizyonun (${basis}) miktarlarına göre ölçülüyor. ` +
    'Onaylanmamış miktarlar esas alınmaz.',
  pendingReapproval:
    'Yeni ticari revizyon onay bekliyor ve son onaylı revizyonun miktarları birebir alınamadı. Esas miktar sütunu güncel ' +
    '(henüz onaylanmamış) revizyonun sipariş miktarını gösterir; onaylı bir ölçüm esası olmadığı için gerçekleşme değerlendirilmedi.',
  tolerance: 'Teslim toleransı',
  toleranceBand: (warn: string, approval: string, block: string) => `Uyarı %${warn} · Onay %${approval} · Blok %${block}`,
  toleranceProfile: 'Tolerans profili sürümü',
  toleranceWindow: 'Profilin geçerliliği',
  toleranceOpenEnded: 'süresiz',
  toleranceEvaluatedOn: 'Değerlendirilen tarih (sipariş tarihi)',
  toleranceNotNeeded: 'Henüz sevk ya da kapanış olmadığı için tolerans gerekmedi.',
  policyUnavailable: (date: string) =>
    `Sipariş tarihinde (${date}) geçerli, onaylı bir teslim toleransı Ayarlar'da bulunamadı; tolerans gerektiren satırlar ` +
    'değerlendirilmedi. Varsayılan bir yüzde kullanılmaz.',
  realizationUnreadable:
    'Teslim kayıtları (Lojistik) okunamadı; miktar ve durum gösterilmiyor. Hiçbir satır başlamamış ya da tamamlanmış sayılmaz.',
  warningNote:
    'Uyarı bandındaki sapma tamamlandı sayılır ve tolerans uyarısıyla işaretlenir.',
  awaitingApprovalNote:
    'Fazla teslim onay bandında; fazla teslim onayı kaydedilene kadar satır "Onay bekliyor" görünür.',
  outsideToleranceNote: 'Fazla teslim blok bandında; satır tolerans dışıdır.',
  returnsNote: 'Onaylı müşteri iadeleri teslim edilen miktardan düşülmez; ayrı sütunda gösterilir.',
  empty: 'Siparişte gerçekleşmesi ölçülecek satır yok.',
  linesCaption: 'Satır bazında gerçekleşme (sipariş biriminde)',
  column: {
    lineNo: 'Satır',
    product: 'Ürün',
    ordered: 'Esas miktar',
    shipped: 'Sevk edilen',
    delivered: 'Teslim edilen',
    deviation: 'Sapma',
    band: 'Tolerans bandı',
    state: 'Durum',
    closedRemainder: 'Kapatılan kalan',
    approvedReturned: 'Onaylı iade',
    unit: 'Birim',
  },
  deviation: {
    None: 'Sapma yok',
    Under: (quantity: string) => `Eksik ${quantity}`,
    Over: (quantity: string) => `Fazla ${quantity}`,
  },
  band: {
    Within: 'Tolerans içinde',
    Warn: 'Uyarı bandı',
    Approval: 'Onay bandı',
    Block: 'Blok bandı',
  } satisfies Record<RealizationBand, string>,
  notRead: 'Okunamadı',
  notMeasured: 'Ölçülmedi',
  notApplicable: 'Yok',
} as const

/** API-03 / UI-15: the order totals card (SAT-D11, delegation No 15). Every amount is the server's; the screen computes none. */
/**
 * MOD-03 → Sales (SAT-D93/D139/D140/D147/D148): the Settings line tax port's and Sales' reason codes in words. An unknown code
 * is shown as itself (a newer server), never hidden.
 */
const TAX_REASON_TEXT: Readonly<Record<string, string>> = {
  tax_snapshot_missing: 'satırın vergi kaydı yok (vergi bağlantısından önce yazılmış)',
  tax_rate_incomplete: 'vergi kaydı eksik',
  tax_unresolved: 'Ayarlar vergi bilgisini veremedi',
  buyer_document_missing: 'alıcının belgesi (no, tarih) siparişte yok',
  product_item_type_missing: 'ürün kartında kalem tipi seçilmemiş',
  product_not_found: 'ürün bulunamadı',
  item_type_unknown: 'kalem tipi tanınmıyor',
  item_type_default_missing: "Ayarlar'da bu kalem tipinin varsayılan vergisi girilmemiş",
  exemption_code_missing: 'istisna kodu seçilmemiş',
  withholding_code_missing: "Ayarlar'da tevkifat kodu girilmemiş",
  code_not_in_list: "kod Ayarlar'daki listede yok",
  code_list_missing: "Ayarlar'da kod listesi girilmemiş",
  withholding_threshold_missing: "Ayarlar'da tevkifat eşiği (VUK 232) girilmemiş",
  buyer_situation_unknown: "alıcı durumu Ayarlar'daki listede yok",
  buyer_situation_list_missing: "Ayarlar'da alıcı durumu listesi yok",
}

export const taxReasonText = (code: string): string => TAX_REASON_TEXT[code] ?? code

/** MOD-03 → Sales: the order's tax card (S-04) and the tax inputs of the order forms. */
export const ORDER_TAX_TEXT = {
  heading: 'Vergi (KDV / tevkifat)',
  note:
    "Satırların KDV ve tevkifatı Ayarlar'daki vergi tanımından, ürünün kalem tipine ve siparişin alıcı durumuna göre sunucuda " +
    'belirlenir ve satırda saklanır; ekranda hesaplanmaz. Değer girilmemişse "hesaplanamıyor" görünür, tahmin edilmez.',
  subject: 'sipariş vergisi',
  forbidden: 'Vergi bilgileri fiyat bilgisidir; fiyatları görme yetkiniz olmadığı için gösterilmiyor.',
  noLines: 'Siparişte satır yok.',
  unreadable: 'Vergi bilgisi okunamadı; hiçbir oran gösterilmiyor.',
  serviceUnavailable: 'Vergi servisi şu anda yanıt veremiyor; biraz sonra yeniden deneyin.',
  buyerSituation: 'Alıcı vergi durumu',
  buyerSituationMissing: 'Seçilmemiş (vergi bağlantısından önce yazılmış sipariş)',
  exemptionCode: 'İstisna kodu',
  document: 'Alıcı belgesi',
  documentValue: (number: string, date: string) => `${number} · ${date}`,
  none: 'Yok',
  linesCaption: 'Satır vergileri',
  column: {
    lineNo: 'Satır',
    product: 'Ürün',
    basis: 'Dayanak',
    vat: 'KDV',
    withholding: 'Tevkifat',
    codes: 'Kodlar',
    state: 'Durum',
    invoice: 'Fatura için eksik',
  },
  origin: { Default: "Ayarlar varsayılanı", Override: 'Satırda değiştirildi' } as Readonly<Record<string, string>>,
  overrideBy: (reason: string, by: string) => `Gerekçe: ${reason} (${by})`,
  vatState: (state: string | null, percent: string | null) =>
    state === 'Resolved' && percent !== null ? `%${percent}`
      : state === 'Exempt' ? 'KDV yok (istisna)'
        : state === 'ZeroRated' ? 'KDV %0'
          : 'Hesaplanamıyor',
  withholdingState: (state: string | null, percent: string | null) =>
    state === 'Resolved' && percent !== null ? `KDV'nin %${percent}'i`
      : state === 'NotApplied' ? 'Uygulanmaz'
        : 'Hesaplanamıyor',
  code: (label: string, code: string | null, state: string | null) =>
    state === 'NotRequired' || state === null ? null : `${label}: ${code ?? 'yok'}`,
  rateComputed: 'Hesaplanıyor',
  rateNoSource: 'Hesaplanamıyor',
  invoiceReady: 'Eksik yok',
  itemType: { Steel: 'Demir', Scrap: 'Hurda', Service: 'Hizmet' } as Readonly<Record<string, string>>,
  situationFallback: (code: string) => code,
  // Form inputs (create, header revision, price revision).
  /** Screen review C4: the group is named apart from its first field, so the name is not read twice. */
  buyerTaxLegend: 'Alıcı vergisi',
  buyerSituationLabel: 'Alıcı vergi durumu',
  buyerSituationHint:
    "Ayarlar'daki alıcı durumu listesinden seçilir; yeni sipariş “Normal” başlar. İhraç kayıtlı / istisna belgeli " +
    'alıcıda KDV %0 olur; istisna kodu ve belge bilgisi eksikse fatura bekler.',
  optionsLoading: 'Alıcı durumları okunuyor…',
  optionsUnavailable: "Alıcı durumu listesi okunamadı; sipariş “Normal” alıcı durumuyla açılır.",
  situationUnverified: 'Müşterinin vergi durumu doğrulanamadı. Yeniden deneyin.',
  situationUnverifiedEffect: 'Şimdi kaydederseniz sipariş “Normal” alıcı durumuyla açılır; faturadan önce vergi durumu kontrol edilmelidir.',
  situationRetry: 'Yeniden dene',
  situationRetrying: 'Okunuyor…',
  keptValuesLabel: 'Korunan değerler',
  optionsEmpty: (reason: string | null) => `Ayarlar'da alıcı durumu listesi yok (${reason === null ? '—' : taxReasonText(reason)}).`,
  exemptionCodeLabel: 'İstisna kodu',
  exemptionCodeNone: 'Seçilmedi (fatura bekler)',
  exemptionCodesEmpty: "Ayarlar'da istisna kodu listesi henüz girilmemiş; kod seçilemez, fatura bekler.",
  documentNoLabel: 'Belge numarası',
  documentDateLabel: 'Belge tarihi',
  documentHint: 'Belge numarası ve tarihi birlikte girilir; eksikse sipariş açılır ama fatura bekler.',
  lineTaxLabel: 'Vergi',
  lineTaxMode: { keep: 'Değiştirme', default: "Ayarlar varsayılanına dön", override: 'Satırda değiştir' } as const,
  lineTaxSituation: 'Satırın alıcı durumu',
  lineTaxItemType: 'Kalem tipi varsayılanı',
  lineTaxItemTypeProduct: 'Ürünün kendi kalem tipi',
  lineTaxReason: 'Değişiklik gerekçesi',
  lineTaxHint:
    "Yalnız Ayarlar'daki değerler seçilir (KDV oranı ve tevkifat oranı listeleri; %0 KDV istisna kodu ister); " +
    'gerekçe zorunludur ve sipariş onayıyla birlikte onaylanır. Onaylı siparişte değişiklik yeni revizyon açar.',
  lineTaxVatRate: 'KDV oranı (Ayarlar listesinden)',
  lineTaxWithholdingRatio: 'Tevkifat oranı (Ayarlar listesinden)',
  lineTaxRateDefault: 'Varsayılandaki oran',
  rateListEmpty: "Ayarlar'da oran listesi henüz girilmemiş; yalnız varsayılan oran kullanılabilir.",
  /** Review A P3: a price revision re-reads every line's tax from Settings, also the lines whose tax choice is not touched. */
  reresolveHint:
    "Kaydedince satırların vergisi Ayarlar'dan yeniden okunur — vergisi değiştirilmeyen satırlar da (o güne kadar Ayarlar'da bir " +
    'değer değiştiyse yeni değer gelir).',
  buildError: {
    'situation-required': 'Alıcı vergi durumu seçin.',
    'document-incomplete': 'Belge numarası ve tarihi birlikte girilir.',
    'situation-unverified': 'Müşterinin vergi durumu doğrulanamadı; girdiğiniz belge ve istisna kodu korunuyor. Listeyi yeniden deneyin, sonra kaydedin.',
    'tax-situation-required': 'Satırın vergisi değişiyorsa alıcı durumunu seçin.',
    'tax-reason-required': 'Satırın vergisi değişiyorsa gerekçe yazın.',
  } as const,
} as const

export const ORDER_TOTALS_TEXT = {
  heading: 'Sipariş toplamları',
  note:
    'Tutarlar sunucudaki tek hesaplayıcıdan gelir: satır tutarı miktar × net birim fiyattır ve satır bazında para birimi ölçeğine ' +
    'yarı-yukarı yuvarlanır; belge toplamları satırların toplamıdır. Ekranda yeniden hesaplanmaz.',
  subject: 'sipariş toplamları',
  unreadable: 'Toplamlar okunamadığı için hiçbir tutar gösterilmiyor; hiçbir tutar sıfır sayılmaz.',
  serviceUnavailable:
    'Toplam servisi şu anda yanıt veremiyor (Satış kaydı ya da yetki tanımı okunamadı). Tutarlar gösterilmiyor; biraz sonra yeniden deneyin.',
  forbidden: 'Sipariş toplamları fiyat bilgisidir; fiyatları görme yetkiniz olmadığı için gösterilmiyor.',
  supportCode: (correlationId: string) => `Destek kodu: ${correlationId}`,
  revision: (revision: string, version: string) => `${revision} · sürüm ${version}`,
  revisionLabel: 'Hesaplanan revizyon',
  currency: 'Para birimi',
  currencyNote: 'Tutarlar siparişin kendi para biriminde; kur çevrimi yapılmaz.',
  documentHeading: 'Belge toplamı',
  linesCaption: 'Satır tutarları (sipariş biriminde)',
  net: 'Net tutar (KDV hariç)',
  vat: 'KDV',
  withheld: 'Tevkif edilen KDV',
  gross: 'KDV dahil toplam',
  payable: 'Ödenecek tutar',
  incomplete: (unpriced: number, unconvertible: number, outOfRange: number) =>
    [
      unpriced > 0 ? `${unpriced} satırın fiyatı yok` : null,
      unconvertible > 0 ? `${unconvertible} satırın fiyat birimi sipariş biriminden farklı (birim çevrimi yapılmaz)` : null,
      outOfRange > 0 ? `${outOfRange} satırın tutarı sistemin sayı sınırını aşıyor` : null,
    ].filter((part) => part !== null).join('; ') +
    '. Bu satırlar tutar taşımadığı için belge toplamı gösterilmiyor; kısmi toplam sipariş tutarı sanılmasın.',
  documentOutOfRange:
    'Satır tutarları hesaplandı ama belge toplamı sistemin sayı sınırını aşıyor; toplam gösterilmiyor (kesilmiş bir tutar gösterilmez).',
  noLines: 'Siparişte satır yok; toplanacak tutar yok.',
  taxNoSource: (lines: number) =>
    `${lines} satırın vergisi hesaplanamıyor (Ayarlar'da değer girilmemiş ya da satırın vergi kaydı yok; nedeni satırda yazıyor). ` +
    'KDV, tevkifat, KDV dahil toplam ve ödenecek tutar gösterilmiyor; sıfır sayılmaz.',
  taxPartial: 'Bazı satırların vergisi hesaplanamadığı için belge vergi toplamı gösterilmiyor.',
  /** MOD-03 → Sales: why a line's tax is not computed (the server's reason code in words). */
  taxReason: (code: string) => `Vergi: ${taxReasonText(code)}`,
  column: {
    lineNo: 'Satır',
    product: 'Ürün',
    quantity: 'Miktar',
    netUnitPrice: 'Net birim fiyat',
    netAmount: 'Net tutar',
    vatPercent: 'KDV oranı',
    vat: 'KDV',
    withheld: 'Tevkifat',
    payable: 'Ödenecek',
    state: 'Durum',
  },
  lineState: {
    Computed: 'Hesaplandı',
    Unpriced: 'Fiyat yok',
    PriceUnitNotOrderUnit: 'Fiyat birimi farklı',
    AmountOutOfRange: 'Tutar sınır dışı',
  } satisfies Record<LineTotalState, string>,
  taxState: {
    Computed: 'Hesaplandı',
    NoSource: 'Kaynağı yok',
    NotComputed: 'Hesaplanmadı',
  } satisfies Record<TaxState, string>,
  percent: (value: string) => `%${value}`,
  notAvailable: 'Yok',
} as const

/**
 * API-04 / S-04: the read-only header summary — the due terms and the sales owner as the header read answers them. The due
 * terms are price information (`sales.orders.price.read`); without it they are named as withheld, never as "no due terms".
 */
export const HEADER_SUMMARY_TEXT = {
  dueTerms: 'Vade',
  salesOwner: 'Satış sorumlusu',
  loading: 'Okunuyor…',
  unreadable: 'Okunamadı',
  forbidden: 'Okuma yetkiniz yok',
  dueTermsWithheld: 'Gizli (fiyat görme yetkisi gerekir)',
  noDueTerms: 'Vade tanımlı değil',
  noSalesOwner: 'Atanmadı',
  /** One instalment in words: its share, its due type and from which date its days run. */
  instalment: (sharePercent: string, basis: DueBasis, daysAfter: number) =>
    basis === 'OrderDate'
      ? `%${sharePercent} · Nokta vade · sipariş tarihinden ${daysAfter} gün sonra`
      : `%${sharePercent} · Sevk vadesi · her sevkin tarihinden ${daysAfter} gün sonra`,
} as const

/**
 * API-04 (DEC-SAL-002, DEC-SAL-008, SAT-D27, SAT-D103): the S-04 header revision — customer account, currency, due terms
 * ("vade"), sales owner and delivery information. Every rule is the server's; these texts only say what it decided.
 */
export const HEADER_REVISION_TEXT = {
  open: 'Başlığı revize et',
  heading: 'Başlık revizyonu',
  close: 'Başlık revizyonundan vazgeç',
  description:
    'Cari hesabı, para birimini, vadeyi, satış sorumlusunu ve teslim bilgisini gerekçeyle değiştirin. Satırlar, fiyatlar ve termin bu revizyonda değişmez.',
  approvedWarning:
    'Onaylı siparişte yalnız satış sorumlusu veya teslim bilgisi değişirse sipariş onaylı kalır; değişiklik gerekçesiyle kaydedilir. ' +
    'Vade, cari hesap veya para birimi değişirse mevcut revizyon başlığıyla arşivlenir ve sipariş yeni revizyonla yeniden onaya ' +
    'girer; vade değişirken sevkiyat son onaylı revizyonla sürer, fatura onay gelene kadar bekler.',
  customerWarning:
    'Satırlarında fiyat olan ya da sevki (tahsis, yükleme, irsaliye) başlamış siparişte cari hesap ve para birimi değiştirilemez; ' +
    'yanlışsa sipariş iptal edilip yeni sipariş açılır. Cari hesap veya para birimi değişirse sipariş yeniden onaylanana kadar sevk edilmez.',
  pendingCustomer: 'Bu siparişin onay bekleyen revizyonu cari hesabı veya para birimini değiştiriyor; onaylanana kadar sevk edilmez.',
  stateUnavailable: 'Onay bekleyen, geri çekilmiş, iptal edilmiş veya kapatılmış siparişte başlık revizyonu yapılamaz.',
  loading: 'Sipariş başlığı okunuyor…',
  readFailed: 'Sipariş başlığı okunamadı; revizyon formu açılamadı.',
  readForbidden: 'Bu siparişin başlığını okuma yetkiniz yok.',
  retryRead: 'Başlığı yeniden oku',
  dueTermsWithheld:
    'Vade koşulları fiyat görme yetkisiyle gösterilir. Bu yetki olmadan başlık revizyonu yapılamaz; vade bilinmeden değiştirilmez.',
  account: 'Cari hesap',
  accountsUnavailable: 'Cari listesi okunamadı; cari hesap değiştirilemez.',
  currentAccount: 'Mevcut cari hesap',
  currency: 'Para birimi',
  currenciesUnavailable: 'Para birimi listesi okunamadı; para birimi değiştirilemez.',
  currentCurrency: 'Mevcut para birimi',
  deliveryAddress: 'Teslim adresi',
  contact: 'Teslim iletişim kişisi',
  none: 'Yok',
  contactUnavailable: 'Seçilen carinin adres ve kişi listesi okunamadı.',
  current: (id: string) => `Mevcut kayıt (${id})`,
  salesOwner: 'Satış sorumlusu',
  salesOwnerSearch: 'Satış sorumlusu ara',
  salesOwnersUnavailable: 'Satış sorumlusu listesi okunamadı; satış sorumlusu değiştirilemez.',
  salesOwnersMore: 'Daha fazla kişi var; aramayı daraltın.',
  dueTerms: 'Vade',
  noDueTerms: 'Vade tanımlı değil. Vade girilmeden sipariş onaylanamaz.',
  addDueTerms: 'Vade tanımla',
  removeDueTerms: 'Vadeyi kaldır',
  addInstalment: 'Taksit ekle',
  removeInstalment: (no: number) => `${no}. taksiti kaldır`,
  instalment: (no: number) => `${no}. taksit`,
  basis: 'Vade tipi',
  basisName: {
    OrderDate: 'Nokta vade (sipariş tarihi + gün)',
    ShipmentDate: 'Sevk vadesi (her sevkin tarihi + gün)',
  },
  daysAfter: 'Gün',
  sharePercent: 'Pay (%)',
  mixedDueTermsHint:
    'Her taksitin vade tipi ayrı seçilir; bir kısmı nokta vade, bir kısmı sevk vadesi olan karma vade de girilebilir.',
  dueTermsHint:
    'Nokta vadede vade sipariş tarihinden, sevk vadesinde her sevkin kendi tarihinden hesaplanır; takvim günü sayılır, hafta sonu ' +
    've tatil günü kaydırılmaz. Taksitlerde payların toplamı tam 100 olmalıdır; tutarlar kuruşa yuvarlanır, kalan fark son taksite eklenir.',
  reason: 'Revizyon gerekçesi',
  reasonHint: 'Zorunlu; en fazla 4000 karakter.',
  submit: 'Başlık revizyonunu kaydet',
  submitting: 'Başlık revizyonu gönderiliyor…',
  unknown: 'İşlemin sonucu alınamadı; kaydedilmiş olabilir. Yeni işlem başlatmayın, sayfayı yenilemeyin; aynı işlemi yeniden deneyin. Böylece işlem iki kez kaydedilmez.',
  completed: 'Başlık revizyonu kaydedildi. Sipariş yeniden onaya gönderilmelidir.',
  completedUnapproved: 'Başlık revizyonu kaydedildi.',
  completedNoReapproval: 'Başlık değişikliği kaydedildi; yalnız satış sorumlusu veya teslim bilgisi değiştiği için sipariş onaylı kalır.',
  replayed: 'Bu başlık revizyonu daha önce kaydedilmişti; güncel sipariş gösteriliyor.',
  retry: 'Aynı revizyonu tekrar dene',
  abandon: 'Bu denemeyi bırak',
  unauthenticated: 'Oturumunuz sona erdi; başlık revizyonu uygulanmadı.',
  forbidden: 'Bu şirkette başlık revizyonu (veya fiyat görme) yetkiniz yok; işlem uygulanmadı.',
  notFound: 'Sipariş bulunamadı; işlem uygulanmadı.',
  conflict: 'Başlık revizyonu uygulanmadı; güncel kayıt yeniden okunuyor.',
  versionConflict: 'Kayıt sürümü değişti; güncel başlığı yeniden inceleyin.',
  validation: 'Başlık revizyonu uygulanmadı; alanları ve gerekçeyi kontrol edin.',
  unavailable: 'Bağlı kayıt sahiplerine şu anda ulaşılamıyor; başlık değiştirilmedi. Daha sonra tekrar deneyin.',
  unexpected: 'Başlık revizyonu uygulanmadı. Beklenmeyen bir yanıt alındı.',
  blockedSource: (source: string) =>
    source === 'inventory.active-allocations' ? 'Aktif stok tahsisi var.'
      : source === 'logistics.loading-without-dispatch-note' ? 'Yükleme talimatı satırı var.'
        : source === 'invoicing.uninvoiced-dispatch-notes' ? 'Onaylı irsaliye var.'
          : `Bağlı kayıt: ${source}`,
  /** The server's field codes the screen explains (the field names the member). */
  fieldCode: {
    // SAT-D175 (EK25): a linked production plan or customer-goods allocation locks the subcontract order's customer.
    sales_subcontract_customer_locked:
      'Fason hizmet siparişine bağlı üretim planı ya da müşteri malı tahsisi varken siparişin carisi değiştirilemez.',
    // SAT-D152 (EK21): the quote's customer stays on the converted order.
    sales_header_revision_quote_customer:
      'Tekliften dönen siparişin carisi değiştirilemez; başka müşteri için sipariş iptal edilip yeni teklif ya da sipariş açılır.',
    // SAT-D157 (EK21): the split is refused, never repaired.
    sales_due_terms_amount_not_splittable: 'Tutar bu kadar taksite bölünemez; daha az taksit girin.',
    sales_header_revision_priced_lines:
      'Satırlarında fiyat olan siparişte cari hesap ve para birimi değiştirilemez; yanlışsa sipariş iptal edilip yeni sipariş açılır.',
    // SAT-D373 (temporary, until the SAT-S8 transfer rule): an active future supply allocation locks the whole header.
    sales_revision_future_allocation_present:
      'Siparişe bağlı aktif ileri tarihli tahsis (gelecek tedarik ayırması) varken sipariş başlığı değiştirilemez; önce tahsis kendi ekranında kaldırılır.',
    sales_due_terms_required: 'Vade girilmeden sipariş onaylanamaz.',
    sales_revision_no_change: 'Başlıkta hiçbir değer değişmedi; onay boşuna düşürülmez.',
    owner_reference_invalid: 'Seçilen kayıt geçerli değil (pasif, bu cariye ait değil veya satış sorumlusu olamaz).',
    sales_due_terms_shares_not_whole: 'Taksit paylarının toplamı tam olarak 100 olmalıdır.',
    sales_due_terms_sequence_invalid: 'Taksitler 1’den başlayarak sırayla numaralanmalıdır.',
    sales_due_terms_days_out_of_range: 'Vade günü izin verilen aralığın dışında.',
    sales_due_terms_share_invalid: 'Taksit payı 0’dan büyük, en fazla 100 olmalıdır.',
    sales_due_terms_instalment_count_out_of_range: 'Taksit sayısı izin verilen aralığın dışında.',
    sales_revision_reason_required: 'Revizyon gerekçesi zorunludur.',
    passive_company_account: 'Seçilen cari hesap pasif.',
    unsupported_currency: 'Seçilen para birimi siparişin tarihinde kullanılamıyor.',
  } as Readonly<Record<string, string>>,
  localError: (error: { readonly kind: string; readonly row?: number; readonly error?: string }) =>
    error.kind === 'reason-required' ? 'Revizyon gerekçesi zorunludur.'
      : error.kind === 'no-instalment' ? 'En az bir taksit girin veya vadeyi kaldırın.'
        : error.kind === 'days' ? `${error.row}. taksitte gün 0 ile 36600 arasında tam sayı olmalıdır.`
          : error.kind === 'share' ? `${error.row}. taksitte pay 0’dan büyük bir sayı olmalıdır.`
            : error.kind === 'buyer-tax' && error.error === 'situation-unverified' ? ORDER_TAX_TEXT.buildError['situation-unverified']
              : error.kind === 'buyer-tax' ? 'Alıcı vergi durumunu seçin; belge numarası ve tarihi birlikte girilir.'
              : 'Başlıkta hiçbir değer değişmedi; onay boşuna düşürülmez.',
} as const

/** SAT-D436 / SAT-D439 / SAT-D437 (AK-4, AK-5): the kg price indicator and the piece line's kg facts. */
export const KILOGRAM_PRICE_TEXT = {
  heading: 'Kg fiyatı ve gerçekleşme',
  subject: 'kg fiyatı',
  note: 'Kg fiyatı bilgi göstergesidir; maliyet değildir ve tutarı değiştirmez. Belge para birimindedir, kur kullanılmaz.',
  pending: 'Kg fiyatı göstergesi formül doğrulaması (golden) ana dala girene kadar kapalıdır.',
  unreadable: 'Kg fiyatı okunamadı; sipariş bilgileri etkilenmez. Sipariş yeniden açıldığında kg fiyatı yeniden okunur.',
  line: (lineNo: number) => `${lineNo}. satır`,
  theoreticalKg: 'Teorik kg',
  theoreticalPrice: 'Teorik kg fiyatı',
  invoicedQuantity: 'Faturalanan miktar',
  invoicedAmount: 'Faturalanan tutar',
  actualKg: 'Gerçek (kantar) kg',
  actualPrice: 'Gerçek kg fiyatı',
  kgDifference: 'Teorik farkı (kg)',
  deviationPercent: 'Teorik farkı (%)',
  documentTheoretical: 'Belge teorik kg fiyatı',
  documentActual: 'Belge gerçek kg fiyatı',
  none: '—',
  /** SAT-D436/SAT-D439: the document currency per kg (the response's currency; no rate). */
  perKg: (value: string, currency: string) => `${value} ${currency}/kg`,
  /** Shown in place of the currency code when the currencies reference is not held or not read — never the raw identity. */
  currencyUnnamed: 'belge para birimi',
  /** An invoice kg price line the invoice does not have: the block is not shown (fail-closed, never a made-up line number). */
  unmatchedLine: 'Kg fiyatı satırları faturanın satırlarıyla eşleşmiyor; gösterge gösterilmiyor.',
  percent: (value: string) => `%${value}`,
  state: {
    Shown: '',
    TheoreticalKgUnavailable: 'Teorik kg yok (onaylı kg/adet kaydı bulunmuyor)',
    WeighedKgUnavailable: 'Gerçek kg yok (faturalanmış ve tartılmış miktar bulunmuyor)',
    ZeroKg: 'Kg sıfır; kg fiyatı hesaplanamaz',
    AmountUnavailable: 'Tutar yok; kg fiyatı hesaplanamaz',
    DocumentNotAllKilogramLines: 'Belge düzeyi gösterilmez: bütün satırlar kg’li mal satırı değil',
    OutOfRange: 'Değer gösterilemiyor',
  },
  kilogramsPerUnit: 'Teorik kg/adet (onayda kaydedildi)',
  invoiceTheoreticalKg: 'Teorik kg (bilgi)',
  invoiceActualKg: 'Gerçek kg (bilgi)',
} as const

/** AG-049: the four quantity buckets (server figures; the screen recomputes nothing). */
export const QUANTITY_BUCKETS_TEXT = {
  heading: 'Miktar özeti',
  subject: 'Kalem',
  productUndetermined: 'Ürünü belirlenmemiş',
  notRequested: 'Sevki istenmemiş',
  openRequested: 'Açık istek',
  countedShipped: { commitment: 'Bağlantıya sayılan', orderLine: 'Satıra sayılan' },
  overShipped: 'Fazla sevk',
  overShippedNote: { commitment: 'Bağlantı payını aşan sevk', orderLine: 'Satır miktarını aşan sevk' },
  totalShipped: 'Siparişten sevk edilen toplam',
  requestedBeyondShare: 'Paydan fazla istek',
  remaining: { commitment: 'Bağlantıda kalan', orderLine: 'Satırda kalan' },
  returned: 'İade edilen',
  withCustomer: 'Müşteride kalan',
  shareCorrection: (quantity: string) => `Pay düzeltmesi bekliyor: ${quantity} iade edildiği hâlde bağlantıya sayılıyor. Pay kendiliğinden değişmez; yetkili, gerekçesini yazarak payı bu kadar azaltabilir.`,
  unknown: 'Hesaplanamadı',
  note: 'Dört kova birbirini dışlar ve toplamları bağlantıya (siparişte satır miktarına) eşittir. Siparişten sevk edilenin yalnız pay kadarı bağlantıya sayılır; üstü "Fazla sevk"te görünür ve sonradan bağlanırsa yeni sevk olmadan bağlantıya geçer. "Paydan fazla istek" payın karşılamadığı açık istektir; varsa dört kovanın toplamı o kadar fazla çıkar. İstek olmadan yapılan sevk de sayılır ve isteği kapatmaz. Kaynağı okunamayan kova "Hesaplanamadı" görünür. Sayılar sunucudan gelir.',
  commitmentRow: 'Bağlantı',
  orderLineRow: (lineNo: number) => `Satır ${lineNo}`,
} as const
