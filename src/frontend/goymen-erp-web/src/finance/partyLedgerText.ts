/**
 * User text of the first-release party ledger (cari hesap ekstresi). Turkish, in one localizable file.
 */

import type { PartyLedgerBalanceSide, PartyLedgerEntryKind } from './partyLedgerContract'

export const LEDGER_TITLE = 'Cari ekstre'
export const LEDGER_OPEN = 'Cari ekstre'
export const LEDGER_OPEN_HINT = 'Bu cari hesabın kesinleşmiş finans kayıtlarını tarih aralığıyla gösterir.'
export const LEDGER_NOTICE =
  'Yalnız kesinleşmiş kayıtlar: fatura taksitleri (açık kalem), tahsilatlar, ters kayıtlar, çek/senet tahsilleri ve '
  + 'ödemeler. Taslaklar ve dağıtımlar (kapama) satır değildir; dağıtım bakiyeyi değiştirmez.'
/** M-01: the same notice as the accounting screen's — the invoice vouchers are in Mikro. */
export const LEDGER_MIKRO_NOTICE = 'Fatura fişleri Mikro\'dadır; bu mizan resmî bakiye değildir.'
export const LEDGER_NO_CARRY_FORWARD =
  'Bu aralık için geçerli dönem devir fişi yok: bakiye sıfırdan başlar; önceki kayıtlar taşınmaz.'
export const LEDGER_PERIOD_CARRY =
  'Aralık başlangıç bakiyesi kesinleşmiş dönem devir fişi ve aralık öncesi kayıtlarından gelir; yeni hareket değildir.'
export const LEDGER_OPENING_BALANCE = 'Aralık başlangıç bakiyesi'
export const LEDGER_CARRY_SOURCE = 'Dönem devir fişi'
export const LEDGER_PER_CURRENCY = 'Her para birimi ayrı gösterilir; tutarlar çevrilmez ve toplanmaz.'
export const LEDGER_FROM = 'Başlangıç tarihi'
export const LEDGER_TO = 'Bitiş tarihi'
export const LEDGER_SHOW = 'Ekstreyi göster'
export const LEDGER_RANGE_INVALID = 'Başlangıç ve bitiş için geçerli tarihler seçin; bitiş başlangıçtan önce olamaz.'
export const LEDGER_EMPTY = 'Bu aralıkta bu cari hesap için kesinleşmiş kayıt yok.'
export const LEDGER_TOO_MANY =
  'Bu aralıkta tek ekstrede gösterilebilecekten fazla kayıt var. Bakiyeyi eksik göstermemek için ekstre verilmedi; '
  + 'aralığı daraltın.'
export const LEDGER_REFUSED_INVALID = 'Sunucu bu tarih aralığını kabul etmedi; aralığı kontrol edin.'
export const LEDGER_UNAVAILABLE =
  'Cari ekstre şu anda alınamadı: bu okuma henüz yetkilendirilmemiş olabilir ya da servis geçici olarak kapalı.'
export const LEDGER_FORBIDDEN = 'Bu cari hesabın ekstresini görme yetkiniz yok.'
export const LEDGER_NEEDS_ACCOUNT = 'Cari ekstre bir cari hesaptan açılır; cari ve hesabı eksik ya da geçersiz.'
export const LEDGER_BACK = 'Tahsilat taslaklarına dön'

export const COLUMN_DATE = 'Tarih'
export const COLUMN_KIND = 'İşlem'
export const COLUMN_SOURCE = 'Kaynak'
export const COLUMN_DUE = 'Vade'
export const COLUMN_DEBIT = 'Borç'
export const COLUMN_CREDIT = 'Alacak'
export const COLUMN_BALANCE = 'Bakiye'
export const TOTALS = 'Toplam'
export const CLOSING_BALANCE = 'Aralık sonu bakiyesi'

export const KIND_LABEL: Readonly<Record<PartyLedgerEntryKind, string>> = {
  OpenItem: 'Satış faturası taksiti (alacak)',
  ManualReceipt: 'Tahsilat',
  ManualReceiptReversal: 'Tahsilat ters kaydı',
  CustomerInstrumentCollection: 'Çek/senet tahsili',
  ManualBankPayment: 'Ödeme',
  PayableOpenItem: 'Alış faturası taksiti (borç)',
  OpenItemCancellation: 'Satış faturası iptali (ters kayıt)',
  PayableOpenItemCancellation: 'Alış faturası iptali (ters kayıt)',
  ManualBankPaymentReversal: 'Ödeme ters kaydı',
  OpeningBalanceDebit: 'Açılış bakiyesi (borç)',
  OpeningBalanceCredit: 'Açılış bakiyesi (alacak)',
  OpeningBalanceDebitReversal: 'Açılış bakiyesi ters kaydı (borç açılışının)',
  OpeningBalanceCreditReversal: 'Açılış bakiyesi ters kaydı (alacak açılışının)',
  BalanceTransferDebit: 'Cari bakiye devir fişi (borç)',
  BalanceTransferCredit: 'Cari bakiye devir fişi (alacak)',
  GivenInstrumentIssue: 'Verilen çek/senet (tedarikçi borcu kapandı)',
  GivenInstrumentReversal: 'Verilen çek/senet iadesi / iptali (ters kayıt)',
  CurrencyConversionDebit: 'Farklı para birimiyle kapama (borç)',
  CurrencyConversionCredit: 'Farklı para birimiyle kapama (alacak)',
  CurrencyConversionReversalDebit: 'Farklı para birimiyle kapama ters kaydı (borç)',
  CurrencyConversionReversalCredit: 'Farklı para birimiyle kapama ters kaydı (alacak)',
  CustomerInstrumentEndorsement: 'Müşteri çeki/senedi ciro edildi (alacak kapandı)',
  EndorsedInstrumentToSupplier: 'Müşteri çeki/senedi tedarikçiye ciro edildi (borç kapandı)',
  CustomerInstrumentEndorsementReversal: 'Ciro edilen evrak karşılıksız döndü (alacak yeniden açıldı)',
  EndorsedInstrumentToSupplierReversal: 'Ciro edilen evrak karşılıksız döndü (borç yeniden açıldı)',
  OpeningInstrumentReceivable: 'Açılış çeki/senedi — açılış alacağı',
  OpeningInstrumentClosure: 'Açılış çeki/senedi — alacağı kapattı',
  OpeningInstrumentReopened: 'Açılış çeki/senedi karşılıksız / iade (alacak yeniden açıldı)',
  OpeningGivenInstrumentDebt: 'Açılış verilen çeki/senedi — açılış borcu',
  ExpensePaymentReceivable: 'Reddedilen masraf ödemesi — cariden alacak',
  CompanyCardPayment: 'Şirket kartıyla ödendi (borç karta geçti)',
  CompanyCardPaymentCancellation: 'Şirket kartı ödemesi iptal edildi (borç geri geldi)',
}

/** Borçlu / alacaklı from the company's view of the party's account. */
export const BALANCE_SIDE_SUFFIX: Readonly<Record<PartyLedgerBalanceSide, string>> = {
  Debit: ' (B)',
  Credit: ' (A)',
  Zero: '',
}

export const BALANCE_SIDE_HINT = '(B) borç bakiyesi — cari borçlu; (A) alacak bakiyesi — cari alacaklı.'

export const OPEN_RECEIPT = 'Tahsilatı aç'
export const OPEN_REVERSAL = 'Ters kaydı aç'
export const OPEN_ORIGINAL = 'Ters kaydedilen tahsilatı aç'
export const OPEN_INSTRUMENT = 'Çek/senedi aç'
export const OPEN_GIVEN_INSTRUMENT = 'Verilen çek/senedi aç'
export const OPEN_COLLECTION_RECEIPT = 'Tahsilat kaydını aç'
export const OPEN_PAYMENT = 'Ödemeyi aç'
export const OPEN_REVERSED_PAYMENT = 'Ters kaydedilen ödemeyi aç'
/** An admitted open item has no detail screen yet: its official document is shown by reference only. */
export const OPEN_ITEM_NO_SCREEN = 'Resmî belge (ayrıntı ekranı yok)'
/** An opening and its reversal are read on the opening balances screen; the row names the opening by reference. */
export const OPENING_BALANCE_SOURCE = 'Açılış bakiyesi'
/** FNS-D249 (2a): the rejected direct expense payment a receivable row came from (the payment screen stays closed for now). */
export const EXPENSE_PAYMENT_SOURCE = 'Masraf ödemesi'
export const COMPANY_CARD_SPEND_SOURCE = 'Şirket kartı harcaması'

export function reference(id: string): string {
  return `ref. …${id.slice(-8)}`
}

export function accountReference(partyId: string, companyAccountId: string): string {
  return `Cari ref. …${partyId.slice(-8)} · hesap ref. …${companyAccountId.slice(-8)}`
}

/** F1b / API-04: the account's all-time balance summary (hubvogal's Toplam Borç / Toplam Alacak / Bakiye). */
export const BALANCE_TITLE = 'Cari bakiye özeti'
export const BALANCE_NOTICE =
  'Bu cari hesabın bütün kesinleşmiş kayıtlarından, tarih aralığından bağımsız; her para birimi ayrı. Açık alacak ve '
  + 'açık borç, kapanmamış satış ve alış faturası taksitlerinin kalanıdır.'
export const BALANCE_COLUMN_CURRENCY = 'Para birimi'
export const BALANCE_COLUMN_DEBIT = 'Toplam borç'
export const BALANCE_COLUMN_CREDIT = 'Toplam alacak'
export const BALANCE_COLUMN_BALANCE = 'Bakiye'
export const BALANCE_COLUMN_OPEN_RECEIVABLE = 'Açık alacak (satış)'
export const BALANCE_COLUMN_OPEN_PAYABLE = 'Açık borç (alış)'
export const BALANCE_EMPTY = 'Bu cari hesap için kesinleşmiş kayıt yok.'
export const BALANCE_FORBIDDEN = 'Bu cari hesabın bakiyesini görme yetkiniz yok.'
export const BALANCE_UNAVAILABLE = 'Cari bakiye özeti şu anda alınamadı.'
export const BALANCE_TOO_MANY =
  'Bu cari hesapta tek bir özetin okuyabileceğinden fazla kayıt var; bakiye eksik kayıtla hesaplanmaz. Ekstreyi tarih aralığıyla açın.'

// B-05 (KLN-D3): the party-ledger workspace opened from Muhasebe > Cari Hesaplar and Cari > Cari Hesap Takibi.
export const WORKSPACE_TITLE_ACCOUNTING = 'Cari Hesaplar'
export const WORKSPACE_TITLE_CARI = 'Cari Hesap Takibi'
export const WORKSPACE_PICK_HINT =
  'Ekstresini ve bakiyesini görmek için bir cari hesap arayıp seçin.'
export const WORKSPACE_PICK_LABEL = 'Cari hesabı'
export const WORKSPACE_NEEDS_COMPANY = 'cari hesap ekstresi'

// AG-029 (FNS-D163/D164/D189/D205): the statement's informational TL equivalents at one rate day.
export const TRY_COLUMN = 'TL karşılığı'
export const TRY_RATE_DAY = 'Kur günü'
export const TRY_RATE_DAY_HINT =
  'TL karşılığı bilgi amaçlıdır: seçilen günün TCMB döviz satış kuruyla her satır ayrı hesaplanır. Bakiyeye girmez, para '
  + 'birimleri birbirine eklenmez. Gün seçilmezse bugünün kuru kullanılır.'
export const TRY_SUMMARY_TITLE = 'TL karşılığı (bilgi amaçlı)'
export const TRY_DEBIT = 'Borç toplamı'
export const TRY_CREDIT = 'Alacak toplamı'
export const TRY_OPENING = 'Açılış bakiyesi'
export const TRY_CLOSING = 'Kapanış bakiyesi'
export const TRY_OWN_CURRENCY = 'TL hesabı: tutarlar kendi TL karşılığıdır.'
export const TRY_WITHHELD = 'Tutarları görme yetkiniz olmadığı için TL karşılığı gösterilmiyor.'

export function tryRateLine(day: string, rate: string): string {
  return `${day} TCMB döviz satış kuru: ${rate}`
}

export function tryUnavailable(day: string | null): string {
  return day === null
    ? 'Kur günü belirlenemedi: TL karşılığı hesaplanamadı (kur yok).'
    : `${day} tarihli kur bulunamadı: TL karşılığı hesaplanamadı (kur yok). Başka bir kur günü seçebilirsiniz.`
}
