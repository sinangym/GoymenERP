using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingPostingAccountMappingStoreV1 : IFinanceNormalJournalAccountReaderV1, IAccountingFinanceDocumentAccountReaderV1
{
    /// <summary>
    /// AG-078: the accounts of the active version for exactly these questions. Every selector must be equal, a missing one included: a row
    /// of another cash account, another expense item or a general row never answers.
    /// </summary>
    public async Task<FinanceNormalJournalAccountsV1?> ReadAsync(Guid companyId, DateOnly businessDate,
        IReadOnlyList<FinanceNormalJournalAccountQuestionV1> questions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(questions);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId || businessDate == default)
        {
            return null;
        }

        var active = await dbContext.PostingAccountMappingVersions.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Status == Active, cancellationToken);
        if (active is not { ActivatedByUserId: { } activatedBy, ActivatedAtUtc: { } activatedAt } || businessDate < active.EffectiveFrom)
        {
            return null;
        }

        var purposes = questions.Select(question => question.Purpose).Distinct().ToArray();
        var rows = await dbContext.PostingAccountMappingRows.AsNoTracking()
            .Where(row => row.MappingVersion == active.MappingVersion && purposes.Contains(row.Purpose))
            .ToListAsync(cancellationToken);
        var plan = await ActivePlanAsync(cancellationToken);
        if (plan is null || !companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            return null;
        }

        return new FinanceNormalJournalAccountsV1(plan, active.MappingVersion, activatedBy, activatedAt,
            [.. questions.Select(question => rows.SingleOrDefault(row => Answers(row, question)) is { } row
                ? new AccountRef(companyId, row.AccountId) : (AccountRef?)null)]);
    }

    public async Task<AccountingFinanceAccountAnswerV1?> ReadAccountsAsync(Guid companyId, DateOnly businessDate,
        IReadOnlyList<AccountingFinanceAccountQuestionV1> questions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(questions);
        var answer = await ReadAsync(companyId, businessDate, [.. questions.Select(question => new FinanceNormalJournalAccountQuestionV1(
            question.MappingKey, PostingSide.Debit, question.Purpose, question.MappingKey, question.TreasuryAccountId,
            LinePurpose: question.LinePurpose))], cancellationToken);
        return answer is null ? null : new(answer.MappingVersion, [.. answer.Accounts.Select(account =>
            account is { } known && answer.Mirror.Lookup(known) is not null ? known.AccountId : (Guid?)null)]);
    }

    private static bool Answers(AccountingPostingAccountMappingEntryRow row, FinanceNormalJournalAccountQuestionV1 question) =>
        string.Equals(row.Purpose, question.Purpose, StringComparison.Ordinal)
        && string.Equals(row.MappingKey, question.MappingKey, StringComparison.Ordinal)
        && string.Equals(row.LinePurpose, question.LinePurpose, StringComparison.Ordinal)
        && row.TreasuryAccountId == question.TreasuryAccountId
        && row.ExpenseItemId == question.ExpenseItemId
        && row.CostCenterDepartmentId == question.CostCenterDepartmentId
        && row.ItemType is null && row.IsExport is null && row.VatRateCode is null;
}
