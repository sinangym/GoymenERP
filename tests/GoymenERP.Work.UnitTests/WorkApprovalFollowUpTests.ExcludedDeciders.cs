using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.ApprovalFollowUp;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Work.UnitTests;

/// <summary>
/// Owner exclusions (D4, YOL-D23) in the approval follow-up: a holder the owner lists in <c>ExcludedDeciders</c> is never an
/// eligible approver, never a reminder recipient and never an escalation or "sahipsiz onay" recipient. When every
/// company-wide approver is excluded the cycle is a "sahipsiz onay". (Accounting's Finance-linked journal reversals put the
/// Finance people here; whether a source is followed at all depends on it being an <see cref="IWorkInboxFollowUpSourceV1"/>.)
/// </summary>
public sealed partial class WorkApprovalFollowUpTests
{
    private static readonly Guid FinancePerson = Guid.Parse("10000000-0000-4000-8000-000000000005");

    [Fact]
    public async Task When_every_company_wide_approver_is_an_excluded_decider_the_cycle_is_orphaned_and_the_excluded_are_not_told()
    {
        var harness = new Harness();
        harness.Source.Excluded = [Approver.ToString("D"), FinancePerson.ToString("D")];
        harness.Holders.Approvers = [Holder(Maker), Holder(Approver), Holder(FinancePerson), Holder(ScopedApprover, companyWide: false)];
        harness.Holders.Escalation = [Holder(Escalator), Holder(FinancePerson)];
        harness.Time.Now = Waiting.AddHours(9);

        var cycle = await harness.RunAsync();

        Assert.Equal((0, 1, 0, 0), (cycle.Waiting, cycle.Orphaned, cycle.Reminders, cycle.Escalations));
        await using var database = harness.Database();
        var orphaned = Assert.Single(await database.ApprovalFollowUps.ToListAsync());
        Assert.Equal(((int)WorkApprovalFollowUpStepV1.Orphaned, 1), (orphaned.Step, orphaned.RecipientCount));
        var notification = Assert.Single(await database.InboxNotifications.ToListAsync());
        Assert.Equal((Escalator, (int)WorkInboxNotificationKindV1.ApprovalOrphaned), (notification.RecipientUserId, notification.Kind));
    }

    [Fact]
    public async Task An_excluded_decider_gets_no_waiting_reminder_or_escalation_while_another_approver_remains()
    {
        var harness = new Harness();
        harness.Source.Excluded = [FinancePerson.ToString("D")];
        harness.Holders.Approvers = [Holder(Maker), Holder(Approver), Holder(FinancePerson)];
        harness.Holders.Escalation = [Holder(Escalator), Holder(FinancePerson)];
        harness.Time.Now = Waiting.AddMinutes(5);
        var waiting = await harness.RunAsync();
        harness.Time.Now = Waiting.AddHours(4).AddMinutes(1);
        var reminder = await harness.RunAsync();
        harness.Time.Now = Waiting.AddHours(8).AddMinutes(1);
        var escalation = await harness.RunAsync();

        Assert.Equal((1, 0), (waiting.Waiting, waiting.Orphaned));
        Assert.Equal(1, reminder.Reminders);
        Assert.Equal(1, escalation.Escalations);
        await using var database = harness.Database();
        var notifications = await database.InboxNotifications.ToListAsync();
        Assert.DoesNotContain(notifications, row => row.RecipientUserId == FinancePerson);
        Assert.Single(notifications, row => row.Kind == (int)WorkInboxNotificationKindV1.ApprovalWaiting && row.RecipientUserId == Approver);
        Assert.Single(notifications, row => row.Kind == (int)WorkInboxNotificationKindV1.ApprovalEscalated && row.RecipientUserId == Escalator);
    }

    [Fact]
    public void The_follow_up_eligibility_refuses_an_excluded_holder_in_any_id_text_form()
    {
        var item = new WorkInboxItemV1("logistics", Kind, Guid.NewGuid(), "SENTETIK", Waiting, "/lojistik/x", Maker.ToString("D"),
            [new WorkApprovalRuleResultV1("logistics.dispatch-note-draft", null, null, null, null)], [],
            [FinancePerson.ToString("D").ToUpperInvariant()]);
        var source = new FakeSource(item.ItemId);

        Assert.False(WorkApprovalFollowUpMaintenanceV1.MayDecide(source, Holder(FinancePerson), item));
        Assert.False(WorkApprovalFollowUpMaintenanceV1.MayDecide(source, Holder(Maker), item));
        Assert.True(WorkApprovalFollowUpMaintenanceV1.MayDecide(source, Holder(Approver), item));
    }
}
