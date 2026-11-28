using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One native OTIF page. Reporting owns every number and ratio; this bridge neither
/// aggregates pages nor treats the native scan-window unmeasured count as a selected-page or whole-period measure.
/// No export or saved-view command.</summary>
public sealed class ReportingOtifAiToolV1(IReportingServiceV1? reporting, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority) : IAiOwnerReadToolV1
{
    public const string ToolId = "reporting.otif-page.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "reporting.company.otif-page";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Fields = ["from", "to", "page", "pageSize"];
    private static ReportingReportDefinitionV1 Definition => ReportingCatalogV1.Find(ReportingCatalogV1.Otif)!;

    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Reporting", AiToolRiskClassV1.Read,
        AiDataClassV1.Confidential, Definition.RequiredPermissions, Fields, null,
        new("reporting.otif-page.v1/input@1", "reporting.otif-page.v1/output@1",
            "reporting.otif-page.v1/native-per-summary-scopes@1", "reporting.otif-page.v1/one-page@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+sales.reports.read@1",
            "IReportingServiceV1.RunAsync/otif@v1", "reporting.otif-page.v1/confidential-on-premises-only@1"),
        "Reads one native OTIF report page with explicit from, to, page and pageSize. All cells and summaries come from Reporting. pageLines, otifLines and otifPercent concern only the selected page. unmeasuredLines is the native-owner scan window, not the selected page or a whole-period total. SummaryScopes names the scope of each returned summary. No arithmetic, cross-page totals or inferred values.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, Fields, out var args, out var invalid)) return Invalid(invalid);
        if (!args.TryText("from", 10, 10, out var from) || from is null) return Invalid("from");
        if (!args.TryText("to", 10, 10, out var to) || to is null) return Invalid("to");
        // Zero is an invalid sentinel, not a default page. The owner's remaining page validation still applies.
        if (!args.TryInt("page", 1, int.MaxValue, 0, out var page) || page == 0) return Invalid("page");
        if (!args.TryInt("pageSize", 1, ReportingCatalogV1.MaximumPageSize, 0, out var size) || size == 0) return Invalid("pageSize");
        var parameters = new Dictionary<string, string?> { ["from"] = from, ["to"] = to };
        try { _ = ReportingParameterSetV1.Parse(Definition, parameters); }
        catch (ReportingException failure) { return Invalid(failure.Field ?? "arguments"); }
        if (reporting is null || authority is null || company is null || user is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } denied) return new(denied);
        ReportingTableV1 answer;
        try { answer = await reporting.RunAsync(ReportingCatalogV1.Otif, parameters, page, size, cancellationToken); }
        catch (ReportingException failure)
        {
            if (await Fence() is { } late) return new(late);
            return failure.StatusCode switch
            {
                400 or 422 => Invalid(failure.Field ?? "arguments"),
                403 => new(AiToolOutcomeV1.Denied),
                404 => new(AiToolOutcomeV1.NotFound),
                409 => new(AiToolOutcomeV1.Conflict),
                _ => new(AiToolOutcomeV1.Unavailable)
            };
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            if (await Fence() is { } late) return new(late);
            return new(AiToolOutcomeV1.Unavailable);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!Current()) return new(AiToolOutcomeV1.Denied);
        if (answer is null || answer.CompanyId != context.CompanyId || answer.ReportId != ReportingCatalogV1.Otif
            || answer.Page != page || answer.PageSize != size || answer.GeneratedAtUtc == default || answer.GeneratedAtUtc.Offset != TimeSpan.Zero
            || answer.Parameters is null || answer.Parameters.Count != 2
            || !answer.Parameters.TryGetValue("from", out var actualFrom) || actualFrom != from
            || !answer.Parameters.TryGetValue("to", out var actualTo) || actualTo != to
            || answer.Columns is null || !answer.Columns.SequenceEqual(Definition.Columns.Select(column => column.Id))
            || answer.Rows is null || answer.Rows.Count > size || answer.Rows.Any(row => row is null || row.Count != Definition.Columns.Count)
            || answer.Summary is null || answer.Summary.Any(item => item is null || !AiExactDecimalV1.TryParse(item.Value, out _))
            || (!answer.Summary.Select(item => item.Id).SequenceEqual(new[] { "pageLines", "otifLines", "unmeasuredLines" })
                && !answer.Summary.Select(item => item.Id).SequenceEqual(new[] { "pageLines", "otifLines", "unmeasuredLines", "otifPercent" }))
            || answer.SourceStatuses is null || answer.SourceStatuses.Count != 0) return new(AiToolOutcomeV1.Unavailable);
        // Detach before the final awaited authority check. A caller-owned mutable table is not a retained snapshot.
        var detached = answer with
        {
            Parameters = new Dictionary<string, string>(answer.Parameters, StringComparer.Ordinal),
            Columns = answer.Columns.ToArray(), Rows = answer.Rows.Select(row => (IReadOnlyList<string?>)row.ToArray()).ToArray(),
            Summary = answer.Summary.ToArray(), SourceStatuses = []
        };
        // The owner accumulates UnmeasuredLines over scanned promise batches BEFORE slicing the target page.
        // This scope metadata describes existing fields; it neither changes nor recomputes their native values.
        var scopes = detached.Summary.Select(item => new ReportingOtifAiSummaryScopeV1(item.Id,
            item.Id == "unmeasuredLines" ? "native-owner-scan-window" : "selected-page")).ToArray();
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(new ReportingOtifAiContentV1(scopes, detached), Json));
        if (await Fence() is { } final) return new(final);
        // CompanyId is the real report scope identity, not a fabricated report/entity id.
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, context.CompanyId,
            "OTIF raporu — sayfa ve kaynak tarama kapsamı", AiSourceVersionV1.Of([json]), detached.GeneratedAtUtc, AiDataClassV1.Confidential));

        async Task<AiToolOutcomeV1?> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Definition.RequiredPermissions,
                context.CompanyId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return !Current() ? AiToolOutcomeV1.Denied : refusal;
        }
        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
    }

    private static AiReadResultV1 Invalid(string field) => new(AiToolOutcomeV1.Invalid, invalidFields: [field]);
}

/// <summary>One scope for each actual native summary field. Rows and measured OTIF belong to the selected page;
/// unmeasured belongs to the owner's scanned promise window. Neither is declared a whole-period total.</summary>
public sealed record ReportingOtifAiContentV1(IReadOnlyList<ReportingOtifAiSummaryScopeV1> SummaryScopes, ReportingTableV1 Table);
public sealed record ReportingOtifAiSummaryScopeV1(string Id, string Scope);
