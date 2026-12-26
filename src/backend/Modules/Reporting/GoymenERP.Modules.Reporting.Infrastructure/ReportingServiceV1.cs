using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Reporting.Infrastructure;

/// <summary>
/// WP14 report centre (DALGA_PLANI_v2 1.15, YOL-D13, ROL-D13, ROL-D15). Every number comes from an OWNER read port through a
/// host adapter and is computed here, never on the screen; Reporting reads no other module's table. Every read names the
/// server-resolved company and is fenced: each required permission is measured fresh (company-wide) before the first read and
/// again before anything is released. Exports and auditor packages write one append-only export record and its audit event in
/// one transaction before the bytes leave. Saved views follow the critical command skeleton (idempotency key per actor,
/// request-hash replay, expected version, durable refusals, correlation/causation, audit, one SaveChanges).
/// </summary>
public sealed class ReportingServiceV1(
    ReportingDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IErpAuthorityRevalidationService authority,
    IReportingStockAgingSourceV1 stockAging,
    IReportingOtifSourceV1 otif,
    IReportingRecallSourceV1 recall,
    IReportingIntercompanySourceV1 intercompany,
    IReportingTrialBalanceSourceV1 trialBalance,
    IReportingPartyAgingSourceV1 partyAging,
    IReportingCustomerReturnSourceV1 customerReturns,
    IReportingPartyBalanceSourceV1 partyBalances,
    IReportingReadyStockSourceV1 readyStock,
    IReportingShipmentSourceV1 shipments,
    IReportingDispatchDifferenceSourceV1 dispatchDifference,
    IAuditEventCollector audit,
    ICorrelationContext correlation,
    TimeProvider time) : IReportingServiceV1
{
    internal const string BusinessTimeZoneId = "Europe/Istanbul";
    internal const int AuditorStockPageLimit = 20;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---- Catalogue -----------------------------------------------------------------------------------------------------

    public async Task<ReportingCatalogResponseV1> ListReportsAsync(CancellationToken cancellationToken = default)
    {
        var actor = RequireActor();
        var held = new Dictionary<string, bool>(StringComparer.Ordinal);
        async Task<bool> Holds(string permission)
        {
            if (!held.TryGetValue(permission, out var granted))
            {
                granted = await HoldsAsync(actor, permission, cancellationToken);
                held[permission] = granted;
            }

            return granted;
        }

        var canExport = await Holds(ReportingPermissionManifestV1.Export);
        var reports = new List<ReportingReportViewV1>();
        foreach (var report in ReportingCatalogV1.Reports)
        {
            var visible = true;
            foreach (var permission in report.RequiredPermissions) visible &= await Holds(permission);
            if (visible) reports.Add(View(report, canExport));
        }

        var canPackage = await Holds(ReportingPermissionManifestV1.AuditorPackageExport);
        RequireStill(actor);
        return new ReportingCatalogResponseV1(actor.CompanyId, reports, canPackage);
    }

    private static ReportingReportViewV1 View(ReportingReportDefinitionV1 report, bool canExport) => new(report.Id, report.OwnerModule,
        report.Parameters.Select(parameter => new ReportingParameterViewV1(parameter.Id, Kebab(parameter.Kind.ToString()), parameter.Required,
            parameter.Choices, parameter.Minimum?.ToString(CultureInfo.InvariantCulture), parameter.Maximum?.ToString(CultureInfo.InvariantCulture))).ToArray(),
        report.Columns.Select(column => new ReportingColumnViewV1(column.Id, Kebab(column.Kind.ToString()))).ToArray(), canExport);

    private static string Kebab(string pascal) => string.Concat(pascal.Select((character, index) =>
        char.IsUpper(character) ? (index == 0 ? "" : "-") + char.ToLowerInvariant(character) : character.ToString()));

    // ---- Run -----------------------------------------------------------------------------------------------------------

    public async Task<ReportingTableV1> RunAsync(string reportId, IReadOnlyDictionary<string, string?> parameters, int? page, int? pageSize,
        CancellationToken cancellationToken = default)
    {
        var actor = RequireActor();
        var report = ReportingCatalogV1.Find(reportId) ?? throw new ReportingException(404, "not_found");
        var scope = await RequireAllAsync(actor, report.RequiredPermissions, cancellationToken);
        var (pageNumber, size) = Page(page, pageSize, ReportingCatalogV1.MaximumPageSize);
        var set = ReportingParameterSetV1.Parse(report, parameters);
        var table = await BuildAsync(actor, report, set, pageNumber, size, cancellationToken);
        await RequireAllAgainAsync(scope, report.RequiredPermissions, cancellationToken);
        return table;
    }

    private static (int Page, int PageSize) Page(int? page, int? pageSize, int maximum)
    {
        var number = page ?? 1;
        var size = pageSize ?? ReportingCatalogV1.DefaultPageSize;
        if (number < 1 || number > 100_000 || size < 1 || size > maximum) throw new ReportingException(400, ReportingProblemCodesV1.PageInvalid);
        return (number, size);
    }

    private async Task<ReportingTableV1> BuildAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set, int page,
        int pageSize, CancellationToken cancellationToken) => report.Id switch
        {
            ReportingCatalogV1.StockAging => await StockAgingAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.Otif => await OtifAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.Recall => await RecallAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.Intercompany => await IntercompanyAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.PartyAging => await PartyAgingAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.CustomerReturns => await CustomerReturnsAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.ReceivableAgingSummary => await ReceivableAgingSummaryAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.PartyBalances => await PartyBalancesAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.ReadyStock => await ReadyStockAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.Shipments => await ShipmentsAsync(actor, report, set, page, pageSize, cancellationToken),
            ReportingCatalogV1.DispatchDifference => await DispatchDifferenceAsync(actor, report, set, page, pageSize, cancellationToken),
            _ => throw new ReportingException(404, "not_found"),
        };

    private static void RequireFound(ReportingSourceOutcomeV1 outcome, Guid answeredCompany, Actor actor)
    {
        switch (outcome)
        {
            case ReportingSourceOutcomeV1.Found when answeredCompany == actor.CompanyId:
                return;
            case ReportingSourceOutcomeV1.Found:
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            case ReportingSourceOutcomeV1.Denied:
                throw new ReportingException(403, "forbidden");
            case ReportingSourceOutcomeV1.NotConnected:
                throw new ReportingException(503, ReportingProblemCodesV1.SourceNotConnected);
            case ReportingSourceOutcomeV1.NotFound:
                throw new ReportingException(404, "not_found");
            default:
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        }
    }

    private static TimeZoneInfo BusinessZone() =>
        TimeZoneInfo.TryFindSystemTimeZoneById(BusinessTimeZoneId, out var zone)
            ? zone
            : throw new ReportingException(503, ReportingProblemCodesV1.TimeZoneUnavailable);

    internal static DateOnly BusinessDate(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static string DateText(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal OwnerNumber(string text) =>
        ReportingFileWritersV1.IsInvariantNumber(text) && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);

    private async Task<ReportingTableV1> StockAgingAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set, int page,
        int pageSize, CancellationToken cancellationToken)
    {
        var zone = BusinessZone();
        var asOf = set.Date("asOf");
        var answer = await stockAging.ReadAsync(actor.CompanyId, page, pageSize, set.OptionalGuid("productId"), set.OptionalGuid("locationId"),
            cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.Items.Count > pageSize) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var bucketKg = ReportingStockAgingCalculatorV1.Buckets.ToDictionary(name => name, _ => 0m, StringComparer.Ordinal);
        decimal unknownKg = 0, totalKg = 0;
        var rows = new List<IReadOnlyList<string?>>(answer.Items.Count);
        foreach (var item in answer.Items)
        {
            var kg = OwnerNumber(item.PhysicalKg);
            if (kg <= 0) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            totalKg += kg;
            var entry = item.EntryAtUtc;
            string? entryText = null, ageText = null, bucket = null;
            if (entry is { } instant)
            {
                var entryDate = BusinessDate(instant, zone);
                var age = ReportingStockAgingCalculatorV1.AgeDays(entryDate, asOf);
                bucket = ReportingStockAgingCalculatorV1.Bucket(age);
                entryText = DateText(entryDate);
                ageText = age.ToString(CultureInfo.InvariantCulture);
                bucketKg[bucket] += kg;
            }
            else
            {
                // The owner could not name the entry (no incoming movement at the root, or a too long chain): unknown, never guessed.
                unknownKg += kg;
            }

            rows.Add([item.LabelCode, item.LabelId.ToString("D"), item.ProductId.ToString("D"), item.LocationId.ToString("D"), item.HeatNumber,
                item.CoilNumber, item.PhysicalKg, entryText, Flag(item.EntryInherited), ageText, bucket]);
        }

        var summary = new List<ReportingSummaryItemV1> { new("pageTotalKg", Number(totalKg)), new("unknownAgeKg", Number(unknownKg)) };
        summary.AddRange(bucketKg.Select(pair => new ReportingSummaryItemV1("bucketKg:" + pair.Key, Number(pair.Value))));
        // YOL-D45: base-unit stock is not aged in kilograms; the table says how many positions it leaves out (never zero-filled).
        if (answer.BaseUnitPositionsNotAged < 0) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        IReadOnlyList<ReportingSummaryItemV1> statuses = answer.BaseUnitPositionsNotAged == 0 ? []
            : [new ReportingSummaryItemV1("baseUnitPositionsNotAged", answer.BaseUnitPositionsNotAged.ToString(CultureInfo.InvariantCulture))];
        return Table(actor, report, set, rows, page, pageSize, answer.HasMore, summary, statuses);
    }

    private async Task<ReportingTableV1> OtifAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set, int page,
        int pageSize, CancellationToken cancellationToken)
    {
        var from = set.Date("from");
        var to = set.Date("to");
        var answer = await otif.ReadAsync(actor.CompanyId, from, to, page, pageSize, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.Lines.Count > pageSize) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var otifLines = 0;
        var rows = new List<IReadOnlyList<string?>>(answer.Lines.Count);
        foreach (var line in answer.Lines)
        {
            if (line.OrderedQuantity <= 0 || line.PromisedDate < from || line.PromisedDate > to
                || line.Shipments.Any(shipment => shipment.Quantity <= 0))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            var result = ReportingOtifCalculatorV1.Evaluate(line.PromisedDate, line.OrderedQuantity, line.Shipments);
            otifLines += result.Otif ? 1 : 0;
            rows.Add([line.OrderNumber, line.OrderId.ToString("D"), line.LineNumber.ToString(CultureInfo.InvariantCulture),
                line.CustomerId.ToString("D"), line.UnitCode, DateText(line.PromisedDate), Number(line.OrderedQuantity),
                Number(result.ShippedByPromisedDate), Number(result.ShippedQuantity), result.InFullDate is { } day ? DateText(day) : null,
                Flag(result.Otif)]);
        }

        var summary = new List<ReportingSummaryItemV1>
        {
            new("pageLines", rows.Count.ToString(CultureInfo.InvariantCulture)),
            new("otifLines", otifLines.ToString(CultureInfo.InvariantCulture)),
            new("unmeasuredLines", answer.UnmeasuredLines.ToString(CultureInfo.InvariantCulture)),
        };
        if (ReportingOtifCalculatorV1.Percent(otifLines, rows.Count) is { } percent) summary.Add(new("otifPercent", percent));
        return Table(actor, report, set, rows, page, pageSize, answer.HasMore, summary, []);
    }

    /// <summary>
    /// KLN-D126: Sales' customer returns of the period, one row each, as Sales answers them. The amount is Sales' exact text (only
    /// checked to be an invariant number, never recomputed or summed across currencies); a row outside the period, a duplicate id,
    /// an empty id or an unordered page is a malformed owner answer (fail-closed). Read-only: nothing is started from here.
    /// </summary>
    private async Task<ReportingTableV1> CustomerReturnsAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var from = set.Date("from");
        var to = set.Date("to");
        var answer = await customerReturns.ReadAsync(actor.CompanyId, from, to, page, pageSize, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.Rows.Count > pageSize || answer.Rows.Select(row => row.CustomerReturnId).Distinct().Count() != answer.Rows.Count)
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var rows = new List<IReadOnlyList<string?>>(answer.Rows.Count);
        DateOnly? previous = null;
        foreach (var row in answer.Rows)
        {
            if (row.CustomerReturnId == Guid.Empty || row.PartyId == Guid.Empty || row.CurrencyId == Guid.Empty
                || row.CustomerDocumentDate < from || row.CustomerDocumentDate > to || row.CustomerDocumentDate < previous
                || string.IsNullOrWhiteSpace(row.CustomerDocumentNo) || string.IsNullOrWhiteSpace(row.State) || row.LineCount < 0)
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            _ = OwnerNumber(row.LineTotalAmount);
            previous = row.CustomerDocumentDate;
            rows.Add([row.CustomerDocumentNo, DateText(row.CustomerDocumentDate), row.OriginalDocumentNo, row.PartyId.ToString("D"), row.State,
                row.CurrencyId.ToString("D"), row.LineTotalAmount, Flag(row.IsShipmentLinked), Flag(row.NeedsReview),
                row.LineCount.ToString(CultureInfo.InvariantCulture),
                row.CreatedAtUtc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), row.CustomerReturnId.ToString("D")]);
        }

        return Table(actor, report, set, rows, page, pageSize, answer.HasMore,
            [new ReportingSummaryItemV1("pageRows", rows.Count.ToString(CultureInfo.InvariantCulture))], []);
    }

    /// <summary>
    /// YOL-D143: "Cari bakiye listesi" — every party account of the company and, per currency, Finance's all-time
    /// totals, balance and the balance's informational TL equivalent, exactly as the owner answers them (each amount is checked to be
    /// an invariant non-negative number, never recomputed, converted or added across currencies). A company with more accounts than
    /// one run may read is refused (never a cut list); an account the owner could not sum stays a row of its own, marked
    /// <c>TooManyFacts</c>, and is counted in the summary (never dropped). Any malformed owner row fails the whole report. Rows are
    /// ordered by party code (numeric order of the CAR- codes), account and currency; the page is a slice of that whole list.
    /// </summary>
    private async Task<ReportingTableV1> PartyBalancesAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var answer = await partyBalances.ReadAsync(actor.CompanyId, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.WindowFull) throw new ReportingException(503, ReportingProblemCodesV1.SourceTooManyAccounts);
        var seen = new HashSet<(Guid Account, Guid? Currency)>();
        var partyOf = new Dictionary<Guid, Guid>();
        var notCalculated = new HashSet<Guid>();
        foreach (var row in answer.Rows)
        {
            if (row.PartyId == Guid.Empty || row.CompanyAccountId == Guid.Empty || string.IsNullOrWhiteSpace(row.PartyCode)
                || string.IsNullOrWhiteSpace(row.PartyName) || row.CurrencyId == Guid.Empty || !seen.Add((row.CompanyAccountId, row.CurrencyId))
                || (partyOf.TryGetValue(row.CompanyAccountId, out var party) && party != row.PartyId) || !PartyBalanceRowIsWellFormed(row))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            partyOf[row.CompanyAccountId] = row.PartyId;
            if (!row.Calculated) notCalculated.Add(row.CompanyAccountId);
        }

        // An account is either one row without a currency (no fact, or not calculated) or one row per currency, never both.
        if (answer.Rows.GroupBy(row => row.CompanyAccountId).Any(account => account.Count() > 1 && account.Any(row => row.CurrencyId is null)))
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var rows = answer.Rows
            .OrderBy(row => row.PartyCode.Length).ThenBy(row => row.PartyCode, StringComparer.Ordinal)
            .ThenBy(row => row.CompanyAccountId).ThenBy(row => row.CurrencyId)
            .Select(row => (IReadOnlyList<string?>)
            [
                row.PartyCode, row.PartyName, row.CompanyAccountId.ToString("D"), row.PartyId.ToString("D"), row.CurrencyId?.ToString("D"),
                row.DebitTotal, row.CreditTotal, row.Balance, row.BalanceSide, row.TryEquivalent, row.TryEquivalentSide,
                row.TryEquivalentState, row.TryRateDay is { } day ? DateText(day) : null,
                row.Calculated ? PartyBalanceCalculated : PartyBalanceTooManyFacts,
            ]).ToArray();
        var skip = (long)(page - 1) * pageSize;
        var slice = rows.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).ToArray();
        return Table(actor, report, set, slice, page, pageSize, skip + slice.Length < rows.Length,
        [
            new ReportingSummaryItemV1("accounts", partyOf.Count.ToString(CultureInfo.InvariantCulture)),
            new ReportingSummaryItemV1("accountsNotCalculated", notCalculated.Count.ToString(CultureInfo.InvariantCulture)),
            new ReportingSummaryItemV1("pageRows", slice.Length.ToString(CultureInfo.InvariantCulture)),
        ], []);
    }

    private const string PartyBalanceCalculated = "Calculated";
    private const string PartyBalanceTooManyFacts = "TooManyFacts";
    private const string TryEquivalentCalculated = "Calculated";
    private const string TryEquivalentUnavailable = "Unavailable";
    private static readonly string[] BalanceSides = ["Debit", "Credit", "Zero"];

    /// <summary>
    /// The owner's row shape: a not-calculated account carries no currency and no figure; a calculated one carries non-negative
    /// invariant totals, a balance whose side agrees with it (zero only with <c>Zero</c>), and a TL figure that is either calculated
    /// (amount and side, its side agreeing with its amount) or unavailable (no amount, no side); the rate day is the owner's.
    /// </summary>
    private static bool PartyBalanceRowIsWellFormed(ReportingPartyBalanceSourceRowV1 row)
    {
        if (!row.Calculated)
            return row.CurrencyId is null && row.DebitTotal is null && row.CreditTotal is null && row.Balance is null
                && row.BalanceSide is null && row.TryEquivalent is null && row.TryEquivalentSide is null && row.TryEquivalentState is null;
        if (row.DebitTotal is null || row.CreditTotal is null || row.Balance is null || row.BalanceSide is null
            || !BalanceSides.Contains(row.BalanceSide, StringComparer.Ordinal))
            return false;
        var debit = OwnerNumber(row.DebitTotal);
        var credit = OwnerNumber(row.CreditTotal);
        var balance = OwnerNumber(row.Balance);
        if (debit < 0 || credit < 0 || balance < 0 || (balance == 0) != (row.BalanceSide == "Zero")) return false;
        if (row.CurrencyId is null && (debit != 0 || credit != 0 || balance != 0)) return false;
        return row.TryEquivalentState switch
        {
            TryEquivalentCalculated => row.TryEquivalent is not null && row.TryEquivalentSide is not null
                && BalanceSides.Contains(row.TryEquivalentSide, StringComparer.Ordinal) && OwnerNumber(row.TryEquivalent) is var amount
                && amount >= 0 && (amount == 0) == (row.TryEquivalentSide == "Zero") && row.TryRateDay is not null,
            TryEquivalentUnavailable => row.TryEquivalent is null && row.TryEquivalentSide is null,
            _ => false,
        };
    }

    /// <summary>
    /// YOL-D144: "Hazır stok" — every stocked label of the company with the stock-position screen's own
    /// components, exactly as Inventory answers them, and under each label one row per active allocation (with the sales order it
    /// belongs to). The four cards (Fiziksel, Tahsisli, Kullanılabilir, Bloklu) are Inventory's totals over the WHOLE list, in kg
    /// and — over the labels that record pieces (KLN-D119) — in pieces; they are checked against the rows, never recomputed or
    /// guessed. Each label's figures must keep the screen's identity (physical = available + allocated + blocked) and its
    /// allocations must add up to its allocated kilograms (and pieces); any malformed owner answer fails the whole report (503).
    /// More labels than one run may read is refused (never a cut list). Base-unit labels (pieces, metres…) are listed in their own
    /// unit ("BaseUnitLabel" rows: unit code and the *Quantity columns, kg columns empty) with the same identity and allocation
    /// checks, and four cards per unit (Inventory's per-unit totals, checked against the rows; units are never added together or
    /// converted). Rows are ordered by label code and label; a page is a slice of that whole list.
    /// AG-038 (DEC-STK-001, URT-D22, KLN-D84): every row carries its owner (ownership, kind, id, and Counterparty's code and name
    /// when the actor may read them). The "our stock" cards are the company's OWN stock only (<c>Company</c> owner = the context
    /// company); customer / fason / emanet stock is a separate card group ("readyThirdParty*"), each checked against its own
    /// rows; the two are never added together. The mark must match the owner (Own only for the context company itself). Customer
    /// goods are never allocated to sales (URT-D22): a third-party label holding a sales order line allocation is a broken stored
    /// record; it is listed in the third-party group with its free quantity not calculable (reason in "availableState") and the
    /// third-party free card it would enter withheld and counted as incomplete — never a 503 for everyone; other demands on
    /// third-party goods (fason service orders, production plan inputs for that customer) are legitimate and listed.
    /// </summary>
    private async Task<ReportingTableV1> ReadyStockAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var answer = await readyStock.ReadAsync(actor.CompanyId, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.TooManyLabels) throw new ReportingException(503, ReportingProblemCodesV1.SourceTooManyLabels);
        if (answer.Totals is not { } totals || answer.BaseUnitLabels is null || answer.BaseUnitTotals is null
            || answer.ThirdPartyTotals is not { } thirdPartyTotals || answer.ThirdPartyBaseUnitTotals is null)
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var labels = new HashSet<Guid>();
        var allocations = new HashSet<Guid>();
        var own = new ReadyStockBucket();
        var thirdParty = new ReadyStockBucket();
        var unitCodes = new Dictionary<Guid, string>();
        int allocatedLabels = 0, thirdPartyLabels = 0;
        var groups = new List<(string Code, Guid Id, IReadOnlyList<IReadOnlyList<string?>> Rows)>();
        foreach (var label in answer.Labels)
        {
            if (label.LabelId == Guid.Empty || label.ProductId == Guid.Empty || label.LocationId == Guid.Empty
                || string.IsNullOrWhiteSpace(label.LabelCode) || !labels.Add(label.LabelId) || !ReadyStockPiecesAreWellFormed(label)
                || !ReadyStockOwnerIsWellFormed(actor, label.OwnerKind, label.OwnerId, label.Ownership, label.OwnerCode, label.OwnerName))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            var bucket = label.Ownership == ReadyStockOwn ? own : thirdParty;
            // URT-D22: customer goods held for a sales order — listed, its free quantity not calculable (never 0, never a 503).
            var salesOnThirdParty = SalesAllocationOnThirdParty(label.Ownership, label.Allocations.Select(allocation => allocation.DemandKind));
            var owner = OwnerCells(label.OwnerKind, label.OwnerId, label.Ownership, label.OwnerCode, label.OwnerName);
            var physical = OwnerNumber(label.PhysicalKg);
            var allocated = OwnerNumber(label.AllocatedKg);
            var available = OwnerNumber(label.AvailableKg);
            var blocked = OwnerNumber(label.BlockedKg);
            // KLN-D146: a listed label holds stock; the screen's identity holds and its allocations are the allocated part.
            if (physical <= 0 || allocated < 0 || available < 0 || blocked < 0 || physical != available + allocated + blocked
                || (allocated > 0) != (label.Allocations.Count > 0))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            decimal allocationKg = 0;
            long allocationPieces = 0;
            var allocationRows = new List<IReadOnlyList<string?>>(label.Allocations.Count);
            foreach (var allocation in label.Allocations.OrderBy(item => item.SalesOrderId).ThenBy(item => item.AllocationId))
            {
                var remaining = OwnerNumber(allocation.RemainingKg);
                if (!allocations.Add(allocation.AllocationId) || remaining <= 0 || allocation.RemainingPieces < 0
                    || !ReadyStockDemandIsWellFormed(allocation.AllocationId, allocation.DemandKind, allocation.SalesOrderId, allocation.SalesOrderLineId))
                    throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
                allocationKg += remaining;
                allocationPieces += allocation.RemainingPieces ?? 0;
                allocationRows.Add(
                [
                    ReadyStockAllocationRow, label.LabelCode, label.LabelId.ToString("D"), label.ProductId.ToString("D"),
                    label.LocationId.ToString("D"), Flag(true), null, Number(remaining), null, null, null, null,
                    allocation.RemainingPieces?.ToString(CultureInfo.InvariantCulture), null, null, null, null, null, null, null, allocation.DemandKind,
                    allocation.SalesOrderId?.ToString("D"), allocation.SalesOrderLineId?.ToString("D"), allocation.AllocationId.ToString("D"),
                    .. owner, AllocationState(salesOnThirdParty, allocation.DemandKind),
                ]);
            }

            if (allocationKg != allocated
                || (label.PieceState == ReadyStockPiecesTracked && allocationPieces != label.AllocatedPieces))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            bucket.KgLabels++;
            bucket.PhysicalKg += physical; bucket.AllocatedKg += allocated; bucket.AvailableKg += available; bucket.BlockedKg += blocked;
            if (label.PieceState == ReadyStockPiecesTracked)
            {
                bucket.Tracked++;
                bucket.PhysicalPieces += label.PhysicalPieces!.Value; bucket.AllocatedPieces += label.AllocatedPieces!.Value;
                bucket.AvailablePieces += label.AvailablePieces!.Value; bucket.BlockedPieces += label.BlockedPieces!.Value;
            }
            else if (label.PieceState == ReadyStockPiecesIncomplete) bucket.Incomplete++;
            if (allocated > 0) allocatedLabels++;
            if (bucket == thirdParty) thirdPartyLabels++;
            if (salesOnThirdParty)
            {
                bucket.KgAvailableIncomplete = true;
                bucket.AvailableIncompleteLabels++;
            }

            var labelRows = new List<IReadOnlyList<string?>>(allocationRows.Count + 1)
            {
                (IReadOnlyList<string?>)
                [
                    ReadyStockLabelRow, label.LabelCode, label.LabelId.ToString("D"), label.ProductId.ToString("D"), label.LocationId.ToString("D"),
                    Flag(allocated > 0), Number(physical), Number(allocated), salesOnThirdParty ? null : Number(available), Number(blocked), label.PieceState,
                    Pieces(label.PhysicalPieces), Pieces(label.AllocatedPieces), salesOnThirdParty ? null : Pieces(label.AvailablePieces),
                    Pieces(label.BlockedPieces), null, null, null, null, null, null, null, null, null, .. owner,
                    salesOnThirdParty ? ReadyAvailableNotCalculable : null,
                ],
            };
            labelRows.AddRange(allocationRows);
            groups.Add((label.LabelCode, label.LabelId, labelRows));
        }

        // Base-unit labels: each in its own unit; the per-unit sums are kept apart (one unit is never added to another), and own and
        // third-party sums of a unit are kept apart too (AG-038).
        foreach (var label in answer.BaseUnitLabels)
        {
            if (label.LabelId == Guid.Empty || label.ProductId == Guid.Empty || label.LocationId == Guid.Empty || label.UnitId == Guid.Empty
                || string.IsNullOrWhiteSpace(label.LabelCode) || string.IsNullOrWhiteSpace(label.UnitCode) || !labels.Add(label.LabelId)
                || (unitCodes.TryGetValue(label.UnitId, out var known) && known != label.UnitCode)
                || unitCodes.Any(unit => unit.Key != label.UnitId && unit.Value == label.UnitCode)
                || !ReadyStockOwnerIsWellFormed(actor, label.OwnerKind, label.OwnerId, label.Ownership, label.OwnerCode, label.OwnerName))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            unitCodes[label.UnitId] = label.UnitCode;
            var bucket = label.Ownership == ReadyStockOwn ? own : thirdParty;
            // URT-D22: customer goods held for a sales order — listed, its free quantity not calculable (never 0, never a 503).
            var salesOnThirdParty = SalesAllocationOnThirdParty(label.Ownership, label.Allocations.Select(allocation => allocation.DemandKind));
            var owner = OwnerCells(label.OwnerKind, label.OwnerId, label.Ownership, label.OwnerCode, label.OwnerName);
            var physical = OwnerNumber(label.Physical);
            var allocated = OwnerNumber(label.Allocated);
            var available = OwnerNumber(label.Available);
            var blocked = OwnerNumber(label.Blocked);
            if (physical <= 0 || allocated < 0 || available < 0 || blocked < 0 || physical != available + allocated + blocked
                || (allocated > 0) != (label.Allocations.Count > 0))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            decimal allocationQuantity = 0;
            var allocationRows = new List<IReadOnlyList<string?>>(label.Allocations.Count);
            foreach (var allocation in label.Allocations.OrderBy(item => item.SalesOrderId).ThenBy(item => item.AllocationId))
            {
                var remaining = OwnerNumber(allocation.RemainingQuantity);
                if (!allocations.Add(allocation.AllocationId) || remaining <= 0
                    || !ReadyStockDemandIsWellFormed(allocation.AllocationId, allocation.DemandKind, allocation.SalesOrderId, allocation.SalesOrderLineId))
                    throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
                allocationQuantity += remaining;
                allocationRows.Add(
                [
                    ReadyStockAllocationRow, label.LabelCode, label.LabelId.ToString("D"), label.ProductId.ToString("D"),
                    label.LocationId.ToString("D"), Flag(true), null, null, null, null, null, null, null, null, null, label.UnitCode, null,
                    Number(remaining), null, null, allocation.DemandKind, allocation.SalesOrderId?.ToString("D"),
                    allocation.SalesOrderLineId?.ToString("D"), allocation.AllocationId.ToString("D"), .. owner,
                    AllocationState(salesOnThirdParty, allocation.DemandKind),
                ]);
            }

            if (allocationQuantity != allocated) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            var sum = bucket.Units.TryGetValue(label.UnitId, out var current) ? current
                : (Code: label.UnitCode, Labels: 0, Physical: 0m, Allocated: 0m, Available: 0m, Blocked: 0m);
            bucket.Units[label.UnitId] = (label.UnitCode, sum.Labels + 1, sum.Physical + physical, sum.Allocated + allocated,
                sum.Available + available, sum.Blocked + blocked);
            if (allocated > 0) allocatedLabels++;
            if (bucket == thirdParty) thirdPartyLabels++;
            if (salesOnThirdParty)
            {
                bucket.UnitsAvailableIncomplete.Add(label.UnitId);
                bucket.AvailableIncompleteLabels++;
            }

            var labelRows = new List<IReadOnlyList<string?>>(allocationRows.Count + 1)
            {
                (IReadOnlyList<string?>)
                [
                    ReadyStockBaseUnitLabelRow, label.LabelCode, label.LabelId.ToString("D"), label.ProductId.ToString("D"),
                    label.LocationId.ToString("D"), Flag(allocated > 0), null, null, null, null, null, null, null, null, null, label.UnitCode,
                    Number(physical), Number(allocated), salesOnThirdParty ? null : Number(available), Number(blocked), null, null, null, null,
                    .. owner, salesOnThirdParty ? ReadyAvailableNotCalculable : null,
                ],
            };
            labelRows.AddRange(allocationRows);
            groups.Add((label.LabelCode, label.LabelId, labelRows));
        }

        // The owner's cards are the sums of the rows it listed (kilograms over all, pieces over Tracked labels only, each base unit
        // over its own labels) — the own cards over the own rows only and the third-party cards over the third-party rows only.
        if (!own.Matches(totals, answer.BaseUnitTotals) || !thirdParty.Matches(thirdPartyTotals, answer.ThirdPartyBaseUnitTotals))
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var rows = groups.OrderBy(group => group.Code, StringComparer.Ordinal).ThenBy(group => group.Id).SelectMany(group => group.Rows).ToArray();
        var skip = (long)(page - 1) * pageSize;
        var slice = rows.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).ToArray();
        // AG-038: "our stock" — the company's own goods only.
        var summary = own.Cards(ReadyOwnCardPrefix, always: true);
        // AG-038: customer / fason / emanet goods — a separate group, never added to the own cards.
        summary.AddRange(thirdParty.Cards(ReadyThirdPartyCardPrefix, always: false));
        summary.AddRange(
        [
            new ReportingSummaryItemV1("labels", Count(labels.Count)), new ReportingSummaryItemV1("thirdPartyLabels", Count(thirdPartyLabels)),
            new ReportingSummaryItemV1("allocatedLabels", Count(allocatedLabels)),
            new ReportingSummaryItemV1("pieceTrackedLabels", Count(own.Tracked + thirdParty.Tracked)),
            new ReportingSummaryItemV1("pieceIncompleteLabels", Count(own.Incomplete + thirdParty.Incomplete)),
            new ReportingSummaryItemV1("baseUnitLabels", Count(answer.BaseUnitLabels.Count)),
            new ReportingSummaryItemV1("pageRows", Count(slice.Length)),
        ]);
        return Table(actor, report, set, slice, page, pageSize, skip + slice.Length < rows.Length, summary, []);

        static string? Pieces(int? value) => value?.ToString(CultureInfo.InvariantCulture);
        static string Count(long value) => value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The five owner cells every ready-stock row ends with (AG-038): ownership, owner kind, owner id, code and name.</summary>
    private static string?[] OwnerCells(string ownerKind, Guid ownerId, string ownership, string? code, string? name) =>
        [ownership, ownerKind, ownerId.ToString("D"), code, name];

    /// <summary>
    /// AG-038 (DEC-STK-001): a known owner kind with an id, the mark agreeing with it (Own exactly when the owner is the context
    /// company itself), and Counterparty's code and name both or neither — only on a Counterparty owner.
    /// </summary>
    private static bool ReadyStockOwnerIsWellFormed(Actor actor, string? ownerKind, Guid ownerId, string? ownership, string? code, string? name)
    {
        if (ownerKind is not (ReadyStockOwnerCompany or ReadyStockOwnerCounterparty) || ownerId == Guid.Empty) return false;
        var own = ownerKind == ReadyStockOwnerCompany && ownerId == actor.CompanyId;
        if (ownership != (own ? ReadyStockOwn : ReadyStockThirdParty)) return false;
        if ((code is null) != (name is null)) return false;
        return code is null || (ownerKind == ReadyStockOwnerCounterparty && !string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(name));
    }

    /// <summary>
    /// URT-D22: customer goods are never allocated to sales. A third-party label holding a sales order line allocation is a broken
    /// stored record. One such record must not close everyone's report: the label is listed in the third-party group, its free
    /// quantity is not calculable (empty, never 0) with the reason in "availableState", and the third-party free card of its
    /// unit is withheld and counted as incomplete ("readyThirdPartyAvailableIncomplete"). The own cards are unaffected.
    /// </summary>
    private static bool SalesAllocationOnThirdParty(string ownership, IEnumerable<string?> demandKinds) =>
        ownership != ReadyStockOwn && demandKinds.Any(kind => string.Equals(kind, SalesOrderLineDemand, StringComparison.Ordinal));

    /// <summary>The offending sales order allocation row of such a label carries the same reason; any other row none.</summary>
    private static string? AllocationState(bool salesOnThirdParty, string? demandKind) =>
        salesOnThirdParty && string.Equals(demandKind, SalesOrderLineDemand, StringComparison.Ordinal) ? ReadyAvailableNotCalculable : null;

    /// <summary>One ownership side's sums over its rows (AG-038: own and third-party are never added together).</summary>
    private sealed class ReadyStockBucket
    {
        public int KgLabels;
        public decimal PhysicalKg, AllocatedKg, AvailableKg, BlockedKg;
        public long PhysicalPieces, AllocatedPieces, AvailablePieces, BlockedPieces;
        public int Tracked, Incomplete;

        // URT-D22: labels whose free quantity is not calculable; the free cards they would enter are withheld, never shown wrong.
        public bool KgAvailableIncomplete;
        public int AvailableIncompleteLabels;
        public HashSet<Guid> UnitsAvailableIncomplete { get; } = [];
        public Dictionary<Guid, (string Code, int Labels, decimal Physical, decimal Allocated, decimal Available, decimal Blocked)> Units { get; } = [];

        public bool Matches(ReportingReadyStockTotalsV1 totals, IReadOnlyList<ReportingReadyStockBaseUnitTotalsV1> units) =>
            OwnerNumber(totals.PhysicalKg) == PhysicalKg && OwnerNumber(totals.AllocatedKg) == AllocatedKg
            && OwnerNumber(totals.AvailableKg) == AvailableKg && OwnerNumber(totals.BlockedKg) == BlockedKg
            && totals.PieceTrackedLabels == Tracked && totals.PieceIncompleteLabels == Incomplete
            && totals.PhysicalPieces == PhysicalPieces && totals.AllocatedPieces == AllocatedPieces
            && totals.AvailablePieces == AvailablePieces && totals.BlockedPieces == BlockedPieces
            && units.Count == Units.Count && units.All(unit => unit is not null)
            && units.Select(unit => unit.UnitId).Distinct().Count() == Units.Count
            && units.All(unit => Units.TryGetValue(unit.UnitId, out var sum) && sum.Code == unit.UnitCode
                && sum.Labels == unit.Labels && sum.Physical == OwnerNumber(unit.Physical) && sum.Allocated == OwnerNumber(unit.Allocated)
                && sum.Available == OwnerNumber(unit.Available) && sum.Blocked == OwnerNumber(unit.Blocked));

        /// <summary>
        /// The cards of this side: four kilogram cards (own: always; third-party: when it lists a kilogram label), four piece cards
        /// when a label records pieces, and four cards per base unit in unit-code order. Ids are <paramref name="prefix"/> + the card.
        /// </summary>
        public List<ReportingSummaryItemV1> Cards(string prefix, bool always)
        {
            var cards = new List<ReportingSummaryItemV1>();
            if (always || KgLabels > 0)
                cards.AddRange(
                [
                    new ReportingSummaryItemV1(prefix + "PhysicalKg", Number(PhysicalKg)), new ReportingSummaryItemV1(prefix + "AllocatedKg", Number(AllocatedKg)),
                    .. Available(prefix + "AvailableKg", Number(AvailableKg), KgAvailableIncomplete),
                    new ReportingSummaryItemV1(prefix + "BlockedKg", Number(BlockedKg)),
                ]);
            // Pieces only where a label records them (YOL-D144: "birimi olan ailelerde adet"); never converted from kilograms.
            if (Tracked > 0)
                cards.AddRange(
                [
                    new ReportingSummaryItemV1(prefix + "PhysicalPieces", Text(PhysicalPieces)), new ReportingSummaryItemV1(prefix + "AllocatedPieces", Text(AllocatedPieces)),
                    .. Available(prefix + "AvailablePieces", Text(AvailablePieces), KgAvailableIncomplete),
                    new ReportingSummaryItemV1(prefix + "BlockedPieces", Text(BlockedPieces)),
                ]);
            // YOL-D144 ("birimi olan ailelerde adet/metre"): four cards per base unit, keyed by the unit's code, in unit-code order.
            foreach (var (unitId, unit) in Units.OrderBy(unit => unit.Value.Code, StringComparer.Ordinal))
                cards.AddRange(
                [
                    new ReportingSummaryItemV1(prefix + "PhysicalBase:" + unit.Code, Number(unit.Physical)),
                    new ReportingSummaryItemV1(prefix + "AllocatedBase:" + unit.Code, Number(unit.Allocated)),
                    .. Available(prefix + "AvailableBase:" + unit.Code, Number(unit.Available), UnitsAvailableIncomplete.Contains(unitId)),
                    new ReportingSummaryItemV1(prefix + "BlockedBase:" + unit.Code, Number(unit.Blocked)),
                ]);
            // The withheld free total is said, never silent: the number of labels it could not be calculated for.
            if (AvailableIncompleteLabels > 0)
                cards.Add(new ReportingSummaryItemV1(prefix + "AvailableIncomplete", Text(AvailableIncompleteLabels)));
            return cards;

            static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
            static ReportingSummaryItemV1[] Available(string id, string value, bool incomplete) =>
                incomplete ? [] : [new ReportingSummaryItemV1(id, value)];
        }
    }

    /// <summary>
    /// YOL-D143 / S-22 (H-8, E-31): "Sevkiyat raporu" — every open sales order line with Sales' own ordered (accepted), shipped and
    /// remaining quantities (the API-41 open-order computation) and the stock allocated to it, exactly
    /// as the owners answer them. Each line's figures are checked, never recomputed: a measured line carries four non-negative
    /// invariant numbers in its order unit whose remainder is either zero or ordered − shipped (API-41's rule); an unmeasured line
    /// carries none (its reason is shown, never zero); the allocation state agrees with its per-unit list. Order quantities and the
    /// allocated quantities are never added together or converted (S17, kural
    /// @ 3fa2db1f: "Hazır miktar tahsisin kendi birimiyle gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." — each unit
    /// is listed apart in the "hazır" cell and only kilograms enter the kilogram total). Any malformed owner
    /// row fails the whole report (503); more lines than one run may read is refused (never a cut list). Rows are ordered by order
    /// number, line number and line; a page is a slice of that whole list; the summary is the whole report's.
    /// </summary>
    private async Task<ReportingTableV1> ShipmentsAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var answer = await shipments.ReadAsync(actor.CompanyId, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.TooManyLines) throw new ReportingException(503, ReportingProblemCodesV1.SourceTooManyLines);
        var lines = new HashSet<Guid>();
        var orders = new HashSet<Guid>();
        int unmeasured = 0, unreadable = 0, allocatedLines = 0;
        decimal readyKg = 0;
        foreach (var line in answer.Lines)
        {
            if (line.OrderId == Guid.Empty || line.LineId == Guid.Empty || line.PartyId == Guid.Empty || line.CompanyAccountId == Guid.Empty
                || line.ProductId == Guid.Empty || line.LineNumber < 1 || string.IsNullOrWhiteSpace(line.OrderNumber)
                || string.IsNullOrWhiteSpace(line.PartyCode) || string.IsNullOrWhiteSpace(line.PartyName)
                || string.IsNullOrWhiteSpace(line.ProductCode) || string.IsNullOrWhiteSpace(line.UnitCode) || !lines.Add(line.LineId)
                || !ShipmentLineIsWellFormed(line))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            orders.Add(line.OrderId);
            if (line.MeasureState != ShipmentMeasured) unmeasured++;
            if (line.ReadyState == ShipmentReadyUnreadable) unreadable++;
            if (line.ReadyState == ShipmentReadyAllocated)
            {
                allocatedLines++;
                // S17: the kilogram total adds kilograms only; another unit is never added to it (nor converted).
                readyKg += line.Ready!.Where(quantity => quantity.IsKilogram).Sum(quantity => OwnerNumber(quantity.Quantity));
            }
        }

        // One order is one customer: two lines of an order under two customers is not an owner answer.
        if (answer.Lines.GroupBy(line => line.OrderId).Any(order => order.Select(line => (line.PartyId, line.CompanyAccountId)).Distinct().Count() > 1))
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var rows = answer.Lines
            .OrderBy(line => line.OrderNumber, StringComparer.Ordinal).ThenBy(line => line.LineNumber).ThenBy(line => line.LineId)
            .Select(line => (IReadOnlyList<string?>)
            [
                line.OrderNumber, line.OrderId.ToString("D"), line.OrderDate is { } day ? DateText(day) : null,
                line.RequestedDeliveryDate is { } requested ? DateText(requested) : null, line.PartyCode, line.PartyName,
                line.PartyId.ToString("D"), line.CompanyAccountId.ToString("D"), line.LineNumber.ToString(CultureInfo.InvariantCulture),
                line.LineId.ToString("D"), line.ProductCode, line.ProductName, line.ProductId.ToString("D"), line.UnitCode,
                Quantity(line.OrderedQuantity), Quantity(line.ShippedQuantity), Quantity(line.RemainingQuantity), ReadyText(line.Ready),
                line.Ready?.Sum(quantity => quantity.Count).ToString(CultureInfo.InvariantCulture), line.ReadyState, Quantity(line.AwaitingAcceptanceQuantity),
                Flag(line.CompletedWithinTolerance), line.MeasureState,
            ]).ToArray();
        var skip = (long)(page - 1) * pageSize;
        var slice = rows.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).ToArray();
        return Table(actor, report, set, slice, page, pageSize, skip + slice.Length < rows.Length,
        [
            new ReportingSummaryItemV1("shipmentOrders", Count(orders.Count)), new ReportingSummaryItemV1("shipmentLines", Count(lines.Count)),
            new ReportingSummaryItemV1("unmeasuredLines", Count(unmeasured)), new ReportingSummaryItemV1("readyLines", Count(allocatedLines)),
            new ReportingSummaryItemV1("readyKgTotal", Number(readyKg)), new ReportingSummaryItemV1("readyUnreadableLines", Count(unreadable)),
            new ReportingSummaryItemV1("pageRows", Count(slice.Length)),
        ], []);

        static string? Quantity(string? value) => value is null ? null : Number(OwnerNumber(value));
        static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
        // S17: each unit apart ("250.5 kg · 12 adet"), in the owner's order (kilograms first); None is "0", Unreadable no figure.
        static string? ReadyText(IReadOnlyList<ReportingShipmentReadyQuantityV1>? ready) => ready switch
        {
            null => null,
            [] => "0",
            _ => string.Join(ReportingTextsTrV1.ReadyQuantitySeparator,
                ready.Select(quantity => ReportingTextsTrV1.ReadyQuantity(Number(OwnerNumber(quantity.Quantity)), quantity.UnitCode))),
        };
    }

    private const string ShipmentMeasured = "Measured";
    private const string ShipmentReadyAllocated = "Allocated";
    private const string ShipmentReadyNone = "None";
    private const string ShipmentReadyUnreadable = "Unreadable";
    private static readonly string[] ShipmentUnmeasuredReasons = ["PendingReapproval", "TolerancePolicyUnavailable", "DeliveryAnswerInvalid"];

    /// <summary>
    /// The owners' line shape. Measured: ordered, shipped, remaining and awaiting are non-negative invariant numbers and the remainder
    /// is zero or exactly ordered − shipped (API-41: nothing open when shipped in full or completed within the tolerance); "completed
    /// within the tolerance" only with nothing remaining. Unmeasured (a known reason): no quantity and no completion. Allocated: more
    /// than zero in each listed unit, held by at least one allocation (S17: per unit, never summed); None: an empty list; Unreadable: no
    /// list.
    /// </summary>
    private static bool ShipmentLineIsWellFormed(ReportingShipmentSourceLineV1 line)
    {
        bool measureOk;
        if (line.MeasureState == ShipmentMeasured)
        {
            if (line is not { OrderedQuantity: { } orderedText, ShippedQuantity: { } shippedText, RemainingQuantity: { } remainingText,
                    AwaitingAcceptanceQuantity: { } awaitingText })
                return false;
            var (ordered, shipped, remaining, awaiting) = (OwnerNumber(orderedText), OwnerNumber(shippedText), OwnerNumber(remainingText),
                OwnerNumber(awaitingText));
            measureOk = ordered >= 0 && shipped >= 0 && remaining >= 0 && awaiting >= 0
                && (remaining == 0 || remaining == ordered - shipped)
                && (!line.CompletedWithinTolerance || remaining == 0);
        }
        else
        {
            measureOk = ShipmentUnmeasuredReasons.Contains(line.MeasureState, StringComparer.Ordinal)
                && line is { OrderedQuantity: null, ShippedQuantity: null, RemainingQuantity: null, AwaitingAcceptanceQuantity: null,
                    CompletedWithinTolerance: false };
        }

        return measureOk && line.ReadyState switch
        {
            ShipmentReadyAllocated => line.Ready is { Count: > 0 } ready && ReadyIsWellFormed(ready),
            ShipmentReadyNone => line.Ready is { Count: 0 },
            ShipmentReadyUnreadable => line.Ready is null,
            _ => false,
        };
    }

    /// <summary>
    /// S17: an allocated line's units — each a non-blank code listed once (one kilogram entry at most, under no other code's name),
    /// more than zero in the unit and held by at least one allocation. Never converted or summed across units.
    /// </summary>
    private static bool ReadyIsWellFormed(IReadOnlyList<ReportingShipmentReadyQuantityV1> ready)
    {
        if (ready.Any(quantity => quantity is null || string.IsNullOrWhiteSpace(quantity.UnitCode) || quantity.UnitCode.Trim() != quantity.UnitCode
                || quantity.Count < 1 || quantity.Quantity is null)
            || ready.Select(quantity => quantity.UnitCode).Distinct(StringComparer.Ordinal).Count() != ready.Count
            || ready.Count(quantity => quantity.IsKilogram) > 1)
            return false;
        return ready.All(quantity => OwnerNumber(quantity.Quantity) > 0);
    }

    /// <summary>An allocation names its id; a sales order line allocation names its order and line, any other demand neither.</summary>
    private static bool ReadyStockDemandIsWellFormed(Guid allocationId, string? demandKind, Guid? salesOrderId, Guid? salesOrderLineId)
    {
        var sales = string.Equals(demandKind, SalesOrderLineDemand, StringComparison.Ordinal);
        return allocationId != Guid.Empty && (demandKind is null || !string.IsNullOrWhiteSpace(demandKind))
            && sales == (salesOrderId is not null) && sales == (salesOrderLineId is not null)
            && salesOrderId != Guid.Empty && salesOrderLineId != Guid.Empty;
    }

    private const string ReadyStockBaseUnitLabelRow = "BaseUnitLabel";
    // The own cards keep their ids ("readyPhysicalKg", "readyPhysicalBase:m"…); the third-party group is "readyThirdParty*" (AG-038).
    private const string ReadyOwnCardPrefix = "ready";
    private const string ReadyThirdPartyCardPrefix = "readyThirdParty";
    private const string ReadyStockOwn = "Own";
    private const string ReadyAvailableNotCalculable = "SalesAllocationOnThirdParty";
    private const string ReadyStockThirdParty = "ThirdParty";
    private const string ReadyStockOwnerCompany = "Company";
    private const string ReadyStockOwnerCounterparty = "Counterparty";

    /// <summary>
    /// YOL-D143 / S-22 (E-31): "İrsaliye satış/alış/fark" — for the business period, one row per unit: the issued sales dispatch-note
    /// quantity, the approved customer returns and the net sales (sales − customer returns), the goods receipt quantity, the receipt
    /// corrections, the recorded supplier returns and the net receipt (receipts − corrections − supplier returns), and the difference
    /// (decision / 7875190992: "Fark = Alış − Satış" on the netted totals, net receipt − net sales; returns in their own
    /// columns and deducted from the nets). A supplier return that recorded no quantity in its line's unit (a stock-exit-only return of
    /// a piece or metre line) deducts nothing from any net and is shown apart in its own row after the unit rows, as the owner's exact
    /// recorded kilograms; such a return without kilograms fails closed. KG, Adet
    /// and Metre are
    /// always rows (zero when nothing was recorded in them); any other unit a fact was recorded in is its own row after them, by code.
    /// Quantities are summed only within one unit, never converted; the recorded kilograms (a kilogram line's own quantity, a piece
    /// line's weighed kilograms) are separate informational columns, with the lines that recorded none counted (never guessed).
    /// Every fact is checked (its side, a positive invariant quantity, positive kilograms, a business day inside the period, a listed
    /// unit, no repeated document line); any malformed owner answer fails the whole report (503) and more facts than one run may read
    /// is refused (never a cut matrix). The page is a slice of the whole matrix; the summary is the whole period's.
    /// </summary>
    private async Task<ReportingTableV1> DispatchDifferenceAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var from = set.Date("from");
        var to = set.Date("to");
        var answer = await dispatchDifference.ReadAsync(actor.CompanyId, from, to, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.TooManyLines) throw new ReportingException(503, ReportingProblemCodesV1.SourceTooManyLines);
        var units = new Dictionary<Guid, DispatchUnitTotals>();
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var unit in answer.Units)
        {
            if (unit is null || unit.UnitId == Guid.Empty || string.IsNullOrWhiteSpace(unit.UnitCode) || !DispatchUnitKinds.Contains(unit.Kind, StringComparer.Ordinal)
                || !codes.Add(unit.UnitCode) || !units.TryAdd(unit.UnitId, new DispatchUnitTotals(unit)))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        }

        // The three named units are always rows, each exactly once.
        foreach (var kind in DispatchNamedUnitKinds)
        {
            if (units.Values.Count(unit => unit.Unit.Kind == kind) != 1) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        }

        var seen = new HashSet<(string Side, Guid Document, int Line)>();
        var salesNotes = new HashSet<Guid>();
        var unmeasuredReturnKg = 0m;
        var unmeasuredReturnLines = 0;
        foreach (var fact in answer.Facts)
        {
            if (fact is null || fact.DocumentId == Guid.Empty || fact.LineNo < 1 || fact.BusinessDate < from || fact.BusinessDate > to
                || !units.TryGetValue(fact.UnitId, out var totals) || !seen.Add((fact.Side, fact.DocumentId, fact.LineNo))
                || (fact.Side != DispatchSideSales && fact.LineNo != 1)
                // Only a supplier return may lack a quantity in its unit, and then it carries its kilograms; any other return carries
                // no kilogram figure.
                || (fact.Quantity is null && (fact.Side != DispatchSideSupplierReturn || fact.Kg is null))
                || (fact.Side is DispatchSideCustomerReturn or DispatchSideSupplierReturn && fact.Quantity is not null && fact.Kg is not null))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            if (fact.Quantity is null)
            {
                // decision: shown apart in kilograms, never converted, deducted from no net.
                var returnedKg = OwnerNumber(fact.Kg!);
                if (returnedKg <= 0) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
                unmeasuredReturnKg += returnedKg;
                unmeasuredReturnLines++;
                continue;
            }

            var quantity = OwnerNumber(fact.Quantity!);
            decimal? kg = fact.Kg is { } kgText ? OwnerNumber(kgText) : null;
            // A kilogram line's kilograms are its quantity; it never carries a second kilogram figure.
            if (quantity <= 0 || kg <= 0 || (totals.Unit.Kind == DispatchKindKilogram && kg is not null))
                throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            var recordedKg = totals.Unit.Kind == DispatchKindKilogram ? quantity : kg;
            switch (fact.Side)
            {
                case DispatchSideCustomerReturn:
                    totals.CustomerReturned += quantity;
                    totals.CustomerReturnLines++;
                    break;
                case DispatchSideSupplierReturn:
                    totals.SupplierReturned += quantity;
                    totals.SupplierReturnLines++;
                    break;
                case DispatchSideSales:
                    totals.Sales += quantity;
                    totals.SalesLines++;
                    if (recordedKg is { } salesKg) totals.SalesKg += salesKg;
                    else totals.SalesKgMissing++;
                    salesNotes.Add(fact.DocumentId);
                    break;
                case DispatchSidePurchaseAccepted:
                    totals.Accepted += quantity;
                    totals.ReceiptLines++;
                    if (recordedKg is { } receiptKg) totals.ReceiptKg += receiptKg;
                    else totals.ReceiptKgMissing++;
                    break;
                case DispatchSidePurchaseCorrected:
                    totals.Corrected += quantity;
                    totals.CorrectionLines++;
                    break;
                default:
                    throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            }
        }

        var ordered = units.Values
            .OrderBy(unit => Array.IndexOf(DispatchUnitKinds, unit.Unit.Kind)).ThenBy(unit => unit.Unit.UnitCode, StringComparer.Ordinal)
            .ToArray();
        var rows = ordered.Select(unit => (IReadOnlyList<string?>)
        [
            unit.Unit.Kind, unit.Unit.UnitCode, unit.Unit.UnitId.ToString("D"), Number(unit.Sales), Number(unit.CustomerReturned),
            Number(unit.SalesNet), Number(unit.Accepted), Number(unit.Corrected), Number(unit.SupplierReturned), Number(unit.PurchaseNet),
            Number(unit.PurchaseNet - unit.SalesNet), Count(unit.SalesLines), Count(unit.CustomerReturnLines), Count(unit.ReceiptLines),
            Count(unit.CorrectionLines), Count(unit.SupplierReturnLines), Number(unit.SalesKg), Count(unit.SalesKgMissing),
            Number(unit.ReceiptKg), Count(unit.ReceiptKgMissing),
        ]).ToList();
        if (unmeasuredReturnLines > 0)
        {
            // The row after the unit rows: the kilograms of the supplier returns without a quantity in their line's unit, in the KG
            // unit's identity; every other figure is empty (not zero) and no net includes it.
            var kilogram = ordered.Single(unit => unit.Unit.Kind == DispatchKindKilogram).Unit;
            rows.Add(
            [
                DispatchKindUnmeasuredSupplierReturn, kilogram.UnitCode, kilogram.UnitId.ToString("D"), null, null, null, null, null,
                Number(unmeasuredReturnKg), null, null, null, null, null, null, Count(unmeasuredReturnLines), null, null, null, null,
            ]);
        }

        var skip = (long)(page - 1) * pageSize;
        var slice = rows.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).ToArray();
        return Table(actor, report, set, slice, page, pageSize, skip + slice.Length < rows.Count,
        [
            new ReportingSummaryItemV1("salesNotes", Count(salesNotes.Count)), new ReportingSummaryItemV1("salesLines", Count(ordered.Sum(unit => unit.SalesLines))),
            new ReportingSummaryItemV1("purchaseReceiptLines", Count(ordered.Sum(unit => unit.ReceiptLines))),
            new ReportingSummaryItemV1("purchaseCorrectionLines", Count(ordered.Sum(unit => unit.CorrectionLines))),
            new ReportingSummaryItemV1("customerReturnLines", Count(ordered.Sum(unit => unit.CustomerReturnLines))),
            new ReportingSummaryItemV1("supplierReturnLines", Count(ordered.Sum(unit => unit.SupplierReturnLines) + unmeasuredReturnLines)),
            new ReportingSummaryItemV1("supplierReturnUnmeasuredLines", Count(unmeasuredReturnLines)),
            new ReportingSummaryItemV1("salesRecordedKgTotal", Number(ordered.Sum(unit => unit.SalesKg))),
            new ReportingSummaryItemV1("salesKgMissingLines", Count(ordered.Sum(unit => unit.SalesKgMissing))),
            new ReportingSummaryItemV1("purchaseRecordedKgTotal", Number(ordered.Sum(unit => unit.ReceiptKg))),
            new ReportingSummaryItemV1("purchaseKgMissingLines", Count(ordered.Sum(unit => unit.ReceiptKgMissing))),
            new ReportingSummaryItemV1("pageRows", Count(slice.Length)),
        ], []);

        static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    private const string DispatchSideSales = "Sales";
    private const string DispatchSidePurchaseAccepted = "PurchaseAccepted";
    private const string DispatchSidePurchaseCorrected = "PurchaseCorrected";
    private const string DispatchSideCustomerReturn = "CustomerReturn";
    private const string DispatchSideSupplierReturn = "SupplierReturn";
    private const string DispatchKindKilogram = "Kilogram";

    /// <summary>decision: the row of the supplier returns without a quantity in their line's unit (kilograms only).</summary>
    private const string DispatchKindUnmeasuredSupplierReturn = "UnmeasuredSupplierReturn";

    /// <summary>The matrix's unit kinds in row order: the three named units (YOL-D143 "KG/Adet/Metre"), then any other unit.</summary>
    private static readonly string[] DispatchUnitKinds = [DispatchKindKilogram, "Piece", "Metre", "Other"];
    private static readonly string[] DispatchNamedUnitKinds = [DispatchKindKilogram, "Piece", "Metre"];

    /// <summary>One unit's running totals over the period's facts (never mixed with another unit's).</summary>
    private sealed class DispatchUnitTotals(ReportingDispatchDifferenceUnitV1 unit)
    {
        public ReportingDispatchDifferenceUnitV1 Unit { get; } = unit;
        public decimal Sales, CustomerReturned, Accepted, Corrected, SupplierReturned, SalesKg, ReceiptKg;
        public int SalesLines, CustomerReturnLines, ReceiptLines, CorrectionLines, SupplierReturnLines, SalesKgMissing, ReceiptKgMissing;

        /// <summary>decision: net sales = sales − approved customer returns.</summary>
        public decimal SalesNet => Sales - CustomerReturned;

        /// <summary>decision: net receipt = receipts − corrections − recorded supplier returns (measured in this unit).</summary>
        public decimal PurchaseNet => Accepted - Corrected - SupplierReturned;
    }

    private const string ReadyStockLabelRow = "Label";
    private const string ReadyStockAllocationRow = "Allocation";
    private const string ReadyStockPiecesNotTracked = "NotTracked";
    private const string ReadyStockPiecesTracked = "Tracked";
    private const string ReadyStockPiecesIncomplete = "Incomplete";
    private const string SalesOrderLineDemand = "sales.order-line";

    /// <summary>
    /// The owner's piece shape: <c>NotTracked</c> carries no count; <c>Tracked</c> carries all four, non-negative, the available
    /// pieces being the free pieces no active allocation holds (the owner's unreserved rule, never below zero — checked, not
    /// shown as a second figure); <c>Incomplete</c> carries no allocated/available count and physical/blocked both or neither.
    /// </summary>
    private static bool ReadyStockPiecesAreWellFormed(ReportingReadyStockSourceLabelV1 label) => label.PieceState switch
    {
        ReadyStockPiecesNotTracked => label.PhysicalPieces is null && label.BlockedPieces is null && label.AllocatedPieces is null
            && label.AvailablePieces is null && label.Allocations.All(allocation => allocation.RemainingPieces is null),
        ReadyStockPiecesTracked => label is { PhysicalPieces: { } physical, BlockedPieces: { } blocked, AllocatedPieces: { } allocated,
                AvailablePieces: { } available }
            && blocked >= 0 && allocated >= 0 && blocked <= physical && available == Math.Max(0, physical - blocked - allocated)
            && label.Allocations.All(allocation => allocation.RemainingPieces is not null),
        ReadyStockPiecesIncomplete => label.AllocatedPieces is null && label.AvailablePieces is null
            && (label.PhysicalPieces is null) == (label.BlockedPieces is null)
            && (label.PhysicalPieces is null || (label.PhysicalPieces >= 0 && label.BlockedPieces >= 0 && label.BlockedPieces <= label.PhysicalPieces)),
        _ => false,
    };

    /// <summary>
    /// YOL-D30: one row per (party, party account, currency) of the chosen direction, the outstanding money of its open items in
    /// the decided buckets. Currencies are never converted or added together; sums are within one currency only. P2-e3 (YOL-D115):
    /// a dishonoured cheque / protested note's receivable is a row of its own beside the same account's other items, flagged.
    /// </summary>
    private async Task<ReportingTableV1> PartyAgingAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set, int page,
        int pageSize, CancellationToken cancellationToken)
    {
        var rows = await PartyAgingRowsAsync(actor, set.Date("asOf"), set.Choice("direction") == ReportingCatalogV1.DirectionReceivable,
            cancellationToken);
        var skip = (long)(page - 1) * pageSize;
        var slice = rows.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).ToArray();
        return Table(actor, report, set, slice, page, pageSize, skip + slice.Length < rows.Count,
            [new("groups", rows.Count.ToString(CultureInfo.InvariantCulture))], []);
    }

    private async Task<IReadOnlyList<IReadOnlyList<string?>>> PartyAgingRowsAsync(Actor actor, DateOnly asOf, bool receivable,
        CancellationToken cancellationToken)
    {
        var groups = await AgingGroupsAsync(actor, asOf, receivable,
            item => (item.PartyId, item.CompanyAccountId, item.CurrencyId, item.DishonouredInstrument), cancellationToken);
        return groups.Select(group => (IReadOnlyList<string?>)
        [
            group.Key.PartyId.ToString("D"), group.Key.CompanyAccountId.ToString("D"), group.Key.CurrencyId.ToString("D"),
            .. AgingCells(group.Sums, group.Count), Flag(group.Key.DishonouredInstrument),
        ]).ToArray();
    }

    /// <summary>
    /// #1189 7660186861 md.1: the receivable side of the party aging summed per currency only (one row per currency). The same owner
    /// read, the same buckets and the same fail-closed rules as the party aging; currencies are never converted or added together.
    /// </summary>
    private async Task<ReportingTableV1> ReceivableAgingSummaryAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var groups = await AgingGroupsAsync(actor, set.Date("asOf"), receivable: true,
            item => (item.CurrencyId, item.DishonouredInstrument), cancellationToken);
        // YOL-D115: within one currency the dishonoured instruments' part is also given apart; currencies are never mixed.
        var rows = groups.GroupBy(group => group.Key.CurrencyId).OrderBy(currency => currency.Key).Select(currency =>
        {
            var sums = ReportingPartyAgingCalculatorV1.Columns.ToDictionary(column => column,
                column => currency.Sum(group => group.Sums[column]), StringComparer.Ordinal);
            var dishonoured = currency.Where(group => group.Key.DishonouredInstrument).Sum(group => group.Sums.Values.Sum());
            return (IReadOnlyList<string?>)
            [
                currency.Key.ToString("D"), .. AgingCells(sums, currency.Sum(group => group.Count)), Number(dishonoured),
            ];
        }).ToArray();
        var skip = (long)(page - 1) * pageSize;
        var slice = rows.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).ToArray();
        return Table(actor, report, set, slice, page, pageSize, skip + slice.Length < rows.Length,
            [new("currencies", rows.Length.ToString(CultureInfo.InvariantCulture))], []);
    }

    /// <summary>
    /// YOL-D30: the owner's open items of one direction as of <paramref name="asOf"/>, summed per <paramref name="keyOf"/> group in the
    /// decided buckets. Every key carries the currency, so no sum ever crosses currencies. A full window or a non-positive amount is a
    /// refusal (a cut or malformed list is never presented as the whole sub-ledger).
    /// </summary>
    private async Task<IReadOnlyList<(TKey Key, IReadOnlyDictionary<string, decimal> Sums, int Count)>> AgingGroupsAsync<TKey>(Actor actor,
        DateOnly asOf, bool receivable, Func<ReportingPartyAgingItemV1, TKey> keyOf, CancellationToken cancellationToken)
        where TKey : notnull
    {
        var answer = await partyAging.ReadAsOfAsync(actor.CompanyId, asOf, receivable, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        // A cut list is never presented as the whole sub-ledger.
        if (answer.WindowFull || answer.Items.Count > IReportingPartyAgingSourceV1.MaximumItems)
            throw new ReportingException(503, ReportingProblemCodesV1.SourceWindowFull);
        var groups = new SortedDictionary<TKey, (Dictionary<string, decimal> Sums, int Count)>();
        foreach (var item in answer.Items)
        {
            var amount = OwnerNumber(item.OutstandingAmount);
            if (amount <= 0) throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
            var key = keyOf(item);
            if (!groups.TryGetValue(key, out var group))
                group = (ReportingPartyAgingCalculatorV1.Columns.ToDictionary(column => column, _ => 0m, StringComparer.Ordinal), 0);
            group.Sums[ReportingPartyAgingCalculatorV1.Bucket(item.DueOn, asOf)] += amount;
            groups[key] = (group.Sums, group.Count + 1);
        }

        return groups.Select(pair => (pair.Key, (IReadOnlyDictionary<string, decimal>)pair.Value.Sums, pair.Value.Count)).ToArray();
    }

    /// <summary>The bucket cells in the decided order, then the total and the item count.</summary>
    private static IEnumerable<string?> AgingCells(IReadOnlyDictionary<string, decimal> sums, int count) =>
    [
        .. ReportingPartyAgingCalculatorV1.Columns.Select(column => (string?)Number(sums[column])),
        Number(sums.Values.Sum()), count.ToString(CultureInfo.InvariantCulture),
    ];

    private static string Flag(bool value) => value ? "true" : "false";

    private async Task<ReportingTableV1> RecallAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set, int page,
        int pageSize, CancellationToken cancellationToken)
    {
        var answer = await recall.ReadAsync(actor.CompanyId, set.Guid("labelId"), set.Choice("direction") == ReportingCatalogV1.DirectionForward,
            cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        var all = answer.Rows.OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.LabelCode, StringComparer.Ordinal).ToArray();
        foreach (var row in all) _ = OwnerNumber(row.QuantityKg);
        var skip = (long)(page - 1) * pageSize;
        var rows = all.Skip((int)Math.Min(skip, int.MaxValue)).Take(pageSize).Select(row => (IReadOnlyList<string?>)
        [
            row.LabelCode, row.LabelId.ToString("D"), row.Step, row.OccurredAtUtc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            row.QuantityKg, row.PartyRole, row.PartyCode, row.PartyName, row.SourceKind, row.SourceId.ToString("D"),
        ]).ToArray();
        var customers = all.Where(row => row.PartyRole == "Customer" && row.PartyCode is not null).Select(row => row.PartyCode!).Distinct().Count();
        var summary = new List<ReportingSummaryItemV1>
        {
            new("events", all.Length.ToString(CultureInfo.InvariantCulture)),
            new("labels", all.Select(row => row.LabelId).Distinct().Count().ToString(CultureInfo.InvariantCulture)),
            new("customers", customers.ToString(CultureInfo.InvariantCulture)),
        };
        var statuses = answer.Statuses.Select(pair => new ReportingSummaryItemV1(pair.Key, pair.Value)).ToList();
        statuses.Add(new("windowFull", Flag(answer.WindowFull)));
        return Table(actor, report, set, rows, page, pageSize, skip + rows.Length < all.Length, summary, statuses);
    }

    private async Task<ReportingTableV1> IntercompanyAsync(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var answer = await intercompany.ReadAsync(actor.CompanyId, set.Date("from"), set.Date("to"), page, pageSize, cancellationToken);
        RequireStill(actor);
        RequireFound(answer.Outcome, answer.CompanyId, actor);
        if (answer.WindowFull) throw new ReportingException(503, ReportingProblemCodesV1.SourceWindowFull);
        if (answer.Rows.Count > pageSize || answer.Rows.Any(row => row.CounterpartyCompanyId == actor.CompanyId))
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        var rows = answer.Rows.Select(IntercompanyRow).ToArray();
        return Table(actor, report, set, rows, page, pageSize, answer.HasMore,
            [new("pageRows", rows.Length.ToString(CultureInfo.InvariantCulture))], []);
    }

    private static IReadOnlyList<string?> IntercompanyRow(ReportingIntercompanySourceRowV1 row) =>
    [
        DateText(row.DocumentDate), row.DocumentKind, row.SourceId.ToString("D"), row.PartyId.ToString("D"), row.CounterpartyCompanyId.ToString("D"),
        row.Direction, row.CurrencyId.ToString("D"), Number(OwnerNumber(row.InitialAmount)), Number(OwnerNumber(row.OutstandingAmount)), row.Status,
    ];

    private ReportingTableV1 Table(Actor actor, ReportingReportDefinitionV1 report, ReportingParameterSetV1 set,
        IReadOnlyList<IReadOnlyList<string?>> rows, int page, int pageSize, bool hasMore, IReadOnlyList<ReportingSummaryItemV1> summary,
        IReadOnlyList<ReportingSummaryItemV1> statuses) =>
        new(actor.CompanyId, report.Id, set.Canonical, report.Columns.Select(column => column.Id).ToArray(), rows, page, pageSize, hasMore,
            summary, statuses, time.GetUtcNow());

    // ---- Export --------------------------------------------------------------------------------------------------------

    public async Task<ReportingFileV1> ExportAsync(string reportId, ReportingExportRequestV1 request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = RequireActor();
        var report = ReportingCatalogV1.Find(reportId) ?? throw new ReportingException(404, "not_found");
        var permissions = report.RequiredPermissions.Append(ReportingPermissionManifestV1.Export).Distinct(StringComparer.Ordinal).ToArray();
        var scope = await RequireAllAsync(actor, permissions, cancellationToken, auditPermission: ReportingPermissionManifestV1.Export);
        var format = request.Format switch
        {
            ReportingApiV1.FormatCsv => ReportingApiV1.FormatCsv,
            ReportingApiV1.FormatXlsx => ReportingApiV1.FormatXlsx,
            _ => throw new ReportingException(400, ReportingProblemCodesV1.FormatInvalid),
        };
        var (page, size) = Page(request.Page, request.PageSize, ReportingCatalogV1.MaximumExportPageSize);
        var set = ReportingParameterSetV1.Parse(report, request.Parameters);
        var columns = Columns(report, request.Columns, 400, ReportingProblemCodesV1.ParameterInvalid);
        var table = await BuildAsync(actor, report, set, page, size, cancellationToken);
        var indexes = columns.Select(column => table.Columns.ToList().IndexOf(column.Id)).ToArray();
        // A wire enum cell leaves in the file as the screen shows it (the run result keeps the wire value for the screen to map).
        var rows = table.Rows.Select(row => (IReadOnlyList<string?>)indexes.Select((index, position) =>
            ReportingTextsTrV1.CellValue(report.Id, columns[position].Id, row[index])).ToArray()).ToArray();
        var content = format == ReportingApiV1.FormatCsv
            ? ReportingFileWritersV1.Csv(columns, rows, table.SourceStatuses)
            : ReportingFileWritersV1.Xlsx(report.Id, columns, rows, table.SourceStatuses);
        await RequireAllAgainAsync(scope, permissions, cancellationToken);
        var fileName = string.Create(CultureInfo.InvariantCulture,
            $"{report.Id}-{time.GetUtcNow():yyyyMMdd'T'HHmmss'Z'}-p{page}.{format}");
        var exportId = await RecordExportAsync(scope, ReportingExportKindsV1.ReportPage, report.Id, format, set.Canonical,
            columns.Select(column => column.Id).ToArray(), page, size, rows.Length, content, permissions, cancellationToken);
        await RequireAllAgainAsync(scope, permissions, cancellationToken);
        return new ReportingFileV1(exportId, fileName, format == ReportingApiV1.FormatCsv
                ? "text/csv; charset=utf-8"
                : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            content, ReportingFileWritersV1.Sha256(content), rows.Length);
    }

    private static IReadOnlyList<ReportingSheetColumnV1> Columns(ReportingReportDefinitionV1 report, IReadOnlyList<string>? requested, int status,
        string code)
    {
        if (requested is null || requested.Count == 0)
            return report.Columns.Select(column => new ReportingSheetColumnV1(column.Id, column.Kind)).ToArray();
        if (requested.Distinct(StringComparer.Ordinal).Count() != requested.Count) throw new ReportingException(status, code, "columns");
        // A row-identifying column is never dropped (two rows would look alike); left out, it is appended.
        var required = ReportingCatalogV1.RequiredColumns(report.Id).Where(id => !requested.Contains(id, StringComparer.Ordinal));
        return requested.Concat(required).Select(id => report.Columns.FirstOrDefault(column => string.Equals(column.Id, id, StringComparison.Ordinal))
                is { } column ? new ReportingSheetColumnV1(column.Id, column.Kind) : throw new ReportingException(status, code, "columns"))
            .ToArray();
    }

    private async Task<Guid> RecordExportAsync(Scope scope, int kind, string reportId, string format, IReadOnlyDictionary<string, string> parameters,
        IReadOnlyList<string> columns, int? page, int? pageSize, int rowCount, byte[] content, IReadOnlyList<string> permissions, CancellationToken cancellationToken)
    {
        var correlationId = correlation.IsResolved ? correlation.CorrelationId : Guid.NewGuid().ToString("N");
        var causationId = correlation.IsResolved ? correlation.CausationId : null;
        var now = time.GetUtcNow();
        var row = new ReportingExportRow
        {
            CompanyId = scope.CompanyId, Id = Guid.NewGuid(), ActorUserId = scope.ActorUserId, Kind = kind, ReportId = reportId,
            Format = format, ParametersJson = JsonSerializer.Serialize(parameters, Json), ColumnsJson = JsonSerializer.Serialize(columns, Json),
            Page = page, PageSize = pageSize, RowCount = rowCount, ByteLength = content.Length,
            ContentSha256 = ReportingFileWritersV1.Sha256(content), RecordedAtUtc = now, CorrelationId = correlationId,
            CausationId = causationId,
        };
        database.Exports.Add(row);
        var after = JsonSerializer.Serialize(new
        {
            reportId, format, parameters, columns, page, pageSize, rowCount, byteLength = content.Length, contentSha256 = row.ContentSha256,
        }, Json);
        var auditEvent = new AuditEventDraft(scope.CompanyId, kind == ReportingExportKindsV1.AuditorPackage
                ? "reporting.auditor-package.exported.v1"
                : "reporting.report.exported.v1", "Reporting.Export", row.Id.ToString("D"), "Export", null, 1, AuditActorTypes.User,
            scope.ActorId, scope.AuditPermission, scope.RoleCodes, "{}", after,
            kind == ReportingExportKindsV1.AuditorPackage ? "Denetçi paketi dışa aktarıldı." : "Rapor dışa aktarıldı.", null,
            AuditAiInvolvement.None, null, correlation.IsResolved ? correlation.SourceChannel : SourceChannels.Web,
            correlation.IsResolved ? correlation.ClientIpAddress : null, correlation.IsResolved ? correlation.UserAgent : null,
            correlationId, causationId, "reporting-export:" + row.Id.ToString("D"));
        RequireStill(scope);
        try
        {
            if (database.Database.IsRelational())
            {
                await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await RequireAllAgainAsync(scope, permissions, cancellationToken);
                audit.Enqueue(auditEvent);
                await database.SaveChangesAsync(cancellationToken);
                await RequireAllAgainAsync(scope, permissions, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await RequireAllAgainAsync(scope, permissions, cancellationToken);
                audit.Enqueue(auditEvent);
                await database.SaveChangesAsync(cancellationToken);
                await RequireAllAgainAsync(scope, permissions, cancellationToken);
            }
        }
        catch (DbUpdateException)
        {
            // Without its record nothing leaves the system.
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }

        return row.Id;
    }

    // ---- Auditor package (YOL-D13, ROL-D13) ------------------------------------------------------------------------------

    private sealed record Section(string Id, string Status, int RowCount, string? FileName, string? Sha256, string? SourceVersion, bool Complete);

    public async Task<ReportingFileV1> BuildAuditorPackageAsync(ReportingAuditorPackageRequestV1 request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = RequireActor();
        var scope = await RequireAllAsync(actor, [ReportingPermissionManifestV1.AuditorPackageExport], cancellationToken);
        var period = ReportingParameterSetV1.Parse(PeriodDefinition, new Dictionary<string, string?> { ["from"] = request.From, ["to"] = request.To });
        var from = period.Date("from");
        var to = period.Date("to");
        var sections = new List<Section>();
        var files = new List<(string Name, byte[] Content)>();
        var includedPermissions = new HashSet<string>(StringComparer.Ordinal) { ReportingPermissionManifestV1.AuditorPackageExport };

        // Mizan: the Accounting owner's trial balance, under Accounting's own read authority as well.
        if (await HoldsAsync(actor, ErpPermissions.AccountingJournalsRead, cancellationToken))
        {
            var answer = await trialBalance.ReadAsync(actor.CompanyId, from, to, cancellationToken);
            RequireStill(actor);
            if (answer.Outcome == ReportingSourceOutcomeV1.Found && answer.CompanyId == actor.CompanyId)
            {
                var columns = new[] { "accountId", "currencyId", "debit", "credit", "balanceSide", "balance" }
                    .Select(id => new ReportingSheetColumnV1(id, id is "debit" or "credit" or "balance" ? ReportingColumnKindV1.Number : ReportingColumnKindV1.Text))
                    .ToArray();
                var rows = answer.Rows.Select(row => (IReadOnlyList<string?>)[row.AccountId.ToString("D"), row.CurrencyId.ToString("D"),
                    row.Debit, row.Credit, row.BalanceSide, row.Balance]).ToArray();
                AddSection(sections, files, "trial-balance", columns, rows, answer.SourceVersion, true);
                includedPermissions.Add(ErpPermissions.AccountingJournalsRead);
            }
            else
            {
                sections.Add(new Section("trial-balance", Status(answer.Outcome), 0, null, null, null, false));
            }
        }
        else
        {
            sections.Add(new Section("trial-balance", "forbidden", 0, null, null, null, false));
        }

        // Stock: current physical positions with the label's entry date (no bucket or threshold is chosen for the auditor).
        if (await HoldsAsync(actor, ErpPermissions.InventoryLabelsRead, cancellationToken)
            && await HoldsAsync(actor, ErpPermissions.InventoryBalancesRead, cancellationToken))
        {
            var zone = BusinessZone();
            var rows = new List<IReadOnlyList<string?>>();
            var status = "included";
            var complete = false;
            for (var page = 1; page <= AuditorStockPageLimit; page++)
            {
                var answer = await stockAging.ReadAsync(actor.CompanyId, page, ReportingCatalogV1.MaximumPageSize, null, null, cancellationToken);
                RequireStill(actor);
                if (answer.Outcome != ReportingSourceOutcomeV1.Found || answer.CompanyId != actor.CompanyId)
                {
                    status = Status(answer.Outcome);
                    rows.Clear();
                    break;
                }

                rows.AddRange(answer.Items.Select(item => (IReadOnlyList<string?>)[item.LabelCode, item.LabelId.ToString("D"),
                    item.ProductId.ToString("D"), item.LocationId.ToString("D"), item.HeatNumber, item.CoilNumber, item.PhysicalKg,
                    item.EntryAtUtc is { } entry ? DateText(BusinessDate(entry, zone)) : null]));
                if (!answer.HasMore)
                {
                    complete = true;
                    break;
                }
            }

            if (status == "included")
            {
                var columns = new[] { "labelCode", "labelId", "productId", "locationId", "heatNumber", "coilNumber", "physicalKg", "entryDate" }
                    .Select(id => new ReportingSheetColumnV1(id, id == "physicalKg" ? ReportingColumnKindV1.Number : ReportingColumnKindV1.Text)).ToArray();
                // A cut list is never presented as the whole stock: the manifest says complete=false.
                AddSection(sections, files, "stock-positions", columns, rows, null, complete);
                includedPermissions.UnionWith(ReportingCatalogV1.Find(ReportingCatalogV1.StockAging)!.RequiredPermissions);
            }
            else
            {
                sections.Add(new Section("stock-positions", status, 0, null, null, null, false));
            }
        }
        else
        {
            sections.Add(new Section("stock-positions", "forbidden", 0, null, null, null, false));
        }

        // Intercompany legs (ROL-D15): only for a holder of the separate permission and of Finance's open-item reads.
        if (await HoldsAsync(actor, ReportingPermissionManifestV1.IntercompanyRead, cancellationToken)
            && await HoldsAsync(actor, ErpPermissions.FinanceOpenItemsRead, cancellationToken)
            && await HoldsAsync(actor, ErpPermissions.FinanceOpenItemsAmountRead, cancellationToken))
        {
            var answer = await intercompany.ReadAsync(actor.CompanyId, from, to, 1, ReportingCatalogV1.MaximumExportPageSize, cancellationToken);
            RequireStill(actor);
            if (answer.Outcome == ReportingSourceOutcomeV1.Found && answer.CompanyId == actor.CompanyId && !answer.WindowFull
                && answer.Rows.All(row => row.CounterpartyCompanyId != actor.CompanyId))
            {
                var report = ReportingCatalogV1.Find(ReportingCatalogV1.Intercompany)!;
                var rows = answer.Rows.Select(IntercompanyRow).ToArray();
                AddSection(sections, files, "intercompany", report.Columns.Select(column => new ReportingSheetColumnV1(column.Id, column.Kind)).ToArray(),
                    rows, null, !answer.HasMore);
                includedPermissions.UnionWith(report.RequiredPermissions);
            }
            else
            {
                sections.Add(new Section("intercompany", Status(answer.Outcome), 0, null, null, null, false));
            }
        }
        else
        {
            sections.Add(new Section("intercompany", "forbidden", 0, null, null, null, false));
        }

        // Cari (YOL-D13): the receivable and payable aging as of the period end, for a holder of Finance's open-item reads.
        var party = ReportingCatalogV1.Find(ReportingCatalogV1.PartyAging)!;
        foreach (var (id, receivable) in new[] { ("receivables-aging", true), ("payables-aging", false) })
        {
            if (!await HoldsAsync(actor, ErpPermissions.FinanceOpenItemsRead, cancellationToken)
                || !await HoldsAsync(actor, ErpPermissions.FinanceOpenItemsAmountRead, cancellationToken))
            {
                sections.Add(new Section(id, "forbidden", 0, null, null, null, false));
                continue;
            }

            try
            {
                var rows = await PartyAgingRowsAsync(actor, to, receivable, cancellationToken);
                AddSection(sections, files, id, party.Columns.Select(column => new ReportingSheetColumnV1(column.Id, column.Kind)).ToArray(), rows,
                    null, true);
                includedPermissions.UnionWith(party.RequiredPermissions);
            }
            catch (ReportingException exception) when (exception.StatusCode is 403 or 503)
            {
                sections.Add(new Section(id, exception.StatusCode == 403 ? "forbidden"
                    : exception.Code == ReportingProblemCodesV1.SourceNotConnected ? "not-connected" : "unavailable", 0, null, null, null, false));
            }
        }

        // YOL-D13 names these too; no owner port is connected to the centre yet, so they are listed, never fabricated.
        foreach (var pending in new[] { "cost", "document-trail" })
            sections.Add(new Section(pending, "not-connected", 0, null, null, null, false));

        var permissions = includedPermissions.Order(StringComparer.Ordinal).ToArray();
        await RequireAllAgainAsync(scope, permissions, cancellationToken);
        var generatedAt = time.GetUtcNow();
        var manifest = JsonSerializer.Serialize(new
        {
            schema = "goymen-erp.auditor-package.v1",
            companyId = actor.CompanyId,
            from = DateText(from),
            to = DateText(to),
            generatedAtUtc = generatedAt,
            generatedBy = actor.ActorId,
            accessNotice = "Salt okuma dışa aktarım. Denetçiye sistem erişimi verilmez (ROL-D13).",
            sections = sections.Select(section => new
            {
                id = section.Id, status = section.Status, rowCount = section.RowCount, fileName = section.FileName, sha256 = section.Sha256,
                sourceVersion = section.SourceVersion, complete = section.Complete,
            }),
        }, new JsonSerializerOptions(Json) { WriteIndented = true });
        var content = ReportingFileWritersV1.ZipBytes([("manifest.json", Encoding.UTF8.GetBytes(manifest)), .. files]);
        var fileName = string.Create(CultureInfo.InvariantCulture, $"denetci-paketi-{DateText(from)}-{DateText(to)}.zip");
        var exportId = await RecordExportAsync(scope, ReportingExportKindsV1.AuditorPackage, ReportingExportKindsV1.AuditorPackageReportId, "zip",
            period.Canonical, sections.Select(section => section.Id + ":" + section.Status).ToArray(), null, null,
            sections.Sum(section => section.RowCount), content, permissions, cancellationToken);
        await RequireAllAgainAsync(scope, permissions, cancellationToken);
        return new ReportingFileV1(exportId, fileName, "application/zip", content, ReportingFileWritersV1.Sha256(content),
            sections.Sum(section => section.RowCount));
    }

    private static readonly ReportingReportDefinitionV1 PeriodDefinition = new("auditor-package", "reporting", [],
        [new("from", ReportingParameterKindV1.Date, true, [], null, null), new("to", ReportingParameterKindV1.Date, true, [], null, null)], []);

    private static string Status(ReportingSourceOutcomeV1 outcome) => outcome switch
    {
        ReportingSourceOutcomeV1.NotConnected => "not-connected",
        ReportingSourceOutcomeV1.Denied => "forbidden",
        _ => "unavailable",
    };

    private static void AddSection(List<Section> sections, List<(string Name, byte[] Content)> files, string id,
        IReadOnlyList<ReportingSheetColumnV1> columns, IReadOnlyList<IReadOnlyList<string?>> rows, string? sourceVersion, bool complete)
    {
        var bytes = ReportingFileWritersV1.Csv(columns, rows);
        var fileName = "sections/" + id + ".csv";
        files.Add((fileName, bytes));
        sections.Add(new Section(id, "included", rows.Count, fileName, ReportingFileWritersV1.Sha256(bytes), sourceVersion, complete));
    }

    // ---- Saved views ---------------------------------------------------------------------------------------------------

    internal static class Commands
    {
        public const string Create = "reporting.saved-view.create";
        public const string Update = "reporting.saved-view.update";
        public const string Passivate = "reporting.saved-view.passivate";
    }

    public async Task<ReportingSavedViewPageV1> ListSavedViewsAsync(string reportId, CancellationToken cancellationToken = default)
    {
        var actor = RequireActor();
        var report = ReportingCatalogV1.Find(reportId) ?? throw new ReportingException(404, "not_found");
        var scope = await RequireAllAsync(actor, report.RequiredPermissions, cancellationToken);
        var rows = await database.SavedViews.AsNoTracking()
            .Where(row => row.CompanyId == actor.CompanyId && row.OwnerUserId == actor.ActorUserId && row.ReportId == report.Id && row.IsActive)
            .OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Take(ReportingSavedViewLimitsV1.MaximumActivePerReport).ToArrayAsync(cancellationToken);
        await RequireAllAgainAsync(scope, report.RequiredPermissions, cancellationToken);
        return new ReportingSavedViewPageV1(actor.CompanyId, report.Id, rows.Select(ViewOf).ToArray());
    }

    public async Task<ReportingSavedViewResponseV1> CreateSavedViewAsync(ReportingSavedViewRequestV1 request, ReportingCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var actor = RequireActor();
        var report = ReportingCatalogV1.Find(request.ReportId) ?? throw new ReportingException(404, "not_found");
        var scope = await RequireAllAsync(actor, report.RequiredPermissions, cancellationToken);
        var requestHash = Hash(Commands.Create, report.Id, request.Name, Sorted(request.Parameters), request.Columns);
        var replay = await FindReplayAsync(scope, metadata, Commands.Create, requestHash, cancellationToken);
        if (replay is not null) return new(await SavedViewAsync(scope, replay.TargetId, cancellationToken), true, replay.CorrelationId);
        var (name, parameters, columns) = ValidateView(report, request);
        var activeCount = await database.SavedViews.AsNoTracking().CountAsync(row => row.CompanyId == scope.CompanyId
            && row.OwnerUserId == scope.ActorUserId && row.ReportId == report.Id && row.IsActive, cancellationToken);
        if (activeCount >= ReportingSavedViewLimitsV1.MaximumActivePerReport) throw new ReportingException(409, ReportingProblemCodesV1.SavedViewLimit);
        if (await NameTakenAsync(scope, report.Id, name, null, cancellationToken))
            throw new ReportingException(409, ReportingProblemCodesV1.SavedViewNameTaken, "name");
        await RequireAllAgainAsync(scope, report.RequiredPermissions, cancellationToken);
        var now = time.GetUtcNow();
        var row = new ReportingSavedViewRow
        {
            CompanyId = scope.CompanyId, Id = Guid.NewGuid(), OwnerUserId = scope.ActorUserId, ReportId = report.Id, Name = name,
            ParametersJson = JsonSerializer.Serialize(parameters, Json), ColumnsJson = JsonSerializer.Serialize(columns, Json), Version = 1,
            IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now,
        };
        database.SavedViews.Add(row);
        AddAttempt(scope, metadata, Commands.Create, requestHash, row.Id, 201, null, now);
        AuditView(scope, metadata, "reporting.saved-view.created.v1", row.Id, "CreateSavedView", null, 1, "{}", ViewAudit(row), "Kayıtlı görünüm oluşturuldu.");
        var saved = await SaveAsync(scope, metadata, Commands.Create, requestHash, cancellationToken);
        if (saved is not null) return new(await SavedViewAsync(scope, saved.TargetId, cancellationToken), true, saved.CorrelationId);
        return new(await SavedViewAsync(scope, row.Id, cancellationToken), false, metadata.CorrelationId);
    }

    public async Task<ReportingSavedViewResponseV1> UpdateSavedViewAsync(Guid viewId, ReportingSavedViewRequestV1 request,
        ReportingCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var actor = RequireActor();
        var requestHash = Hash(Commands.Update, viewId, request.ReportId, request.Name, Sorted(request.Parameters), request.Columns, request.ExpectedVersion);
        return await MutateAsync(actor, viewId, request.ExpectedVersion, Commands.Update, requestHash, metadata, (scope, report, row) =>
        {
            if (!string.Equals(request.ReportId, row.ReportId, StringComparison.Ordinal))
                throw new ReportingException(422, ReportingProblemCodesV1.SavedViewInvalid, "reportId");
            var (name, parameters, columns) = ValidateView(report, request);
            return (row2 =>
            {
                row2.Name = name;
                row2.ParametersJson = JsonSerializer.Serialize(parameters, Json);
                row2.ColumnsJson = JsonSerializer.Serialize(columns, Json);
            }, name, "reporting.saved-view.updated.v1", "UpdateSavedView", "Kayıtlı görünüm güncellendi.");
        }, cancellationToken);
    }

    public async Task<ReportingSavedViewResponseV1> PassivateSavedViewAsync(Guid viewId, ReportingSavedViewPassivateRequestV1 request,
        ReportingCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var actor = RequireActor();
        var requestHash = Hash(Commands.Passivate, viewId, request.ExpectedVersion);
        return await MutateAsync(actor, viewId, request.ExpectedVersion, Commands.Passivate, requestHash, metadata, (_, _, _) =>
            (row => row.IsActive = false, null, "reporting.saved-view.passivated.v1", "PassivateSavedView", "Kayıtlı görünüm pasifleştirildi."),
            cancellationToken);
    }

    private delegate (Action<ReportingSavedViewRow> Apply, string? NewName, string EventType, string Operation, string Reason) Mutation(
        Scope scope, ReportingReportDefinitionV1 report, ReportingSavedViewRow row);

    private async Task<ReportingSavedViewResponseV1> MutateAsync(Actor actor, Guid viewId, string? expectedVersion, string command, string requestHash,
        ReportingCommandMetadataV1 metadata, Mutation mutation, CancellationToken cancellationToken)
    {
        // The view's own report decides the permissions; an unknown or foreign view answers like no view at all.
        var owned = viewId == Guid.Empty ? null : await database.SavedViews.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CompanyId == actor.CompanyId && row.Id == viewId && row.OwnerUserId == actor.ActorUserId, cancellationToken);
        RequireStill(actor);
        var report = owned is null ? null : ReportingCatalogV1.Find(owned.ReportId);
        if (owned is null || report is null) throw new ReportingException(404, "not_found");
        var scope = await RequireAllAsync(actor, report.RequiredPermissions, cancellationToken);
        var replay = await FindReplayAsync(scope, metadata, command, requestHash, cancellationToken);
        if (replay is not null) return new(await SavedViewAsync(scope, replay.TargetId, cancellationToken), true, replay.CorrelationId);
        var version = ParseVersion(expectedVersion);
        var row = await database.SavedViews.SingleOrDefaultAsync(item => item.CompanyId == scope.CompanyId && item.Id == viewId
            && item.OwnerUserId == scope.ActorUserId, cancellationToken) ?? throw new ReportingException(404, "not_found");
        if (!row.IsActive) throw await TerminalAsync(scope, metadata, command, requestHash, viewId, ReportingProblemCodesV1.SavedViewPassive, cancellationToken);
        if (row.Version != version)
            throw await TerminalAsync(scope, metadata, command, requestHash, viewId, ReportingProblemCodesV1.VersionMismatch, cancellationToken);
        var (apply, newName, eventType, operation, reason) = mutation(scope, report, row);
        if (newName is not null && await NameTakenAsync(scope, row.ReportId, newName, row.Id, cancellationToken))
            throw new ReportingException(409, ReportingProblemCodesV1.SavedViewNameTaken, "name");
        await RequireAllAgainAsync(scope, report.RequiredPermissions, cancellationToken);
        var before = ViewAudit(row);
        apply(row);
        row.Version = checked(row.Version + 1);
        row.UpdatedAtUtc = time.GetUtcNow();
        AddAttempt(scope, metadata, command, requestHash, row.Id, 200, null, row.UpdatedAtUtc);
        AuditView(scope, metadata, eventType, row.Id, operation, row.Version - 1, row.Version, before, ViewAudit(row), reason);
        var saved = await SaveAsync(scope, metadata, command, requestHash, cancellationToken);
        if (saved is not null) return new(await SavedViewAsync(scope, saved.TargetId, cancellationToken), true, saved.CorrelationId);
        return new(await SavedViewAsync(scope, viewId, cancellationToken), false, metadata.CorrelationId);
    }

    private static (string Name, IReadOnlyDictionary<string, string> Parameters, IReadOnlyList<string> Columns) ValidateView(
        ReportingReportDefinitionV1 report, ReportingSavedViewRequestV1 request)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > ReportingSavedViewLimitsV1.NameMaximumLength || name.Any(char.IsControl))
            throw new ReportingException(422, ReportingProblemCodesV1.SavedViewInvalid, "name");
        ReportingParameterSetV1 parameters;
        try
        {
            parameters = ReportingParameterSetV1.ParsePartial(report, request.Parameters);
        }
        catch (ReportingException exception)
        {
            throw new ReportingException(422, ReportingProblemCodesV1.SavedViewInvalid, exception.Field);
        }

        if (request.Columns is null || request.Columns.Count == 0) throw new ReportingException(422, ReportingProblemCodesV1.SavedViewInvalid, "columns");
        var columns = Columns(report, request.Columns, 422, ReportingProblemCodesV1.SavedViewInvalid).Select(column => column.Id).ToArray();
        return (name, parameters.Canonical, columns);
    }

    private Task<bool> NameTakenAsync(Scope scope, string reportId, string name, Guid? except, CancellationToken cancellationToken) =>
        database.SavedViews.AsNoTracking().AnyAsync(row => row.CompanyId == scope.CompanyId && row.OwnerUserId == scope.ActorUserId
            && row.ReportId == reportId && row.IsActive && row.Name == name && (except == null || row.Id != except), cancellationToken);

    private static ReportingSavedViewV1 ViewOf(ReportingSavedViewRow row) => new(row.Id, row.CompanyId, row.ReportId, row.Name,
        JsonSerializer.Deserialize<Dictionary<string, string>>(row.ParametersJson, Json) ?? new Dictionary<string, string>(),
        JsonSerializer.Deserialize<string[]>(row.ColumnsJson, Json) ?? [], row.Version.ToString(CultureInfo.InvariantCulture), row.IsActive,
        row.CreatedAtUtc, row.UpdatedAtUtc);

    private async Task<ReportingSavedViewV1> SavedViewAsync(Scope scope, Guid viewId, CancellationToken cancellationToken)
    {
        var row = await database.SavedViews.AsNoTracking().SingleOrDefaultAsync(item => item.CompanyId == scope.CompanyId && item.Id == viewId
            && item.OwnerUserId == scope.ActorUserId, cancellationToken) ?? throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        return ViewOf(row);
    }

    private static string ViewAudit(ReportingSavedViewRow row) => JsonSerializer.Serialize(new
    {
        row.Id, row.ReportId, nameLength = row.Name.Length, parameters = row.ParametersJson, columns = row.ColumnsJson, row.Version, row.IsActive,
    }, Json);

    private void AuditView(Scope scope, ReportingCommandMetadataV1 metadata, string eventType, Guid viewId, string operation, long? before, long? after,
        string beforeJson, string afterJson, string reason) =>
        audit.Enqueue(new AuditEventDraft(scope.CompanyId, eventType, "Reporting.SavedView", viewId.ToString("D"), operation, before, after,
            AuditActorTypes.User, scope.ActorId, scope.AuditPermission, scope.RoleCodes, beforeJson, afterJson, reason, null, AuditAiInvolvement.None,
            null, correlation.IsResolved ? correlation.SourceChannel : SourceChannels.Web, correlation.IsResolved ? correlation.ClientIpAddress : null,
            correlation.IsResolved ? correlation.UserAgent : null, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

    private static SortedDictionary<string, string?>? Sorted(IReadOnlyDictionary<string, string?>? values) =>
        values is null ? null : new SortedDictionary<string, string?>(values.ToDictionary(pair => pair.Key, pair => pair.Value), StringComparer.Ordinal);

    private static long ParseVersion(string? value) =>
        value is not null && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version >= 1
            && value == version.ToString(CultureInfo.InvariantCulture)
            ? version
            : throw new ReportingException(400, ReportingProblemCodesV1.SavedViewInvalid, "expectedVersion");

    private static string Hash(params object?[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts, Json))));

    private static string KeyHash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private sealed record Replay(Guid TargetId, string CorrelationId);

    private async Task<Replay?> FindReplayAsync(Scope scope, ReportingCommandMetadataV1 metadata, string command, string requestHash,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Length > 128
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || metadata.CorrelationId.Length > 128 || metadata.CausationId?.Length > 128)
            throw new ReportingException(400, ReportingProblemCodesV1.CommandMetadataInvalid);
        var keyHash = KeyHash(metadata.IdempotencyKey);
        var attempt = await database.Attempts.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CompanyId == scope.CompanyId && row.ActorUserId == scope.ActorUserId && row.IdempotencyKeySha256 == keyHash, cancellationToken);
        RequireStill(scope);
        if (attempt is null) return null;
        if (attempt.Command != command || attempt.RequestSha256 != requestHash)
            throw new ReportingException(409, ReportingProblemCodesV1.SameKeyPayloadMismatch);
        if (attempt.Status == 409) throw new ReportingException(409, attempt.RefusalCode!, isReplay: true, originalCorrelationId: attempt.CorrelationId);
        return new Replay(attempt.TargetId, attempt.CorrelationId);
    }

    private void AddAttempt(Scope scope, ReportingCommandMetadataV1 metadata, string command, string requestHash, Guid targetId, int status,
        string? refusalCode, DateTimeOffset now) => database.Attempts.Add(new ReportingAttemptRow
        {
            CompanyId = scope.CompanyId, ActorUserId = scope.ActorUserId, IdempotencyKeySha256 = KeyHash(metadata.IdempotencyKey), Command = command,
            RequestSha256 = requestHash, TargetId = targetId, Status = status, RefusalCode = refusalCode, CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = now,
        });

    /// <summary>A refusal of state is durable: recorded with its key, then thrown; a lost race answers with the winner.</summary>
    private async Task<ReportingException> TerminalAsync(Scope scope, ReportingCommandMetadataV1 metadata, string command, string requestHash,
        Guid targetId, string code, CancellationToken cancellationToken)
    {
        RequireStill(scope);
        database.ChangeTracker.Clear();
        AddAttempt(scope, metadata, command, requestHash, targetId, 409, code, time.GetUtcNow());
        var saved = await SaveAsync(scope, metadata, command, requestHash, cancellationToken);
        return saved is null ? new ReportingException(409, code) : new ReportingException(409, ReportingProblemCodesV1.ConcurrentChange);
    }

    private async Task<Replay?> SaveAsync(Scope scope, ReportingCommandMetadataV1 metadata, string command, string requestHash,
        CancellationToken cancellationToken)
    {
        RequireStill(scope);
        try
        {
            if (database.Database.IsRelational())
            {
                await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                RequireStill(scope);
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await database.SaveChangesAsync(cancellationToken);
            }

            return null;
        }
        catch (DbUpdateException)
        {
            database.ChangeTracker.Clear();
            var replay = await FindReplayAsync(scope, metadata, command, requestHash, cancellationToken);
            return replay ?? throw new ReportingException(409, ReportingProblemCodesV1.ConcurrentChange);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    // ---- Authority fence -----------------------------------------------------------------------------------------------

    private sealed record Actor(Guid CompanyId, string ActorId, Guid ActorUserId);

    private sealed record Scope(Guid CompanyId, string ActorId, Guid ActorUserId, string AuditPermission, IReadOnlyList<string> RoleCodes)
    {
        public static implicit operator Actor(Scope scope) => new(scope.CompanyId, scope.ActorId, scope.ActorUserId);
    }

    private Actor RequireActor()
    {
        if (!user.IsAuthenticated || !Guid.TryParse(user.UserId, out var actorUserId) || actorUserId == Guid.Empty)
            throw new ReportingException(401, "unauthenticated");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId))
            throw new ReportingException(403, "forbidden");
        return new Actor(company.CompanyId, user.UserId!, actorUserId);
    }

    private void RequireStill(Actor actor)
    {
        if (!user.IsAuthenticated || user.UserId != actor.ActorId || !company.IsResolved || company.CompanyId != actor.CompanyId
            || !user.CanAccessCompany(actor.CompanyId))
            throw new ReportingException(403, "forbidden");
    }

    private async Task<bool> HoldsAsync(Actor actor, string permission, CancellationToken cancellationToken)
    {
        if (!ErpPermissions.IsKnown(permission)) throw new ReportingException(503, ReportingProblemCodesV1.PermissionUnregistered);
        var granted = await authority.RevalidatePermissionScopeAsync(permission, actor.CompanyId, cancellationToken);
        RequireStill(actor);
        return granted is { IsGranted: true, IsCompanyWide: true };
    }

    private async Task<Scope> RequireAllAsync(Actor actor, IReadOnlyList<string> permissions, CancellationToken cancellationToken,
        string? auditPermission = null)
    {
        var roles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var permission in permissions)
        {
            if (!ErpPermissions.IsKnown(permission)) throw new ReportingException(503, ReportingProblemCodesV1.PermissionUnregistered);
            var granted = await authority.RevalidatePermissionScopeAsync(permission, actor.CompanyId, cancellationToken);
            RequireStill(actor);
            if (granted is not { IsGranted: true, IsCompanyWide: true }) throw new ReportingException(403, "forbidden");
            roles.UnionWith(granted.RoleCodes);
        }

        return new Scope(actor.CompanyId, actor.ActorId, actor.ActorUserId, auditPermission ?? permissions[0], roles.ToArray());
    }

    private async Task RequireAllAgainAsync(Scope scope, IReadOnlyList<string> permissions, CancellationToken cancellationToken)
    {
        RequireStill(scope);
        cancellationToken.ThrowIfCancellationRequested();
        if (permissions.Any(permission => !ErpPermissions.IsKnown(permission)))
            throw new ReportingException(503, ReportingProblemCodesV1.PermissionUnregistered);
        AuthorityRevalidationBatch? image;
        try { image = await authority.RevalidatePermissionScopesAsync(permissions, scope.CompanyId, cancellationToken); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireStill(scope);
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        }
        cancellationToken.ThrowIfCancellationRequested();
        RequireStill(scope);
        if (image is { IsDenied: true } && image.CompanyId == scope.CompanyId)
            throw new ReportingException(403, "forbidden");
        if (image is null || image.IsDenied || image.CompanyId != scope.CompanyId || image.ActorId != scope.ActorId
            || image.Snapshot is null || image.Snapshot.PermissionScopes.Count != permissions.Count
            || permissions.Distinct(StringComparer.Ordinal).Count() != permissions.Count
            || permissions.Any(permission => !image.Snapshot.PermissionScopes.ContainsKey(permission)))
            throw new ReportingException(503, ReportingProblemCodesV1.SourceUnavailable);
        if (!image.Snapshot.AllowedCompanyIds.Contains(scope.CompanyId)) throw new ReportingException(403, "forbidden");
        foreach (var permission in permissions)
            if (image.Snapshot.PermissionScopes[permission] is not { IsGranted: true, IsCompanyWide: true })
                throw new ReportingException(403, "forbidden");
    }
}
