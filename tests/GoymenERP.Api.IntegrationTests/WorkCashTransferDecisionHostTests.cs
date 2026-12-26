using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Delegations;

namespace GoymenERP.Api.IntegrationTests;

// FNS-D208, FNS-D210, FNS-D213, FNS-D215: synthetic owner/authority composition, not SQL or HTTP acceptance. Onaylarım
// approves through the owner's ApproveAsync and rejects through RejectAsync, which carries no date (the owner books the
// rejection day); an unproven owner answer is never Work success.
public sealed class WorkCashTransferDecisionHostTests
{
    private static readonly Guid Company = Guid.NewGuid(), Id = Guid.NewGuid(), SourceAccount = Guid.NewGuid(),
        TargetAccount = Guid.NewGuid(), Currency = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly OccurredOn = new(2026, 12, 14);
    private const string Actor = "SENTETIK-checker", Maker = "SENTETIK-treasurer", Reason = "SENTETIK yanlış hesap";

    private static CashTransferView Value(bool approve) => new(Id, Company,
        new(CashTransferKind.SameCurrency, CashTransferAccountKind.Bank, SourceAccount, new("125.00", Currency),
            new("SENTETIK", "1"), CashTransferAccountKind.Cash, TargetAccount, new("125.00", Currency), new("SENTETIK", "1"),
            null, OccurredOn, null, null, "SENTETIK virman"),
        Maker, At, true, "1",
        Approval: new(approve ? CashTransferApprovalStatusV1.Approved : CashTransferApprovalStatusV1.Rejected, Actor,
            At.AddHours(1), approve ? null : Reason, approve ? null : new DateOnly(2026, 12, 15)));

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Approve_and_reject_call_only_the_owner_commands_and_a_reject_sends_no_date(bool approve, bool replay)
    {
        var run = new Rig();
        run.Source.Pending = !replay;
        run.Source.Version = replay ? "2" : "1";
        run.Owner.Answer = new(CommandOutcome.Succeeded, Value(approve), replay, replay ? "SENTETIK-original" : "SENTETIK-work", []);

        var preview = await run.Host.PreviewAsync(run.Source.Kind, Id, default);
        Assert.False(preview.ApprovalReasonRequired);
        Assert.True(preview.RejectionSupported);
        var result = await run.Host.DecideAsync(run.Source.Kind, Id, new("1", approve, approve ? null : Reason), "original-key", default);

        Assert.Equal((approve ? "Approved" : "Rejected", replay), (result.State, result.Replayed));
        Assert.Equal("original-key", run.Owner.Key);
        if (approve)
        {
            Assert.Equal(new ApproveCashTransferRequest(Id, "1"), run.Owner.Approved);
            Assert.Null(run.Owner.Rejected);
        }
        else
        {
            Assert.Equal(new RejectCashTransferRequest(Id, "1", Reason), run.Owner.Rejected);
            Assert.Null(run.Owner.Approved);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_currency_exchange_is_decided_when_the_owner_legs_match_the_item_and_its_target_currency(bool matches)
    {
        // FNS-D221: an exchange waits like a same-currency virman; the item names its target currency as a fifth reference.
        var run = new Rig();
        var euro = Guid.NewGuid();
        run.Source.TargetCurrency = matches ? euro : Guid.NewGuid();
        var v = Value(approve: true);
        v = v with { Preparation = v.Preparation with { Kind = CashTransferKind.CurrencyExchange, TargetMoney = new("3.10", euro),
            Rate = "40" } };
        run.Owner.Answer = new(CommandOutcome.Succeeded, v, false, "SENTETIK-work", []);

        if (matches)
        {
            var result = await run.Host.DecideAsync(run.Source.Kind, Id, new("1", true, null), "key", default);
            Assert.Equal(("Approved", false), (result.State, result.Replayed));
        }
        else
        {
            var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
                run.Host.DecideAsync(run.Source.Kind, Id, new("1", true, null), "key", default));
            Assert.Equal(503, error.Status);
        }
    }

    [Theory]
    [InlineData("company")] [InlineData("id")] [InlineData("kind")] [InlineData("status")] [InlineData("actor")]
    [InlineData("recorder")] [InlineData("time")] [InlineData("version")] [InlineData("source")] [InlineData("target")]
    [InlineData("amount")] [InlineData("reversal")] [InlineData("reason")] [InlineData("correlation")] [InlineData("currency")]
    public async Task An_unproven_owner_answer_never_becomes_a_work_rejection_success(string fault)
    {
        var run = new Rig();
        var v = Value(approve: false);
        v = fault switch
        {
            "company" => v with { CompanyId = Guid.NewGuid() },
            "id" => v with { Id = Guid.NewGuid() },
            "kind" => v with { Preparation = v.Preparation with { Kind = CashTransferKind.CurrencyExchange } },
            "status" => v with { Approval = v.Approval! with { Status = CashTransferApprovalStatusV1.Pending } },
            "actor" => v with { Approval = v.Approval! with { DecidedBy = "SENTETIK-other" } },
            "recorder" => v with { RecordedBy = Actor },
            "time" => v with { Approval = v.Approval! with { DecidedAtUtc = At.AddDays(-1) } },
            "version" => v with { Version = "2" },
            "currency" => v with { Preparation = v.Preparation with { SourceMoney = new("125.00", Guid.NewGuid()),
                TargetMoney = new("125.00", Guid.NewGuid()) } },
            "source" => v with { Preparation = v.Preparation with { SourceAccountId = Guid.NewGuid() } },
            "target" => v with { Preparation = v.Preparation with { TargetAccountId = Guid.NewGuid() } },
            "amount" => v with { Preparation = v.Preparation with { SourceMoney = new("126", Currency) } },
            "reversal" => v with { Approval = v.Approval! with { ReversalOccurredOn = OccurredOn.AddDays(-1) } },
            "reason" => v with { Approval = v.Approval! with { RejectionReason = "SENTETIK başka" } },
            _ => v,
        };
        run.Owner.Answer = new(CommandOutcome.Succeeded, v, false, fault == "correlation" ? "wrong" : "SENTETIK-work", []);

        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("1", false, Reason), "key", default));

        Assert.Equal(503, error.Status);
    }

    [Theory]
    [InlineData(false, null, "1")] [InlineData(false, " ", "1")] [InlineData(false, " SENTETIK", "1")]
    [InlineData(true, "note", "1")] [InlineData(true, null, "2")] [InlineData(true, null, "01")]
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
    public async Task A_reason_over_the_owners_1000_characters_calls_no_owner()
    {
        var run = new Rig();
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("1", false, new string('x', 1001)), "key", default));
        Assert.Equal(400, error.Status);
        Assert.Null(run.Owner.Rejected);
    }

    [Fact]
    public async Task The_recorder_cannot_open_the_decision_and_a_wrong_source_authority_is_unavailable()
    {
        var recorder = new Rig(Maker);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            recorder.Host.PreviewAsync(recorder.Source.Kind, Id, default))).Status);
        var wrong = new Rig();
        wrong.Source.Permission = FinancePermissionNames.ReceiptApprove;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            wrong.Host.PreviewAsync(wrong.Source.Kind, Id, default))).Status);
        Assert.Null(wrong.Owner.Approved);
    }

    [Fact]
    public async Task A_native_refusal_keeps_its_code_replay_and_original_correlation()
    {
        var run = new Rig();
        run.Owner.Answer = new(CommandOutcome.ValidationFailed, null, true, "SENTETIK-terminal",
            [new("targetMoney.amount", TreasuryBalanceAnswer.InsufficientCode)]);
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("1", false, Reason), "key", default));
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
                [Source], new NoDelegations(), fence, null!, null!, cashTransfers: Owner);
        }
    }

    private sealed class Source : IWorkApprovalDecisionSourceV1
    {
        public bool Pending = true;
        public string Version = "1";
        public Guid? TargetCurrency;
        public string Permission = FinancePermissionNames.CashTransferApprove;
        public string Module => "finance";
        public string Kind => WorkDecisionHostV1.CashTransfer;
        public string ApproverPermission => Permission;

        public Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 c, Guid id, CancellationToken t) =>
            Task.FromResult<WorkApprovalDecisionSnapshotV1?>(new(Company,
                new(Module, Kind, Id, "SENTETIK-VRM-1", At, "/onaylarim/finance.cash-transfer.v1/" + Id, Maker,
                    [new("finance.cash-transfer-approval-required", null, "125", null, null)],
                    [
                        new("cash-transfer", "SENTETIK-VRM-1", Id, null),
                        new("source-account", "SENTETIK banka", SourceAccount, null),
                        new("target-account", "SENTETIK kasa", TargetAccount, null),
                        new("currency", "SENTETIK", Currency, null),
                        .. (TargetCurrency is { } target ? [new WorkApprovalReferenceV1("target-currency", "SENTETIK", target, null)]
                            : Array.Empty<WorkApprovalReferenceV1>()),
                    ]), Version, Pending));

        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 c, int max, CancellationToken t) =>
            throw new NotSupportedException();
    }

    private sealed class Owner : ICashTransferApprovalService
    {
        public ApproveCashTransferRequest? Approved;
        public RejectCashTransferRequest? Rejected;
        public string? Key;
        public CashTransferCommandResult Answer = new(CommandOutcome.Succeeded, Value(true), false, "SENTETIK-work", []);

        public Task<CashTransferCommandResult> ApproveAsync(FinanceContext c, CommandMetadata m, ApproveCashTransferRequest r,
            CancellationToken t)
        {
            Approved = r;
            Key = m.IdempotencyKey;
            return Task.FromResult(Answer);
        }

        public Task<CashTransferCommandResult> RejectAsync(FinanceContext c, CommandMetadata m, RejectCashTransferRequest r,
            CancellationToken t)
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
