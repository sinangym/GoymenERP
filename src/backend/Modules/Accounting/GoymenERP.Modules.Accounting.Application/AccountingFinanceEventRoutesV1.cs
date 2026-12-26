namespace GoymenERP.Modules.Accounting.Application;

/// <summary>How one Finance or supplier-return event reaches the ledger, or why it never does.</summary>
internal enum AccountingFinanceEventRouteKindV1
{
    /// <summary>A voucher plan exists here and the host subscribes its consumer.</summary>
    VoucherPlan = 1,

    /// <summary>A person prepares the draft from the source list; an event consumer must not book it as well.</summary>
    PreparedByPerson = 2,

    /// <summary>The counter voucher of an already booked source.</summary>
    CounterVoucher = 3,

    /// <summary>The rule is not decided; the event must stay visible and unbooked.</summary>
    RulePending = 4,

    /// <summary>Not a ledger event.</summary>
    NotPosted = 5,
}

internal sealed record AccountingFinanceEventRouteV1(AccountingFinanceEventRouteKindV1 Kind, string Reason);

/// <summary>
/// AG-078: every event type Finance publishes has one written route. A type without a row fails the unit gate, so a new money
/// event cannot stay out of the ledger unnoticed.
/// </summary>
internal static class AccountingFinanceEventRoutesV1
{
    internal static IReadOnlyDictionary<string, AccountingFinanceEventRouteV1> All { get; } =
        new Dictionary<string, AccountingFinanceEventRouteV1>(StringComparer.Ordinal)
        {
            ["finance.party-receipt.recorded.v1"] = Plan("Kasa tahsilatı fişlenir; banka tahsilatı kişinin hazırladığı taslakta kalır."),
            ["finance.party-receipt.reversed.v1"] = Plan("Kasa ve banka tahsilatının reddi görünür biçimde bekler; ters fiş asıl fişin ters kayıt yolundadır, burada ikinci kez üretilmez."),
            ["finance.party-payment.recorded.v1"] = Plan("Kasa ve banka cari ödemesi."),
            ["finance.party-payment.reversed.v1"] = Plan("Ters kayıt görünür biçimde bekler; ters fiş asıl fişin ters kayıt yolundadır."),
            ["finance.customer-instrument.moved.v1"] = Plan("Her durum adımı bir belgedir; tahsil edilen çekin ayrı tahsilat olayı yoktur."),
            ["finance.given-instrument.moved.v1"] = Plan("Her durum adımı bir belgedir."),
            ["finance.party-offset.approved.v1"] = Plan("Cari mahsup."),
            ["finance.party-offset.reversal-approved.v1"] = Plan("Ters kayıt görünür biçimde bekler; ters fiş asıl fişin ters kayıt yolundadır."),
            ["finance.advance-allocation.applied.v1"] = Plan("Avansın açık kalemi kapatması; eşleme yoksa bekler."),
            ["finance.advance-allocation.released.v1"] = Plan("Avans kullanımının geri alınması; ayrı belgedir, aynı satırların tersidir."),
            ["finance.employee-advance.payment-recorded.v1"] = Plan("Çalışan avansı ödemesi."),
            ["finance.employee-advance.refund-recorded.v1"] = Plan("Çalışan avansı iadesi."),
            ["finance.employee-advance.movement-rejection-reversed.v1"] = Plan("Ret görünür biçimde bekler; ters fiş asıl fişin ters kayıt yolundadır."),
            ["finance.employee-advance.payment-rejected-money-kept.v1"] = new(AccountingFinanceEventRouteKindV1.NotPosted,
                "Ödeme reddedildi, para çalışanda kaldı: ilk ödeme fişi durur, avans açık kalır; yeni para hareketi ve alacak yoktur."),
            ["finance.party-payment.purpose-set.v1"] = Pending("Amacı sonradan belirlenen ödeme ya da tahsilat; bekleyen belge bu olayla bir kez fişe dönecek. Finans'ta yazan komut yok, tüketici onunla gelir."),
            ["purchasing.supplier-return-invoice.finalized.v1"] = Pending("Tedarikçi iade faturası içeriğiyle tutulur; fiş kuralı onaylanana kadar bekler."),
            ["finance.company-card.spend-recorded.v1"] = Pending("Kart harcaması içeriğiyle tutulur; fiş kuralı bekleniyor."),
            ["finance.company-card.payable-spend-recorded.v1"] = Pending("Kartla ödenen borç içeriğiyle tutulur; fiş kuralı bekleniyor."),
            ["finance.company-card.spend-cancelled.v1"] = Pending("Kart harcamasının iptali içeriğiyle tutulur; fiş kuralı bekleniyor."),
            ["finance.employee-advance.claim-offset.v1"] = Pending("İçeriğiyle tutulur; kişi KDV'yi ayırınca gider yazılır, avans ya da reddedilen ödemenin alacağı kapanır."),
            ["finance.expense-claim.payment-recorded.v1"] = Pending("İçeriğiyle tutulur; masraf belgesinin KDV ayrımı yok, brüt tutar gidere yazılmaz."),
            ["finance.expense-claim.payment-rejection-reversed.v1"] = Pending("Ret içeriğiyle tutulur; masraf ödemesi fişlenmeden ters fişi olmaz."),
            ["finance.expense-claim-payment.rejected-to-receivable.v1"] = Plan("Para geri gelmedi: alacak açılır, ilk ödemenin gider ve KDV satırları kapanır."),
            ["finance.expense-payment.rejected-to-receivable.v1"] = Plan("Para geri gelmedi: alacak açılır, kişinin hazırladığı ve kaydedilen ilk fişin satırları kapanır; o fiş yoksa bekler."),
            ["finance.expense-payment.recorded.v1"] = Person("Taslak kaynak listesinden hazırlanır."),
            ["finance.cash-transfer.recorded.v1"] = Person("Taslak kaynak listesinden hazırlanır."),
            ["finance.cash-exchange.book-value-approved.v1"] = Person("Onaylı defter değeriyle taslak hazırlanır."),
            ["finance.credit-movement.recorded.v1"] = Person("Taslak kredi önerileri listesinden hazırlanır."),
            ["finance.expense-payment.rejection-reversed.v1"] = new(AccountingFinanceEventRouteKindV1.CounterVoucher,
                "Asıl fişin ters fiş önerisi Finans reddi yolundadır."),
            ["finance.cash-transfer.rejection-reversed.v1"] = new(AccountingFinanceEventRouteKindV1.CounterVoucher,
                "Virman reddinin ters fiş önerisi Finans reddi yolundadır; burada ikinci kez üretilmez."),
            ["finance.cash-exchange.rejection-reversed.v1"] = new(AccountingFinanceEventRouteKindV1.CounterVoucher,
                "Döviz bozdurma reddinin ters fiş önerisi Finans reddi yolundadır; burada ikinci kez üretilmez."),
            ["finance.cash-exchange.recorded.v1"] = new(AccountingFinanceEventRouteKindV1.NotPosted,
                "Defter değeri onaylanınca ayrı olay gelir; bu olay fişlenmez."),
            ["finance.payment-allocation.created.v1"] = NoLedger("Ödemeyi açık kaleme bağlar; para hareketi değildir."),
            ["finance.payment-allocation.released.v1"] = NoLedger("Ödeme bağını çözer; para hareketi değildir."),
            ["finance.customer-instrument.dishonoured-settled.v1"] = NoLedger("Açık kalem izidir; karşılıksız adımı çek hareketinden fişlenir."),
            ["finance.customer-instrument.dishonoured-reopened.v1"] = NoLedger("Açık kalem izidir; karşılıksız adımı çek hareketinden fişlenir."),
            ["finance.official-invoice.source-difference.v1"] = NoLedger("Resmî fatura farkının izidir; tutar fatura olayından fişlenir."),
        };

    private static AccountingFinanceEventRouteV1 Plan(string reason) => new(AccountingFinanceEventRouteKindV1.VoucherPlan, reason);
    private static AccountingFinanceEventRouteV1 Pending(string reason) => new(AccountingFinanceEventRouteKindV1.RulePending, reason);
    private static AccountingFinanceEventRouteV1 Person(string reason) => new(AccountingFinanceEventRouteKindV1.PreparedByPerson, reason);
    private static AccountingFinanceEventRouteV1 NoLedger(string reason) => new(AccountingFinanceEventRouteKindV1.NotPosted, reason);
}
