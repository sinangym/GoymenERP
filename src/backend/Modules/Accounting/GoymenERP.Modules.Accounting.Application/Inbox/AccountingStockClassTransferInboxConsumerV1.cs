using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>FNS-D272/D273: a changed stock class becomes one kept record. No voucher is made from it here.</summary>
public sealed class AccountingStockClassTransferInboxConsumerV1(IAccountingStockClassTransferStoreV1 store, ICompanyContext company) : IWorkInboxConsumerV1
{
    public async Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        await store.AcceptAsync(envelope, cancellationToken);
        if (!company.IsResolved || company.CompanyId != envelope.CompanyId)
            throw new InvalidOperationException("Stok sınıfı değişikliğinin kabulünde şirket bağlamı değişti.");
    }
}
