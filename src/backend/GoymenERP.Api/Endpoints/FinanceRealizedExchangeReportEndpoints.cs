using System.Globalization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// FX-E (FNS-D158, FNS-D162): the realized exchange difference report — measured lines, the ones still pending, and the
/// invoice candidates per party account — over a settlement-day range, as JSON and as one Excel sheet. Reads only: nothing
/// is written, posted or invoiced (the invoice is issued outside the ERP in the first period; its VAT is an open question).
/// Authenticated and company-bound here; the party ledger's two authorities are measured by the service.
/// </summary>
public static class FinanceRealizedExchangeReportEndpoints
{
    public const string Path = "/api/v1/finance/realized-exchange-differences";
    public const string XlsxMediaType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static IEndpointRouteBuilder MapRealizedExchangeDifferenceReportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Path)
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext();

        // from / to are declared so the contract carries them; the handler still parses them strictly (yyyy-MM-dd, once each).
        group.MapGet("", async ([FromQuery] string from, [FromQuery] string to, HttpContext http,
            IFinanceRealizedExchangeDifferenceReportServiceV1 service,
            ICompanyContext company, ICurrentUser actor, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            PrivateNoStore(http);
            if (Range(http, ["from", "to"]) is not { } range)
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var result = await service.ReadAuthorizedAsync(Context(company, actor, correlation), range.From, range.To,
                cancellationToken);
            return Answer(result) ?? Results.Json(result.Report, FinanceJson.CreateOptions());
        })
            .WithName("GetFinanceRealizedExchangeDifferenceReportV1")
            .Produces<RealizedExchangeDifferenceReportV1>()
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(RealizedExchangeDifferenceReportRules.InvalidRangeCode,
                RealizedExchangeDifferenceReportRules.TooManyFactsCode)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/export", async ([FromQuery] string from, [FromQuery] string to, [FromQuery] string? list,
            HttpContext http, IFinanceRealizedExchangeDifferenceReportServiceV1 service,
            ICompanyContext company, ICurrentUser actor, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            PrivateNoStore(http);
            if (Range(http, ["from", "to", "list"]) is not { } range
                || http.Request.Query.TryGetValue("list", out var raw) && raw[0] is not ("lines" or "candidates"))
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var candidates = list == "candidates";
            var result = await service.ReadAuthorizedAsync(Context(company, actor, correlation), range.From, range.To,
                cancellationToken);
            if (Answer(result) is { } refused)
                return refused;
            var report = result.Report!;
            var content = candidates ? CandidateWorkbook(report) : LineWorkbook(report);
            var name = string.Create(CultureInfo.InvariantCulture,
                $"{(candidates ? "kur-farki-fatura-adaylari" : "kur-farki")}-{report.From:yyyy-MM-dd}-{report.To:yyyy-MM-dd}.xlsx");
            return Results.File(content, XlsxMediaType, name);
        })
            .WithName("ExportFinanceRealizedExchangeDifferenceReportV1")
            .Produces<Stream>(StatusCodes.Status200OK, XlsxMediaType)
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(RealizedExchangeDifferenceReportRules.InvalidRangeCode,
                RealizedExchangeDifferenceReportRules.TooManyFactsCode)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        return endpoints;
    }

    private static byte[] LineWorkbook(RealizedExchangeDifferenceReportV1 report)
    {
        ReportingSheetColumnV1[] columns =
        [
            new(FinanceRealizedExchangeReportTexts.Status, ReportingColumnKindV1.Text),
            new(FinanceRealizedExchangeReportTexts.SettlementDay, ReportingColumnKindV1.Date),
            new(FinanceRealizedExchangeReportTexts.Source, ReportingColumnKindV1.Text),
            new(FinanceRealizedExchangeReportTexts.Party, ReportingColumnKindV1.Identifier),
            new(FinanceRealizedExchangeReportTexts.Account, ReportingColumnKindV1.Identifier),
            new(FinanceRealizedExchangeReportTexts.Currency, ReportingColumnKindV1.Identifier),
            new(FinanceRealizedExchangeReportTexts.Amount, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.InvoiceRate, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.SettlementRate, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.BaseTry, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.SettledTry, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.Effect, ReportingColumnKindV1.Text),
            new(FinanceRealizedExchangeReportTexts.Difference, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.Allocation, ReportingColumnKindV1.Identifier),
            new(FinanceRealizedExchangeReportTexts.ReversedOn, ReportingColumnKindV1.Date),
        ];
        var rows = report.Lines.Concat(report.Pending).Concat(report.Reversed).Select(line => (IReadOnlyList<string?>)
        [
            line.ReversedOn is null ? FinanceRealizedExchangeReportTexts.StatusLabel(line.Status)
                : FinanceRealizedExchangeReportTexts.ReversedStatus,
            line.SettlementDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            FinanceRealizedExchangeReportTexts.SourceLabel(line.Source),
            Id(line.PartyId), Id(line.CompanyAccountId), Id(line.CurrencyId), line.Amount, line.InvoiceRate,
            line.SettlementRate, line.BaseTry, line.SettledTry,
            line.Effect is { } effect ? FinanceRealizedExchangeReportTexts.EffectLabel(effect) : null,
            line.Difference, Id(line.AllocationId),
            line.ReversedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ]).ToList();
        return ReportingFileWritersV1.Xlsx(FinanceRealizedExchangeReportTexts.LineSheet, columns, rows, Notes(report));
    }

    private static byte[] CandidateWorkbook(RealizedExchangeDifferenceReportV1 report)
    {
        ReportingSheetColumnV1[] columns =
        [
            new(FinanceRealizedExchangeReportTexts.Party, ReportingColumnKindV1.Identifier),
            new(FinanceRealizedExchangeReportTexts.Account, ReportingColumnKindV1.Identifier),
            new(FinanceRealizedExchangeReportTexts.Side, ReportingColumnKindV1.Text),
            new(FinanceRealizedExchangeReportTexts.GainTry, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.LossTry, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.NetEffect, ReportingColumnKindV1.Text),
            new(FinanceRealizedExchangeReportTexts.NetTry, ReportingColumnKindV1.Number),
            new(FinanceRealizedExchangeReportTexts.LineCount, ReportingColumnKindV1.Number),
        ];
        var rows = report.Candidates.Select(candidate => (IReadOnlyList<string?>)
        [
            Id(candidate.PartyId), Id(candidate.CompanyAccountId), FinanceRealizedExchangeReportTexts.SideLabel(candidate.Source),
            candidate.GainTry, candidate.LossTry,
            FinanceRealizedExchangeReportTexts.EffectLabel(candidate.NetEffect), candidate.NetTry,
            candidate.Lines.ToString(CultureInfo.InvariantCulture),
        ]).ToList();
        return ReportingFileWritersV1.Xlsx(FinanceRealizedExchangeReportTexts.CandidateSheet, columns, rows, Notes(report));
    }

    private static IReadOnlyList<ReportingSummaryItemV1> Notes(RealizedExchangeDifferenceReportV1 report) =>
    [
        new(FinanceRealizedExchangeReportTexts.RangeLabel, string.Create(CultureInfo.InvariantCulture,
            $"{report.From:yyyy-MM-dd} – {report.To:yyyy-MM-dd}")),
        new(FinanceRealizedExchangeReportTexts.PendingLabel, report.Pending.Count.ToString(CultureInfo.InvariantCulture)),
        new(FinanceRealizedExchangeReportTexts.ReversedLabel, report.Reversed.Count.ToString(CultureInfo.InvariantCulture)),
        new(FinanceRealizedExchangeReportTexts.NoteLabel, FinanceRealizedExchangeReportTexts.LateEntryNote),
        new(FinanceRealizedExchangeReportTexts.NoteLabel, FinanceRealizedExchangeReportTexts.VatNote),
    ];

    private static string Id(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);

    private static (DateOnly From, DateOnly To)? Range(HttpContext http, string[] allowed)
    {
        if (http.Request.Query.Any(pair => !allowed.Contains(pair.Key) || pair.Value.Count != 1)
            || !Day(http, "from", out var from) || !Day(http, "to", out var to))
            return null;
        return (from, to);
    }

    private static bool Day(HttpContext http, string name, out DateOnly day)
    {
        day = default;
        return http.Request.Query.TryGetValue(name, out var raw)
            && DateOnly.TryParseExact(raw[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)
            && day != default;
    }

    private static IResult? Answer(RealizedExchangeDifferenceReportResultV1 result) => result.Outcome switch
    {
        RealizedExchangeDifferenceReportOutcome.Found when result.Report is not null => null,
        RealizedExchangeDifferenceReportOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
        RealizedExchangeDifferenceReportOutcome.Unavailable =>
            Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
        RealizedExchangeDifferenceReportOutcome.Invalid => Unprocessable(RealizedExchangeDifferenceReportRules.InvalidRangeCode),
        RealizedExchangeDifferenceReportOutcome.TooManyFacts =>
            Unprocessable(RealizedExchangeDifferenceReportRules.TooManyFactsCode),
        _ => throw new InvalidOperationException("The realized exchange report returned an invalid outcome."),
    };

    private static IResult Unprocessable(string code) => Results.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        extensions: new Dictionary<string, object?> { ["code"] = code });

    private static FinanceContext Context(ICompanyContext company, ICurrentUser actor, ICorrelationContext correlation) =>
        new(company.CompanyId, actor.UserId ?? string.Empty, correlation.CorrelationId, correlation.CausationId);

    private static void PrivateNoStore(HttpContext http)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Pragma = "no-cache";
    }
}

/// <summary>FX-E: the Turkish texts of the Excel sheets (user texts in one place, localizable).</summary>
internal static class FinanceRealizedExchangeReportTexts
{
    public const string LineSheet = "Kur farkı";
    public const string CandidateSheet = "Fatura adayları";
    public const string Status = "Durum";
    public const string SettlementDay = "Ödeme günü";
    public const string Source = "Kaynak";
    public const string Party = "Cari";
    public const string Account = "Cari hesap";
    public const string Currency = "Para birimi";
    public const string Amount = "Tutar";
    public const string InvoiceRate = "Fatura kuru";
    public const string SettlementRate = "Ödeme günü kuru";
    public const string BaseTry = "Fatura TL";
    public const string SettledTry = "Ödeme TL";
    public const string Effect = "Etki";
    public const string Difference = "Kur farkı TL";
    public const string Allocation = "Eşleşme";
    public const string GainTry = "Kazanç TL";
    public const string LossTry = "Zarar TL";
    public const string NetEffect = "Net etki";
    public const string NetTry = "Net TL";
    public const string LineCount = "Satır sayısı";
    public const string ReversedOn = "Ters kayıt günü";
    public const string ReversedStatus = "Ters kaydedildi (eşleşme bırakıldı)";
    public const string ReversedLabel = "Ters kaydedilen satır";
    public const string Side = "Taraf";
    public const string RangeLabel = "Tarih aralığı";
    public const string PendingLabel = "Bekleyen satır";
    public const string NoteLabel = "Not";
    public const string LateEntryNote = "Geç girilen kayıt geçmiş tarihi değiştirebilir; rapor istendiği anda yeniden hesaplanır.";
    public const string VatNote = "Kur farkı faturası ERP dışında kesilir; KDV uygulaması mali müşavirle netleşecek.";

    public static string StatusLabel(RealizedExchangeDifferenceStatusV1 status) => status switch
    {
        RealizedExchangeDifferenceStatusV1.Calculated => "Hesaplandı",
        RealizedExchangeDifferenceStatusV1.Pending => "Hesaplanamadı (kur bekleniyor)",
        RealizedExchangeDifferenceStatusV1.BaseUnknown => "Hesaplanamadı (fatura kuru yok)",
        RealizedExchangeDifferenceStatusV1.Rounding => "Yuvarlama farkı",
        _ => throw new InvalidOperationException("Unknown realized exchange difference status."),
    };

    public static string SourceLabel(RealizedExchangeDifferenceSourceV1 source) => source switch
    {
        RealizedExchangeDifferenceSourceV1.Receipt => "Tahsilat",
        RealizedExchangeDifferenceSourceV1.Payment => "Ödeme",
        RealizedExchangeDifferenceSourceV1.OffsetReceivable => "Mahsup (alacak)",
        RealizedExchangeDifferenceSourceV1.OffsetPayable => "Mahsup (borç)",
        // P2-f1d (SINAN-CEVAP 7578572430 item 1): an endorsed customer instrument's allocation closed a receivable.
        RealizedExchangeDifferenceSourceV1.Endorsement => "Ciro",
        RealizedExchangeDifferenceSourceV1.CompanyCardPayable => "Şirket kartı",
        _ => throw new InvalidOperationException("Unknown realized exchange difference source."),
    };

    /// <summary>A candidate's side: receivables (collected, offset or endorsed) and payables (paid or offset) point at invoices in opposite directions.</summary>
    public static string SideLabel(RealizedExchangeDifferenceSourceV1 source) => source switch
    {
        RealizedExchangeDifferenceSourceV1.Receipt => "Alacak (tahsilat)",
        RealizedExchangeDifferenceSourceV1.Payment => "Borç (ödeme)",
        RealizedExchangeDifferenceSourceV1.OffsetReceivable => "Alacak (mahsup)",
        RealizedExchangeDifferenceSourceV1.OffsetPayable => "Borç (mahsup)",
        RealizedExchangeDifferenceSourceV1.Endorsement => "Alacak (ciro)",
        RealizedExchangeDifferenceSourceV1.CompanyCardPayable => "Borç (şirket kartı)",
        _ => throw new InvalidOperationException("Unknown realized exchange difference source."),
    };

    public static string EffectLabel(FxDifferenceEffect effect) => effect switch
    {
        FxDifferenceEffect.Gain => "Kazanç",
        FxDifferenceEffect.Loss => "Zarar",
        _ => "Fark yok",
    };
}
