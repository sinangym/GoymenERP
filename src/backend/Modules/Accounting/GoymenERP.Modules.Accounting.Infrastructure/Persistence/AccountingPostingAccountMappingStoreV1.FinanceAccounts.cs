using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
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
        var closed = await ClosedAccountsAsync(dbContext, [.. rows.Select(row => row.AccountId)], cancellationToken);
        var plan = await ActivePlanAsync(cancellationToken);
        if (plan is null || !companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            return null;
        }

        return new FinanceNormalJournalAccountsV1(plan, active.MappingVersion, activatedBy, activatedAt,
            [.. questions.Select(question => rows.SingleOrDefault(row => Answers(row, question)) is { } row && !closed.Contains(row.AccountId)
                ? new AccountRef(companyId, row.AccountId) : (AccountRef?)null)]);
    }

    public async Task<AccountingFinanceAccountAnswerV1?> ReadAccountsAsync(Guid companyId, DateOnly businessDate,
        IReadOnlyList<AccountingFinanceAccountQuestionV1> questions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(questions);
        var answer = await ReadAsync(companyId, businessDate, [.. questions.Select(question => new FinanceNormalJournalAccountQuestionV1(
            question.MappingKey, PostingSide.Debit, question.Purpose, question.MappingKey, question.TreasuryAccountId,
            question.ExpenseItemId, question.CostCenterDepartmentId, question.LinePurpose))], cancellationToken);
        return answer is null ? null : new AccountingFinanceAccountAnswerV1(answer.MappingVersion, [.. answer.Accounts.Select(account =>
            account is { } known && answer.Mirror.Lookup(known) is not null ? known.AccountId : (Guid?)null)]);
    }

    public async Task<bool> HasAdvanceVoucherAsync(Guid companyId, AccountingAdvanceSourceV1 source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return false;
        }

        // Another movement (an instrument, a bank receipt) has no advance part on its voucher yet, so its allocation stays visible and waits.
        return source.Kind == "opening-advance" || source.Kind is "payment" or "receipt"
            && await dbContext.SourceDocumentVoucherDrafts.AsNoTracking().AnyAsync(draft => draft.InvoiceId == source.Id
                && (draft.DocumentKind == AccountingSourceDocumentKindsV1.PartyPayment || draft.DocumentKind == AccountingSourceDocumentKindsV1.PartyCashReceipt)
                && draft.Status != AccountingSourceVoucherDraftStatusV1.Closed && draft.AdvanceAmount > 0m, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountingPostedExpenseLineV1>?> ReadPostedExpenseAsync(Guid companyId, Guid paymentId, CancellationToken cancellationToken)
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId) return null;
        return await ReadStandingExpenseAsync(dbContext, paymentId, cancellationToken);
    }

    /// <summary>Read once to prepare the receivable and again, inside its transaction, to approve it.</summary>
    internal static async Task<IReadOnlyList<AccountingPostedExpenseLineV1>?> ReadStandingExpenseAsync(AccountingDbContext dbContext, Guid paymentId,
        CancellationToken cancellationToken)
    {
        var posted = (await dbContext.SourceDocumentVoucherDrafts.AsNoTracking().Where(draft => draft.InvoiceId == paymentId
                && draft.DocumentKind == AccountingSourceDocumentKindsV1.ExpenseClaimPayment && draft.Status == AccountingSourceVoucherDraftStatusV1.Posted && draft.JournalId != null)
            .Select(draft => new { draft.Id, JournalId = draft.JournalId!.Value, Normal = false }).ToListAsync(cancellationToken))
            // A single expense payment is booked by a person from Finance's source list, as a normal draft.
            .Concat(await ExpensePaymentDrafts(dbContext).Where(draft => draft.SourceId == paymentId && draft.PostedJournalId != null)
                .Select(draft => new { draft.Id, JournalId = draft.PostedJournalId!.Value, Normal = true }).ToListAsync(cancellationToken)).ToArray();
        var journals = posted.Select(draft => draft.JournalId).ToArray();
        // A voucher that was or is being reversed has no expense left to close.
        var undone = await dbContext.JournalReversalProposals.AsNoTracking().Where(proposal => journals.Contains(proposal.SourceJournalId)
                && (proposal.Status == (int)AccountingJournalReversalProposalStatusV1.Pending || proposal.Status == (int)AccountingJournalReversalProposalStatusV1.Approved
                    || proposal.Status == (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager))
            .Select(proposal => proposal.SourceJournalId).ToListAsync(cancellationToken);
        undone.AddRange(await dbContext.Journals.AsNoTracking().Where(journal => journal.LinkedJournalId != null && journals.Contains(journal.LinkedJournalId.Value)
            && journal.Kind == (int)JournalKind.Reversal).Select(journal => journal.LinkedJournalId!.Value).ToListAsync(cancellationToken));
        // Two standing vouchers of one payment are not chosen between: the receivable waits until one is left.
        if (posted.Where(draft => !undone.Contains(draft.JournalId)).ToArray() is not [var voucher]) return null;
        if (voucher.Normal)
        {
            // A package names its keys freely and longer than a voucher line may, so the line carries one fixed key; side, account and amount are the booked ones.
            return await dbContext.NormalJournalDraftLines.AsNoTracking().Where(line => line.DraftId == voucher.Id).OrderBy(line => line.LineNumber)
                .Select(line => new AccountingPostedExpenseLineV1(AccountingRejectedExpenseReceivableV1.PostedLineKey, line.Side, line.AccountId, line.Amount))
                .ToListAsync(cancellationToken);
        }

        return await dbContext.SourceDocumentVoucherDraftLines.AsNoTracking().Where(line => line.DraftId == voucher.Id).OrderBy(line => line.LineNumber)
            .Select(line => new AccountingPostedExpenseLineV1(line.MappingKey, line.Side, line.AccountId, line.Amount)).ToListAsync(cancellationToken);
    }

    /// <summary>The normal drafts whose source is a recorded single expense payment, by Finance's own event and not by a free purpose text.</summary>
    internal static IQueryable<NormalJournalDraftRow> ExpensePaymentDrafts(AccountingDbContext dbContext) =>
        dbContext.NormalJournalDrafts.AsNoTracking().Where(draft => dbContext.FinanceJournalSources.Any(source =>
            source.SourceId == draft.SourceId && source.SourceKind == NormalJournalSourceKindsV1.RecordedExpensePayment));

    private static bool Answers(AccountingPostingAccountMappingEntryRow row, FinanceNormalJournalAccountQuestionV1 question) =>
        // KIM-D152: a product's stock account has one reader, which asks the product rule first.
        question.Purpose != AccountingPostingAccountMappingPurposesV1.ProductStock
        && string.Equals(row.Purpose, question.Purpose, StringComparison.Ordinal)
        && string.Equals(row.MappingKey, question.MappingKey, StringComparison.Ordinal)
        && string.Equals(row.LinePurpose, question.LinePurpose, StringComparison.Ordinal)
        && row.TreasuryAccountId == question.TreasuryAccountId
        && row.ExpenseItemId == question.ExpenseItemId
        && row.CostCenterDepartmentId == question.CostCenterDepartmentId
        && row.ItemType is null && row.IsExport is null && row.VatRateCode is null;
}
