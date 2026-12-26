using System.Reflection;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Delegations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-031: the Work decision of one purchase order line becomes the Purchasing owner's own command. Synthetic owners.</summary>
public sealed class WorkPurchaseOrderLineDecisionHostTests
{
    private static readonly Guid Company = Guid.Parse("d8230000-0000-4000-8000-000000000001");
    private static readonly Guid Order = Guid.Parse("d8230000-0000-4000-8000-000000000011");
    private static readonly Guid Line = Guid.Parse("d8230000-0000-4000-8000-000000000012");
    private const string Actor = "SENTETIK-reviewer";

    [Theory]
    [InlineData("purchasing.order-line-stock.v1", "stock", "Stock", "Owner", true)]
    [InlineData("purchasing.order-line-department.v1", "department", "Department", "Owner", false)]
    [InlineData("purchasing.order-line-general-manager.v1", "department", "Department", "GeneralManager", true)]
    [InlineData("purchasing.order-line-general-manager.v1", "investment", "Investment", "GeneralManager", false)]
    [InlineData("purchasing.order-line-second-manager.v1", "investment", "Investment", "SecondManager", true)]
    public async Task A_line_decision_reaches_the_owner_with_its_order_kind_step_and_reason(string work, string rule, string kind, string step, bool approve)
    {
        var (host, calls) = Host(work, "purchasing.order-line-" + rule);

        var result = await host.DecideAsync(work, Line, new("7", approve, approve ? null : "SENTETIK gerek yok"), "line-key", default);

        Assert.Equal((Line, "Draft", true, "SENTETIK-original"), (result.ItemId, result.State, result.Replayed, result.OriginalCorrelationId));
        var call = Assert.Single(calls);
        Assert.Equal((nameof(IPurchasingService.DecideOrderLineAsync), Order, Line), (call.Method, (Guid)call.Args[0]!, (Guid)call.Args[1]!));
        Assert.Equal(new DecidePurchaseOrderLineRequest("7", kind, step, approve, approve ? null : "SENTETIK gerek yok"), call.Args[2]);
        Assert.Equal("line-key", ((PurchasingCommandMetadata)call.Args[3]!).IdempotencyKey);
    }

    [Fact]
    public async Task The_owners_refusal_keeps_its_code_and_an_item_without_a_known_kind_never_reaches_the_owner()
    {
        const string work = "purchasing.order-line-department.v1";
        var (host, _) = Host(work, "purchasing.order-line-department", new PurchasingServiceException(409, PurchasingProblemCodesV1.OrderLineApproverUndefined));
        var refused = await Assert.ThrowsAsync<WorkDecisionException>(() => host.DecideAsync(work, Line, new("7", true, null), "k", default));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApproverUndefined), (refused.Status, refused.Code));

        var (unknown, calls) = Host(work, "purchasing.order-line-other");
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => unknown.DecideAsync(work, Line, new("7", true, null), "k", default))).Status);
        Assert.Empty(calls);
    }

    private static (WorkDecisionHostV1 Host, List<(string Method, object?[] Args)> Calls) Host(string kind, string rule, Exception? refusal = null)
    {
        var calls = new List<(string, object?[])>();
        var company = new CompanyContext();
        company.Set(Company);
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-correlation", null, "api", null, null);
        var fence = new WorkDecisionExecutionFenceV1();
        var owner = DispatchProxy.Create<IPurchasingService, OwnerProxy>();
        ((OwnerProxy)(object)owner).Handler = (method, args) =>
        {
            calls.Add((method.Name, args));
            return refusal is not null
                ? Task.FromException<PurchaseOrderResponse>(refusal)
                : Task.FromResult(new PurchaseOrderResponse(new(new(Order, Company, "Draft", "8", Company, Company, null,
                    new DateOnly(2026, 12, 23), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 2), []), true, "SENTETIK-original"));
        };
        return (new(company, new User(), correlation, new WorkDecisionAuthorityV1(new Authority(), fence), [new Source(kind, rule)], new NoDelegations(), fence, null!, null!,
            purchasing: owner), calls);
    }

    public class OwnerProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[], object?> Handler { get; set; } = (_, _) => throw new NotSupportedException();
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args!);
    }

    private sealed class Source(string kind, string rule) : IWorkApprovalDecisionSourceV1
    {
        public string Module => "purchasing";
        public string Kind => kind;
        public string ApproverPermission => PurchaseOrderLineWorkStepV1.All.Single(step => step.WorkKind == kind).Permission;

        public Task<WorkApprovalDecisionSnapshotV1?> ReadDecisionAsync(WorkInboxSourceContextV1 context, Guid itemId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkApprovalDecisionSnapshotV1?>(new(Company, new(Module, Kind, itemId, "SENTETIK / 1", DateTimeOffset.UtcNow,
                $"/onaylarim/{Kind}/{itemId:D}", "SENTETIK-maker", [new(rule, null, null, null, null)],
                [new("purchase-order", "SENTETIK", Order, $"/satinalma/siparisler/{Order:D}")]), "7", true));

        public Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class NoDelegations : IWorkDelegationReaderV1
    {
        public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken cancellationToken = default) =>
            Task.FromResult<WorkDelegationViewV1?>(null);
    }

    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => Actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([Company]);
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
