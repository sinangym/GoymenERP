namespace GoymenERP.Modules.Finance.Contracts;

// AG-080 (Purchasing's draft §5, R6 "fazla ödeme engeli"): goods returned to a supplier leave the warehouse before the return
// invoice is finalised and accepted (FinanceInvoiceAcceptanceKindV2.SupplierReturn). Until then the returned value still sits
// in the purchase invoice's open payable, and paying it in full would overpay the supplier. Finance reads the pending return
// value per invoice through this Finance-owned port and caps what a payment may still close on that invoice:
//   payable cap = the invoice's outstanding payable − its pending return value, never below zero.
// The pending value is the producer's (Purchasing's) figure; Finance never computes or rounds it (the amount rule is Q-06).
// The host composes the port from Purchasing's own read; until it is composed the cap is not applied (the pre-AG-080
// behaviour). Once composed, a read that fails or does not answer for the invoice stops that invoice's payment only.

/// <summary>The pending return value of one purchase invoice, in the invoice's currency, as exact non-negative text.</summary>
public sealed record FinanceSupplierReturnPendingV1(Guid InvoiceId, Guid CurrencyId, string PendingPayable, string Version);

/// <summary>
/// The answer for the asked invoices. <see cref="Available"/> false means the producer could not answer (every asked invoice
/// is then closed for payment); an invoice missing from <see cref="Invoices"/> is likewise not answered.
/// </summary>
public sealed record FinanceSupplierReturnPendingResultV1(bool Available, IReadOnlyList<FinanceSupplierReturnPendingV1> Invoices);

/// <summary>AG-080: the pending supplier return read Finance consumes; implemented by the host from Purchasing's read.</summary>
public interface IFinanceSupplierReturnPendingPortV1
{
    Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken);
}

/// <summary>
/// AG-080 bridge: the producer's answer before Finance takes its own acceptances off. The host maps Purchasing's
/// pending read (<c>IPurchaseSupplierReturnPendingReadPortV1</c>, frozen contract) onto this record; Finance never reads
/// Purchasing's tables. <see cref="ReturnInvoiceIds"/> are the return documents already holding part of the pending value.
/// </summary>
public sealed record FinanceSupplierReturnSourceAnswerV1(Guid InvoiceId, string State, string? PendingPayable, Guid? CurrencyId,
    long? InvoiceVersion, IReadOnlyList<Guid> ReturnInvoiceIds);

/// <summary>The producer states, as the frozen Purchasing contract names them.</summary>
public static class FinanceSupplierReturnSourceStatesV1
{
    /// <summary>Nothing waits: the pending value is zero.</summary>
    public const string None = "None";

    /// <summary><see cref="FinanceSupplierReturnSourceAnswerV1.PendingPayable"/> is the value to hold back.</summary>
    public const string Amount = "Amount";

    /// <summary>Goods wait and no amount bounds them: the invoice is closed for payment, never taken as zero.</summary>
    public const string AmountUnavailable = "AmountUnavailable";
}

/// <summary>AG-080 bridge: the producer read the host composes; at most <see cref="MaximumInvoices"/> invoices per call.</summary>
public interface IFinanceSupplierReturnSourcePortV1
{
    const int MaximumInvoices = 200;

    /// <summary>One answer per asked invoice; throws when the producer cannot read its records.</summary>
    Task<IReadOnlyList<FinanceSupplierReturnSourceAnswerV1>> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken);
}
