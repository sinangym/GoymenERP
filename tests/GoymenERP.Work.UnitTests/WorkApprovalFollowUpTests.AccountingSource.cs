using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.ApprovalFollowUp;
using GoymenERP.Modules.Work.Infrastructure.ApprovalRules;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Work.UnitTests;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D34, ROL-D3): the follow-up cycle follows an Accounting-shaped follow-up source (a journal reversal
/// proposal listed through <see cref="WorkInboxFollowUpKitV1"/>, with a Finance person among the owner's excluded deciders and
/// a rule that carries amounts). When every company-wide approver is the maker or excluded the cycle is a "sahipsiz onay" for
/// the escalation holders, the excluded person is never told, and nothing the follow-up keeps or notifies carries an amount.
/// </summary>
public sealed partial class WorkApprovalFollowUpTests
{
    private const string AccountingKind = "accounting.journal-reversal.v1";
    private const string AccountingApprove = "accounting.journal.reverse.approve";

    [Fact]
    public async Task An_accounting_shaped_source_without_an_eligible_approver_is_orphaned_to_the_escalation_holders_without_amounts()
    {
        var harness = new AccountingHarness();
        harness.Holders.Approvers = [Holder(Maker), Holder(FinancePerson), Holder(ScopedApprover, companyWide: false)];
        harness.Holders.Escalation = [Holder(Escalator), Holder(FinancePerson), Holder(Maker)];
        harness.Time.Now = Waiting.AddMinutes(5);

        var cycle = await harness.RunAsync();

        Assert.Equal((1, 0, 0, 1, 1), (cycle.KindsFollowed, cycle.KindsUnavailable, cycle.Waiting, cycle.Orphaned, cycle.Notifications));
        await using var database = harness.Database();
        var orphaned = Assert.Single(await database.ApprovalFollowUps.ToListAsync());
        Assert.Equal(((int)WorkApprovalFollowUpStepV1.Orphaned, AccountingKind, harness.ItemId, 1),
            (orphaned.Step, orphaned.Kind, orphaned.ItemId, orphaned.RecipientCount));
        // The owner's label carried an amount: the follow-up keeps the record's short reference instead.
        Assert.Equal(harness.ItemId.ToString("D")[..8], orphaned.DocumentLabel);
        Assert.DoesNotContain("1.250", orphaned.DocumentLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("1250", orphaned.DocumentLabel, StringComparison.Ordinal);
        var notification = Assert.Single(await database.InboxNotifications.ToListAsync());
        Assert.Equal((Escalator, (int)WorkInboxNotificationKindV1.ApprovalOrphaned, orphaned.Id),
            (notification.RecipientUserId, notification.Kind, notification.SourceId));
        Assert.Null(notification.ReasonText);
        Assert.DoesNotContain(await database.InboxNotifications.ToListAsync(), row => row.RecipientUserId == FinancePerson);
    }

    [Fact]
    public async Task An_accounting_shaped_source_tells_the_eligible_approver_but_never_the_excluded_finance_person()
    {
        var harness = new AccountingHarness();
        harness.Holders.Approvers = [Holder(Maker), Holder(Approver), Holder(FinancePerson)];
        harness.Holders.Escalation = [Holder(Escalator), Holder(FinancePerson)];
        harness.Time.Now = Waiting.AddMinutes(5);

        var cycle = await harness.RunAsync();

        Assert.Equal((1, 1, 0), (cycle.KindsFollowed, cycle.Waiting, cycle.Orphaned));
        await using var database = harness.Database();
        var notification = Assert.Single(await database.InboxNotifications.ToListAsync());
        Assert.Equal((Approver, (int)WorkInboxNotificationKindV1.ApprovalWaiting), (notification.RecipientUserId, notification.Kind));

        // The manager's decision ends the cycle at the owner's recorded time.
        harness.Source.Pending = false;
        harness.Source.Decision = WorkInboxDecisionFactV1.Decided(Company, harness.ItemId, Waiting, Waiting.AddMinutes(50),
            WorkInboxDecisionsV1.Approved);
        harness.Time.Now = Waiting.AddHours(1);
        var decided = await harness.RunAsync();
        Assert.Equal(1, decided.DecisionsRecorded);
        await using var read = harness.Database();
        var event_ = Assert.Single(await read.ApprovalInboxEvents.Where(row => row.EventType == (int)WorkApprovalInboxEventTypeV1.Decided).ToListAsync());
        Assert.Equal(Waiting.AddMinutes(50), event_.OccurredAtUtc);
    }

    private sealed class AccountingHarness
    {
        private readonly string name = Guid.NewGuid().ToString("N");

        public AccountingHarness()
        {
            Source = new AccountingShapedSource(ItemId);
        }

        public Guid ItemId { get; } = Guid.NewGuid();
        public AccountingShapedSource Source { get; }
        public AccountingHolders Holders { get; } = new();
        public FakeTiming Timing { get; } = new();
        public MutableTime Time { get; } = new();

        public WorkDbContext Database()
        {
            var company = new CompanyContext();
            company.Set(Company);
            return new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseInMemoryDatabase(name).Options, company);
        }

        public async Task<WorkApprovalFollowUpCycleV1> RunAsync()
        {
            var company = new CompanyContext();
            company.Set(Company);
            await using var database = Database();
            await using var measurementsDb = Database();
            await using var rulesDb = Database();
            var maintenance = new WorkApprovalFollowUpMaintenanceV1(database, company, [Source], new WorkApprovalRuleReaderV1(rulesDb),
                new WorkApprovalInboxMeasurementStoreV1(measurementsDb, company, Time), Timing, Holders,
                new SystemWorkBusinessTimeZoneSourceV1(), Time, NullLogger<WorkApprovalFollowUpMaintenanceV1>.Instance);
            return await maintenance.RunCycleAsync();
        }
    }

    /// <summary>A journal reversal proposal as Accounting lists it: the proposer is the maker, a Finance person is excluded.</summary>
    private sealed class AccountingShapedSource(Guid itemId) : IWorkInboxFollowUpSourceV1
    {
        public string Module => "accounting";
        public string Kind => AccountingKind;
        public string ApproverPermission => AccountingApprove;
        public bool Pending { get; set; } = true;
        public WorkInboxDecisionFactV1? Decision { get; set; }

        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The follow-up never asks as a person.");

        public Task<WorkInboxSourceResultV1> ListPendingForFollowUpAsync(Guid companyId, int maxCount, CancellationToken cancellationToken) =>
            WorkInboxFollowUpKitV1.ListAsync(companyId, maxCount, id => id == Company,
                _ => Task.FromResult<IReadOnlyList<Guid>>(Pending ? [itemId] : []),
                rows => WorkInboxFollowUpKitV1.Page(rows, maxCount, id => new WorkInboxItemV1("accounting", AccountingKind, id,
                    "SENTETIK ters kayit 1.250,00 TL", Waiting, "/onaylarim/accounting.journal-reversal.v1/" + id.ToString("D"),
                    Maker.ToString("D"),
                    [new WorkApprovalRuleResultV1("accounting.journal-reversal-approval-required", "1000", "1250", "250", "TRY")],
                    [new WorkApprovalReferenceV1("journal", id.ToString("D")[..8], Guid.NewGuid(), null)],
                    [FinancePerson.ToString("D")])),
                cancellationToken);

        public Task<WorkInboxDecisionAnswerV1> ReadDecisionAsync(Guid companyId, Guid itemId, DateTimeOffset waitingSinceUtc,
            CancellationToken cancellationToken) =>
            WorkInboxFollowUpKitV1.ReadDecisionAsync(companyId, itemId, waitingSinceUtc, id => id == Company,
                _ => Task.FromResult<WorkInboxDecisionFactV1?>(Decision ?? WorkInboxDecisionFactV1.Pending(Company, itemId, Waiting)),
                cancellationToken);
    }

    private sealed class AccountingHolders : IWorkPermissionHolderDirectoryV1
    {
        public IReadOnlyList<WorkPermissionHolderV1> Approvers { get; set; } = [];
        public IReadOnlyList<WorkPermissionHolderV1> Escalation { get; set; } = [];

        public Task<WorkPermissionHoldersV1> ListHoldersAsync(Guid companyId, string permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(companyId != Company
                ? WorkPermissionHoldersV1.Unavailable
                : new WorkPermissionHoldersV1(true, permission == WorkPermissionManifestV1.ApprovalsEscalate ? Escalation
                    : permission == AccountingApprove ? Approvers : []));
    }
}
