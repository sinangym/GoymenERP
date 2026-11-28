using System.Text.Json.Serialization;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateInventoryPhysicalAllocationRequestV2(
    [property: JsonRequired] Guid AllocationId, [property: JsonRequired] Guid SalesOrderId,
    [property: JsonRequired] Guid SalesOrderLineId, [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string ExpectedLabelVersion, [property: JsonRequired] string Quantity,
    [property: JsonRequired] string Reason, DateTimeOffset? ReservedUntilUtc);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangeInventoryPhysicalAllocationRequestV2(
    [property: JsonRequired] string ExpectedAllocationVersion, [property: JsonRequired] Guid SalesOrderId,
    [property: JsonRequired] Guid SalesOrderLineId, [property: JsonRequired] Guid TargetLabelId,
    [property: JsonRequired] string ExpectedTargetLabelVersion, [property: JsonRequired] string Quantity,
    [property: JsonRequired] string Reason, Guid? NewAllocationId);

public sealed partial class InventoryPhysicalAllocationHostService
{
    public async Task<InventoryBaseAllocationSuggestionsV2> SuggestBaseAsync(Guid orderId, Guid lineId, CancellationToken token)
    {
        var scope = await RequireAsync(token);
        if (orderId == Guid.Empty || lineId == Guid.Empty) throw new InventoryPhysicalAllocationHostException(400, InventoryAllocationCodesV1.ValidationFailed);
        var (line, final) = await ApprovedLineAsync(scope, orderId, lineId, token);
        if (line.OrderUnitId == Guid.Empty) throw new InventoryPhysicalAllocationHostException(503);
        var answer = await suggestions.ReadBaseAsync(new(orderId, lineId, line.ProductId, line.ProductVersion, line.OrderUnitId), token);
        await RequireStillAsync(final, token);
        if (answer.CompanyId != final.CompanyId || answer.SalesOrderId != orderId || answer.SalesOrderLineId != lineId
            || answer.ProductId != line.ProductId || answer.ProductVersion != line.ProductVersion || answer.OrderUnitId != line.OrderUnitId
            || answer.Items.Any(item => item.UnitId != line.OrderUnitId)) throw new InventoryPhysicalAllocationHostException(503);
        return answer;
    }

    public async Task<InventoryPhysicalAllocationResultV2> CreateBaseAsync(CreateInventoryPhysicalAllocationRequestV2 request,
        InventoryCommandMetadata transport, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); var scope = await RequireAsync(token);
        if (request.AllocationId == Guid.Empty || request.SalesOrderId == Guid.Empty || request.SalesOrderLineId == Guid.Empty
            || request.LabelId == Guid.Empty || string.IsNullOrWhiteSpace(request.ExpectedLabelVersion)
            || string.IsNullOrWhiteSpace(request.Quantity) || string.IsNullOrWhiteSpace(request.Reason))
            throw new InventoryPhysicalAllocationHostException(400, InventoryAllocationCodesV1.ValidationFailed);
        var (line, final) = await ApprovedLineAsync(scope, request.SalesOrderId, request.SalesOrderLineId, token);
        return await writer.CreateBaseAsync(new(request.AllocationId, request.SalesOrderId, request.SalesOrderLineId,
            line.ProductId, line.ProductVersion, request.LabelId, request.ExpectedLabelVersion, request.Quantity, request.Reason, request.ReservedUntilUtc),
            Metadata(final, transport), async current => { await RequireStillAsync(final, current); }, token);
    }

    public async Task<InventoryPhysicalAllocationResultV2> ReleaseBaseAsync(Guid allocationId, ReleasePhysicalAllocationV1 request,
        InventoryCommandMetadata transport, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); var scope = await RequireAsync(token); var final = await RequireStillAsync(scope, token);
        return await writer.ReleaseBaseAsync(allocationId, request, Metadata(final, transport), async current => { await RequireStillAsync(final, current); }, token);
    }

    public async Task<InventoryPhysicalAllocationChangeResultV2> ChangeBaseAsync(Guid allocationId, ChangeInventoryPhysicalAllocationRequestV2 request,
        InventoryCommandMetadata transport, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request); var scope = await RequireAsync(token);
        if (allocationId == Guid.Empty || request.SalesOrderId == Guid.Empty || request.SalesOrderLineId == Guid.Empty || request.TargetLabelId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.ExpectedAllocationVersion) || string.IsNullOrWhiteSpace(request.ExpectedTargetLabelVersion)
            || string.IsNullOrWhiteSpace(request.Quantity) || string.IsNullOrWhiteSpace(request.Reason))
            throw new InventoryPhysicalAllocationHostException(400, InventoryAllocationCodesV1.ValidationFailed);
        var (line, final) = await ApprovedLineAsync(scope, request.SalesOrderId, request.SalesOrderLineId, token);
        return await writer.ChangeBaseAsync(allocationId, new(request.ExpectedAllocationVersion, request.SalesOrderId, request.SalesOrderLineId,
            line.ProductId, line.ProductVersion, request.TargetLabelId, request.ExpectedTargetLabelVersion, request.Quantity, request.Reason, request.NewAllocationId),
            Metadata(final, transport), async current => { await RequireStillAsync(final, current); }, token);
    }
}
