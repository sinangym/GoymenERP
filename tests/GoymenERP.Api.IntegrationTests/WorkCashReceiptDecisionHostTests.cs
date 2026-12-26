using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using GoymenERP.Modules.Work.Infrastructure.Delegations;

namespace GoymenERP.Api.IntegrationTests;

// E-35 (FNS-D207, FNS-D210, FNS-D211, FNS-D214): synthetic owner/authority composition, not SQL or HTTP acceptance.
// Onaylarım approves through the owner's ApproveAsync and rejects through RejectOnDecisionDayAsync (no date is sent; the
// owner books the rejection day); an unproven owner answer is never Work success.
public sealed class WorkCashReceiptDecisionHostTests
{
    private static readonly Guid Company = Guid.NewGuid(), Id = Guid.NewGuid(), Party = Guid.NewGuid(), Account = Guid.NewGuid(),
        Cash = Guid.NewGuid(), Currency = Guid.NewGuid(), Reversal = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private const string Actor = "SENTETIK-checker", Maker = "SENTETIK-cashier", Reason = "SENTETIK sayım farkı";

    private static SourceDetail Value(bool approve) => new(
        new SourceSummary(Id, Company, "SENTETIK-KTH-1", "3",
            approve ? SourceStage.Recorded : SourceStage.Reversed, Party, Account, Cash, Currency, new DateOnly(2026, 12, 15),
            null, new AmountView(AmountDisclosure.Visible, new MoneyText("125.00", Currency)),
            FinanceTreasuryAccountKindV1.Cash,
            approve ? CashReceiptApprovalStatusV1.Approved : CashReceiptApprovalStatusV1.Rejected),
        new ProfileReference("SENTETIK", "1"), null, null, At, approve ? null : Reversal, null,
        new UnallocatedView(AllocationKnowledge.Known, new AmountView(AmountDisclosure.Visible, new MoneyText("125.00", Currency))),
        CashApproval: new CashReceiptApprovalView(approve ? CashReceiptApprovalStatusV1.Approved : CashReceiptApprovalStatusV1.Rejected,
            Actor, At.AddHours(1), approve ? null : Reason));

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Approve_and_reject_call_only_the_owner_commands_and_a_reject_sends_no_date(bool approve, bool replay)
    {
        var run = new Rig();
        run.Source.Pending = !replay;
        run.Source.Version = replay ? "3" : "2";
        run.Owner.Answer = new(CommandOutcome.Succeeded, Value(approve), replay, replay ? "SENTETIK-original" : "SENTETIK-work", []);

        var preview = await run.Host.PreviewAsync(run.Source.Kind, Id, default);
        Assert.False(preview.ApprovalReasonRequired);
        Assert.True(preview.RejectionSupported);
        var result = await run.Host.DecideAsync(run.Source.Kind, Id, new("2", approve, approve ? null : Reason), "original-key", default);

        Assert.Equal((approve ? "Approved" : "Rejected", replay), (result.State, result.Replayed));
        Assert.Equal("original-key", run.Owner.Key);
        if (approve)
        {
            Assert.Equal(new ApproveCashReceiptRequest(Id, "2"), run.Owner.Approved);
            Assert.Null(run.Owner.Rejected);
        }
        else
        {
            Assert.Equal(new RejectCashReceiptOnDecisionDayRequest(Id, "2", Reason), run.Owner.Rejected);
            Assert.Null(run.Owner.Approved);
        }
    }

    [Theory]
    [InlineData("company")] [InlineData("id")] [InlineData("kind")] [InlineData("status")] [InlineData("actor")]
    [InlineData("time")] [InlineData("version")] [InlineData("party")] [InlineData("cash")] [InlineData("currency")]
    [InlineData("amount")] [InlineData("reversal")] [InlineData("reason")] [InlineData("correlation")]
    public async Task An_unproven_owner_answer_never_becomes_a_work_rejection_success(string fault)
    {
        var run = new Rig();
        var v = Value(approve: false);
        v = fault switch
        {
            "company" => v with { Source = v.Source with { CompanyId = Guid.NewGuid() } },
            "id" => v with { Source = v.Source with { Id = Guid.NewGuid() } },
            "kind" => v with { Source = v.Source with { TreasuryKind = null } },
            "status" => v with { CashApproval = v.CashApproval! with { Status = CashReceiptApprovalStatusV1.Pending } },
            "actor" => v with { CashApproval = v.CashApproval! with { DecidedBy = Maker } },
            "time" => v with { CashApproval = v.CashApproval! with { DecidedAtUtc = At.AddDays(-1) } },
            "version" => v with { Source = v.Source with { Version = "4" } },
            "party" => v with { Source = v.Source with { PartyId = Guid.NewGuid() } },
            "cash" => v with { Source = v.Source with { TreasuryAccountId = Guid.NewGuid() } },
            "currency" => v with { Source = v.Source with { CurrencyId = Guid.NewGuid() } },
            "amount" => v with { Source = v.Source with { Amount = new(AmountDisclosure.Visible, new MoneyText("126", Currency)) } },
            "reversal" => v with { ReversalSourceId = null },
            "reason" => v with { CashApproval = v.CashApproval! with { RejectionReason = "SENTETIK başka" } },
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
    public async Task A_reason_over_the_owners_1000_characters_calls_no_owner()
    {
        var run = new Rig();
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("2", false, new string('x', 1001)), "key", default));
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
        wrong.Source.Permission = FinancePermissionNames.ReverseApprove;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            wrong.Host.PreviewAsync(wrong.Source.Kind, Id, default))).Status);
        Assert.Null(wrong.Owner.Approved);
    }

    [Theory]
    [InlineData(true, "receipt-purpose-customer", "open-supplier-advance")]
    [InlineData(true, "receipt-purpose-advance-refund")]
    [InlineData(true, "receipt-purpose-return-refund")]
    [InlineData(false, "receipt-purpose-unknown")]
    [InlineData(false, "receipt-purpose-customer", "receipt-purpose-advance-refund")]
    [InlineData(false, "open-supplier-advance", "open-supplier-advance")]
    [InlineData(false, "expense-item")]
    public async Task The_chosen_purpose_and_open_advances_reach_the_approver_and_nothing_else_does(bool shown, params string[] roles)
    {
        // FNS-D263 (b)
        var run = new Rig();
        run.Source.Extra = [.. roles.Select(role => new WorkApprovalReferenceV1(role, "SENTETIK", null, null))];
        if (shown)
        {
            var preview = await run.Host.PreviewAsync(run.Source.Kind, Id, default);
            Assert.Equal(roles, preview.References.Skip(5).Select(reference => reference.Role));
            return;
        }

        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.PreviewAsync(run.Source.Kind, Id, default))).Status);
    }

    /// <summary>
    /// FNS-D312: every purpose a receipt can carry has one role, and the decision host and the screen both know it.
    /// A purpose missing in one of them left its cash receipt neither approvable nor rejectable.
    /// </summary>
    [Fact]
    public async Task Every_receipt_purpose_reaches_the_approver_in_the_source_the_host_and_the_screen()
    {
        var roles = Enum.GetValues<ManualReceiptPurposeV1>().Select(FinanceCashReceiptWorkInboxSourceV1.RoleOf).ToArray();
        Assert.Equal(roles.Length, roles.Distinct(StringComparer.Ordinal).Count());
        Assert.All(roles, role => Assert.StartsWith("receipt-purpose-", role, StringComparison.Ordinal));
        foreach (var role in roles)
        {
            var run = new Rig();
            run.Source.Extra = [new WorkApprovalReferenceV1(role, "SENTETIK", null, null)];
            Assert.Equal(role, (await run.Host.PreviewAsync(run.Source.Kind, Id, default)).References[^1].Role);
        }

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent!;
        var screen = Path.Combine(root.FullName, "src", "frontend", "goymen-erp-web", "src", "work");
        foreach (var file in new[] { "workCashReceiptDecision.ts", Path.Combine("inboxKinds", "financeAccountingText.ts") })
        {
            var known = System.Text.RegularExpressions.Regex.Matches(await File.ReadAllTextAsync(Path.Combine(screen, file)), "'(receipt-purpose-[a-z-]+)'")
                .Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal);
            Assert.Equal(roles.Order(StringComparer.Ordinal), known);
        }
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
                [Source], new NoDelegations(), fence, null!, null!, cashReceipts: Owner);
        }
    }

    private sealed class Source : IWorkApprovalDecisionSourceV1
    {
        public bool Pending = true;
        public string Version = "2";
        public string Permission = FinancePermissionNames.ReceiptApprove;
        public WorkApprovalReferenceV1[] Extra = [];
        public string Module => "finance";
        public string Kind => WorkDecisionHostV1.CashReceipt;
        public string ApproverPermission => Permission;

        public Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 c, Guid id, CancellationToken t) =>
            Task.FromResult<WorkApprovalDecisionSnapshotV1?>(new(Company,
                new(Module, Kind, Id, "SENTETIK-KTH-1", At, "/onaylarim/finance.cash-receipt.v1/" + Id, Maker,
                    [new("finance.cash-receipt-approval-required", null, "125", null, null)],
                    [
                        new("manual-receipt", "SENTETIK-KTH-1", Id, "/finans/tahsilatlar/" + Id),
                        new("party", "SENTETIK", Party, null), new("company-account", "SENTETIK", Account, null),
                        new("cash-account", "SENTETIK kasa", Cash, null), new("currency", "SENTETIK", Currency, null),
                        .. Extra,
                    ]), Version, Pending));

        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 c, int max, CancellationToken t) =>
            throw new NotSupportedException();
    }

    private sealed class Owner : ICashReceiptApprovalService
    {
        public ApproveCashReceiptRequest? Approved;
        public RejectCashReceiptOnDecisionDayRequest? Rejected;
        public string? Key;
        public CommandResult Answer = new(CommandOutcome.Succeeded, Value(true), false, "SENTETIK-work", []);

        public Task<CommandResult> ApproveAsync(FinanceContext c, CommandMetadata m, ApproveCashReceiptRequest r, CancellationToken t)
        {
            Approved = r;
            Key = m.IdempotencyKey;
            return Task.FromResult(Answer);
        }

        public Task<CommandResult> RejectAsync(FinanceContext c, CommandMetadata m, RejectCashReceiptRequest r, CancellationToken t) =>
            throw new NotSupportedException("Onaylarım never sends a rejection date (FNS-D214).");

        public Task<CommandResult> RejectOnDecisionDayAsync(FinanceContext c, CommandMetadata m,
            RejectCashReceiptOnDecisionDayRequest r, CancellationToken t)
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
