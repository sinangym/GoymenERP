using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>The purchasing records a person sees only as their preparer, or with the "all purchasing records" name (AG-006 / ROL-D60).</summary>
public enum PurchasingRecordKindV1
{
    /// <summary>Owners: who first prepared it and who prepared its current content.</summary>
    Order = 1,

    /// <summary>Owner: who recorded the supplier's invoice.</summary>
    IncomingInvoice = 2,

    /// <summary>Owner: who prepared the return invoice.</summary>
    SupplierReturnInvoice = 3,

    /// <summary>Owners: who first prepared it and who prepared its current version.</summary>
    ServiceOrder = 4,

    /// <summary>Owner: who reserved the import.</summary>
    InvoiceImport = 5,

    /// <summary>Owner: who recorded the receipt without an order.</summary>
    UnorderedAcceptance = 6,

    /// <summary>A purchase or a service order: an invoice line names either by the same field.</summary>
    AnyOrder = 7,

    /// <summary>A service control of a receipt without an order; owner: who recorded that receipt.</summary>
    UnorderedServiceControl = 8,

    /// <summary>A price review of a receipt without an order; owner: who recorded that receipt.</summary>
    UnorderedCommercialReview = 9,
}

/// <summary>
/// Whose invoices, return invoices, service orders, imports and receipts without an order an actor sees. A record whose owner cannot be
/// told is seen only with the "all purchasing records" name.
/// </summary>
public interface IPurchasingRecordGateV1
{
    Task<RecordVisibilityV1> MeasureAsync(Guid companyId, string actorId, CancellationToken cancellationToken = default);

    /// <summary>Which of these records the scope sees; an unknown one is not among them, except under "all", which answers every id.</summary>
    Task<IReadOnlySet<Guid>> VisibleAsync(RecordVisibilityV1 visibility, PurchasingRecordKindV1 kind, Guid companyId, IReadOnlyCollection<Guid> recordIds,
        CancellationToken cancellationToken = default);
}

public static class PurchasingRecordGateExtensionsV1
{
    /// <summary>
    /// A record the actor does not see is answered like a missing one (404), before its version, its state or a stored answer of the key is
    /// looked at. A service built without a gate (a unit test) separates nothing; the host always registers one.
    /// </summary>
    public static async Task RequireVisibleAsync(this IPurchasingRecordGateV1? gate, PurchasingRecordKindV1 kind, Guid companyId, string actorId,
        IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken)
    {
        if (gate is null || recordIds.Count == 0) return;
        bool seen;
        try
        {
            var visibility = await gate.MeasureAsync(companyId, actorId, cancellationToken);
            seen = (await gate.VisibleAsync(visibility, kind, companyId, recordIds, cancellationToken)).IsSupersetOf(recordIds);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not PurchasingServiceException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new PurchasingServiceException(503, "service_unavailable");
        }

        if (!seen) throw new PurchasingServiceException(404, "not_found");
    }

    public static Task RequireVisibleAsync(this IPurchasingRecordGateV1? gate, PurchasingRecordKindV1 kind, Guid companyId, string actorId, Guid recordId,
        CancellationToken cancellationToken) => gate.RequireVisibleAsync(kind, companyId, actorId, [recordId], cancellationToken);

    /// <summary>A list read under a scope that changed meanwhile is never released.</summary>
    public static async Task<T> ReadVisibleAsync<T>(this IPurchasingRecordGateV1? gate, Guid companyId, string actorId,
        Func<RecordVisibilityV1, Task<T>> read, CancellationToken cancellationToken)
    {
        if (gate is null) return await read(RecordVisibilityV1.All);
        var visibility = await gate.MeasureAsync(companyId, actorId, cancellationToken);
        var value = await read(visibility);
        return await gate.MeasureAsync(companyId, actorId, cancellationToken) == visibility ? value : throw new PurchasingServiceException(403, "forbidden");
    }
}
