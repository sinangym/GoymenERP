using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// kural host adapter: answers Finance's <see cref="IFinanceOpeningJournalGateReadPortV1"/> from Accounting's own reads
/// (read only). Posted = at least one opening journal of the company (any currency), with the earliest server store instant
/// and the accounting date of that journal; the period holding that date is read from the period owner's store (Open,
/// NotOpen for proposed/closed, Unknown when none covers it or it cannot be read — never open). NotPosted = none. A read
/// that fails is Unavailable + source_unavailable. A company other than the server-resolved one is an
/// <see cref="ArgumentException"/>: the port never reads another company. It answers one bit of state and two dates, no
/// amount; it reads under the module's own company fence like <see cref="AccountingFinanceOpeningCutoffDatePortV1"/>.
/// </summary>
public sealed class AccountingFinanceOpeningJournalGatePortV1(
    IAccountingOpeningJournalLedgerReadV1 openings,
    IAccountingPeriodStore periods,
    ICompanyContext companyContext) : IFinanceOpeningJournalGateReadPortV1
{
    public async Task<FinanceOpeningJournalGateAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || !companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            throw new ArgumentException("The opening journal gate is read only for the server-resolved company.", nameof(companyId));
        }

        IReadOnlyList<AccountingOpeningJournalPostedRowV1> posted;
        try
        {
            posted = await openings.ListPostedAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unavailable();
        }

        if (posted.Count == 0)
        {
            return FinanceOpeningJournalGateAnswerV1.NotPosted;
        }

        if (posted.Any(row => row.StoredAtUtc is null))
        {
            return Unavailable();
        }

        var first = posted.OrderBy(row => row.StoredAtUtc).ThenBy(row => row.JournalId).First();
        var periodState = FinanceOpeningJournalPeriodStateV1.Unknown;
        try
        {
            if (await periods.FindPeriodCoveringAsync(first.AccountingDate, cancellationToken) is { } record
                && record.Period.CompanyId == companyId)
            {
                periodState = record.Period.Status == AccountingPeriodStatus.Open
                    ? FinanceOpeningJournalPeriodStateV1.Open
                    : FinanceOpeningJournalPeriodStateV1.NotOpen;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            periodState = FinanceOpeningJournalPeriodStateV1.Unknown;
        }

        return new FinanceOpeningJournalGateAnswerV1(FinanceOpeningJournalGateStatusV1.Posted, first.StoredAtUtc, first.AccountingDate,
            periodState, null);
    }

    private static FinanceOpeningJournalGateAnswerV1 Unavailable() =>
        FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
}
