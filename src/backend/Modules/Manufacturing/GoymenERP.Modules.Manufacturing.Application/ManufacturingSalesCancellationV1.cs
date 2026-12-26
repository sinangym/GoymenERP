using System.Data.Common;
using GoymenERP.Modules.Manufacturing.Domain.Common;

namespace GoymenERP.Modules.Manufacturing.Application;

// URT-D113: cancelling a sales order closes stock and sales at once; the production linked to it asks its planner for a decision.
// Production that started is never stopped by it; what did not start waits until the decision. The three decisions are commands
// the plan already has: move the link (another order), remove the link (keep producing for stock), cancel the plan or close its
// order (release).

/// <summary>What the planner decided for a plan whose sales order was cancelled.</summary>
public enum ManufacturingSalesCancellationDecisionV1
{
    /// <summary>The plan was cancelled, or its order closed: nothing more is produced for the cancelled order.</summary>
    Released = 1,

    /// <summary>The plan was linked to another approved sales order line.</summary>
    Transferred = 2,

    /// <summary>The plan's link was removed: it produces for stock.</summary>
    KeptForStock = 3,
}

/// <summary>One plan that waits: <see cref="ProductionStarted"/> is true once its open order recorded any fact.</summary>
public sealed record ManufacturingUndecidedSalesCancellationV1(Guid PlanId, Guid? OrderId, bool ProductionStarted, Guid SalesOrderId,
    Guid SalesOrderLineId, DateTimeOffset CancelledAtUtc);

/// <summary>The waiting plans, oldest first, at most <see cref="MaximumItems"/>.</summary>
public sealed record ManufacturingUndecidedSalesCancellationsV1(IReadOnlyList<ManufacturingUndecidedSalesCancellationV1> Items, bool HasMore)
{
    public const int MaximumItems = 200;
}

public interface IManufacturingSalesCancellationStoreV1
{
    Task<ManufacturingUndecidedSalesCancellationsV1> ReadUndecidedSalesCancellationsAsync(Guid? planId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The write Sales's cancellation asks for, through the host, inside the cancellation's own SQL transaction: every open plan linked to the
/// order (a draft or approved plan without an order, or with an open one) starts to wait. The caller owns the transaction, the authority
/// and the idempotency key. The order's line locks are taken first, in ascending order, as linking a plan takes them: a plan linked before is
/// found, one that comes later sees the cancelled order. The answer is the number of plans that started to wait. A plan that already waits is not counted twice.
/// </summary>
public interface IManufacturingSalesCancellationParticipantV1
{
    Task<int> HoldLinkedProductionAsync(DbConnection connection, DbTransaction transaction, Guid companyId, Guid salesOrderId, IReadOnlyList<Guid> salesOrderLineIds,
        ManufacturingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public sealed partial class ManufacturingCommandService
{
    /// <summary><c>GET /sales-cancellations/undecided</c>, of the company or of one plan, under the plan read's grant.</summary>
    public async Task<ManufacturingApiResult<ManufacturingUndecidedSalesCancellationsV1>> ReadUndecidedSalesCancellationsAsync(Guid? planId,
        CancellationToken cancellationToken)
    {
        if (!HasContext()) return Denied<ManufacturingUndecidedSalesCancellationsV1>();
        if (planId == Guid.Empty) return Invalid<ManufacturingUndecidedSalesCancellationsV1>("planId");
        if (salesCancellations is null) return new(ManufacturingApiStatus.Unavailable, null, false, null);
        return new(ManufacturingApiStatus.Ok, await salesCancellations.ReadUndecidedSalesCancellationsAsync(planId, cancellationToken), false, null);
    }
}
