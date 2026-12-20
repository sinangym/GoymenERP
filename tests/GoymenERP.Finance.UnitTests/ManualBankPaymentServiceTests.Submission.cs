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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_the_preparer_submits_and_neither_preparer_nor_reviser_but_an_independent_checker_approves(bool cash)
    {
        // SINAN-CEVAP R16-R18 (decisions 2, 10, 13): bank and cash alike. A prepares, B (a holder of the draft permission)
        // edits; B cannot send it, A sends it; neither A nor B approves; an independent C approves.
        await using var run = await Run.StartAsync();
        if (cash) await SeedCashAsync(run, status: 2);
        var first = cash ? CashDraft() : Draft();
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), first, CancellationToken.None);
        }
        Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            var early = await checker.Service.ApproveAsync(checker.Context, Key("approve-early"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, early.Outcome);
        }

        ManualBankPaymentCommandResult revised;
        await using (var reviser = run.Scope("reviser", new AllowAll()))
        {
            revised = await reviser.Service.DraftSaveAsync(reviser.Context, Key("draft-2"),
                new ManualBankPaymentDraftSaveRequest(draft.Resource.Id, draft.Resource.Version,
                    first.Preparation with { Description = "SENTETIK duzeltme" }, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, "maker"), (revised.Outcome, revised.Resource!.PreparedBy));
            var byReviser = await reviser.Service.SubmitAsync(reviser.Context, Key("submit-reviser"),
                new SubmitManualBankPaymentRequest(draft.Resource.Id, revised.Resource.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ManualBankPaymentService.SubmitterNotPreparerCode),
                (byReviser.Outcome, Assert.Single(byReviser.Issues).Code));
        }
        await using (var other = run.Scope("other-editor", new AllowAll()))
        {
            var byOther = await other.Service.SubmitAsync(other.Context, Key("submit-other"),
                new SubmitManualBankPaymentRequest(draft.Resource.Id, revised.Resource.Version), CancellationToken.None);
            Assert.Equal(ManualBankPaymentService.SubmitterNotPreparerCode, Assert.Single(byOther.Issues).Code);
        }
        // The preparer under another company context is refused before anything is read.
        await using (var foreign = run.Scope("maker", new AllowAll(), companyContext: new MutableCompanyContext(Guid.NewGuid())))
        {
            var byForeign = await foreign.Service.SubmitAsync(foreign.Context, Key("submit-foreign"),
                new SubmitManualBankPaymentRequest(draft.Resource.Id, revised.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, byForeign.Outcome);
        }
        await using (var unchanged = run.Context())
        {
            var row = await unchanged.ManualBankPayments.SingleAsync();
            Assert.Equal((ManualBankPaymentStatuses.Draft, 2L, (string?)null), (row.Status, row.Version, row.SubmittedBy));
        }

        ManualBankPaymentCommandResult submitted;
        var request = new SubmitManualBankPaymentRequest(draft.Resource.Id, revised.Resource.Version);
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            submitted = await maker.Service.SubmitAsync(maker.Context, Key("submit-1"), request, CancellationToken.None);
        }
        Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Submitted, "maker"),
            (submitted.Outcome, submitted.Resource!.Status, submitted.Resource.SubmittedBy));
        Assert.NotNull(submitted.Resource.SubmittedAtUtc);

        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            var replay = await maker.Service.SubmitAsync(maker.Context, Key("submit-1"), request, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, submitted.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
            var again = await maker.Service.SubmitAsync(maker.Context, Key("submit-2"),
                new SubmitManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal("payment_not_draft", Assert.Single(again.Issues).Code);
            var byMaker = await maker.Service.ApproveAsync(maker.Context, Key("approve-maker"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal("payment_approval_invalid", Assert.Single(byMaker.Issues).Code);
        }
        await using (var reviser = run.Scope("reviser", new AllowAll()))
        {
            var byReviser = await reviser.Service.ApproveAsync(reviser.Context, Key("approve-reviser"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal("payment_approval_invalid", Assert.Single(byReviser.Issues).Code);
        }

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            var approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, submitted.Resource.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Approved, "maker"),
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
