using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D160 on real SQL Server, through the real service, store and Identity permissions: who approves a department line above the limit when
/// a general manager prepared the order. SENTETIK people, price and limit; the line is 20.00, the limit 19.99.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_order_a_general_manager_prepared_gets_the_responsible_persons_and_the_second_managers_approval_or_waits()
    {
        await using Run run = await Run.StartAsync();
        Guid manager = Guid.NewGuid(), otherManager = Guid.NewGuid(), responsible = Guid.NewGuid(), second = Guid.NewGuid();
        await GrantLineApproversAsync(run, manager, otherManager, responsible, second);
        var managers = new List<Guid> { manager, otherManager };
        var (kind, investmentLimit) = (PurchaseOrderLineApprovalKind.Department, 5000m);

        // Four different people: the responsible person, then the second manager; another general manager does not step in.
        var usual = await PreparedAsync("usual", manager);
        await RefusedAsync(usual, manager, "Owner", 3, 403, "forbidden", responsible, second);
        await RefusedAsync(usual, second, "Owner", 3, 403, "forbidden", responsible, second);
        Assert.Equal("Draft", await ApproveAsync(usual, responsible, "Owner", 3, responsible, second));
        await RefusedAsync(usual, responsible, "GeneralManager", 4, 403, "forbidden", responsible, second);
        await RefusedAsync(usual, manager, "GeneralManager", 4, 403, "forbidden", responsible, second);
        await RefusedAsync(usual, otherManager, "GeneralManager", 4, 403, "forbidden", responsible, second);
        Assert.Equal("Approved", await ApproveAsync(usual, second, "GeneralManager", 4, responsible, second));
        Assert.Equal((2, 2), (await StepsAsync(usual.Order), await run.ScalarAsync<int>(
            "SELECT COUNT(DISTINCT RecordedBy) FROM purchasing.PurchaseOrderLineApprovalEvents WHERE OrderId = @id AND Decision = 1", ("@id", usual.Order))));

        // The second manager prepared the order (and is a general manager): the second approval waits.
        var prepared = await PreparedAsync("prepared", manager);
        Assert.Equal("Draft", await ApproveAsync(prepared, responsible, "Owner", 3, responsible, manager));
        await WaitsAsync(prepared, "GeneralManager", 4, responsible, manager);

        // The second manager gave the first approval as the responsible person: two duties are not two approvals.
        var twoDuties = await PreparedAsync("two-duties", manager);
        Assert.Equal("Draft", await ApproveAsync(twoDuties, second, "Owner", 3, second, second));
        await WaitsAsync(twoDuties, "GeneralManager", 4, second, second);

        // The second manager prepared an order whose responsible person is somebody else: a general manager still gives the second approval.
        var bySecond = await PreparedAsync("by-second", second);
        Assert.Equal("Draft", await ApproveAsync(bySecond, responsible, "Owner", 3, responsible, second));
        await RefusedAsync(bySecond, second, "GeneralManager", 4, 403, "forbidden", responsible, second);
        Assert.Equal("Approved", await ApproveAsync(bySecond, manager, "GeneralManager", 4, responsible, second));

        // The second manager is a general manager too: a first approval that leaves the second one to them is never theirs.
        managers.Add(second);
        var standIn = await PreparedAsync("stand-in", responsible);
        await RefusedAsync(standIn, second, "Owner", 3, 403, "forbidden", responsible, second);
        Assert.Equal("Draft", await ApproveAsync(standIn, manager, "Owner", 3, responsible, second));
        Assert.Equal("Approved", await ApproveAsync(standIn, second, "GeneralManager", 4, responsible, second));
        (kind, investmentLimit) = (PurchaseOrderLineApprovalKind.Investment, 19.99m);
        var investment = await PreparedAsync("investment", responsible);
        await RefusedAsync(investment, second, "GeneralManager", 3, 403, "forbidden", responsible, second);
        Assert.Equal("Draft", await ApproveAsync(investment, manager, "GeneralManager", 3, responsible, second));
        await RefusedAsync(investment, otherManager, "SecondManager", 4, 403, "forbidden", responsible, second);
        Assert.Equal("Approved", await ApproveAsync(investment, second, "SecondManager", 4, responsible, second));

        async Task<(Guid Order, Guid Line)> PreparedAsync(string key, Guid preparer)
        {
            Owners owners = Owners.For(CompanyA);
            var now = DateTimeOffset.UtcNow;
            var actor = preparer.ToString("D");
            var order = PurchaseOrder.Create(Guid.NewGuid(), CompanyA, owners.Party,
                PurchaseOrderMoney.Of(SettingsCurrencyIdentitiesV1.TurkishLira, "TRY", Guid.NewGuid(), 1, 2), now, actor);
            var line = order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Quantity.Of(4m, QuantityUnit.Kilogram), null,
                new PurchaseOrderLinePrice(5m, KgUnit), true, now).Id;
            await using StoreScope a = run.Store(CompanyA);
            await a.Store.StoreOrderAsync(run.Envelope("approvers-" + key, actor: actor), Hash("approvers-" + key), owners.Account, Day, () => order, VersionsOf(order));
            await a.Store.MutateOrderAsync(run.Envelope("approvers-kind-" + key, actor: actor), Hash("approvers-kind-" + key),
                PurchasingCommands.OrderLineClassifyV1, order.Id,
                (item, at) => item.ClassifyLine(item.Version, line, kind, kind == PurchaseOrderLineApprovalKind.Department ? LineDepartment : null, actor, at), LineClassifiedAudit);
            return (order.Id, line);
        }

        async Task<string> ApproveAsync((Guid Order, Guid Line) target, Guid actor, string step, long version, Guid owner, Guid secondManager)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var service = LineApprovalService(scope.ServiceProvider, actor, Policy(owner, secondManager));
            return (await service.DecideOrderLineAsync(target.Order, target.Line, new(version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                kind.ToString(), step, true, null), new($"SENTETIK-approvers-{Guid.NewGuid():N}", run.Correlation, null, AcceptanceTime))).Detail.Order.Status;
        }

        async Task RefusedAsync((Guid Order, Guid Line) target, Guid actor, string step, long version, int status, string code, Guid owner, Guid secondManager)
        {
            var before = await StepsAsync(target.Order);
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => ApproveAsync(target, actor, step, version, owner, secondManager));
            Assert.Equal((status, code), (refused.Status, refused.Code));
            Assert.Equal((before, version), (await StepsAsync(target.Order),
                await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", target.Order))));
        }

        async Task WaitsAsync((Guid Order, Guid Line) target, string step, long version, Guid owner, Guid secondManager)
        {
            foreach (var person in new[] { manager, otherManager, responsible, second })
                await RefusedAsync(target, person, step, version, 409, PurchasingProblemCodesV1.OrderLineNoOtherApprover, owner, secondManager);
            await using var scope = run.Factory.Services.CreateAsyncScope();
            var view = Assert.Single((await LineApprovalService(scope.ServiceProvider, manager, Policy(owner, secondManager))
                .GetOrderLineApprovalsAsync(target.Order)).Lines);
            Assert.Equal(("Waiting", step, PurchasingProblemCodesV1.OrderLineNoOtherApprover), (view.Status, view.NextStep, view.BlockedBy));
        }

        Task<int> StepsAsync(Guid order) => run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.PurchaseOrderLineApprovalEvents WHERE OrderId = @id AND Decision = 1", ("@id", order));

        PurchaseOrderLineApprovalPolicyV1 Policy(Guid owner, Guid secondManager) => new(CompanyA, 1, true, new(19.99m, investmentLimit), secondManager.ToString("D"),
            new Dictionary<Guid, string> { [LineDepartment] = owner.ToString("D") },
            GeneralManagerIds: [.. managers.Select(item => item.ToString("D"))],
            InvestmentApproverIds: [manager.ToString("D"), otherManager.ToString("D"), second.ToString("D")]);
    }

    private static PurchasingService LineApprovalService(IServiceProvider services, Guid actor, PurchaseOrderLineApprovalPolicyV1 policy,
        IPurchaseServiceOrderApprovalPreparationV1? serviceOrders = null)
    {
        var company = services.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var user = new ReturnDisclosureUser(actor);
        var correlation = services.GetRequiredService<ICorrelationContext>();
        correlation.Set("SENTETIK-line-approvers", null, SourceChannels.Web, "127.0.0.1", "SENTETIK-agent");
        return new PurchasingService(company, user, new ErpAuthorizationService(services.GetRequiredService<IdentityDbContext>(), user), correlation,
            new EligibleRevisionSupplier(), null, services.GetRequiredService<PurchaseUnitVerifier>(), services.GetRequiredService<IPurchasingStore>(),
            new PurchasingServiceBindings(), TimeProvider.System, serviceApprovalPreparation: serviceOrders, lineApprovalPolicies: new FixedLineApprovalPolicy(policy),
            orderApprovers: services.GetRequiredService<IPurchaseOrderApproverListPortV1>());
    }

    private static async Task GrantLineApproversAsync(Run run, params Guid[] people)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var role = new RoleDefinition(Guid.NewGuid(), $"LINE-APPROVERS-{Guid.NewGuid():N}", "SENTETIK line approvers", true);
        role.AddPermission(PurchasingPermissionManifestV1.OrdersRead);
        role.AddPermission(PurchasingPermissionManifestV1.OrdersApprove);
        role.AddPermission(ErpPermissions.PurchasingOrderLinesApproveDepartment);
        role.AddPermission(ErpPermissions.PurchasingOrderLinesApproveInvestment);
        identity.Roles.Add(role);
        foreach (var person in people)
        {
            identity.Users.Add(new UserAccount(person, "SENTETIK line approver", null));
            identity.RoleAssignments.Add(DisclosureAssignment(person, role.Id));
        }

        await identity.SaveChangesAsync();
    }

    private sealed class FixedLineApprovalPolicy(PurchaseOrderLineApprovalPolicyV1 policy) : IPurchaseOrderLineApprovalPolicyPortV1
    {
        public Task<PurchaseOrderLineApprovalPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(policy);
    }
}
