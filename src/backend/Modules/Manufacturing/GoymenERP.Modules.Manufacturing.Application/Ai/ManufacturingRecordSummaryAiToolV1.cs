using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Manufacturing.Application.Ai;

public enum ManufacturingRecordKindV1 { Plan, Order }

/// <summary>B1 exact owner reads share one admission/projection path. Native list and calculation tools are unchanged.</summary>
public sealed class ManufacturingRecordSummaryAiToolV1 : IAiOwnerReadToolV1
{
    public const string PlanToolId = "manufacturing.plan-summary.v1";
    public const string OrderToolId = "manufacturing.order-summary.v1";
    public const string PlanTargetKind = "manufacturing.plan.summary";
    public const string OrderTargetKind = "manufacturing.order.summary";
    public const string PlanIdField = "planId";
    public const string OrderIdField = "orderId";
    public const string ToolVersion = "1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ManufacturingRecordKindV1 kind;
    private readonly IManufacturingAiReadSourceV1? source;
    private readonly ICompanyContext? company;
    private readonly ICurrentUser? user;
    private readonly IErpAuthorityRevalidationService? authority;
    private readonly TimeProvider time;
    private readonly string field;
    private readonly string targetKind;
    private readonly string permission;
    public AiToolDescriptorV1 Descriptor { get; }

    public ManufacturingRecordSummaryAiToolV1(ManufacturingRecordKindV1 kind, IManufacturingAiReadSourceV1? source,
        ICompanyContext? company, ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time)
    {
        if (kind is not (ManufacturingRecordKindV1.Plan or ManufacturingRecordKindV1.Order))
            throw new ArgumentOutOfRangeException(nameof(kind));
        this.kind = kind; this.source = source; this.company = company; this.user = user; this.authority = authority; this.time = time;
        var plan = kind == ManufacturingRecordKindV1.Plan;
        field = plan ? PlanIdField : OrderIdField;
        targetKind = plan ? PlanTargetKind : OrderTargetKind;
        permission = plan ? ErpPermissions.ManufacturingPlansRead : ErpPermissions.ManufacturingOrdersRead;
        var tool = plan ? PlanToolId : OrderToolId;
        Descriptor = new(tool, ToolVersion, "Manufacturing", AiToolRiskClassV1.Read, AiDataClassV1.Internal,
            [permission], [field], null,
            new(tool + "/input@1", tool + "/output@1", tool + "/identity-status-only@1", tool + "/one-record@1",
                "contracts/ai/tool-catalog-v1.json", "ai.panel.use+" + permission + "@1",
                plan ? "ManufacturingCommandService.GetPlanAsync@v1" : "ManufacturingCommandService.GetOrderAsync@v1",
                tool + "/no-people-cost-quantity-free-text@1"),
            "Reads one current production " + (plan ? "plan by planId" : "order by orderId")
                + ". Returns only record/company/work-center identity GUIDs, exact version text, native process and status."
                + " No people, reasons, specifications, input/output quantities, costs, calculations, inferred blockers or readiness.");
    }

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, [field], out var args, out var invalid))
            return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(field, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [field]);
        if (source is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } first) return new(first);
        ManufacturingApiStatus status;
        ManufacturingRecordSummaryAiContentV1? content;
        try
        {
            if (kind == ManufacturingRecordKindV1.Plan)
            {
                var result = await source.GetPlanAsync(id.Value, cancellationToken);
                status = result.Status;
                var row = result.Resource;
                content = row is null ? null : new(row.PlanId, row.CompanyId, row.WorkCenterId, row.Process, row.Status,
                    row.Version.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                var result = await source.GetOrderAsync(id.Value, cancellationToken);
                status = result.Status;
                var row = result.Resource;
                content = row is null ? null : new(row.OrderId, row.CompanyId, row.WorkCenterId, row.Process, row.Status,
                    row.Version.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new(await Fence() ?? AiToolOutcomeV1.Unavailable);
        }
        // The released scalars were captured before any external authority callback; private native fields are never serialized.
        if (await Fence() is { } after) return new(after);
        if (status != ManufacturingApiStatus.Ok) return new(status switch
        {
            ManufacturingApiStatus.Denied => AiToolOutcomeV1.Denied,
            ManufacturingApiStatus.NotFound => AiToolOutcomeV1.NotFound,
            ManufacturingApiStatus.Conflict => AiToolOutcomeV1.Conflict,
            _ => AiToolOutcomeV1.Unavailable,
        });
        if (content is null || content.RecordId != id || content.CompanyId != context.CompanyId || content.WorkCenterId == Guid.Empty
            || !long.TryParse(content.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0
            || content.Process is not ("Slitting" or "ColdRolling" or "TubeProfile" or "Paint" or "CutToLength")
            || (kind == ManufacturingRecordKindV1.Plan ? content.Status is not ("Draft" or "Approved" or "Cancelled")
                : content.Status is not ("Open" or "Closed" or "Cancelled"))) return new(AiToolOutcomeV1.Unavailable);
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(Descriptor.ToolId, ToolVersion, targetKind, content.RecordId,
            kind == ManufacturingRecordKindV1.Plan ? "Üretim planı özeti" : "Üretim emri özeti",
            AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, [permission], context.CompanyId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return !Current() ? AiToolOutcomeV1.Denied : refusal;
        }
    }
}

public sealed record ManufacturingRecordSummaryAiContentV1(Guid RecordId, Guid CompanyId, Guid WorkCenterId,
    string Process, string Status, string Version);
