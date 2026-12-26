using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseIncomingInvoiceWorkspace
{
    /// <summary>ROL-D60: the invoice is hidden before anything about it is read; see <see cref="PurchasingRecordGateExtensionsV1"/>.</summary>
    private Task RequireVisibleInvoiceAsync((Guid CompanyId, string Actor) scope, Guid invoiceId, CancellationToken token) =>
        records.RequireVisibleAsync(PurchasingRecordKindV1.IncomingInvoice, scope.CompanyId, scope.Actor, invoiceId, token);
}
