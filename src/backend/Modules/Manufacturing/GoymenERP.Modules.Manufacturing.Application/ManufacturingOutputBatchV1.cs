using System.Runtime.ExceptionServices;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Modules.Manufacturing.Application;

public sealed partial class ManufacturingCommandService
{
    /// <summary>
    /// Records the outputs of one order together: one idempotency key, one transaction, all or none. Every row passes the same checks as a single
    /// declaration; the first refused row is named in the answer's field.
    /// </summary>
    public Task<ManufacturingApiResult<OrderViewV1>> DeclareInventoryOutputsAsync(Guid orderId, DeclareInventoryOutputsRequestV1? request,
        string idempotencyKey, string permission, CancellationToken cancellationToken)
    {
        if (request is null || orderId == Guid.Empty || request.Outputs is not { Count: > 0 and <= DeclareInventoryOutputsRequestV1.MaximumRows } rows)
            return Task.FromResult(Invalid<OrderViewV1>("outputs"));
        if (request.ExpectedVersion <= 0 || request.ExpectedVersion > long.MaxValue - rows.Count)
            return Task.FromResult(Invalid<OrderViewV1>("expectedVersion"));

        var outputs = new OutputRead[rows.Count];
        HashSet<Guid> outputIds = [], lots = [], labels = [], movements = [];
        for (var index = 0; index < rows.Count; index++)
        {
            outputs[index] = ReadOutput(orderId, rows[index]?.At(request.ExpectedVersion + index));
            var invalid = outputs[index].InvalidField
                ?? (!outputIds.Add(rows[index].OutputId) ? "outputId"
                    : !lots.Add(rows[index].LotId) ? "lotId"
                    : !labels.Add(rows[index].LabelId) ? "labelId"
                    : !movements.Add(rows[index].MovementId) ? "movementId" : null);
            if (invalid is not null) return Task.FromResult(Invalid<OrderViewV1>(RowField(index, invalid)!));
        }

        int? row = null;
        return RunAsync<OrderViewV1>(permission, idempotencyKey, ManufacturingCommandNames.DeclareOutputs,
            new { orderId, expectedVersion = request.ExpectedVersion, outputs = outputs.Select(output => output.CanonicalRequest).ToArray() },
            ManufacturingApiStatus.Ok, async (metadata, _, _) =>
            {
                if (inventoryReturnsAndOutputs is null)
                    return new ManufacturingApiResult<OrderViewV1>(ManufacturingApiStatus.Unavailable, null, false,
                        InventoryManufacturingRealizationCodesV1.Unavailable);

                var commands = new ManufacturingInventoryOutputPortCommandV1[outputs.Length];
                for (var index = 0; index < outputs.Length; index++)
                {
                    row = index;
                    var (refusal, command) = await outputs[index].VerifyAsync!(cancellationToken);
                    if (refusal is not null) return refusal;
                    commands[index] = command!;
                }

                row = null;
                if (await FenceAsync<OrderViewV1>(permission, cancellationToken) is { } fenced) return fenced;
                try
                {
                    var replay = await inventoryReturnsAndOutputs.DeclareOutputsAsync(commands, metadata, cancellationToken);
                    return await OrderResultAsync(orderId, ManufacturingApiStatus.Ok, replay, cancellationToken);
                }
                catch (ManufacturingInventoryOutputRowRefusedException refused)
                {
                    row = refused.Index;
                    ExceptionDispatchInfo.Throw(refused.Refusal);
                    throw;
                }
            }, stored => OrderView((Domain.Orders.ProductionOrder)stored), cancellationToken, refusedField: field => RowField(row, field));
    }

    private static string? RowField(int? row, string? field) =>
        row is not { } index ? field : field is null ? $"outputs[{index}]" : $"outputs[{index}].{field}";
}
