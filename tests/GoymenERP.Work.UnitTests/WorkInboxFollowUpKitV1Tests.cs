using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Work.UnitTests;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the module-independent follow-up kit every owner's follow-up source
/// uses — company check before and after the read, oldest-first paging with a fail-closed row rule, the owner's decision
/// fact as a valid answer, and notification-safe items. SENTETIK data only.
/// </summary>
public sealed class WorkInboxFollowUpKitV1Tests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000000b3");
    private static readonly Guid Other = Guid.Parse("bbbbbbbb-0000-4000-8000-0000000000b3");
    private static readonly Guid Maker = Guid.Parse("10000000-0000-4000-8000-000000000011");
    private static readonly Guid Excluded = Guid.Parse("10000000-0000-4000-8000-000000000012");
    private static readonly DateTimeOffset Since = new(2026, 12, 1, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_list_checks_the_company_before_and_after_the_read_and_a_read_failure_is_unavailable()
    {
        var reads = 0;
        var before = await WorkInboxFollowUpKitV1.ListAsync(Company, 5, _ => false,
            _ => { reads++; return Task.FromResult(Rows(1)); }, rows => WorkInboxFollowUpKitV1.Page(rows, 5, Item), CancellationToken.None);
        Assert.Equal((NativeApprovalQueueOutcomeV1.Denied, 0), (before.Outcome, reads));

        var answers = new Queue<bool>([true, false]);
        var after = await WorkInboxFollowUpKitV1.ListAsync(Company, 5, _ => answers.Dequeue(),
            _ => Task.FromResult(Rows(1)), rows => WorkInboxFollowUpKitV1.Page(rows, 5, Item), CancellationToken.None);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, after.Outcome);
        Assert.Null(after.Items);

        var failed = await WorkInboxFollowUpKitV1.ListAsync<IReadOnlyList<Row>>(Company, 5, id => id == Company,
            _ => throw new InvalidOperationException("SENTETIK owner failure"), rows => WorkInboxFollowUpKitV1.Page(rows, 5, Item),
            CancellationToken.None);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, failed.Outcome);

        var empty = await WorkInboxFollowUpKitV1.ListAsync(Guid.Empty, 5, _ => true,
            _ => Task.FromResult(Rows(1)), rows => WorkInboxFollowUpKitV1.Page(rows, 5, Item), CancellationToken.None);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, empty.Outcome);

        using var cancelled = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkInboxFollowUpKitV1.ListAsync(Company, 5, _ => true,
            _ => { cancelled.Cancel(); return Task.FromResult(Rows(1)); }, rows => WorkInboxFollowUpKitV1.Page(rows, 5, Item),
            cancelled.Token));
    }

    [Fact]
    public async Task Paging_reads_one_more_row_for_has_more_and_an_invalid_identity_or_company_row_makes_the_page_unavailable()
    {
        var page = await WorkInboxFollowUpKitV1.ListAsync(Company, 2, id => id == Company,
            _ => Task.FromResult(Rows(3)), rows => WorkInboxFollowUpKitV1.Page(rows, 2, Item), CancellationToken.None);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, page.Outcome);
        Assert.Equal(Company, page.CompanyId);
        Assert.True(page.HasMore);
        Assert.Equal(2, page.Items!.Count);
        Assert.True(page.Items[0].WaitingSinceUtc <= page.Items[1].WaitingSinceUtc);

        var exact = WorkInboxFollowUpKitV1.Page(Rows(2), 2, Item);
        Assert.False(exact.HasMore);

        var broken = Rows(2).Append(new Row(Guid.Empty, Company, Since)).ToArray();
        Assert.Null(WorkInboxFollowUpKitV1.Page(broken, 5, Item).Items);
        var otherCompany = Rows(2).Append(new Row(Guid.NewGuid(), Other, Since)).ToArray();
        Assert.Null(WorkInboxFollowUpKitV1.Page(otherCompany, 5, Company, row => row.Company, Item).Items);
        Assert.Equal(2, WorkInboxFollowUpKitV1.Page(Rows(2), 5, Company, row => row.Company, Item).Items!.Count);
        // A row past the page is only "has more": its validity does not matter.
        Assert.True(WorkInboxFollowUpKitV1.Page(broken, 2, Item).HasMore);

        var unreadable = await WorkInboxFollowUpKitV1.ListAsync(Company, 5, id => id == Company,
            _ => Task.FromResult<IReadOnlyList<Row>>(broken), rows => WorkInboxFollowUpKitV1.Page(rows, 5, Item), CancellationToken.None);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Unavailable, unreadable.Outcome);
    }

    [Fact]
    public void A_decision_fact_becomes_a_valid_answer_and_anything_inconsistent_is_unavailable()
    {
        var item = Guid.NewGuid();
        var decidedAt = Since.AddMinutes(42);
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(),
            WorkInboxFollowUpKitV1.Answer(Company, item, Since, WorkInboxDecisionFactV1.Pending(Company, item, Since)));
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(decidedAt, WorkInboxDecisionsV1.Rejected),
            WorkInboxFollowUpKitV1.Answer(Company, item, Since,
                WorkInboxDecisionFactV1.Decided(Company, item, Since, decidedAt.ToOffset(TimeSpan.FromHours(3)), WorkInboxDecisionsV1.Rejected)));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            WorkInboxFollowUpKitV1.Answer(Company, item, Since, WorkInboxDecisionFactV1.Ended(Company, item, Since)));
        // The record's current cycle began at another time: the asked cycle ended without a recorded decision.
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            WorkInboxFollowUpKitV1.Answer(Company, item, Since, WorkInboxDecisionFactV1.Pending(Company, item, Since.AddDays(1))));

        var unavailable = WorkInboxDecisionAnswerV1.Unavailable();
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since, null));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since, WorkInboxDecisionFactV1.Pending(Other, item, Since)));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since, WorkInboxDecisionFactV1.Pending(Company, Guid.NewGuid(), Since)));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, Guid.Empty, Since, WorkInboxDecisionFactV1.Pending(Company, Guid.Empty, Since)));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since,
            WorkInboxDecisionFactV1.Decided(Company, item, Since, Since.AddMinutes(-1), WorkInboxDecisionsV1.Approved)));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since,
            WorkInboxDecisionFactV1.Decided(Company, item, Since, decidedAt, "posted")));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since,
            new WorkInboxDecisionFactV1(Company, item, Since, true, decidedAt, WorkInboxDecisionsV1.Approved)));
        Assert.Equal(unavailable, WorkInboxFollowUpKitV1.Answer(Company, item, Since,
            new WorkInboxDecisionFactV1(Company, item, Since, false, decidedAt, null)));
    }

    [Fact]
    public async Task The_decision_read_checks_the_company_and_a_read_failure_or_empty_item_is_unavailable()
    {
        var item = Guid.NewGuid();
        var decided = await WorkInboxFollowUpKitV1.ReadDecisionAsync(Company, item, Since, id => id == Company,
            _ => Task.FromResult<WorkInboxDecisionFactV1?>(
                WorkInboxDecisionFactV1.Decided(Company, item, Since, Since.AddHours(1), WorkInboxDecisionsV1.Approved)),
            CancellationToken.None);
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(Since.AddHours(1), WorkInboxDecisionsV1.Approved), decided);
        Assert.True(WorkInboxDecisionsV1.IsValid(decided, Since));

        var unavailable = WorkInboxDecisionAnswerV1.Unavailable();
        var reads = 0;
        Assert.Equal(unavailable, await WorkInboxFollowUpKitV1.ReadDecisionAsync(Other, item, Since, id => id == Company,
            _ => { reads++; return Task.FromResult<WorkInboxDecisionFactV1?>(null); }, CancellationToken.None));
        Assert.Equal(unavailable, await WorkInboxFollowUpKitV1.ReadDecisionAsync(Company, Guid.Empty, Since, id => id == Company,
            _ => { reads++; return Task.FromResult<WorkInboxDecisionFactV1?>(null); }, CancellationToken.None));
        Assert.Equal(0, reads);
        Assert.Equal(unavailable, await WorkInboxFollowUpKitV1.ReadDecisionAsync(Company, item, Since, id => id == Company,
            _ => throw new InvalidOperationException("SENTETIK owner failure"), CancellationToken.None));
        var answers = new Queue<bool>([true, false]);
        Assert.Equal(unavailable, await WorkInboxFollowUpKitV1.ReadDecisionAsync(Company, item, Since, _ => answers.Dequeue(),
            _ => Task.FromResult<WorkInboxDecisionFactV1?>(WorkInboxDecisionFactV1.Pending(Company, item, Since)), CancellationToken.None));
    }

    [Fact]
    public void A_follow_up_item_keeps_rule_names_only_and_downgrades_an_amount_label_but_keeps_maker_exclusions_and_scope()
    {
        var id = Guid.Parse("c0ffee00-1234-4000-8000-0000000000b3");
        var scope = new WorkInboxItemScopeV1(Guid.NewGuid(), null, null);
        var item = new WorkInboxItemV1("accounting", "accounting.source-voucher.v1", id, "Fatura 1.250,00 TL", Since,
            "/onaylarim/accounting.source-voucher.v1/" + id.ToString("D"), Maker.ToString("D"),
            [new WorkApprovalRuleResultV1("accounting.source-voucher-approval-required", "1000", "1250", "250", "TRY"),
                new WorkApprovalRuleResultV1("accounting.source-voucher-period-waiting", null, null, null, null)],
            [new WorkApprovalReferenceV1("invoice", "SENTETIK-FTR", Guid.NewGuid(), null)], [Excluded.ToString("D")], scope);

        var safe = WorkInboxFollowUpKitV1.NotificationSafe(item);

        Assert.Equal("c0ffee00", safe.DocumentLabel);
        Assert.Equal(item.Rules.Select(rule => rule.RuleCode), safe.Rules.Select(rule => rule.RuleCode));
        Assert.All(safe.Rules, rule => Assert.Equal((null, null, null, null), (rule.Threshold, rule.Actual, rule.Deviation, rule.Unit)));
        Assert.Equal((item.ItemId, item.WaitingSinceUtc, item.Link, item.PreparedBy, item.Scope),
            (safe.ItemId, safe.WaitingSinceUtc, safe.Link, safe.PreparedBy, safe.Scope));
        Assert.Equal(item.ExcludedDeciders, safe.ExcludedDeciders);
        Assert.Equal(item.References, safe.References);

        // A label without an amount stays as the owner wrote it.
        var period = item with { DocumentLabel = "2026-12-01 / 2026-12-31", Rules = [item.Rules[1]] };
        Assert.Equal("2026-12-01 / 2026-12-31", WorkInboxFollowUpKitV1.NotificationSafe(period).DocumentLabel);
        Assert.Equal("GIB2026000000017", WorkInboxFollowUpKitV1.NotificationSafe(item with { DocumentLabel = "GIB2026000000017" }).DocumentLabel);
        // A label carrying a rule's number, a currency sign or a decimal amount is downgraded, never dropped.
        Assert.False(WorkInboxFollowUpKitV1.IsNotificationSafeLabel("SENTETIK-1250", item.Rules));
        Assert.False(WorkInboxFollowUpKitV1.IsNotificationSafeLabel("SENTETIK 99 \u20BA", null));
        Assert.False(WorkInboxFollowUpKitV1.IsNotificationSafeLabel("SENTETIK 12.5", null));
        Assert.False(WorkInboxFollowUpKitV1.IsNotificationSafeLabel("SENTETIK 500 EUR", null));
        Assert.False(WorkInboxFollowUpKitV1.IsNotificationSafeLabel("SENTETIK\nsatir", null));
        Assert.False(WorkInboxFollowUpKitV1.IsNotificationSafeLabel(new string('a', WorkInboxRulesV1.MaxDocumentLabelLength + 1), null));
        Assert.True(WorkInboxFollowUpKitV1.IsNotificationSafeLabel("SENTETIK-irsaliye", item.Rules));
    }

    private static IReadOnlyList<Row> Rows(int count) =>
        [.. Enumerable.Range(0, count).Select(index => new Row(Guid.NewGuid(), Company, Since.AddMinutes(index)))];

    private static WorkInboxItemV1? Item(Row row) =>
        row.Id == Guid.Empty ? null : new WorkInboxItemV1("accounting", "accounting.period-opening.v1", row.Id,
            WorkInboxFollowUpKitV1.ShortReference(row.Id), row.At, "/onaylarim/accounting.period-opening.v1/" + row.Id.ToString("D"),
            Maker.ToString("D"), [new WorkApprovalRuleResultV1("accounting.period-opening-approval-required", null, null, null, null)], []);

    private sealed record Row(Guid Id, Guid Company, DateTimeOffset At);
}
