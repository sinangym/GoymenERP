using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.Ai.Tools;

/// <summary>One authorized native order snapshot. Recorded quantities are copied, never aggregated or interpreted as readiness.</summary>
public sealed class PurchasingOrderSummaryAiToolV1(IPurchasingOrderRecordReadSourceV1? orders, ICompanyContext? company,
    ICurrentUser? user, IErpAuthorityRevalidationService? authority, TimeProvider time) : IAiOwnerReadToolV1
{
    public const string ToolId = "purchasing.order-summary.v1";
    public const string ToolVersion = "1";
    public const string TargetKind = "purchasing.order.summary";
    public const string OrderIdField = "orderId";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Permissions = [PurchasingPermissionManifestV1.OrdersRead];
    public AiToolDescriptorV1 Descriptor { get; } = new(ToolId, ToolVersion, "Purchasing", AiToolRiskClassV1.Read,
        AiDataClassV1.Internal, Permissions, [OrderIdField], null,
        new("purchasing.order-summary.v1/input@1", "purchasing.order-summary.v1/output@1",
            "purchasing.order-summary.v1/no-price-no-people-no-free-text@1", "purchasing.order-summary.v1/one-order@1",
            "contracts/ai/tool-catalog-v1.json", "ai.panel.use+purchasing.orders.read@1",
            "IPurchasingOrderRecordReadSourceV1.GetOrderDetailAsync@v1", "purchasing.order-summary.v1/recorded-quantities@1"),
        "Reads one current purchase order by orderId. Returns its exact identity, version, native Draft/Approved/Cancelled status and recorded line identities, product versions, units and quantity texts. No supplier names, prices, costs, notes, closure reasons, totals, inferred blockers or derived readiness. Quantities describe commercial shares, not physical stock.");

    public async Task<AiReadResultV1> ReadAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!AiReadArgumentsV1.TryParse(input.ArgumentsJson, [OrderIdField], out var args, out var invalid))
            return new(AiToolOutcomeV1.Invalid, invalidFields: [invalid]);
        if (!args.TryGuid(OrderIdField, out var id) || id is null) return new(AiToolOutcomeV1.Invalid, invalidFields: [OrderIdField]);
        if (orders is null || company is null || user is null || authority is null) return new(AiToolOutcomeV1.Unavailable);
        if (await Fence() is { } first) return new(first);
        PurchaseOrderDetailView detail;
        try { detail = await orders.GetOrderDetailAsync(id.Value, cancellationToken); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (await Fence() is { } lost) return new(lost);
            return new(error is PurchasingServiceException native ? native.Status switch
            { 401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound, 409 => AiToolOutcomeV1.Conflict, _ => AiToolOutcomeV1.Unavailable }
                : AiToolOutcomeV1.Unavailable);
        }
        cancellationToken.ThrowIfCancellationRequested();
        // Detach the only released fields before any permission callback can mutate an external collection.
        var header = detail?.Order;
        var lines = detail?.Lines?.ToArray();
        if (await Fence() is { } after) return new(after);
        if (header is null || header.Id != id || header.CompanyId != context.CompanyId
            || !long.TryParse(header.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version <= 0
            || version.ToString(CultureInfo.InvariantCulture) != header.Version
            || header.Status is not ("Draft" or "Approved" or "Cancelled")
            || lines is null || lines.Length != header.LineCount || lines.Length == 0
            || lines.Any(line => line is null || line.LineId == Guid.Empty || line.LineNo <= 0
                || line.ProductId == Guid.Empty || line.UnitId == Guid.Empty || string.IsNullOrWhiteSpace(line.ProductVersion)
                || line.Kind is not ("General" or "Technical") || line.SourceRequestLineId == Guid.Empty
                || (line.Kind == "General" ? line.ParentLineId is not null : line.ParentLineId is null || line.ParentLineId == Guid.Empty)
                || !Quantity(line.Ordered) || !Quantity(line.Technical) || !Quantity(line.Committed)
                || !Quantity(line.Accepted) || !Quantity(line.Remaining) || !Quantity(line.Cancelled) || !Quantity(line.Closed))
            || lines.Select(line => line.LineId).Distinct().Count() != lines.Length
            || lines.Select(line => line.LineNo).Distinct().Count() != lines.Length
            || lines.Any(line => line.Kind == "Technical" && !lines.Any(parent => parent.LineId == line.ParentLineId && parent.Kind == "General")))
            return new(AiToolOutcomeV1.Unavailable);
        var content = new PurchasingOrderSummaryAiContentV1(header.Id, header.Version, header.Status, header.LineCount,
            lines.Select(line => new PurchasingOrderSummaryAiLineV1(line.LineId, line.LineNo, line.Kind, line.ParentLineId,
                line.SourceRequestLineId, line.ProductId, line.ProductVersion, line.UnitId, line.Ordered, line.Technical,
                line.Committed, line.Accepted, line.Remaining, line.Cancelled, line.Closed)).ToArray());
        var json = AiCanonicalJson.Canonicalize(JsonSerializer.Serialize(content, Json));
        if (await Fence() is { } final) return new(final);
        return new(AiToolOutcomeV1.Succeeded, json, new(ToolId, ToolVersion, TargetKind, header.Id, "Satın alma siparişi özeti",
            AiSourceVersionV1.Of([json]), time.GetUtcNow().ToUniversalTime(), AiDataClassV1.Internal));

        bool Current() => context.CompanyId != Guid.Empty && company is { IsResolved: true } && company.CompanyId == context.CompanyId
            && user is { IsAuthenticated: true } && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);
        async Task<AiToolOutcomeV1?> Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current()) return AiToolOutcomeV1.Denied;
            var refusal = await AiOwnerReadFenceV1.RequireCompanyWideAsync(authority, Permissions, context.CompanyId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return !Current() ? AiToolOutcomeV1.Denied : refusal;
        }
    }
    private static bool Quantity(string? value) => AiExactDecimalV1.TryParse(value, out var quantity) && quantity >= 0;
}

public sealed record PurchasingOrderSummaryAiContentV1(Guid OrderId, string Version, string Status, int LineCount,
    IReadOnlyList<PurchasingOrderSummaryAiLineV1> Lines);
public sealed record PurchasingOrderSummaryAiLineV1(Guid LineId, int LineNo, string Kind, Guid? ParentLineId,
    Guid? SourceRequestLineId, Guid ProductId, string ProductVersion, Guid UnitId, string Ordered, string Technical,
    string Committed, string Accepted, string Remaining, string Cancelled, string Closed);
