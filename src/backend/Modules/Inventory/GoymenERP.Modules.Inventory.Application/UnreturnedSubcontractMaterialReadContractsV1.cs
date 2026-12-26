namespace GoymenERP.Modules.Inventory.Application;

public enum UnreturnedSubcontractMaterialOutcomeV1
{
    /// <summary>Nothing of this order is with a subcontractor or on the road.</summary>
    None = 1,
    Found = 2,

    /// <summary>It could not be read. Never to be taken for "nothing".</summary>
    Unavailable = 3,
}

public enum UnreturnedSubcontractMaterialPlaceV1
{
    /// <summary>At the subcontractor: it comes back by a transfer, or its use is recorded.</summary>
    AtSubcontractor = 1,

    /// <summary>It left for the subcontractor and nobody accepted it there yet.</summary>
    OnTheWayOut = 2,

    /// <summary>It left the subcontractor and nobody accepted it here yet.</summary>
    OnTheWayBack = 3,
}

/// <summary>One label that is still outside (ALS-D167).</summary>
/// <param name="SubcontractorPartyId">Who keeps it now.</param>
/// <param name="TransferId">The document to act on: the transfer it left on, or the return transfer while it is on the way back.</param>
/// <param name="QuantityKg">Null for goods that are not kept in kilograms; never zero.</param>
/// <param name="IsProduced">Made there from the goods of the order (URT-D17), not the goods that were sent.</param>
/// <param name="SharedWithOtherSource">Merged with, or made together with, goods that did not leave on this order: the kilograms are the
/// whole label's.</param>
public sealed record UnreturnedSubcontractMaterialV1(Guid SubcontractorPartyId, Guid TransferId, UnreturnedSubcontractMaterialPlaceV1 Place,
    Guid LabelId, string LabelCode, Guid ProductId, string? QuantityKg, string OwnerKind, Guid OwnerId, bool IsProduced, bool SharedWithOtherSource);

/// <param name="Items">Null when it could not be read.</param>
public sealed record UnreturnedSubcontractMaterialAnswerV1(UnreturnedSubcontractMaterialOutcomeV1 Outcome, Guid ServiceOrderId,
    IReadOnlyList<UnreturnedSubcontractMaterialV1>? Items);

/// <summary>
/// For Purchasing, before a subcontract order is closed; it gives no authority and reserves nothing. Read it again in the closing's own
/// Serializable transaction with <c>SubcontractCoilExcessReader.EnlistAsync</c>. Goods that left once more, on another order or on none,
/// belong to that dispatch.
/// </summary>
public interface IUnreturnedSubcontractMaterialReadPortV1
{
    Task<UnreturnedSubcontractMaterialAnswerV1> ReadUnreturnedAsync(Guid companyId, Guid serviceOrderId, CancellationToken cancellationToken = default);
}
