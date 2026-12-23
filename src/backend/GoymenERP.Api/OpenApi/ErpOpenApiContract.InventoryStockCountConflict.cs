using GoymenERP.Modules.Inventory.Application;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace GoymenERP.Api.OpenApi;

public static partial class ErpOpenApiContract
{
    /// <summary>
    /// The stock-count decision's 409: the shared coded problem plus an optional <c>unpricedLabels</c> member. Same
    /// status and codes as <see cref="ProducesErpConflict"/>; a client that ignores the member reads it as before.
    /// </summary>
    public static RouteHandlerBuilder ProducesInventoryStockCountDecisionConflict(
        this RouteHandlerBuilder builder, params string[] stableCodes)
    {
        if (stableCodes.Length == 0) throw new InvalidOperationException("A stock-count conflict requires stable codes.");
        builder.Produces<InventoryStockCountDecisionConflictProblemContract>(StatusCodes.Status409Conflict, "application/problem+json");
        AddProblemCodeMetadata(builder, StatusCodes.Status409Conflict, stableCodes);
        return builder;
    }

    private static Task TransformInventoryStockCountConflictSchemaAsync(OpenApiSchema schema,
        OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var type = context.JsonTypeInfo.Type;
        if (type == typeof(InventoryStockCountDecisionConflictProblemContract))
        {
            SetIntegerProperty(schema, "status", nullable: false);
            schema.Description = "The stock-count decision's 409 problem: the shared coded problem with the same codes. "
                + "unpricedLabels is optional: only on inventory_stock_count_cost_not_calculated, and only for a caller "
                + "who may also read labels. The refusal stores nothing; the same decision can be sent again.";
        }
        else if (type == typeof(InventoryStockCountUnpricedLabelsV1))
        {
            SetIntegerProperty(schema, "total", nullable: false);
            schema.Description = "The labels without an approved cost in the counted location and product: at most 20 codes "
                + "in code order, and how many there are in all. It carries no amount.";
        }

        return Task.CompletedTask;
    }
}

// Documentation only: the runtime writes Results.Problem. It mirrors ErpProblemDetailsContract and adds one optional member.
public sealed class InventoryStockCountDecisionConflictProblemContract
{
    public required string Type { get; init; }
    public required string Title { get; init; }
    public required int Status { get; init; }
    public required string Detail { get; init; }
    public required string Code { get; init; }
    public string? CorrelationId { get; init; }
    public ErpVersionConflictContract? Conflict { get; init; }
    public InventoryStockCountUnpricedLabelsV1? UnpricedLabels { get; init; }
}
