using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>K-114: the approved cutoff date from its own definition, on this scope's context (the approval's transaction when one is open).</summary>
public sealed class AccountingOpeningCutoffReadV1(IAccountingOpeningCutoffStoreV1 definitions) : IAccountingOpeningCutoffReadV1
{
    public async Task<AccountingOpeningCutoffAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        AccountingOpeningCutoffRecordV1? record;
        try
        {
            record = await definitions.ReadAsync(cancellationToken);
        }
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception))
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The opening cutoff date was being changed at the same time.", exception);
        }

        if (record is not null && record.CompanyId != companyId)
        {
            return new(AccountingOpeningCutoffReadStatusV1.Unavailable, null);
        }

        return AccountingOpeningCutoffRulesV1.Effective(record) is { } approved
            ? new(AccountingOpeningCutoffReadStatusV1.Approved, approved)
            : new(AccountingOpeningCutoffReadStatusV1.Missing, null);
    }
}
