namespace GoymenERP.Modules.Accounting.Application.Contracts;

/// <summary>M-01: who makes the voucher of a document kind on one date.</summary>
public enum AccountingVoucherOwnerV1
{
    /// <summary>No owner is recorded for the kind on that date, or the record could not be read. No voucher is made.</summary>
    Unknown = 0,
    Erp = 1,

    /// <summary>The voucher is made in Mikro. The ERP never makes a second one.</summary>
    Mikro = 2,
}

/// <summary>
/// M-01: the one read of the ownership record. The record itself (kind, owner, effective date, its two people) belongs to the Mikro
/// export; this port adds no second setting. The kind is the document kind of <see cref="AccountingSourceDocumentKindsV1"/>.
/// </summary>
public interface IAccountingVoucherOwnerReadPortV1
{
    /// <summary>The owner in force on <paramref name="documentDate"/>; <see cref="AccountingVoucherOwnerV1.Unknown"/> when none is.</summary>
    Task<AccountingVoucherOwnerV1> OwnerOnAsync(Guid companyId, string documentKind, DateOnly documentDate,
        CancellationToken cancellationToken = default);
}

/// <summary>Stands until the ownership record is composed: every owner is unknown, so no invoice voucher is made.</summary>
public sealed class UndefinedAccountingVoucherOwnerReadPortV1 : IAccountingVoucherOwnerReadPortV1
{
    public Task<AccountingVoucherOwnerV1> OwnerOnAsync(Guid companyId, string documentKind, DateOnly documentDate,
        CancellationToken cancellationToken = default) => Task.FromResult(AccountingVoucherOwnerV1.Unknown);
}

public static class AccountingVoucherOwnerRulesV1
{
    public const string ApprovalRefused = "source_voucher_owner_not_erp";

    /// <summary>YOL-D258: the approval of a cost voucher whose owner is Mikro or not recorded. The proposal stays and can be approved once the owner is the ERP.</summary>
    public const string CostApprovalRefused = "accounting_cost_voucher_owner_not_erp";

    /// <summary>YOL-D258: every voucher on the cost of sales accounts (sale cost, purchase cost difference, account correction).</summary>
    public const string CostOfGoodsSold = "cost-of-goods-sold";

    /// <summary>The voucher of a manufacturing cost difference. It has its own owner; until it is recorded no voucher is made.</summary>
    public const string ManufacturingCost = "manufacturing-cost";

    /// <summary>FNS-D272: the transfer between two stock accounts when goods change their purpose class.</summary>
    public const string StockClassTransfer = "stock-class-transfer";

    /// <summary>
    /// Only invoices, return invoices and cost vouchers ask for an owner. A return is its own kind and is never answered by the owner of the invoice it
    /// returns. Collections, payments, advances, instruments and expenses do not ask and go on.
    /// </summary>
    public static bool Asks(string? documentKind) => documentKind is AccountingSourceDocumentKindsV1.SalesInvoice
        or AccountingSourceDocumentKindsV1.PurchaseInvoice or AccountingSourceDocumentKindsV1.SalesReturnInvoice
        or AccountingSourceDocumentKindsV1.SupplierReturnInvoice or CostOfGoodsSold or ManufacturingCost or StockClassTransfer;

    /// <summary>The dates on which the ERP makes no voucher of this kind, whether Mikro makes it or nobody knows who does.</summary>
    public static async Task<IReadOnlyList<DateOnly>> HeldDatesAsync(IAccountingVoucherOwnerReadPortV1? owners, Guid companyId, string documentKind,
        IEnumerable<DateOnly> dates, CancellationToken cancellationToken)
    {
        var held = new List<DateOnly>();
        foreach (var date in dates.Distinct())
        {
            if (await HoldReasonAsync(owners, companyId, documentKind, date, cancellationToken) is not null) held.Add(date);
        }

        return held;
    }

    /// <summary>Null when the ERP makes the voucher; otherwise why none is made. An unreadable record is an unknown owner.</summary>
    public static async Task<string?> HoldReasonAsync(IAccountingVoucherOwnerReadPortV1? owners, Guid companyId, string documentKind,
        DateOnly documentDate, CancellationToken cancellationToken)
    {
        if (!Asks(documentKind)) return null;
        var owner = AccountingVoucherOwnerV1.Unknown;
        if (owners is not null)
        {
            try { owner = await owners.OwnerOnAsync(companyId, documentKind, documentDate, cancellationToken); }
            catch (Exception exception) when (exception is not OperationCanceledException) { owner = AccountingVoucherOwnerV1.Unknown; }
        }

        return owner switch
        {
            AccountingVoucherOwnerV1.Erp => null,
            AccountingVoucherOwnerV1.Mikro => AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro,
            _ => AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown,
        };
    }
}
