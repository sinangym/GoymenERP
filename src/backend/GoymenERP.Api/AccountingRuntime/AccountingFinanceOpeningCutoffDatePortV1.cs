using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// Q-19 küçük paket (a) host adapter: answers Finance's <see cref="IFinanceOpeningCutoffDateReadPortV1"/> from Accounting's
/// approved opening cutoff definition (<see cref="IAccountingOpeningCutoffStoreV1"/>, read only). Found = an approved date
/// (whether or not an opening journal exists); NotConfigured = no definition or none approved yet (a waiting first proposal
/// is not a date); Unavailable + source_unavailable = the definition could not be read. A company other than the
/// server-resolved one (or none) is an <see cref="ArgumentException"/>: the port never reads another company.
/// </summary>
public sealed class AccountingFinanceOpeningCutoffDatePortV1(
    IAccountingOpeningCutoffStoreV1 store,
    ICompanyContext companyContext) : IFinanceOpeningCutoffDateReadPortV1
{
    public async Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || !companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            throw new ArgumentException("The cutoff date is read only for the server-resolved company.", nameof(companyId));
        }

        AccountingOpeningCutoffRecordV1? record;
        try
        {
            record = await store.ReadAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unavailable();
        }

        if (record is not null && record.CompanyId != companyId)
        {
            return Unavailable();
        }

        return AccountingOpeningCutoffRulesV1.Effective(record) is { } approved
            ? new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.Found, approved, null)
            : new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.NotConfigured, null, null);
    }

    private static FinanceOpeningCutoffDateAnswerV1 Unavailable() =>
        new(FinanceOpeningCutoffDateStatusV1.Unavailable, null, FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
}
