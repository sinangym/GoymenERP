using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Delegations;

namespace GoymenERP.Api.IntegrationTests;

// İP-15 3a-2 (Sinan #1189 7874130749, 7886712243 and the 20 December decisions): synthetic owner/authority composition,
// not SQL or HTTP acceptance. Onaylarım decides an expense claim only through the owner's DecideAsync; an unproven owner
// answer is never Work success, and the owner's maker ≠ checker and step-role refusals reach the screen as a 422.
public sealed class WorkExpenseClaimDecisionHostTests
{
    private static readonly Guid Company = Guid.NewGuid(), Id = Guid.NewGuid(), Employee = Guid.NewGuid(), Currency = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 12, 20, 7, 0, 0, TimeSpan.Zero);
    private const string Actor = "SENTETIK-approver", Maker = "SENTETIK-clerk", Reason = "SENTETIK fiş okunmuyor";

    private static FinanceExpenseClaimViewV1 Claim(FinanceExpenseClaimStatusV1 status, string version = "3") =>
        new(Id, Employee, "SENTETIK-1", "SENTETIK Çalışan", Currency, "SENTETIK masraf", status, "12.5", version, Maker, At,
            At.AddHours(1), []);

    [Theory]
    [InlineData(true, FinanceExpenseClaimStatusV1.Approved, false)]
    [InlineData(true, FinanceExpenseClaimStatusV1.FirstApproved, false)]
    [InlineData(false, FinanceExpenseClaimStatusV1.Rejected, false)]
    [InlineData(true, FinanceExpenseClaimStatusV1.Approved, true)]
    public async Task A_decision_calls_only_the_owner_command_with_its_body_and_key(bool approve, FinanceExpenseClaimStatusV1 status,
        bool replay)
    {
        var run = new Rig();
        run.Source.Pending = !replay;
        run.Owner.Answer = new(CommandOutcome.Succeeded, Claim(status), null, replay, replay ? "SENTETIK-original" : "SENTETIK-work");

        var preview = await run.Host.PreviewAsync(run.Source.Kind, Id, default);
        Assert.True(preview.RejectionSupported);
        var result = await run.Host.DecideAsync(run.Source.Kind, Id, new("2", approve, approve ? null : Reason), "original-key", default);

        Assert.Equal((status.ToString(), replay), (result.State, result.Replayed));
        Assert.Equal(new DecideFinanceExpenseClaimV1(Id, "2", approve, approve ? null : Reason), run.Owner.Request);
        Assert.Equal("original-key", run.Owner.Key);
    }

    [Theory]
    [InlineData("id")] [InlineData("status")] [InlineData("version")] [InlineData("employee")] [InlineData("currency")]
    [InlineData("total")] [InlineData("correlation")] [InlineData("none")]
    public async Task An_unproven_owner_answer_never_becomes_work_success(string fault)
    {
        var run = new Rig();
        var claim = Claim(FinanceExpenseClaimStatusV1.Approved);
        claim = fault switch
        {
            "id" => claim with { Id = Guid.NewGuid() },
            "status" => claim with { Status = FinanceExpenseClaimStatusV1.Rejected },
            "version" => claim with { Version = "4" },
            "employee" => claim with { EmployeeId = Guid.NewGuid() },
            "currency" => claim with { CurrencyId = Guid.NewGuid() },
            "total" => claim with { Total = "12.6" },
            _ => claim,
        };
        run.Owner.Answer = new(CommandOutcome.Succeeded, fault == "none" ? null : claim, null, false,
            fault == "correlation" ? "wrong" : "SENTETIK-work");

        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("2", true, null), "key", default));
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
        Assert.Null(run.Owner.Request);
    }

    [Theory]
    [InlineData(CommandOutcome.Denied, FinanceExpenseClaimCodesV1.DeciderExcluded, 422)]
    [InlineData(CommandOutcome.Denied, FinanceExpenseClaimCodesV1.ApproverRoleMismatch, 422)]
    [InlineData(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SecondStepUnverifiable, 422)]
    [InlineData(CommandOutcome.Denied, null, 403)]
    [InlineData(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable, 503)]
    [InlineData(CommandOutcome.VersionConflict, null, 409)]
    public async Task An_owner_refusal_keeps_its_code_and_the_business_rule_refusals_are_a_422(CommandOutcome outcome, string? code,
        int status)
    {
        var run = new Rig();
        run.Owner.Answer = new(outcome, null, code, true, "SENTETIK-terminal");
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() =>
            run.Host.DecideAsync(run.Source.Kind, Id, new("2", true, null), "key", default));
        Assert.Equal((status, code), (error.Status, error.Code));
    }

    [Fact]
    public async Task The_maker_cannot_open_the_decision_and_a_wrong_source_permission_is_unavailable()
    {
        var maker = new Rig(Maker);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            maker.Host.PreviewAsync(maker.Source.Kind, Id, default))).Status);
        var wrong = new Rig();
        wrong.Source.Permission = FinanceExpenseClaimPermissionsV1.Manage;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            wrong.Host.PreviewAsync(wrong.Source.Kind, Id, default))).Status);
        Assert.Null(wrong.Owner.Request);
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
                [Source], new NoDelegations(), fence, null!, null!, expenseClaims: Owner);
        }
    }

    private sealed class Source : IWorkApprovalDecisionSourceV1
    {
        public bool Pending = true;
        public string Permission = FinanceExpenseClaimPermissionsV1.Approve;
        public string Module => "finance";
        public string Kind => WorkDecisionHostV1.ExpenseClaim;
        public string ApproverPermission => Permission;

        public Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 c, Guid id, CancellationToken t) =>
            Task.FromResult<WorkApprovalDecisionSnapshotV1?>(new(Company,
                new(Module, Kind, Id, "SENTETIK-MB-1", At, "/onaylarim/finance.expense-claim.v1/" + Id, Maker,
                    [new("finance.expense-claim-approval-required", null, "12.5", null, null)],
                    [
                        new("expense-claim", "SENTETIK-MB-1", Id, "/finans/masraf-beyanlari"),
                        new("employee", "SENTETIK", Employee, null), new("currency", "SENTETIK", Currency, null),
                    ]), "2", Pending));

        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 c, int max, CancellationToken t) =>
            throw new NotSupportedException();
    }

    private sealed class Owner : IFinanceExpenseClaimServiceV1
    {
        public DecideFinanceExpenseClaimV1? Request;
        public string? Key;
        public FinanceExpenseClaimCommandResultV1 Answer =
            new(CommandOutcome.Succeeded, Claim(FinanceExpenseClaimStatusV1.Approved), null, false, "SENTETIK-work");

        public Task<FinanceExpenseClaimCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
            DecideFinanceExpenseClaimV1 request, CancellationToken cancellationToken)
        {
            Request = request;
            Key = metadata.IdempotencyKey;
            return Task.FromResult(Answer);
        }

        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimListViewV1>> ListAsync(FinanceContext context, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimViewV1>> GetAsync(FinanceContext context, Guid claimId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimChoicesV1>> ChoicesAsync(FinanceContext context, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> SaveDraftAsync(FinanceContext context, CommandMetadata metadata, SaveFinanceExpenseClaimDraftV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> SubmitAsync(FinanceContext context, CommandMetadata metadata, ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> WithdrawAsync(FinanceContext context, CommandMetadata metadata, ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>> GetForDecisionAsync(FinanceContext context, Guid claimId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FinanceExpenseClaimCommandResultV1> ReturnToDraftAsync(FinanceContext context, CommandMetadata metadata, ChangeFinanceExpenseClaimStateV1 request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class NoDelegations : IWorkDelegationReaderV1
    {
        public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken t = default) =>
            Task.FromResult<WorkDelegationViewV1?>(null);
    }
}
