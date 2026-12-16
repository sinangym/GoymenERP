/**
 * Turkish text for H-3 (FNS-D204) — Günlük kasa/banka raporu (each treasury account's day: opening, movements, closing).
 *
 * Same rule as ./financeText.ts: chosen from a decoded state or a stable status/code, never parsed from server prose. The
 * screen shows the server's amounts only; it adds, subtracts, converts and rounds nothing (FNS-D6).
 */

import type { DailyTreasuryMovementDirection, DailyTreasuryMovementSource } from './dailyTreasuryReportContract'

export const DAILY_TREASURY_REPORT_TEXT = {
  title: 'Günlük kasa/banka raporu',
  subject: 'günlük kasa/banka raporu',
  notice:
    'Her banka ve kasa hesabı için seçilen günün açılış bakiyesi, gün içindeki girişler ve çıkışlar ile gün sonu ' +
    'bakiyesi Finans defterindeki kayıtlı hareketlerden gelir ve hesabın kendi para biriminde gösterilir. Tutarlar ve ' +
    'toplamlar sunucuda hesaplanır; farklı para birimleri toplanmaz ve çevrilmez. Banka ekstresi değildir.',
  date: 'Rapor günü',
  dateHelp: 'Boş bırakılırsa sunucunun bugünkü iş günü (Türkiye saati) raporlanır.',
  dateInvalid: 'Geçerli bir tarih seçin.',
  serverDay: 'Sunucunun bugünkü iş günü',
  reportOf: (date: string) => `${date} günü`,
  print: 'Yazdır',
  empty: 'Raporlanacak banka veya kasa hesabı yok.',
  bankHeading: 'Banka hesapları',
  cashHeading: 'Kasa hesapları',
  companyHeading: 'Şirket toplamları (para birimi bazında)',
  companyCaption: 'Tüm banka ve kasa hesaplarının para birimi bazında toplamları',
  groupHeading: (currency: string) => `Para birimi: ${currency}`,
  groupTotal: (count: number) => `Toplam (${count} hesap)`,
  accountCaption: (name: string) => `${name} — günlük özet`,
  movementsCaption: (name: string) => `${name} — günün hareketleri`,
  noMovements: 'Bu gün hareket yok.',
  /** A currency the caller cannot name: only a proposer reads Settings' candidates. */
  currencyUnnamed: (currencyId: string) => `Para birimi ${currencyId.slice(0, 8)}`,
  /** A party Cari did not present (no grant, inactive or unavailable): its identity is not guessed. */
  partyUnnamed: 'Cari (adı gösterilemiyor)',
  column: {
    account: 'Hesap',
    currency: 'Para birimi',
    opening: 'Açılış bakiyesi',
    incoming: 'Giriş toplamı',
    outgoing: 'Çıkış toplamı',
    closing: 'Kapanış bakiyesi',
    documentNumber: 'Belge no',
    counterparty: 'Cari / açıklama',
    source: 'Hareket türü',
    direction: 'Yön',
    amount: 'Tutar',
  },
  noDocumentNumber: '—',
  noCounterparty: '—',
  source: {
    OpeningBalance: 'Açılış bakiyesi',
    OpeningBalanceReversal: 'Açılış bakiyesi iptali',
    CreditDrawdown: 'Kredi kullanımı',
    CreditRepayment: 'Kredi ödemesi',
    Receipt: 'Tahsilat',
    ReceiptReversal: 'Tahsilat iptali',
    CustomerInstrumentCollection: 'Çek/senet tahsili',
    Payment: 'Ödeme',
    PaymentReversal: 'Ödeme iptali',
    GivenInstrumentPayment: 'Verilen çek/senet ödemesi',
    ExpensePayment: 'Masraf ödemesi',
    TransferOut: 'Virman (çıkış)',
    TransferIn: 'Virman (giriş)',
  } satisfies Record<DailyTreasuryMovementSource, string>,
  direction: {
    Incoming: 'Giriş',
    Outgoing: 'Çıkış',
  } satisfies Record<DailyTreasuryMovementDirection, string>,
  state: {
    badDate: 'Seçilen tarih kabul edilmedi. Geçerli bir gün seçin.',
    tooManyMovements:
      'Bu günün hareket sayısı tek raporda gösterilebilecek sınırı aşıyor. Rapor eksik gösterilmez; lütfen yöneticinize bildirin.',
  },
} as const
