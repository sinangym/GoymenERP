using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D267: the foreign amount behind one TL line. The ledger stays in TL; these six are all present or all absent. A line of a foreign
/// document may still be TL only (an exchange difference, a VAT line).
/// </summary>
internal interface IAccountingForeignLineRow
{
    Guid? ForeignCurrencyId { get; set; }

    /// <summary>Always positive; the side of the TL amount is its side too.</summary>
    decimal? ForeignAmount { get; set; }

    /// <summary>TL for one unit of the foreign currency.</summary>
    decimal? ExchangeRate { get; set; }

    DateOnly? RateDate { get; set; }

    string? RateType { get; set; }

    /// <summary>settings-rate, source-document or manual.</summary>
    string? RateSource { get; set; }
}

/// <summary>Carries the foreign part of a line from its draft to its journal, and to the screens.</summary>
internal static class AccountingForeignLines
{
    internal static AccountingForeignAmountV1? Read(IAccountingForeignLineRow line) => line.ForeignCurrencyId is not { } currency ? null
        : new(currency, line.ForeignAmount!.Value, line.ExchangeRate!.Value, line.RateDate!.Value, line.RateType!, line.RateSource!);

    internal static void Write(IAccountingForeignLineRow line, AccountingForeignAmountV1? foreign)
    {
        line.ForeignCurrencyId = foreign?.CurrencyId;
        line.ForeignAmount = foreign?.Amount;
        line.ExchangeRate = foreign?.Rate;
        line.RateDate = foreign?.RateDate;
        line.RateType = foreign?.RateType;
        line.RateSource = foreign?.RateSource;
    }
}

/// <summary>FNS-D267: one change of a draft line's rate by a person. Append-only; it is never removed when the draft is posted.</summary>
internal sealed class JournalDraftLineRateChangeRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public string DraftKind { get; set; } = string.Empty;
    public Guid DraftId { get; set; }
    public long DraftVersion { get; set; }
    public int LineNumber { get; set; }
    public decimal OldRate { get; set; }
    public decimal NewRate { get; set; }
    public DateOnly OldRateDate { get; set; }
    public DateOnly NewRateDate { get; set; }
    public string OldRateType { get; set; } = string.Empty;
    public string NewRateType { get; set; } = string.Empty;
    public string OldRateSource { get; set; } = string.Empty;
    public string NewRateSource { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public Guid ChangedBy { get; set; }
    public DateTimeOffset ChangedAtUtc { get; set; }
}
