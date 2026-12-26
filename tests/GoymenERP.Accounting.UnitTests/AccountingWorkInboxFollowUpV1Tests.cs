using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>WRK-03: the follow-up item is the screen item with only the follow-up kit's notification-safe shaping.</summary>
internal static class AccountingWorkInboxFollowUpAssert
{
    public static void SameAsScreen(WorkInboxSourceResultV1 screen, WorkInboxSourceResultV1 followUp)
    {
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, screen.Outcome);
        Assert.Equal((NativeApprovalQueueOutcomeV1.Found, screen.CompanyId, screen.HasMore),
            (followUp.Outcome, followUp.CompanyId, followUp.HasMore));
        Assert.NotEmpty(screen.Items!);
        Assert.Equal(screen.Items!.Count, followUp.Items!.Count);
        foreach (var (shown, followed) in screen.Items.Zip(followUp.Items))
        {
            var safe = WorkInboxFollowUpKitV1.NotificationSafe(shown);
            Assert.Equal((shown.Module, shown.Kind, shown.ItemId, shown.WaitingSinceUtc, shown.Link, shown.PreparedBy, shown.Scope),
                (followed.Module, followed.Kind, followed.ItemId, followed.WaitingSinceUtc, followed.Link, followed.PreparedBy, followed.Scope));
            Assert.Equal(shown.ExcludedDeciders ?? [], followed.ExcludedDeciders ?? []);
            Assert.Equal(shown.ExcludedDeciders is null, followed.ExcludedDeciders is null);
            Assert.Equal(safe.DocumentLabel, followed.DocumentLabel);
            Assert.Equal(shown.Rules.Select(rule => rule.RuleCode), followed.Rules.Select(rule => rule.RuleCode));
            Assert.All(followed.Rules, rule => Assert.Equal((null, null, null, null), (rule.Threshold, rule.Actual, rule.Deviation, rule.Unit)));
            Assert.Equal(shown.References, followed.References);
        }
    }

    public static async Task DeniedAndUnavailable(Kit kit, IWorkInboxFollowUpSourceV1 source, Guid itemId, DateTimeOffset since)
    {
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await source.ListPendingForFollowUpAsync(Kit.OtherCompany, 10, default)).Outcome);
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.OtherCompany, itemId, since, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.Company, Guid.Empty, since, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.Company, Guid.NewGuid(), since, default));
        await kit.Db.DisposeAsync();
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, (await source.ListPendingForFollowUpAsync(Kit.Company, 10, default)).Outcome);
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.Company, itemId, since, default));
    }
}

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the normal journal drafts, source vouchers, period openings and period
/// reopenings as Work's follow-up cycle reads them, on SYNTHETIC rows: the same items as the screen list, only under the
/// resolved company, and each owner's decision at its own recorded time.
/// </summary>
public sealed class AccountingWorkInboxFollowUpV1Tests
{
    // ---- Normal journal draft ----

    [Fact]
    public async Task Normal_drafts_follow_up_equals_the_screen_list_and_is_company_bound()
    {
        await using var kit = new Kit();
        var older = Draft(Kit.Start, Kit.Maker);
        var newer = Draft(Kit.Start.AddMinutes(5), Kit.Caller);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(newer, older);
            db.CreditMovementProposals.Add(new CreditMovementProposalRow
            {
                Id = newer.SourceId, CompanyId = Kit.Company, MovementId = Guid.NewGuid(), SourceHash = new string('b', 64),
                SourceJson = "{}", MappingStatus = "SENTETIK", WaitingReasonsJson = "[]", ReceivedAtUtc = Kit.Start.ToUniversalTime(),
            });
        });
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([older.Id, newer.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(2, followUp.Items![1].Rules.Count);
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, older.Id, older.PreparedAtUtc);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("approved")]
    [InlineData("awaiting-general-manager")]
    [InlineData("general-manager-approved")]
    [InlineData("general-manager-rejected")]
    [InlineData("awaiting-without-step")]
    [InlineData("rejected-without-step")]
    [InlineData("another-cycle")]
    public async Task A_normal_drafts_decision_is_the_managers_recorded_approval(string scenario)
    {
        await using var kit = new Kit();
        var row = Draft(Kit.Start, Kit.Maker);
        var since = row.PreparedAtUtc;
        var approvedAt = since.AddMinutes(30);
        var managerAt = since.AddMinutes(10);
        AccountingNormalJournalDraftGeneralManagerStepRow? step = null;
        switch (scenario)
        {
            case "approved":
                Approve(row, approvedAt);
                break;
            case "awaiting-general-manager" or "awaiting-without-step":
                row.Status = (int)NormalJournalDraftStatusV1.AwaitingGeneralManager;
                break;
            case "general-manager-approved":
                Approve(row, approvedAt);
                break;
            case "general-manager-rejected" or "rejected-without-step":
                row.Status = (int)NormalJournalDraftStatusV1.Rejected;
                break;
        }

        if (scenario is "awaiting-general-manager" or "general-manager-approved" or "general-manager-rejected")
            step = new AccountingNormalJournalDraftGeneralManagerStepRow
            {
                CompanyId = Kit.Company, DraftId = row.Id, ManagerApprovedBy = Kit.Caller, ManagerApprovedAtUtc = managerAt,
                PeriodId = Guid.NewGuid(), LimitTl = 1000m, LimitVersion = 1, JournalIsTurkishLira = true, TotalDebit = 5000m,
                Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting,
            };
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.Add(row);
            if (step is not null) db.NormalJournalDraftGeneralManagerSteps.Add(step);
        });
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftWorkInboxSourceV1(kit.Db, fence);
        var asked = scenario == "another-cycle" ? since.AddDays(-1) : since;

        var answer = await source.ReadDecisionAsync(Kit.Company, row.Id, asked, default);

        Assert.Equal(scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "approved" => WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
            "awaiting-general-manager" or "general-manager-approved" or "general-manager-rejected" =>
                WorkInboxDecisionAnswerV1.Decided(managerAt, WorkInboxDecisionsV1.Approved),
            "another-cycle" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        }, answer);
        Assert.True(WorkInboxDecisionsV1.IsValid(answer, asked));
    }

    // ---- Source voucher ----

    [Fact]
    public async Task Source_vouchers_follow_up_equals_the_screen_list_without_the_payable_amount()
    {
        await using var kit = new Kit();
        var older = Voucher(Kit.Start, "GIB2026000000017", 1250.5m);
        var newer = Voucher(Kit.Start.AddMinutes(3), null, 99m);
        await kit.SeedAsync(Kit.Company, db => db.SourceDocumentVoucherDrafts.AddRange(newer, older));
        var fence = kit.Fence();
        var source = new AccountingSourceVoucherWorkInboxSourceV1(kit.Db, fence, voucherOwners: new SyntheticVoucherOwner());

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal("1250.5", screen.Items![0].Rules[0].Actual);
        Assert.Null(followUp.Items![0].Rules[0].Actual);
        Assert.Equal("GIB2026000000017", followUp.Items[0].DocumentLabel);
        Assert.Equal(Kit.Maker.ToString("D"), followUp.Items[0].PreparedBy);
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, older.Id, older.CreatedAtUtc);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("approved")]
    [InlineData("invoice-cancelled")]
    [InlineData("voucher-cancelled")]
    [InlineData("approved-without-time")]
    public async Task A_source_vouchers_decision_is_its_recorded_approval_or_an_end_without_decision(string scenario)
    {
        await using var kit = new Kit();
        var row = Voucher(Kit.Start, null, 10m);
        var approvedAt = row.CreatedAtUtc.AddMinutes(40);
        if (scenario is "approved" or "approved-without-time")
        {
            (row.Status, row.ApprovedBy, row.JournalId, row.Version) = (2, Kit.Caller, row.Id, 2);
            row.ApprovedAtUtc = scenario == "approved" ? approvedAt : null;
        }

        if (scenario == "voucher-cancelled") (row.Status, row.Version) = (3, 2);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.SourceDocumentVoucherDrafts.Add(row);
            if (scenario is "invoice-cancelled" or "voucher-cancelled")
                db.SourceInvoiceCancellations.Add(new AccountingSourceInvoiceCancellationRow
                {
                    CompanyId = Kit.Company, CancellationId = Guid.NewGuid(), DocumentKind = row.DocumentKind,
                    SourceDocumentId = row.SourceDocumentId, InvoiceId = row.InvoiceId, FinalizedVersion = 1, CancelledBy = Kit.Maker,
                    CancelledAtUtc = approvedAt, Reason = Kit.SyntheticReason, RequestHash = new string('f', 64),
                    CorrelationId = "SENTETIK-correlation", RecordedAtUtc = approvedAt,
                });
        });
        var fence = kit.Fence();
        var source = new AccountingSourceVoucherWorkInboxSourceV1(kit.Db, fence, voucherOwners: new SyntheticVoucherOwner());

        var answer = await source.ReadDecisionAsync(Kit.Company, row.Id, row.CreatedAtUtc, default);

        Assert.Equal(scenario switch
        {
            "pending" => WorkInboxDecisionAnswerV1.StillPending(),
            "approved" => WorkInboxDecisionAnswerV1.Decided(approvedAt, WorkInboxDecisionsV1.Approved),
            "invoice-cancelled" or "voucher-cancelled" => WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            _ => WorkInboxDecisionAnswerV1.Unavailable(),
        }, answer);
    }

    // ---- Period opening ----

    [Fact]
    public async Task Period_openings_follow_up_equals_the_screen_list_and_the_decision_is_the_recorded_approval()
    {
        await using var kit = new Kit();
        var proposed = AccountingPeriodOpeningWorkInboxSourceV1Tests.Period(new DateOnly(2026, 12, 1), Kit.Start, Kit.Maker);
        var opened = AccountingPeriodOpeningWorkInboxSourceV1Tests.Period(new DateOnly(2026, 11, 1), Kit.Start.AddDays(-3), Kit.Maker,
            AccountingPeriodStatus.Open);
        opened.ApprovedAtUtc = opened.PreparedAtUtc.AddHours(2);
        var broken = AccountingPeriodOpeningWorkInboxSourceV1Tests.Period(new DateOnly(2026, 10, 1), Kit.Start.AddDays(-9), Kit.Maker,
            AccountingPeriodStatus.Open);
        broken.ApprovedAtUtc = null;
        await kit.SeedAsync(Kit.Company, db => db.Periods.AddRange(proposed, opened, broken));
        var fence = kit.Fence();
        var source = new AccountingPeriodOpeningWorkInboxSourceV1(kit.Db, fence);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default),
            await source.ListPendingForFollowUpAsync(Kit.Company, 10, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Kit.Company, proposed.Id, proposed.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(opened.ApprovedAtUtc.Value, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, opened.Id, opened.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Kit.Company, broken.Id, broken.PreparedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, opened.Id, opened.PreparedAtUtc.AddMinutes(-1), default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, proposed.Id, proposed.PreparedAtUtc);
    }

    // ---- Period reopening ----

    [Fact]
    public async Task Period_reopenings_follow_up_equals_the_screen_list_and_the_decision_follows_the_proposal_and_its_close()
    {
        await using var kit = new Kit();
        var (period, close) = Closed(new DateOnly(2026, 10, 1), 3);
        var waiting = Reopening(period, close, Kit.Start);
        var (approvedPeriod, approvedClose) = Closed(new DateOnly(2026, 9, 1), 2);
        var approved = Reopening(approvedPeriod, approvedClose, Kit.Start.AddDays(-1));
        approved.ApprovedBy = Kit.Caller;
        approved.ApprovedAtUtc = approved.ProposedAtUtc.AddMinutes(15);
        var (overtakenPeriod, overtakenClose) = Closed(new DateOnly(2026, 8, 1), 2);
        var overtaken = Reopening(overtakenPeriod, overtakenClose, Kit.Start.AddDays(-2));
        overtakenClose.ReopeningId = Guid.NewGuid();
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.Periods.AddRange(period, approvedPeriod, overtakenPeriod);
            db.PeriodClosures.AddRange(close, approvedClose, overtakenClose);
            db.PeriodReopenings.AddRange(waiting, approved, overtaken);
        });
        var fence = kit.Fence();
        var source = new AccountingPeriodReopeningWorkInboxSourceV1(kit.Db, fence);

        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);
        AccountingWorkInboxFollowUpAssert.SameAsScreen(await source.ListPendingAsync(Kit.Context(), 10, default), followUp);
        Assert.Equal([waiting.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Kit.Company, waiting.Id, waiting.ProposedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(approved.ApprovedAtUtc.Value, WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Kit.Company, approved.Id, approved.ProposedAtUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Kit.Company, overtaken.Id, overtaken.ProposedAtUtc, default));
        await AccountingWorkInboxFollowUpAssert.DeniedAndUnavailable(kit, source, waiting.Id, waiting.ProposedAtUtc);
    }

    private static void Approve(NormalJournalDraftRow row, DateTimeOffset at)
    {
        row.Status = (int)NormalJournalDraftStatusV1.Approved;
        row.ApprovedByUserId = Kit.Caller;
        row.ApprovedAtUtc = at;
        row.PostedJournalId = row.Id;
        row.Version = 2;
    }

    private static NormalJournalDraftRow Draft(DateTimeOffset at, Guid preparedBy) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Kit.Company, Status = (int)NormalJournalDraftStatusV1.Draft, Version = 1,
        ContentHash = new string('c', 64), PreparedByUserId = preparedBy, PreparedAtUtc = at.ToUniversalTime(),
        Consumer = "SENTETIK-consumer", MessageId = "SENTETIK-" + Guid.NewGuid().ToString("N"), SourceId = Guid.NewGuid(),
        PostingPurpose = "SENTETIK-purpose", PostingRuleVersion = "1", CurrencyId = Guid.NewGuid(),
        TransactionDate = new DateOnly(2026, 11, 20), AccountingDate = new DateOnly(2026, 11, 20), RecordedAtUtc = at.ToUniversalTime(),
        AccountPlanSourceVersion = "SENTETIK-plan", AccountPlanSourceSha256 = new string('d', 64), AccountPlanApprovedByUserId = Kit.Maker,
        AccountPlanApprovedAtUtc = at.ToUniversalTime(), PostingRuleApprovedByUserId = Kit.Maker, PostingRuleApprovedAtUtc = at.ToUniversalTime(),
        CreatedAtUtc = at.ToUniversalTime(), UpdatedAtUtc = at.ToUniversalTime(),
    };

    private static AccountingSourceDocumentVoucherDraftRow Voucher(DateTimeOffset createdAt, string? invoiceNumber, decimal payable) => new()
    {
        CompanyId = Kit.Company, Id = Guid.NewGuid(), DocumentKind = "sales-invoice", SourceDocumentId = Guid.NewGuid(),
        InvoiceId = Guid.NewGuid(), FinalizedVersion = 1, SourceActorId = Kit.Maker, PartyId = Guid.NewGuid(), CurrencyId = Guid.NewGuid(),
        DocumentDate = new DateOnly(2026, 11, 20), MappingVersion = 1, Status = 1, OfficialInvoiceNo = invoiceNumber,
        DocumentNet = payable, DocumentPayable = payable, FunctionalNet = payable, FunctionalPayable = payable, Version = 1,
        CreatedAtUtc = createdAt.ToUniversalTime(), UpdatedAtUtc = createdAt.ToUniversalTime(),
    };

    private static (PeriodRow Period, AccountingPeriodClosureRow Close) Closed(DateOnly startsOn, long version)
    {
        var period = AccountingPeriodOpeningWorkInboxSourceV1Tests.Period(startsOn, Kit.Start.AddDays(-30), Kit.Maker,
            AccountingPeriodStatus.Closed, null, version);
        return (period, new AccountingPeriodClosureRow
        {
            Id = Guid.NewGuid(), CompanyId = period.CompanyId, PeriodId = period.Id, ClosedPeriodVersion = version,
            TargetPeriodId = Guid.NewGuid(), CarryVoucherId = Guid.NewGuid(), SourceHash = new string('a', 64), LineCount = 1,
            ClosedBy = Kit.Maker, ClosedAtUtc = Kit.Start.AddDays(-2).ToUniversalTime(), Version = 1,
        });
    }

    private static AccountingPeriodReopeningRow Reopening(PeriodRow period, AccountingPeriodClosureRow close, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), CompanyId = period.CompanyId, PeriodId = period.Id, ClosureId = close.Id,
        ClosedPeriodVersion = close.ClosedPeriodVersion, ProposedBy = Kit.Maker, ProposedAtUtc = at.ToUniversalTime(),
        Reason = Kit.SyntheticReason, Version = 1,
    };
}
