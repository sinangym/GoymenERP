using System.Globalization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Reporting.Domain;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-08 / M2: the ledger ↔ sub-ledger reconciliation report as one CSV or XLSX file. The file is the SAME service answer
/// the JSON read gives (<see cref="AccountingSubledgerReconciliationServiceV1.ReadAsync"/>, its permission fence and its
/// evidence hash); every figure is the server's exact decimal text, nothing is recomputed, rounded or converted here. The
/// shared WP14 writers (<see cref="ReportingFileWritersV1"/>) write the bytes, formula-injection guard included. Reads only.
/// </summary>
public static partial class AccountingEndpoints
{
    public const string SubledgerReconciliationExportPath = "/api/v1/accounting/reconciliation/export";

    private static void MapAccountingSubledgerReconciliationExportV1(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(SubledgerReconciliationExportPath, async (
                AccountingSubledgerReconciliationServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                var query = httpContext.Request.Query;
                if (query.Any(pair => pair.Key is not ("asOf" or "format") || pair.Value.Count != 1)
                    || !query.TryGetValue("asOf", out var dates)
                    || !DateOnly.TryParseExact(dates[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                        out var asOf))
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "asOf");
                }

                if (!query.TryGetValue("format", out var formats)
                    || AccountingSubledgerReconciliationExportV1.TryFormat(formats[0]) is not { } format)
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "format");
                }

                var result = await service.ReadAsync(asOf, cancellationToken);
                if (result.Status != AccountingApiStatus.Ok || result.Resource is not { } report)
                {
                    return ToHttpResult(httpContext, result, null);
                }

                var file = AccountingSubledgerReconciliationExportV1.Write(report, format);
                return Results.File(file.Content, file.MediaType, file.FileName);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingSubledgerReconciliationPermissionNamesV1.Read)
            .WithName("ExportAccountingSubledgerReconciliationV1")
            .Produces<Stream>(StatusCodes.Status200OK, AccountingSubledgerReconciliationExportV1.CsvMediaType,
                AccountingSubledgerReconciliationExportV1.XlsxMediaType)
            .WithReadProblems(notFound: false);
    }
}

public enum AccountingSubledgerReconciliationExportFormatV1
{
    Csv = 1,
    Xlsx = 2,
}

public sealed record AccountingSubledgerReconciliationExportFileV1(byte[] Content, string MediaType, string FileName);

/// <summary>
/// The pure table of the reconciliation file: one row per report line in the report's order, the server's figures as
/// written, Turkish labels for the wire enums and the evidence lines (date, counts, hash, read moment) after the table.
/// </summary>
public static class AccountingSubledgerReconciliationExportV1
{
    public const string CsvMediaType = "text/csv";
    public const string XlsxMediaType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static AccountingSubledgerReconciliationExportFormatV1? TryFormat(string? value) => value switch
    {
        "csv" => AccountingSubledgerReconciliationExportFormatV1.Csv,
        "xlsx" => AccountingSubledgerReconciliationExportFormatV1.Xlsx,
        _ => null,
    };

    public static IReadOnlyList<ReportingSheetColumnV1> Columns { get; } =
    [
        new(AccountingSubledgerReconciliationExportTexts.Kind, ReportingColumnKindV1.Text),
        new(AccountingSubledgerReconciliationExportTexts.Scope, ReportingColumnKindV1.Identifier),
        new(AccountingSubledgerReconciliationExportTexts.Currency, ReportingColumnKindV1.Identifier),
        new(AccountingSubledgerReconciliationExportTexts.AccountCodes, ReportingColumnKindV1.Text),
        new(AccountingSubledgerReconciliationExportTexts.TrialBalance, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.Subledger, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.Difference, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.Status, ReportingColumnKindV1.Text),
        new(AccountingSubledgerReconciliationExportTexts.Reason, ReportingColumnKindV1.Text),
        new(AccountingSubledgerReconciliationExportTexts.Basis, ReportingColumnKindV1.Text),
        new(AccountingSubledgerReconciliationExportTexts.ReadAt, ReportingColumnKindV1.Instant),
        new(AccountingSubledgerReconciliationExportTexts.OnHand, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.HeldElsewhere, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.InTransit, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.StockExact, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.StockRounded, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.Parallel, ReportingColumnKindV1.Text),
        new(AccountingSubledgerReconciliationExportTexts.LateCount, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.LateAmount, ReportingColumnKindV1.Number),
        new(AccountingSubledgerReconciliationExportTexts.AccountIds, ReportingColumnKindV1.Text),
    ];

    public static IReadOnlyList<IReadOnlyList<string?>> Rows(AccountingSubledgerReconciliationReportV1 report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return [.. report.Lines.Select(line => (IReadOnlyList<string?>)
        [
            AccountingSubledgerReconciliationExportTexts.KindLabel(line.SubledgerKind),
            Id(line.ScopeId),
            Id(line.CurrencyId),
            string.Join(", ", line.AccountCodes),
            line.TrialBalance,
            line.Subledger,
            line.Difference,
            AccountingSubledgerReconciliationExportTexts.StatusLabel(line.Status),
            line.UnavailableReason is { } reason ? AccountingSubledgerReconciliationExportTexts.ReasonLabel(reason) : null,
            AccountingSubledgerReconciliationExportTexts.BasisLabel(line.ValuationBasis),
            Instant(line.SubledgerReadAtUtc),
            Part(line.StockDetail, AccountingStockValuePartsV1.OnHand),
            Part(line.StockDetail, AccountingStockValuePartsV1.HeldElsewhere),
            Part(line.StockDetail, AccountingStockValuePartsV1.InTransit),
            line.StockDetail?.Compared.ExactTotal,
            line.StockDetail?.RoundedTotal,
            line.StockDetail is { } detail ? Parallel(detail) : null,
            line.LateAcceptance?.ItemCount.ToString(CultureInfo.InvariantCulture),
            line.LateAcceptance?.Amount,
            string.Join(", ", line.AccountIds.Select(id => id.ToString("D", CultureInfo.InvariantCulture))),
        ])];
    }

    public static IReadOnlyList<ReportingSummaryItemV1> Notes(AccountingSubledgerReconciliationReportV1 report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return
        [
            new(AccountingSubledgerReconciliationExportTexts.AsOfLabel,
                report.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new(AccountingSubledgerReconciliationExportTexts.EqualLabel,
                report.Summary.EqualCount.ToString(CultureInfo.InvariantCulture)),
            new(AccountingSubledgerReconciliationExportTexts.DifferenceLabel,
                report.Summary.DifferenceCount.ToString(CultureInfo.InvariantCulture)),
            new(AccountingSubledgerReconciliationExportTexts.UnavailableLabel,
                report.Summary.UnavailableCount.ToString(CultureInfo.InvariantCulture)),
            new(AccountingSubledgerReconciliationExportTexts.EvidenceLabel, report.Receipt.SourceVersion),
            new(AccountingSubledgerReconciliationExportTexts.ServerAsOfLabel, Instant(report.Receipt.ServerAsOfUtc)!),
            new(AccountingSubledgerReconciliationExportTexts.NoteLabel, AccountingSubledgerReconciliationExportTexts.CurrentNote),
            new(AccountingSubledgerReconciliationExportTexts.NoteLabel, AccountingSubledgerReconciliationExportTexts.CurrencyNote),
            new(AccountingSubledgerReconciliationExportTexts.NoteLabel, AccountingSubledgerReconciliationExportTexts.LateNote),
        ];
    }

    public static AccountingSubledgerReconciliationExportFileV1 Write(
        AccountingSubledgerReconciliationReportV1 report,
        AccountingSubledgerReconciliationExportFormatV1 format)
    {
        var rows = Rows(report);
        var notes = Notes(report);
        var day = report.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return format switch
        {
            AccountingSubledgerReconciliationExportFormatV1.Csv => new(ReportingFileWritersV1.Csv(Columns, rows, notes),
                CsvMediaType, $"mutabakat-{day}.csv"),
            AccountingSubledgerReconciliationExportFormatV1.Xlsx => new(
                ReportingFileWritersV1.Xlsx(AccountingSubledgerReconciliationExportTexts.Sheet, Columns, rows, notes),
                XlsxMediaType, $"mutabakat-{day}.xlsx"),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }

    private static string? Id(Guid? value) => value?.ToString("D", CultureInfo.InvariantCulture);

    private static string? Instant(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>A part's amount as the owner told it; an unreadable part stays empty (never a guessed zero).</summary>
    private static string? Part(AccountingStockValueDetailV1? detail, string part) =>
        detail?.Compared.Parts.FirstOrDefault(item => item.Part == part)?.Amount;

    private static string Parallel(AccountingStockValueDetailV1 detail) =>
        string.Join("; ", detail.ParallelValuations.Select(valuation =>
            valuation.CurrencyId.ToString("D", CultureInfo.InvariantCulture) + ": "
            + (valuation.ExactTotal ?? AccountingSubledgerReconciliationExportTexts.UnavailableValue)));
}

/// <summary>İP-08 / M2: the Turkish texts of the reconciliation file (user texts in one place, localizable).</summary>
public static class AccountingSubledgerReconciliationExportTexts
{
    public const string Sheet = "Mutabakat";
    public const string Kind = "Alt defter türü";
    public const string Scope = "Banka/kasa hesabı";
    public const string Currency = "Para birimi";
    public const string AccountCodes = "Kontrol hesapları";
    public const string AccountIds = "Kontrol hesabı kimlikleri";
    public const string TrialBalance = "Mizan";
    public const string Subledger = "Alt defter";
    public const string Difference = "Fark";
    public const string Status = "Durum";
    public const string Reason = "Neden";
    public const string Basis = "Değerleme dayanağı";
    public const string ReadAt = "Alt defter okunma anı (UTC)";
    public const string OnHand = "Stok elde";
    public const string HeldElsewhere = "Stok dışarıda";
    public const string InTransit = "Stok yolda";
    public const string StockExact = "Stok tam değer";
    public const string StockRounded = "Stok karşılaştırılan değer";
    public const string Parallel = "Paralel değerleme (bilgi)";
    public const string LateCount = "Geç kabul edilen açık kalem sayısı";
    public const string LateAmount = "Geç kabul edilen açık kalem tutarı";
    public const string AsOfLabel = "Mutabakat tarihi";
    public const string EqualLabel = "Eşit satır";
    public const string DifferenceLabel = "Farklı satır";
    public const string UnavailableLabel = "Okunamayan satır";
    public const string EvidenceLabel = "Kanıt özeti";
    public const string ServerAsOfLabel = "Rapor anı (UTC)";
    public const string NoteLabel = "Not";
    public const string UnavailableValue = "Okunamadı";
    public const string CurrentNote =
        "Stok satırı stoğun güncel değeriyle (okunma anı) karşılaştırılır; seçilen tarihteki değer değildir.";
    public const string CurrencyNote = "Para birimleri çevrilmez ve birbirine eklenmez; tolerans yoktur.";
    public const string LateNote =
        "Geç kabul: mutabakat tarihinden sonra kabul edilen eski tarihli faturaların açık kalemleri (her taksit ayrı sayılır); cari farkı bu tutardan kaynaklanabilir, fark düzeltilmez.";

    public static string KindLabel(string kind) => kind switch
    {
        AccountingSubledgerKindsV1.Party => "Cari",
        AccountingSubledgerKindsV1.Bank => "Banka",
        AccountingSubledgerKindsV1.Cash => "Kasa",
        AccountingSubledgerKindsV1.Stock => "Stok",
        _ => kind,
    };

    public static string StatusLabel(string status) => status switch
    {
        AccountingSubledgerReconciliationStatusesV1.Equal => "Eşit",
        AccountingSubledgerReconciliationStatusesV1.Difference => "Fark var",
        AccountingSubledgerReconciliationStatusesV1.Unavailable => UnavailableValue,
        _ => status,
    };

    public static string BasisLabel(string basis) => basis switch
    {
        AccountingSubledgerValuationBasesV1.AsOf => "Tarihli",
        AccountingSubledgerValuationBasesV1.Current => "Güncel değer",
        _ => basis,
    };

    public static string ReasonLabel(string reason) => reason switch
    {
        AccountingSubledgerUnavailableReasonsV1.NotConnected => "Alt defter okuması bu kurulumda bağlı değil.",
        AccountingSubledgerUnavailableReasonsV1.Denied => "Alt defteri görme yetkiniz yok.",
        AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable => "Alt defter bu tarih için tutar veremedi.",
        AccountingSubledgerUnavailableReasonsV1.ScopeNotFound => "Eşlenen banka/kasa hesabı alt defterde bulunamadı.",
        AccountingSubledgerUnavailableReasonsV1.StockValueReadMissing => "Stok değeri okuması bu kurulumda bağlı değil.",
        AccountingSubledgerUnavailableReasonsV1.StockValueScaleUnavailable =>
            "Para biriminin kuruş ölçeği okunamadı; stok değeri yuvarlanmadı.",
        AccountingSubledgerUnavailableReasonsV1.StockValueConcurrentChange =>
            "Stok okunurken değişti; raporu yeniden alın.",
        _ => reason,
    };
}
