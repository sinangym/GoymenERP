using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// AG-078 / S9p: a taken back Finance movement stops waiting once its own reversal journal is posted, in every reader of the
/// waiting admissions: the source voucher list, the retry list and the single retry read. A reversal not yet posted (pending,
/// waiting for the General Manager, rejected) or not received keeps the row waiting. SENTETIK facts.
/// </summary>
public sealed class AccountingWaitingAdmissionsV1Tests
{
    private static readonly Guid Company = Guid.Parse("a0000000-0000-4000-8000-0000000079b1");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Only_a_reversal_pending_row_whose_reversal_journal_is_posted_leaves_every_waiting_reader()
    {
        var company = new CompanyContext();
        company.Set(Company);
        await using var db = Db(company);
        var posted = Seed(db, 1, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, AccountingJournalReversalProposalStatusV1.Approved, true);
        var pending = Seed(db, 2, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, AccountingJournalReversalProposalStatusV1.Pending, false);
        var awaitingGm = Seed(db, 3, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending,
            AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, false);
        var rejected = Seed(db, 4, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, AccountingJournalReversalProposalStatusV1.Rejected, false);
        var notReceived = Seed(db, 5, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, null, false);
        // Another reason keeps waiting even when a posted reversal names the same movement.
        var otherReason = Seed(db, 6, AccountingSourceDocumentAdmissionReasonsV1.PostingRulePending, AccountingJournalReversalProposalStatusV1.Approved, true);
        // A posted reversal of another version of the movement does not close this row.
        var otherVersion = Seed(db, 7, AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending, AccountingJournalReversalProposalStatusV1.Approved, true,
            reversalVersion: 2);
        await db.SaveChangesAsync();
        Guid[] expected = [pending.SourceDocumentId, awaitingGm.SourceDocumentId, rejected.SourceDocumentId, notReceived.SourceDocumentId,
            otherReason.SourceDocumentId, otherVersion.SourceDocumentId];

        var admissions = new AccountingSourceDocumentAdmissionStoreV1(db, company, null!, TimeProvider.System);
        var vouchers = new AccountingSourceVoucherStoreV1(db, null!, company, null!, null!, null!, TimeProvider.System);

        Assert.Equal(expected, await admissions.ListAsync());
        Assert.Equal(expected, (await vouchers.ListWaitingAsync()).Select(x => x.SourceDocumentId));
        Assert.Equal(expected, await db.SourceDocumentAdmissions.AsNoTracking()
            .Where(x => x.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting)
            .WithoutPostedFinanceReversal(db, Company).OrderBy(x => x.FirstAttemptedAtUtc).Select(x => x.SourceDocumentId).ToListAsync());
        Assert.Null(await admissions.ReadHeldRequestAsync(posted.SourceDocumentId));
        Assert.Equal("{}", await admissions.ReadHeldRequestAsync(awaitingGm.SourceDocumentId));
        // The closed row itself is untouched: still Waiting with its first attempt.
        var stored = await db.SourceDocumentAdmissions.AsNoTracking().SingleAsync(x => x.SourceDocumentId == posted.SourceDocumentId);
        Assert.Equal((1, 1, 1L), (stored.Status, stored.AttemptCount, stored.Version));
    }

    private static AccountingSourceDocumentAdmissionRow Seed(AccountingDbContext db, int order, string reason,
        AccountingJournalReversalProposalStatusV1? proposalStatus, bool journal, long reversalVersion = 1)
    {
        var movement = Guid.NewGuid();
        var row = new AccountingSourceDocumentAdmissionRow
        {
            CompanyId = Company, SourceDocumentId = Guid.NewGuid(), DocumentKind = AccountingSourceDocumentKindsV1.PartyCashReceipt,
            InvoiceId = movement, FinalizedVersion = 1, IdempotencyKeyHash = new string((char)('A' + order), 64), RequestHash = new string('B', 64),
            SourceActorId = Guid.NewGuid(), Status = (int)AccountingSourceDocumentAdmissionStatusV1.Waiting, ReasonCode = reason,
            AttemptCount = 1, FirstAttemptedAtUtc = Now.AddMinutes(order), LastAttemptedAtUtc = Now.AddMinutes(order), CorrelationId = "c",
            Version = 1, CreatedAtUtc = Now, UpdatedAtUtc = Now, RequestJson = "{}",
        };
        db.SourceDocumentAdmissions.Add(row);
        if (proposalStatus is not { } status) return row;
        var proposal = Guid.NewGuid();
        db.FinanceRejectionReversals.Add(new AccountingFinanceRejectionReversalRow
        {
            CompanyId = Company, EventId = Guid.NewGuid(), SourceKind = AccountingSourceDocumentKindsV1.PartyCashReceipt, SourceId = Guid.NewGuid(),
            RejectedBy = Guid.NewGuid(), RecordedBy = Guid.NewGuid(), RejectedAtUtc = Now, ReversalOn = new DateOnly(2026, 12, 23),
            Reason = "r", RequestHash = new string('C', 64), CorrelationId = "c", ReceivedAtUtc = Now, Status = 1, ProposalId = proposal,
            UpdatedAtUtc = Now, ReversalSourceId = movement, ReversalSourceVersion = reversalVersion, OriginalSourceVersion = 1,
        });
        db.JournalReversalProposals.Add(new AccountingJournalReversalProposalRow
        {
            Id = proposal, CompanyId = Company, SourceJournalId = Guid.NewGuid(), ReversalJournalId = journal ? Guid.NewGuid() : null,
            PeriodId = Guid.NewGuid(), TransactionDate = new DateOnly(2026, 12, 23), AccountingDate = new DateOnly(2026, 12, 23),
            Reason = "r", ProposedByUserId = Guid.NewGuid(), ProposedAtUtc = Now, Status = (int)status, Version = 1,
        });
        return row;
    }

    private static AccountingDbContext Db(CompanyContext company) =>
        new(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning, CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options, company);
}
