namespace GoymenERP.Modules.Inventory.Application;

public enum SubcontractCoilExcessOutcomeV1
{
    /// <summary>Nothing left beyond this order.</summary>
    None = 1,
    Found = 2,

    /// <summary>It could not be read; nothing may be concluded from it.</summary>
    Unavailable = 3,
}

/// <summary>One whole coil that took a shipment beyond its subcontract order (kural).</summary>
/// <param name="SentKg">The real weight of this coil.</param>
/// <param name="ExcessKg">What this transfer sent of the product beyond the order. Every coil of the product on the transfer carries the same
/// figure: count it once per transfer and product.</param>
/// <param name="RecordVersion">Always 1: the record never changes.</param>
public sealed record SubcontractCoilExcessV1(Guid TransferId, Guid LabelId, Guid ProductId, string SentKg, string ExcessKg, long RecordVersion,
    DateTimeOffset RecordedAtUtc);

public sealed record SubcontractCoilExcessAnswerV1(SubcontractCoilExcessOutcomeV1 Outcome, Guid ServiceOrderId,
    IReadOnlyList<SubcontractCoilExcessV1> Excesses);

/// <summary>For Purchasing; it gives no authority. A cancelled dispatch has no excess. Inside another module's transaction use
/// <c>SubcontractCoilExcessReader.EnlistAsync</c>.</summary>
public interface ISubcontractCoilExcessReadPortV1
{
    Task<SubcontractCoilExcessAnswerV1> ReadAsync(Guid companyId, Guid serviceOrderId, CancellationToken cancellationToken = default);
}
