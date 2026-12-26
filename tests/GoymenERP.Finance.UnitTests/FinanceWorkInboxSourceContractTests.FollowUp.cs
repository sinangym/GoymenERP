using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// WRK-03 (YOL-D17, YOL-D28, YOL-D33, YOL-D34, ROL-D3): the follow-up facts of the eight Finance approval sources, on
/// SYNTHETIC rows. The follow-up list is the screen list (same read, same items, same maker) under the server-resolved company
/// only, made notification safe (rule names only, no amount in a label); another resolved company is denied; a pending
/// record answers StillPending for its own cycle, another cycle NoDecisionRecorded, an unknown or foreign record Unavailable;
/// a decided record answers its stored decision at its stored time. A source that is not followed says so.
/// </summary>
public abstract partial class FinanceWorkInboxSourceContractTests
{
    /// <summary>True for the eight sources Work's follow-up cycle reads.</summary>
    private protected virtual bool ExpectsFollowUp => false;

    /// <summary>The link Work keeps for an item: the Onaylarım route, or the owner's own screen for a kind decided there.</summary>
    private protected virtual string ExpectedFollowUpLink(Guid itemId) => $"/onaylarim/{ExpectedKind}/{itemId:D}";

    /// <summary>Adds one decided record; returns its id, the decision word and the stored decision time.</summary>
    private protected virtual (Guid Id, string Decision, DateTimeOffset DecidedAtUtc) AddDecided(FinanceDbContext db, Guid company,
        DateTimeOffset at) => throw new NotSupportedException();

    [Fact]
    public async Task The_source_is_followed_exactly_when_it_is_one_of_the_eight_finance_approval_sources()
    {
        await using var run = new Run(this);
        Assert.Equal(ExpectsFollowUp, run.Source() is IWorkInboxFollowUpSourceV1);
    }

    [Fact]
    public async Task The_follow_up_list_is_the_screen_list_made_notification_safe_under_the_resolved_company()
    {
        if (!ExpectsFollowUp) return;
        await using var run = new Run(this);
        await run.SeedAsync(Company, db => AddPending(db, Company, Start.AddHours(1), Maker));
        await run.SeedAsync(Company, db => AddPending(db, Company, Start, Caller));
        await run.SeedAsync(OtherCompany, db => AddPending(db, OtherCompany, Start.AddDays(-2), Maker));

        var screen = await run.Source().ListPendingAsync(Context(), 10, CancellationToken.None);
        var followUp = await ((IWorkInboxFollowUpSourceV1)run.Source()).ListPendingForFollowUpAsync(Company, 10, CancellationToken.None);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, followUp.Outcome);
        Assert.Equal(Company, followUp.CompanyId);
        var expected = screen.Items!.Select(WorkInboxFollowUpKitV1.NotificationSafe).ToList();
        Assert.Equal(expected.Count, followUp.Items!.Count);
        foreach (var (want, got) in expected.Zip(followUp.Items!))
        {
            Assert.Equal(want with { Rules = [], References = [] }, got with { Rules = [], References = [] });
            Assert.Equal(want.Rules, got.Rules);
            Assert.Equal(want.References, got.References);
            Assert.Equal(want.ExcludedDeciders ?? [], got.ExcludedDeciders ?? []);
        }
        Assert.All(followUp.Items!, item =>
        {
            Assert.All(item.Rules, rule => Assert.Equal((null, null, null, null), (rule.Threshold, rule.Actual, rule.Deviation, rule.Unit)));
            Assert.True(WorkInboxFollowUpKitV1.IsNotificationSafeLabel(item.DocumentLabel, item.Rules));
        });
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task The_follow_up_list_of_another_resolved_company_is_denied_and_its_has_more_holds()
    {
        if (!ExpectsFollowUp) return;
        await using var run = new Run(this);
        for (var index = 0; index < 3; index++)
        {
            var at = Start.AddMinutes(index);
            await run.SeedAsync(Company, db => AddPending(db, Company, at, Maker));
        }

        var denied = await ((IWorkInboxFollowUpSourceV1)run.Source(OtherCompany)).ListPendingForFollowUpAsync(Company, 10,
            CancellationToken.None);
        var page = await ((IWorkInboxFollowUpSourceV1)run.Source()).ListPendingForFollowUpAsync(Company, 2, CancellationToken.None);

        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, denied.Outcome);
        Assert.Null(denied.Items);
        Assert.True(page.HasMore);
        Assert.Equal(2, page.Items!.Count);
    }

    [Fact]
    public async Task A_pending_record_waits_in_its_own_cycle_and_an_unknown_or_foreign_record_is_unavailable()
    {
        if (!ExpectsFollowUp) return;
        await using var run = new Run(this);
        var mine = await run.SeedAsync(Company, db => AddPending(db, Company, Start, Maker));
        var theirs = await run.SeedAsync(OtherCompany, db => AddPending(db, OtherCompany, Start, Maker));
        var since = Assert.Single((await run.Source().ListPendingAsync(Context(), 10, CancellationToken.None)).Items!).WaitingSinceUtc;
        var source = (IWorkInboxFollowUpSourceV1)run.Source();

        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Company, mine, since, CancellationToken.None));
        Assert.Equal(WorkInboxDecisionAnswerV1.NoDecisionRecorded(),
            await source.ReadDecisionAsync(Company, mine, since.AddMinutes(-1), CancellationToken.None));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await source.ReadDecisionAsync(Company, Guid.NewGuid(), since, CancellationToken.None));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Company, theirs, since, CancellationToken.None));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(),
            await ((IWorkInboxFollowUpSourceV1)run.Source(OtherCompany)).ReadDecisionAsync(Company, mine, since, CancellationToken.None));
    }

    [Fact]
    public async Task A_decided_record_answers_its_stored_decision_at_its_stored_time()
    {
        if (!ExpectsFollowUp) return;
        await using var run = new Run(this);
        var decided = (Id: Guid.Empty, Decision: string.Empty, At: default(DateTimeOffset));
        await run.SeedAsync(Company, db => (decided = AddDecided(db, Company, Start)).Id);

        var answer = await ((IWorkInboxFollowUpSourceV1)run.Source()).ReadDecisionAsync(Company, decided.Id, Start.ToUniversalTime(),
            CancellationToken.None);

        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(decided.At, decided.Decision), answer);
        Assert.True(WorkInboxDecisionsV1.IsValid(answer, Start.ToUniversalTime()));
    }

    /// <summary>
    /// Whether <paramref name="value"/> appears in <paramref name="text"/> as its own token — not as part of a longer run of
    /// letters, digits, decimal marks or hyphens (so "5" or "1250" inside a random GUID's hex is no leak, while "5" or "1.250,00" standing
    /// alone, or a whole reference label, is). Exact and ordinal, as before; only incidental sub-strings are excluded.
    /// </summary>
    private static bool Standalone(string value, string text) =>
        value.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(text,
            "(?<![0-9A-Za-z.,-])" + System.Text.RegularExpressions.Regex.Escape(value) + "(?![0-9A-Za-z.,-])");

    [Fact]
    public void The_standalone_check_finds_a_figure_or_a_name_on_its_own_and_ignores_it_inside_a_longer_token()
    {
        Assert.True(Standalone("1250.00", "Tutar 1250.00 TL"));
        Assert.True(Standalone("SENTETIK Ad", "Hazırlayan SENTETIK Ad"));
        Assert.True(Standalone("5", "/finans/x/5"));
        Assert.False(Standalone("5", "/finans/x/3fa85f64-5717-4562-b3fc-2c963f66afa6"));
        Assert.False(Standalone("12", "SENTETIK-120"));
        Assert.False(Standalone("1250", "/finans/x/3fa85f64-1250-4562-b3fc-2c963f66afa6"));
    }

    [Fact]
    public async Task What_the_follow_up_keeps_and_notifies_carries_no_amount_party_or_person_name()
    {
        if (!ExpectsFollowUp) return;
        await using var run = new Run(this);
        await run.SeedAsync(Company, db => AddPending(db, Company, Start, Maker));
        var screen = Assert.Single((await run.Source().ListPendingAsync(Context(), 10, CancellationToken.None)).Items!);
        var item = Assert.Single((await ((IWorkInboxFollowUpSourceV1)run.Source()).ListPendingForFollowUpAsync(Company, 10,
            CancellationToken.None)).Items!);

        // Work keeps and notifies the label and the link only (WorkApprovalFollowUpRow): the link is the record's own route,
        // the label has no amount shape, none of the screen rules' figures, no maker and no name a reference carries.
        Assert.Equal(ExpectedFollowUpLink(item.ItemId), item.Link);
        // The kit's own fallback, the record's short reference, is always allowed: a random identity may contain a rule's digits.
        Assert.True(item.DocumentLabel == WorkInboxFollowUpKitV1.ShortReference(item.ItemId)
            || WorkInboxFollowUpKitV1.IsNotificationSafeLabel(item.DocumentLabel, screen.Rules));
        Assert.DoesNotContain(Maker, item.DocumentLabel, StringComparison.Ordinal);
        Assert.DoesNotContain(Maker, item.Link, StringComparison.Ordinal);
        foreach (var reference in screen.References)
        {
            if (reference.RecordId is not { } recordId || reference.Label != WorkInboxFollowUpKitV1.ShortReference(recordId))
            {
                Assert.False(Standalone(reference.Label, item.DocumentLabel), $"label carries '{reference.Label}'");
                Assert.False(Standalone(reference.Label, item.Link), $"link carries '{reference.Label}'");
            }
        }
        foreach (var figure in screen.Rules.SelectMany(rule => new[] { rule.Threshold, rule.Actual, rule.Deviation }).OfType<string>())
        {
            Assert.False(Standalone(figure, item.DocumentLabel), $"label carries '{figure}'");
            Assert.False(Standalone(figure, item.Link), $"link carries '{figure}'");
        }
        Assert.All(item.Rules, rule => Assert.Equal((null, null, null, null), (rule.Threshold, rule.Actual, rule.Deviation, rule.Unit)));
    }
}
