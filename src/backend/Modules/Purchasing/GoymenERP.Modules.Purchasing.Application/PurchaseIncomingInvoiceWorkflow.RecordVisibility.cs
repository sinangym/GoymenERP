using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Application;

public sealed partial class PurchaseIncomingInvoiceWorkflow
{
    /// <summary>
    /// ROL-D60: the gate of every operation on one invoice, and on every other invoice and order the request names: the person who recorded it,
    /// or the "all purchasing records" name. It stands before the version and before a stored answer of the key.
    /// </summary>
    private Task RequireVisibleInvoiceAsync(Scope scope, CancellationToken token, params Guid[] invoiceIds) =>
        records.RequireVisibleAsync(PurchasingRecordKindV1.IncomingInvoice, scope.Company, scope.Actor, invoiceIds, token);

    private Task RequireVisibleOrdersAsync(Scope scope, IEnumerable<Guid> orderIds, CancellationToken token) =>
        records.RequireVisibleAsync(PurchasingRecordKindV1.AnyOrder, scope.Company, scope.Actor, [.. orderIds], token);

    /// <summary>The receipts without an order behind these controls and reviews; asked before the version, like the invoice itself.</summary>
    private async Task RequireVisibleUnorderedAsync(Scope scope, IEnumerable<Guid> controlIds, IEnumerable<Guid> reviewIds, CancellationToken token)
    {
        await records.RequireVisibleAsync(PurchasingRecordKindV1.UnorderedServiceControl, scope.Company, scope.Actor, [.. controlIds], token);
        await records.RequireVisibleAsync(PurchasingRecordKindV1.UnorderedCommercialReview, scope.Company, scope.Actor, [.. reviewIds], token);
    }
}
