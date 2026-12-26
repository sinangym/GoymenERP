using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// Q-19 küçük paket (a) host adapter: answers Accounting's <see cref="IAccountingOpeningCutoffDependencePortV1"/> through
/// Finance's own <see cref="IFinanceOpeningCutoffDependentAcceptanceReadPortV1"/>, judged by Finance's own
/// <see cref="FinanceOpeningCutoffChangeRulesV1"/> (YOL-D259); no Finance table is read and no rule is repeated here. An answer
/// that is not Known, or whose count and dates disagree, or a Finance failure is Unknown (the date is then not approved).
/// </summary>
public sealed class FinanceAccountingOpeningCutoffDependencePortV1(IFinanceOpeningCutoffDependentAcceptanceReadPortV1 finance)
    : IAccountingOpeningCutoffDependencePortV1
{
    public async Task<AccountingOpeningCutoffDependenceAnswerV1> ReadAsync(Guid companyId, DateOnly? inForce, DateOnly newCutoff,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("A company is required.", nameof(companyId));
        }

        FinanceCutoffDependentAcceptancesV1? answer;
        try
        {
            answer = await finance.ReadAsync(companyId, newCutoff, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return AccountingOpeningCutoffDependenceAnswerV1.Unknown;
        }

        var decision = FinanceOpeningCutoffChangeRulesV1.Judge(inForce, newCutoff, answer);
        var mapped = decision.Outcome switch
        {
            FinanceOpeningCutoffChangeOutcomeV1.Allowed => new AccountingOpeningCutoffDependenceAnswerV1(true, 0, null, null),
            FinanceOpeningCutoffChangeOutcomeV1.AdmittedInvoices or FinanceOpeningCutoffChangeOutcomeV1.DatedRecords
                or FinanceOpeningCutoffChangeOutcomeV1.ApprovedOpenings => new AccountingOpeningCutoffDependenceAnswerV1(true,
                    decision.Count, decision.EarliestOn, decision.LatestOn, decision.Code),
            _ => AccountingOpeningCutoffDependenceAnswerV1.Unknown,
        };
        return mapped.IsConsistent && (decision.Outcome == FinanceOpeningCutoffChangeOutcomeV1.Allowed || mapped.Count > 0)
            ? mapped
            : AccountingOpeningCutoffDependenceAnswerV1.Unknown;
    }
}
