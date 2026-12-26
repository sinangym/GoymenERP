using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>SAT-D544: the cost of sold goods of a cancelled purchase invoice becomes one kept record. No voucher is made from it here.</summary>
public sealed class AccountingPurchaseCostReversalInboxConsumerV1(IAccountingPurchaseCostReversalStoreV1 store, ICompanyContext company) : IWorkInboxConsumerV1
{
    public async Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        await store.AcceptAsync(envelope, cancellationToken);
        if (!company.IsResolved || company.CompanyId != envelope.CompanyId)
            throw new InvalidOperationException("İptal maliyeti kabulünde şirket bağlamı değişti.");
    }
}
