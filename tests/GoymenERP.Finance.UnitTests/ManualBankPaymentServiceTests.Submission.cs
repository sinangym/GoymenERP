using System.Globalization;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// SINAN-CEVAP Issue #1189 7884498226 (option A): "Kontrol ettim ve onaya gönder". SENTETIK / NOT_ENV in memory.
/// </summary>
public sealed partial class ManualBankPaymentServiceTests
{
    [Fact]
    public async Task Submission_is_needed_before_approval_and_the_submitter_cannot_approve()
    {
        await using var run = await Run.StartAsync();
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            var early = await checker.Service.ApproveAsync(checker.Context, Key("approve-early"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, early.Outcome);
        }

        // A second user who may edit the draft checks and sends it; the maker did not.
        ManualBankPaymentCommandResult submitted;
        var request = new SubmitManualBankPaymentRequest(draft.Resource.Id, draft.Resource.Version);
        await using (var sender = run.Scope("sender", new AllowAll()))
        {
            submitted = await sender.Service.SubmitAsync(sender.Context, Key("submit-1"), request, CancellationToken.None);
        }
        Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Submitted, "sender"),
            (submitted.Outcome, submitted.Resource!.Status, submitted.Resource.SubmittedBy));
        Assert.NotNull(submitted.Resource.SubmittedAtUtc);

        await using (var replayActor = run.Scope("sender", new AllowAll()))
        {
            var replay = await replayActor.Service.SubmitAsync(replayActor.Context, Key("submit-1"), request,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, submitted.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
            var again = await replayActor.Service.SubmitAsync(replayActor.Context, Key("submit-2"),
                new SubmitManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal("payment_not_draft", Assert.Single(again.Issues).Code);
            var bySender = await replayActor.Service.ApproveAsync(replayActor.Context, Key("approve-sender"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal("payment_approval_invalid", Assert.Single(bySender.Issues).Code);
        }

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            var approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Approved, "sender"),
                (approved.Outcome, approved.Resource!.Status, approved.Resource.SubmittedBy));
        }

        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
        Assert.Contains(await verify.Set<AuditEvent>().ToListAsync(),
            audit => audit.EventType == "finance.manual-bank-payment.submitted.v1");
    }

    [Fact]
    public async Task Editing_a_submitted_draft_returns_it_to_draft_and_a_stale_submission_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }
        ManualBankPaymentCommandResult submitted;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            submitted = await maker.Service.SubmitAsync(maker.Context, Key("submit-1"),
                new SubmitManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }
        Assert.Equal(CommandOutcome.Succeeded, submitted.Outcome);

        ManualBankPaymentCommandResult edited;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            var stale = await maker.Service.SubmitAsync(maker.Context, Key("submit-stale"),
                new SubmitManualBankPaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
            edited = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-2"),
                new ManualBankPaymentDraftSaveRequest(draft.Resource.Id, submitted.Resource!.Version,
                    Draft().Preparation with { Description = "SENTETIK duzeltilen odeme" }, null), CancellationToken.None);
        }
        Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Draft),
            (edited.Outcome, edited.Resource!.Status));
        Assert.Null(edited.Resource.SubmittedBy);
        Assert.Null(edited.Resource.SubmittedAtUtc);

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, edited.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        }

        await using var verify = run.Context();
        var row = await verify.ManualBankPayments.SingleAsync();
        Assert.Equal((ManualBankPaymentStatuses.Draft, (string?)null, (DateTimeOffset?)null, 3L),
            (row.Status, row.SubmittedBy, row.SubmittedAtUtc, row.Version));
        Assert.Equal(3, await verify.Set<AuditEvent>().CountAsync());
        Assert.Equal(edited.Resource.Version, row.Version.ToString(CultureInfo.InvariantCulture));
    }
}
