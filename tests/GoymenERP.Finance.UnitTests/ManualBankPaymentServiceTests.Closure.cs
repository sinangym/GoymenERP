using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// Para iadesi iptal / ret dilimi (S10 treni): the preparer cancels a customer refund request (Draft; Approved only with a
/// reason), another person rejects a Draft with a reason; status change only, with attempt, audit and replay; the reservation
/// is released at once (a new request for the same amount fits); recorded money is never cancelled and a cancelled request
/// is never recorded (409); a supplier payment is outside the slice.
/// </summary>
public sealed partial class ManualBankPaymentServiceTests
{
    private static readonly HeldPort Nothing = new("0");

    [Fact]
    public async Task The_preparer_cancels_a_draft_refund_request_the_reservation_is_released_and_a_replay_answers_the_same()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "1250.50");
        await using var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing);
        var draft = await maker.Service.DraftSaveAsync(maker.Context, Key("closure-draft"), RefundDraft("1250.50"), CancellationToken.None);
        Assert.Equal(CommandOutcome.VersionConflict, (await maker.Service.DraftSaveAsync(maker.Context, Key("closure-second"),
            RefundDraft("1250.50"), CancellationToken.None)).Outcome);

        var request = new CancelManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version, null);
        var cancelled = await maker.Closure.CancelAsync(maker.Context, Key("closure-cancel"), request, CancellationToken.None);
        var replay = await maker.Closure.CancelAsync(maker.Context, Key("closure-cancel"), request, CancellationToken.None);

        Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Cancelled, "maker", (string?)null),
            (cancelled.Outcome, cancelled.Resource!.Status, cancelled.Resource.Closure!.ClosedBy, cancelled.Resource.Closure.Reason));
        Assert.True(replay.IsReplay);
        Assert.Equal(ManualBankPaymentStatus.Cancelled, replay.Resource!.Status);
        // The 1 250.50 is free again: a new request for the same amount fits.
        Assert.Equal(CommandOutcome.Succeeded, (await maker.Service.DraftSaveAsync(maker.Context, Key("closure-again"),
            RefundDraft("1250.50"), CancellationToken.None)).Outcome);
        await using var verify = run.Context();
        var row = await verify.ManualBankPayments.SingleAsync(candidate => candidate.Id == draft.Resource.Id);
        Assert.Equal((ManualBankPaymentStatuses.Cancelled, 2L, "maker"), (row.Status, row.Version, row.ClosedBy));
        Assert.Contains(await verify.Set<AuditEvent>().ToListAsync(), audit => audit.EventType == "finance.manual-bank-payment.cancelled.v1");
    }

    [Fact]
    public async Task Someone_else_cannot_cancel_an_approved_request_needs_a_reason_and_a_recorded_payment_is_never_cancelled()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "5000.00");
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("c2-draft"), RefundDraft("1000.00"), CancellationToken.None);
        }

        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll(), customerCashUses: Nothing))
        {
            var foreign = await checker.Closure.CancelAsync(checker.Context, Key("c2-foreign"),
                new CancelManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ManualBankPaymentClosureProblemCodesV1.NotPreparer),
                (foreign.Outcome, Assert.Single(foreign.Issues).Code));
            approved = await checker.Service.ApproveAsync(checker.Context, Key("c2-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
        }

        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing))
        {
            var noReason = await maker.Closure.CancelAsync(maker.Context, Key("c2-no-reason"),
                new CancelManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ManualBankPaymentClosureProblemCodesV1.ReasonRequired),
                (noReason.Outcome, Assert.Single(noReason.Issues).Code));
        }

        await using (var recorder = run.Scope("checker", new AllowAll(), customerCashUses: Nothing))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Service.RecordAsync(recorder.Context, Key("c2-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None)).Outcome);
        }

        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing))
        {
            var recorded = await maker.Closure.CancelAsync(maker.Context, Key("c2-recorded"),
                new CancelManualBankPaymentRequest(approved.Resource!.Id, "3", "SENTETIK geç iptal"), CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, ManualBankPaymentClosureProblemCodesV1.NotCancellable),
                (recorded.Outcome, Assert.Single(recorded.Issues).Code));
        }
    }

    [Fact]
    public async Task An_approved_request_cancelled_with_a_reason_is_never_recorded_afterwards()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "5000.00");
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("c3-draft"), RefundDraft("1000.00"), CancellationToken.None);
        }

        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll(), customerCashUses: Nothing))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("c3-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }

        ManualBankPaymentCommandResult cancelled;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing))
        {
            cancelled = await maker.Closure.CancelAsync(maker.Context, Key("c3-cancel"),
                new CancelManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, "SENTETIK banka talimatı verilmedi"),
                CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, "checker"), (cancelled.Outcome, cancelled.Resource!.ApprovedBy));
        await using (var recorder = run.Scope("checker", new AllowAll(), customerCashUses: Nothing))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("c3-record"),
                new RecordManualBankPaymentRequest(cancelled.Resource.Id, cancelled.Resource.Version, true), CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, ManualBankPaymentClosureProblemCodesV1.Closed),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
    }

    [Fact]
    public async Task An_approver_rejects_a_draft_only_with_a_reason_the_preparer_cannot_and_a_supplier_payment_is_outside_the_slice()
    {
        await using var run = await Run.StartAsync();
        await SeedCollectedAsync(run, "5000.00");
        ManualBankPaymentCommandResult draft;
        ManualBankPaymentCommandResult supplier;
        await using (var maker = run.Scope("maker", new AllowAll(), customerCashUses: Nothing))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("r-draft"), RefundDraft("1000.00"), CancellationToken.None);
            supplier = await maker.Service.DraftSaveAsync(maker.Context, Key("r-supplier"), Draft(), CancellationToken.None);
            var own = await maker.Closure.RejectAsync(maker.Context, Key("r-own"),
                new RejectManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal(ManualBankPaymentClosureProblemCodesV1.RejecterIsPreparer, Assert.Single(own.Issues).Code);
        }

        await using var checker = run.Scope("checker", new AllowAll(), customerCashUses: Nothing);
        foreach (var blank in new[] { "", " ", " SENTETIK" })
        {
            var refused = await checker.Closure.RejectAsync(checker.Context, Key("r-blank-" + blank.Length),
                new RejectManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version, blank), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, ManualBankPaymentClosureProblemCodesV1.ReasonRequired),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        var notRefund = await checker.Closure.RejectAsync(checker.Context, Key("r-supplier"),
            new RejectManualBankPaymentRequest(supplier.Resource!.Id, supplier.Resource.Version, "SENTETIK"), CancellationToken.None);
        Assert.Equal(ManualBankPaymentClosureProblemCodesV1.NotRefund, Assert.Single(notRefund.Issues).Code);
        var rejected = await checker.Closure.RejectAsync(checker.Context, Key("r-reject"),
            new RejectManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version, "SENTETIK yanlış cari"), CancellationToken.None);
        Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Rejected, "checker", "SENTETIK yanlış cari"),
            (rejected.Outcome, rejected.Resource!.Status, rejected.Resource.Closure!.ClosedBy, rejected.Resource.Closure.Reason));
        var again = await checker.Closure.RejectAsync(checker.Context, Key("r-again"),
            new RejectManualBankPaymentRequest(draft.Resource.Id, rejected.Resource.Version, "SENTETIK"), CancellationToken.None);
        Assert.Equal((CommandOutcome.VersionConflict, ManualBankPaymentClosureProblemCodesV1.Closed), (again.Outcome, Assert.Single(again.Issues).Code));
    }
}
