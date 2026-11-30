using GoymenERP.Api.WorkRuntime;
using Microsoft.Extensions.DependencyInjection;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Work.Infrastructure.ApprovalFollowUp;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Host composition and fresh owner fence; synthetic owners do not prove SQL acceptance.</summary>
public sealed partial class WorkDecisionHostTests
{
    private static readonly Guid Company = Guid.Parse("d8210000-0000-4000-8000-000000000001");
    private static readonly Guid ItemId = Guid.Parse("d8210000-0000-4000-8000-000000000002");
    private static readonly Guid Actor = Guid.Parse("d8210000-0000-4000-8000-000000000003");
    [Theory]
    [InlineData("finance.cash-account.v1", true)]
    [InlineData("finance.cash-account.v1", false)]
    [InlineData("finance.cash-account-passivation.v1", true)]
    [InlineData("finance.cash-account-passivation.v1", false)]
    [InlineData("finance.cash-account-reactivation.v1", true)]
    [InlineData("finance.cash-account-reactivation.v1", false)]
    [InlineData("inventory.opening-cost.v1", true)]
    [InlineData("inventory.opening-cost.v1", false)]
    public async Task The_four_screenless_kinds_call_the_exact_owner_command_with_the_same_version_key_and_correlation(string kind, bool approve)
    {
        var run = new Run(kind);
        var version = (await run.Host.PreviewAsync(kind, ItemId, default)).SourceVersion;
        var result = await run.Host.DecideAsync(kind, ItemId, new(version, approve, kind == WorkDecisionHostV1.OpeningCost || !approve ? "SENTETIK" : null), "same-key", default);
        Assert.Equal(Company, result.CompanyId); Assert.Equal(ItemId, result.ItemId);
        Assert.Equal("SENTETIK-original", result.OriginalCorrelationId); Assert.True(result.Replayed);
        if (kind == WorkDecisionHostV1.OpeningCost)
        { Assert.Equal(approve ? InventoryOpeningCostDecisionKindV1.Approve : InventoryOpeningCostDecisionKindV1.Reject, run.Owner.InventoryDecision); }
        else
        { Assert.Equal((kind, approve, "7"), run.Owner.Command);
          Assert.Equal(kind == "finance.cash-account-passivation.v1" ? CashAccountStateChange.Passivation
              : kind == "finance.cash-account-reactivation.v1" ? CashAccountStateChange.Reactivation : (CashAccountStateChange?)null, run.Owner.Change); }
        Assert.Equal("same-key", run.Owner.Key); Assert.Equal("SENTETIK-correlation", run.Owner.Correlation);
    }
    [Fact]
    public async Task A_delegation_that_expires_inside_the_owner_command_is_denied_at_the_owners_next_fresh_fence()
    {
        var run = new Run("finance.cash-account.v1");
        run.Owner.BeforeLastFence = () => run.Delegations.Allowed = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.DecideAsync(run.Source.Kind, ItemId,
            new("7", true, null, Guid.NewGuid()), "late", default))).Status);
        Assert.False(run.Owner.Written);
        Assert.Equal(new[] { "lease.open", "owner.execute", "owner.fence", "owner.dispose", "lease.dispose" }, run.Events);
        Assert.True(run.Raw.Calls > 0); // The participant is additional evidence, never a replacement for native authority.
    }
    [Fact]
    public async Task Maker_foreign_company_missing_authority_and_unknown_kinds_never_reach_an_owner_command()
    {
        var run = new Run("finance.cash-account.v1");
        run.Source.Maker = Actor.ToString("D");
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.PreviewAsync(run.Source.Kind, ItemId, default))).Status);
        run.Source.Maker = "SENTETIK-maker"; run.Source.CompanyId = Guid.NewGuid();
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.PreviewAsync(run.Source.Kind, ItemId, default))).Status);
        run.Source.CompanyId = Company; run.Raw.Allowed = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.PreviewAsync(run.Source.Kind, ItemId, default))).Status);
        run.Raw.Allowed = true;
        Assert.Equal(404, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.PreviewAsync("payments.execute.v1", ItemId, default))).Status);
        Assert.Null(run.Owner.Key); Assert.False(run.Owner.Written);
    }
    [Fact]
    public async Task A_completed_owner_record_can_still_reach_the_original_receipt_and_the_scope_cannot_leak_to_the_next_command()
    {
        var run = new Run("finance.cash-account.v1"); run.Source.Pending = false;
        var result = await run.Host.DecideAsync(run.Source.Kind, ItemId, new("7", true, null, Guid.NewGuid()), "original-key", default);
        Assert.True(result.Replayed);
        Assert.Equal(new[] { "lease.open", "owner.execute", "owner.fence", "owner.commit", "owner.dispose", "lease.dispose" }, run.Events);
        var checkedBefore = run.Delegations.Calls;
        run.Delegations.Allowed = false;
        Assert.True((await run.Authority.RevalidatePermissionScopeAsync(run.Source.ApproverPermission, Company)).IsGranted);
        Assert.Equal(checkedBefore, run.Delegations.Calls);
    }
    [Fact]
    public async Task Registration_preserves_the_scoped_owner_authority_factory_and_removes_the_extra_fence_after_disposal()
    {
        var raw = new RawAuthority(); var services = new ServiceCollection(); var factories = 0;
        services.AddScoped<IErpAuthorityRevalidationService>(_ => { factories++; return raw; });
        services.AddWorkDecisionHostV1();
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        var authority = scope.ServiceProvider.GetRequiredService<IErpAuthorityRevalidationService>();
        var fence = scope.ServiceProvider.GetRequiredService<WorkDecisionExecutionFenceV1>();
        Assert.True((await authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, Company)).IsGranted);
        using (fence.Enter(_ => Task.FromResult(false)))
            Assert.False((await authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, Company)).IsGranted);
        Assert.True((await authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, Company)).IsGranted);
        Assert.Equal(1, factories); Assert.Equal(3, raw.Calls);
        // A SQL-less composition can resolve the deferred participant without native resources.
        var deferred = scope.ServiceProvider.GetRequiredService<IWorkDecisionDelegationLeaseFactoryV1>();
        var source = new Source("finance.cash-account.v1");
        var item = new WorkInboxItemV1("finance", source.Kind, ItemId, "SENTETIK", DateTimeOffset.UtcNow, "/", null, [], []);
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => deferred.OpenAsync(Guid.NewGuid(), source, item, default))).Status);
        Assert.Equal(1, factories); Assert.Equal(3, raw.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delegation_lifetime_is_checked_after_the_last_native_single_or_paired_authority_await(bool paired)
    {
        var fence = new WorkDecisionExecutionFenceV1();
        var valid = true;
        var raw = new LeaseCallbackAuthority(() => valid = false);
        var authority = new WorkDecisionAuthorityV1(raw, fence);
        using (fence.Enter(_ => Task.FromResult(valid), _ => { if (!valid) throw new WorkDecisionException(403); }))
        {
            var error = await Assert.ThrowsAsync<WorkDecisionException>(async () =>
            {
                if (paired) await authority.RevalidatePermissionScopesAsync([ErpPermissions.FinanceCashAccountApprove], Company);
                else await authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, Company);
            });
            Assert.Equal(403, error.Status);
            Assert.Equal(1, raw.Calls);
        }
        Assert.True((await authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, Company)).IsGranted);
    }

    private sealed class LeaseCallbackAuthority(Action afterRead) : IErpAuthorityRevalidationService
    {
        public int Calls;
        private static PermissionScope Granted() => new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
        public async Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        { Calls++; await Task.Yield(); afterRead(); return Granted(); }
        public async Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId, CancellationToken cancellationToken = default)
        {
            Calls++; await Task.Yield(); afterRead();
            return new AuthorityRevalidationBatch(companyId, Actor.ToString("D"), new AuthorizationSnapshot("synthetic", new HashSet<Guid> { companyId },
                permissions.ToDictionary(permission => permission, _ => Granted())));
        }
    }

    [Fact]
    public async Task Delegation_expiry_in_owner_cleanup_withholds_committed_result_and_disposes_lease_after_owner_cleanup()
    {
        var run = new Run("finance.cash-account.v1");
        run.Owner.AfterDispose = () => run.Delegations.Allowed = false;
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => run.Host.DecideAsync(run.Source.Kind, ItemId,
            new("7", true, null, Guid.NewGuid()), "retained", default))).Status);
        Assert.True(run.Owner.Written);
        Assert.Equal(new[] { "lease.open", "owner.execute", "owner.fence", "owner.commit", "owner.dispose", "lease.dispose" }, run.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Identity_system_persona_survives_directory_and_native_lease_mapping_for_the_shared_general_manager_policy(bool systemRecipient)
    {
        var target = Guid.NewGuid();
        var sender = new PermissionHolderV1(Actor, true, [], [], [], IsGeneralManager: true);
        var receiver = new PermissionHolderV1(target, true, [], [], [],
            ModuleManagerScope: new(true, [], [], []), IsSystemAdministrator: systemRecipient);
        var port = new PersonaHolderPort([sender, receiver]);
        var source = new Source("finance.cash-account.v1");
        var directory = await new WorkIdentityPermissionHolderDirectoryV1(port).ListHoldersAsync(Company, source.ApproverPermission);
        Assert.Equal(new PermissionHolderListRequestV1(Company, source.ApproverPermission), port.Request);
        // The native transaction-bound lease calls this same map on the actual Identity participant proof.
        var native = new WorkPermissionHoldersV1(true,
            [WorkIdentityPermissionHolderDirectoryV1.Map(sender), WorkIdentityPermissionHolderDirectoryV1.Map(receiver)]);
        foreach (var answer in new[] { directory, native })
        {
            var mapped = Assert.Single(answer.Holders, holder => holder.UserId == target);
            Assert.Equal(systemRecipient, mapped.IsSystemAdministrator);
            Assert.True(mapped.ModuleManagerScope!.IsCompanyWide);
            if (systemRecipient)
            {
                var refusal = Assert.Throws<WorkDelegationException>(() =>
                    WorkDelegationServiceV1.ValidateHolders(source, answer, Actor, target));
                Assert.Equal((422, WorkDelegationCodesV1.MissingPermission), (refusal.Status, refusal.Code));
            }
            else Assert.Equal(target, WorkDelegationServiceV1.ValidateHolders(source, answer, Actor, target).Delegate.UserId);
        }
    }

    private sealed class PersonaHolderPort(IReadOnlyList<PermissionHolderV1> holders) : IPermissionHolderListPortV1
    {
        public PermissionHolderListRequestV1? Request;
        public Task<PermissionHolderListAnswerV1> ListAsync(PermissionHolderListRequestV1 request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Request = request;
            return Task.FromResult(new PermissionHolderListAnswerV1(UserDirectoryOutcomeV1.Found, holders));
        }
    }

    private sealed class Run
    {
        public readonly RawAuthority Raw = new(); public readonly Delegations Delegations = new(); public readonly Source Source;
        public readonly List<string> Events = [];
        public readonly Owner Owner; public readonly WorkDecisionAuthorityV1 Authority; public readonly WorkDecisionHostV1 Host;
        public Run(string kind, Guid? actualCompany = null, string? actualActor = null)
        {
            var company = new CompanyContext(); company.Set(actualCompany ?? Company);
            var correlation = new CorrelationContext(); correlation.Set("SENTETIK-correlation", null, "api", null, null);
            var fence = new WorkDecisionExecutionFenceV1(); Authority = new(Raw, fence); Delegations.Authority = Authority;
            Source = new(kind) { CompanyId = actualCompany ?? Company }; Owner = new(Authority, Source, Events);
            Host = new(company, new User(actualActor, actualCompany), correlation, Authority, [Source], Delegations, fence, Owner, Owner,
                delegationLeases: new SyntheticWorkDecisionDelegationLeaseFactoryV1(Delegations, () => Delegations.Allowed,
                    Events.Add, () => Assert.Equal("owner.dispose", Events.Last())));
        }
    }
    private sealed class RawAuthority : IErpAuthorityRevalidationService
    {
        public bool Allowed = true; public int Calls;
        public bool Costs = true; public int ApprovalReads; public Action? BeforeFinalApproval; public Action? BeforeBatch;
        public string? BatchFault; public IReadOnlyCollection<string>? BatchPermissions;
        private PermissionScope Scope(string permission) => Allowed && (permission != ErpPermissions.InventoryAverageCostRead || Costs)
            ? new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied;
        public async Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId, CancellationToken cancellationToken = default)
        {
            await Task.Yield(); cancellationToken.ThrowIfCancellationRequested(); BeforeBatch?.Invoke(); BatchPermissions = permissions;
            if (BatchFault == "unsupported") return null;
            return new(BatchFault == "company" ? Guid.NewGuid() : companyId,
                BatchFault == "actor" ? "SENTETIK-other-actor" : Actor.ToString("D"),
                new AuthorizationSnapshot("SENTETIK-opening-cost-current", new HashSet<Guid> { companyId },
                    permissions.ToDictionary(permission => permission, Scope)));
        }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (permission == ErpPermissions.InventoryOpeningCostApprove && ++ApprovalReads == 3) BeforeFinalApproval?.Invoke();
            return Task.FromResult(Scope(permission));
        }
    }
    private sealed class Delegations : IWorkDelegationReaderV1
    {
        public bool Allowed = true; public int Calls; public IErpAuthorityRevalidationService Authority = null!;
        public async Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken cancellationToken = default)
        {
            Calls++; await Authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, Company, cancellationToken);
            return Allowed ? new(id, Company, item.Kind, ErpPermissions.FinanceCashAccountApprove, Guid.NewGuid(), Actor,
                DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), "1", Actor, DateTimeOffset.UtcNow, "SENTETIK", null, null, null) : null;
        }
    }
    private sealed class Source(string kind) : IWorkApprovalDecisionSourceV1
    {
        public Guid CompanyId = Company; public string Maker = "SENTETIK-maker"; public bool Pending = true;
        public string Version = "7";
        public readonly DateTimeOffset WaitingSince = new(2026, 11, 16, 7, 0, 0, TimeSpan.Zero);
        public IReadOnlyList<WorkApprovalRuleResultV1> Rules = [];
        public IReadOnlyList<WorkApprovalReferenceV1> References = [];
        public string Module => kind.StartsWith("finance", StringComparison.Ordinal) ? "finance" : "inventory";
        public string Kind => kind;
        public string ApproverPermission => kind switch {
            WorkDecisionHostV1.OpeningCost => ErpPermissions.InventoryOpeningCostApprove,
            "finance.cash-account-passivation.v1" => ErpPermissions.FinanceCashAccountPassivationApprove,
            "finance.cash-account-reactivation.v1" => ErpPermissions.FinanceCashAccountReactivationApprove,
            _ => ErpPermissions.FinanceCashAccountApprove };
        public Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 context, Guid itemId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkApprovalDecisionSnapshotV1?>(new(CompanyId, new(Module, Kind, itemId, "SENTETIK source", WaitingSince,
                "/onaylarim", Maker, Rules, References), kind == WorkDecisionHostV1.OpeningCost ? "submission/" + itemId.ToString("D") : Version, Pending));
        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
    private sealed class User(string? actorId = null, Guid? companyId = null) : ICurrentUser
    {
        public bool IsAuthenticated => true; public string? UserId => actorId ?? Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([companyId ?? Company]); public bool CanAccessCompany(Guid requestedCompany) => requestedCompany == (companyId ?? Company);
    }
    private sealed class Owner(IErpAuthorityRevalidationService authority, Source source, List<string> events) : IFinanceCashAccountMaster, IInventoryOpeningCostCommandV1
    {
        public (string, bool, string)? Command; public string? Key; public string? Correlation; public bool Written; public Action? BeforeLastFence; public Action? AfterDispose;
        public InventoryOpeningCostDecisionKindV1 InventoryDecision; public CashAccountStateChange? Change;
        private async Task<CashAccountCommandResult> Decide(FinanceContext context, CommandMetadata metadata, string version, bool approve)
        {
            events.Add("owner.execute");
            try
            {
                Key = metadata.IdempotencyKey; Correlation = context.CorrelationId; Command = (source.Kind, approve, version);
                BeforeLastFence?.Invoke();
                events.Add("owner.fence");
                if (!(await authority.RevalidatePermissionScopeAsync(source.ApproverPermission, context.CompanyId)).IsGranted)
                    return new(CommandOutcome.Denied, null, false, context.CorrelationId, []);
                Written = true;
                events.Add("owner.commit");
                return new(CommandOutcome.Succeeded, new(ItemId, Company, Guid.NewGuid(), "SENTETIK cash", CashAccountStatus.Approved, true, null, null, "8"), true, "SENTETIK-original", []);
            }
            finally { events.Add("owner.dispose"); AfterDispose?.Invoke(); }
        }
        public Task<CashAccountCommandResult> ApproveAsync(FinanceContext c, CommandMetadata m, CashAccountApproveRequest r, CancellationToken t) => Decide(c,m,r.ExpectedVersion,true);
        public Task<CashAccountCommandResult> RejectAsync(FinanceContext c, CommandMetadata m, CashAccountRejectRequest r, CancellationToken t) => Decide(c,m,r.ExpectedVersion,false);
        public Task<CashAccountCommandResult> ApproveStateChangeAsync(FinanceContext c, CommandMetadata m, CashAccountStateChange k, CashAccountStateChangeRequest r, CancellationToken t) { Change = k; return Decide(c,m,r.ExpectedVersion,true); }
        public Task<CashAccountCommandResult> RejectStateChangeAsync(FinanceContext c, CommandMetadata m, CashAccountStateChange k, CashAccountStateChangeRejectRequest r, CancellationToken t) { Change = k; return Decide(c,m,r.ExpectedVersion,false); }
        public Task<CashAccountCommandResult> ProposeAsync(FinanceContext c, CommandMetadata m, CashAccountProposeRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<CashAccountCommandResult> ProposeStateChangeAsync(FinanceContext c, CommandMetadata m, CashAccountStateChange k, CashAccountStateChangeRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<CashAccountMasterPage>> ListAsync(FinanceContext c, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<CashAccountView>> GetAsync(FinanceContext c, Guid id, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<CashAccountCurrencyCandidates>> CurrencyCandidatesAsync(FinanceContext c, CancellationToken t) => throw new NotSupportedException();
        public Task<InventoryOpeningCostResultV1> SubmitAsync(SubmitInventoryOpeningCostV1 r, InventoryCommandMetadata m, CancellationToken t = default) => throw new NotSupportedException();
        public Task<InventoryOpeningCostResultV1> DecideAsync(Guid id, DecideInventoryOpeningCostV1 r, InventoryCommandMetadata m, CancellationToken t = default)
        { InventoryDecision = r.Decision; Key = m.IdempotencyKey; Correlation = m.CorrelationId;
          return Task.FromResult(new InventoryOpeningCostResultV1(new(id, Company, Guid.NewGuid(), Guid.NewGuid(), "12.3", "SENTETIK", DateTimeOffset.UtcNow,
              r.Decision == InventoryOpeningCostDecisionKindV1.Approve ? "Approved" : "Rejected", null), true, "SENTETIK-original")); }
    }
}
