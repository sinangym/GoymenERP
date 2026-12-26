using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Delegations;

namespace GoymenERP.Api.IntegrationTests;

// FNS-D208, FNS-D210, FNS-D213, FNS-D215: synthetic owner/authority composition, not SQL or HTTP acceptance. Onaylarım
// approves through the owner's ApproveRecordedAsync and rejects through RejectRecordedAsync (no date is sent; the owner books
// the rejection day); an unproven owner answer is never Work success.
public sealed class WorkRecordedExpensePaymentDecisionHostTests
{
    private static readonly Guid Company = Guid.NewGuid(), Id = Guid.NewGuid(), Cash = Guid.NewGuid(), Item = Guid.NewGuid(),
        Currency = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private const string Actor = "SENTETIK-checker", Recorder = "SENTETIK-recorder", Preparer = "SENTETIK-preparer",
        Reason = "SENTETIK yanlış kayıt";

    private static ExpensePaymentView Value(bool approve) => new(Id, Company, ExpensePaymentStatus.Recorded,
        new ExpensePaymentPreparation(ExpensePaymentSourceKind.Cash, Cash, Item, new MoneyText("125.00", Currency),
            new ProfileReference("SENTETIK", "1"), new DateOnly(2026, 12, 14), null, null, "SENTETIK gider"),
        Preparer, At.AddHours(-2), approve ? Actor : null, approve ? At.AddHours(1) : null, Recorder, At, true, "2",
        RecordApproval: new ExpensePaymentRecordApprovalView(
            approve ? ExpensePaymentRecordApprovalStatusV1.Approved : ExpensePaymentRecordApprovalStatusV1.Rejected,
            Actor, At.AddHours(1), approve ? null : Reason, approve ? null : new DateOnly(2026, 12, 15)));

    [Fact]
    public async Task A_rejection_into_the_payees_receivable_is_a_work_rejection_success()
    {
        // FNS-D249: the owner books no reversal (ReversalOn null); the amount became the payee's receivable on its day.
        var run = new Rig();
        run.Source.Version = "2";
        var rejected = Value(approve: false);
        run.Owner.Answer = new(CommandOutcome.Succeeded, rejected with
        {
            RecordApproval = rejected.RecordApproval! with { ReversalOn = null, ReceivableOn = new DateOnly(2026, 12, 15) },
        }, false, "SENTETIK-work", []);

        var result = await run.Host.DecideAsync(run.Source.Kind, Id, new("2", false, Reason), "original-key", default);

        Assert.Equal(("Rejected", false), (result.State, result.Replayed));
        Assert.Equal(new RejectRecordedExpensePaymentRequest(Id, "2", Reason), run.Owner.Rejected);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Approve_and_reject_call_only_the_owner_commands_and_a_reject_sends_no_date(bool approve, bool replay)
    {
        var run = new Rig();
        run.Source.Pending = !replay;
        // A decided payment keeps its recorded version (Accounting binds to it), so a replay reads the same version.
        run.Source.Version = "2";
        run.Owner.Answer = new(CommandOutcome.Succeeded, Value(approve), replay, replay ? "SENTETIK-original" : "SENTETIK-work", []);

        var preview = await run.Host.PreviewAsync(run.Source.Kind, Id, default);
        Assert.False(preview.ApprovalReasonRequired);
        Assert.True(preview.RejectionSupported);
        var result = await run.Host.DecideAsync(run.Source.Kind, Id, new("2", approve, approve ? null : Reason), "original-key", default);

        Assert.Equal((approve ? "Approved" : "Rejected", replay), (result.State, result.Replayed));
        Assert.Equal("original-key", run.Owner.Key);
        if (approve)
        {
            Assert.Equal(new ApproveRecordedExpensePaymentRequest(Id, "2"), run.Owner.Approved);
            Assert.Null(run.Owner.Rejected);
        }
        else
        {
            Assert.Equal(new RejectRecordedExpensePaymentRequest(Id, "2", Reason), run.Owner.Rejected);
            Assert.Null(run.Owner.Approved);
        }
    }

    [Theory]
    [InlineData("company")] [InlineData("id")] [InlineData("status")] [InlineData("decision")] [InlineData("actor")]
    [InlineData("time")] [InlineData("version")] [InlineData("recorder")] [InlineData("cash")] [InlineData("currency")]
    [InlineData("item")] [InlineData("amount")] [InlineData("reversal")] [InlineData("reason")] [InlineData("approver")]
    [InlineData("correlation")] [InlineData("both-days")]
    public async Task An_unproven_owner_answer_never_becomes_a_work_rejection_success(string fault)
    {
        var run = new Rig();
        var v = Value(approve: false);
        var p = v.Preparation;
        v = fault switch
        {
            "company" => v with { CompanyId = Guid.NewGuid() },
            "id" => v with { Id = Guid.NewGuid() },
            "status" => v with { Status = ExpensePaymentStatus.Approved },
            "decision" => v with { RecordApproval = v.RecordApproval! with { Status = ExpensePaymentRecordApprovalStatusV1.Pending } },
            "actor" => v with { RecordApproval = v.RecordApproval! with { DecidedBy = Recorder } },
            "time" => v with { RecordApproval = v.RecordApproval! with { DecidedAtUtc = At.AddDays(-1) } },
            "version" => v with { Version = "4" },
            "recorder" => v with { RecordedBy = "SENTETIK-other" },
            "cash" => v with { Preparation = p with { TreasuryAccountId = Guid.NewGuid() } },
            "currency" => v with { Preparation = p with { Money = new MoneyText("125.00", Guid.NewGuid()) } },
            "item" => v with { Preparation = p with { ExpenseItemId = Guid.NewGuid() } },
            "amount" => v with { Preparation = p with { Money = new MoneyText("126", Currency) } },
            "reversal" => v with { RecordApproval = v.RecordApproval! with { ReversalOn = null } },
            // FNS-D249: a rejection names one day only (the receivable's, or a replayed earlier reversal's).
            "both-days" => v with { RecordApproval = v.RecordApproval! with { ReceivableOn = new DateOnly(2026, 12, 15) } },
            "reason" => v with { RecordApproval = v.RecordApproval! with { RejectionReason = "SENTETIK başka" } },
            "approver" => v with { ApprovedBy = Actor },
            _ => v,
        };
        run.Owner.Answer = new(CommandOutcome.Succeeded, v, false, fault == "correlation" ? "wrong" : "SENTETIK-work", []);

        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("2", false, Reason), "key", default));

        Assert.Equal(503, error.Status);
    }

    [Theory]
    [InlineData(false, null, "2")] [InlineData(false, " ", "2")] [InlineData(false, " SENTETIK", "2")]
    [InlineData(true, "note", "2")] [InlineData(true, null, "02")] [InlineData(true, null, "0")]
    public async Task A_missing_or_untrimmed_reason_a_reason_on_approval_or_a_bad_version_calls_no_owner(bool approve,
        string? reason, string version)
    {
        var run = new Rig();
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new(version, approve, reason), "key", default));
        Assert.Equal(400, error.Status);
        Assert.Null(run.Owner.Approved);
        Assert.Null(run.Owner.Rejected);
    }

    [Fact]
    public async Task The_recorder_and_an_excluded_preparer_cannot_open_the_decision_and_a_wrong_source_authority_is_unavailable()
    {
        foreach (var actor in new[] { Recorder, Preparer })
        {
            var excluded = new Rig(actor);
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
                excluded.Host.PreviewAsync(excluded.Source.Kind, Id, default))).Status);
        }

        var wrong = new Rig();
        wrong.Source.Permission = FinancePermissionNames.ExpensePaymentRecord;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            wrong.Host.PreviewAsync(wrong.Source.Kind, Id, default))).Status);
        Assert.Null(wrong.Owner.Approved);
    }

    [Fact]
    public async Task A_native_refusal_keeps_its_code_replay_and_original_correlation()
    {
        var run = new Rig();
        run.Owner.Answer = new(CommandOutcome.ValidationFailed, null, true, "SENTETIK-terminal",
            [new("money.amount", TreasuryBalanceAnswer.InsufficientCode)]);
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("2", false, Reason), "key", default));
        Assert.Equal((422, TreasuryBalanceAnswer.InsufficientCode, true, "SENTETIK-terminal"),
            (error.Status, error.Code, error.Replayed, error.OriginalCorrelationId));
    }

    private sealed class Rig
    {
        public readonly Source Source = new();
        public readonly Owner Owner = new();
        public readonly WorkDecisionHostV1 Host;

        public Rig(string actor = Actor)
        {
            var company = new CompanyContext();
            company.Set(Company);
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK-work", null, "Web", null, null);
            var fence = new WorkDecisionExecutionFenceV1();
            var authority = new WorkDecisionAuthorityV1(new WorkInventoryTransferLossDecisionHostTests.LossAuthority(), fence);
            Host = new(company, new WorkInventoryTransferLossDecisionHostTests.LossUser(Company, actor), correlation, authority,
                [Source], new NoDelegations(), fence, null!, null!, recordedExpensePayments: Owner);
        }
    }

    private sealed class Source : IWorkApprovalDecisionSourceV1
    {
        public bool Pending = true;
        public string Version = "2";
        public string Permission = FinancePermissionNames.ExpensePaymentApprove;
        public string Module => "finance";
        public string Kind => WorkDecisionHostV1.RecordedExpensePayment;
        public string ApproverPermission => Permission;

        public Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 c, Guid id, CancellationToken t) =>
            Task.FromResult<WorkApprovalDecisionSnapshotV1?>(new(Company,
                new(Module, Kind, Id, "SENTETIK-MSF-1", At, "/onaylarim/finance.recorded-expense-payment.v1/" + Id, Recorder,
                    [new("finance.recorded-expense-payment-approval-required", null, "125", null, null)],
                    [
                        new("expense-payment", "SENTETIK-MSF-1", Id, "/finans/masraf-odemeleri/" + Id),
                        new("cash-account", "SENTETIK kasa", Cash, null), new("expense-item", "SENTETIK", Item, null),
                        new("currency", "SENTETIK", Currency, null),
                    ], [Preparer]), Version, Pending));

        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 c, int max, CancellationToken t) =>
            throw new NotSupportedException();
    }

    private sealed class Owner : IExpensePaymentRecordApprovalService
    {
        public ApproveRecordedExpensePaymentRequest? Approved;
        public RejectRecordedExpensePaymentRequest? Rejected;
        public string? Key;
        public ExpensePaymentCommandResult Answer = new(CommandOutcome.Succeeded, Value(true), false, "SENTETIK-work", []);

        public Task<ExpensePaymentCommandResult> ApproveRecordedAsync(FinanceContext c, CommandMetadata m,
            ApproveRecordedExpensePaymentRequest r, CancellationToken t)
        {
            Approved = r;
            Key = m.IdempotencyKey;
            return Task.FromResult(Answer);
        }

        public Task<ExpensePaymentCommandResult> RejectRecordedAsync(FinanceContext c, CommandMetadata m,
            RejectRecordedExpensePaymentRequest r, CancellationToken t)
        {
            Rejected = r;
            Key = m.IdempotencyKey;
            return Task.FromResult(Answer);
        }
    }

    private sealed class NoDelegations : IWorkDelegationReaderV1
    {
        public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken t = default) =>
            Task.FromResult<WorkDelegationViewV1?>(null);
    }
}
