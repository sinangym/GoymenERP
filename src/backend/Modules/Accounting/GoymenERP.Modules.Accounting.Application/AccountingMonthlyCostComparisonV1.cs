using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>The accounts of the comparison: stock at the end of the last month, cost of sales for the whole range.</summary>
public static class AccountingCostComparisonRolesV1
{
    public static IReadOnlyList<string> Balances { get; } = ["150", "151", "152", "153"];
    public static IReadOnlyList<string> Totals { get; } = ["620", "621"];
    public static IReadOnlyList<string> All { get; } = [.. Balances, .. Totals];
}

/// <summary>What the ERP itself says about its figure. Every note but <see cref="LabourExcluded"/> means the figure is not complete.</summary>
public static class AccountingCostComparisonNotesV1
{
    /// <summary>Labour and overhead are not in the ERP figure; the sharing rule is open.</summary>
    public const string LabourExcluded = "labour-excluded";
    public const string SourceMissing = "source-missing";
    public const string UnknownCost = "unknown-cost";
    public const string ProductionWaiting = "production-waiting";
    public const string ClassWaiting = "class-waiting";
    public const string InvoiceCostMissing = "invoice-cost-missing";
    public const string ReturnCostMissing = "return-cost-missing";
    public const string ManufacturingDifferenceApart = "manufacturing-difference-apart";
    /// <summary>URT-D128: what a corrected stock class did to goods already sold, told by the day of the change and in neither account.</summary>
    public const string StockClassSalesApart = "stock-class-sales-apart";
    /// <summary>SAT-D544: the sold part of a cancelled purchase invoice, told by the day of the cancellation and in neither account.</summary>
    public const string PurchaseCancellationApart = "purchase-cancellation-apart";
}

/// <summary>What a person says about a difference. A reason explains; it never makes the figures agree.</summary>
public static class AccountingCostComparisonReasonsV1
{
    public const string Labour = "labour-overhead";
    public static IReadOnlyList<string> All { get; } = [Labour, "timing", "return-cost", "late-price", "other"];
}

public static class AccountingCostComparisonStatesV1
{
    public const string SourceMissing = "source-missing";
    public const string NotEntered = "not-entered";
    public const string Difference = "difference";
    public const string Explained = "explained";
    public const string Incomplete = "incomplete";
    public const string AwaitingControl = "awaiting-control";
    public const string Matched = "matched";
}

public static class AccountingCostComparisonCodesV1
{
    public const string SelfControl = "accounting_cost_comparison_self_control";
    public const string NothingToControl = "accounting_cost_comparison_nothing_to_control";
    /// <summary>The ERP figures are not the ones the controller looked at.</summary>
    public const string FiguresChanged = "accounting_cost_comparison_figures_changed";
}

/// <summary>Stock value by class at the end of a day, our own goods only. Inventory answers it; a class it leaves out has no source.</summary>
public interface IAccountingCostComparisonStockValueReadPortV1
{
    /// <summary>Null means the figures cannot be read now.</summary>
    Task<AccountingStockValuesV1?> ReadAsync(Guid companyId, DateOnly day, CancellationToken cancellationToken = default);
}

public sealed record AccountingStockValuesV1(Guid CompanyId, DateOnly Day, IReadOnlyList<AccountingStockValueV1> Values);

/// <summary>Classes as in Inventory's production events: Production, FinishedProduced, Trade. Lots without a known cost are counted, not valued.</summary>
public sealed record AccountingStockValueV1(string AccountClass, decimal TlValue, int UnknownCostCount);

public sealed record AccountingCostComparisonNoteV1(string Code, int? Count, string? Amount);
public sealed record AccountingCostComparisonErpFigureV1(string Role, string? Amount, IReadOnlyList<AccountingCostComparisonNoteV1> Notes);
public sealed record AccountingCostComparisonReasonV1(string Kind, string Amount, string Text);

/// <summary>A null amount says the figure was not entered; it is never read as zero.</summary>
public sealed record AccountingCostComparisonMikroLineV1(string Role, string? Amount, IReadOnlyList<AccountingCostComparisonReasonV1> Reasons);

public sealed record EnterAccountingCostComparisonRequestV1(DateOnly FromMonth, DateOnly ToMonth, long ExpectedSequence,
    IReadOnlyList<AccountingCostComparisonMikroLineV1> Lines, string? Note);
public sealed record ControlAccountingCostComparisonRequestV1(DateOnly FromMonth, DateOnly ToMonth, long ExpectedSequence, string ErpFingerprint, string? Note);

public sealed record AccountingCostComparisonRowV1(string Role, string? Erp, string? Mikro, string? Difference, string Explained, string? Unexplained,
    string State, IReadOnlyList<AccountingCostComparisonNoteV1> Notes, IReadOnlyList<AccountingCostComparisonReasonV1> Reasons);
public sealed record AccountingCostComparisonActV1(Guid ActorUserId, DateTimeOffset AtUtc, string? Note);

/// <summary>Computed on every read from the figures of today and the last entry. It posts nothing and closes nothing.</summary>
public sealed record AccountingCostComparisonViewV1(Guid CompanyId, DateOnly FromMonth, DateOnly ToMonth, long Sequence, string ErpFingerprint,
    IReadOnlyList<AccountingCostComparisonRowV1> Rows, AccountingCostComparisonActV1? Entered, AccountingCostComparisonActV1? Controlled);

public interface IAccountingCostComparisonStoreV1
{
    Task<AccountingCostComparisonViewV1> ReadAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    Task<AccountingCostComparisonViewV1> EnterAsync(EnterAccountingCostComparisonRequestV1 request, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<AccountingCostComparisonViewV1> ControlAsync(ControlAccountingCostComparisonRequestV1 request, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static partial class AccountingCostComparisonRulesV1
{
    public const int MaximumMonths = 12;
    public const int MaximumReasons = 10;
    public const int MaximumTextLength = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    /// <summary>Both ends are first days of a month, in order and at most a year; the wrong field otherwise.</summary>
    public static string? RangeIssue(DateOnly from, DateOnly to) =>
        from == default || from.Day != 1 ? "fromMonth" : to.Day != 1 || to < from || to >= from.AddMonths(MaximumMonths) ? "toMonth" : null;

    /// <summary>A month that is not over has no end balance to compare yet.</summary>
    public static bool IsOver(DateOnly toMonth, DateTimeOffset now) => LastDay(toMonth) < Day(now);
    public static DateOnly LastDay(DateOnly month) => month.AddMonths(1).AddDays(-1);
    public static DateOnly Day(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Istanbul).DateTime);

    public static string? LinesIssue(IReadOnlyList<AccountingCostComparisonMikroLineV1>? lines)
    {
        if (lines is null || !lines.Select(line => line?.Role).SequenceEqual(AccountingCostComparisonRolesV1.All, StringComparer.Ordinal)) return "lines";
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.Amount is not null && !TryAmount(line.Amount, out _)) return $"lines[{index}].amount";
            if (line.Reasons is null || line.Reasons.Count > MaximumReasons || line.Amount is null && line.Reasons.Count > 0
                || line.Reasons.Any(reason => reason is null || !AccountingCostComparisonReasonsV1.All.Contains(reason.Kind) || !TryAmount(reason.Amount, out var amount)
                    || amount == 0m || string.IsNullOrWhiteSpace(reason.Text) || reason.Text.Length > MaximumTextLength))
                return $"lines[{index}].reasons";
        }

        return null;
    }

    /// <summary>
    /// The difference is Mikro less ERP. "Matched" needs three things: 0.00 between two complete figures, no reason left standing, and a second
    /// person's control of this entry. A reason, labour included, can explain a difference but never turns it into a match.
    /// </summary>
    public static AccountingCostComparisonRowV1 Row(AccountingCostComparisonErpFigureV1 erp, AccountingCostComparisonMikroLineV1? mikro, bool controlled)
    {
        ArgumentNullException.ThrowIfNull(erp);
        var reasons = mikro?.Reasons ?? [];
        var explained = reasons.Sum(reason => Amount(reason.Amount));
        var difference = erp.Amount is null || mikro?.Amount is null ? (decimal?)null : Amount(mikro.Amount) - Amount(erp.Amount);
        var unexplained = difference - explained;
        var state = erp.Amount is null ? AccountingCostComparisonStatesV1.SourceMissing
            : mikro?.Amount is null ? AccountingCostComparisonStatesV1.NotEntered
            : unexplained != 0m ? AccountingCostComparisonStatesV1.Difference
            : difference != 0m || reasons.Count > 0 ? AccountingCostComparisonStatesV1.Explained
            : erp.Notes.Any(note => note.Code != AccountingCostComparisonNotesV1.LabourExcluded) ? AccountingCostComparisonStatesV1.Incomplete
            : controlled ? AccountingCostComparisonStatesV1.Matched : AccountingCostComparisonStatesV1.AwaitingControl;
        return new(erp.Role, erp.Amount, mikro?.Amount is { } entered ? Text(Amount(entered)) : null, difference is { } value ? Text(value) : null, Text(explained),
            unexplained is { } rest ? Text(rest) : null, state, erp.Notes, reasons);
    }

    public static string Fingerprint(IReadOnlyList<AccountingCostComparisonErpFigureV1> figures) => AccountingApiService.Sha256(JsonSerializer.Serialize(figures, Json));

    public static string Text(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    private static decimal Amount(string text) => TryAmount(text, out var amount) ? amount : throw new FormatException("A stored comparison amount could not be read.");

    /// <summary>A dot is the decimal sign and at most two digits follow it; anything else is refused, never guessed.</summary>
    public static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        return text is not null && AmountPattern().IsMatch(text)
            && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    [GeneratedRegex(@"\A-?[0-9]{1,15}(\.[0-9]{1,2})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();
}
