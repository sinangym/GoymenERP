using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// FNS-D248: the virman recorder when no received <c>FinanceJournalSources</c> row names it. A virman draft can be
/// prepared from an approved package without any received row, so the recorder is read from Finance's own record
/// (<see cref="IFinanceJournalSourceHoldPortV1.CashTransferRecorderAsync"/>). The four-eyes rule needs it whoever decides, so no Finance
/// permission of the caller is asked. A missing or another company's transfer, or any failure, answers null (the caller stays
/// fail-closed, 503).
/// </summary>
public sealed class FinanceCashTransferRecorderReadV1(IFinanceJournalSourceHoldPortV1? finance, ICompanyContext company)
{
    /// <summary>The person who recorded the cash transfer in Finance, or null.</summary>
    public async Task<Guid?> RecordedByAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (finance is null || companyId == Guid.Empty || sourceId == Guid.Empty || !Current(companyId)) return null;
        Guid? recorder;
        try { recorder = await finance.CashTransferRecorderAsync(companyId, sourceId, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }
        return Current(companyId) && recorder != Guid.Empty ? recorder : null;
    }

    private bool Current(Guid companyId) => company.IsResolved && company.CompanyId == companyId;
}
