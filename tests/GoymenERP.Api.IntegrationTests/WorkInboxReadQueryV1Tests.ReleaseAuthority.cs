using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkInboxReadQueryV1Tests
{
    [Theory]
    [InlineData("measurement", false)][InlineData("policy", false)][InlineData("holiday", false)]
    [InlineData("measurement", true)][InlineData("policy", true)][InlineData("holiday", true)]
    public async Task Metadata_await_cannot_release_captured_cards_after_owner_grant_or_scope_changes(string phase, bool scoped)
    {
        var inside = Guid.NewGuid(); var outside = Guid.NewGuid();
        var source = new Source(scoped ? "inventory" : "finance", scoped ? "inventory.scoped.v1" : "finance.bank-account.v1",
            scoped ? "inventory.scoped.approve" : ErpPermissions.FinanceBankAccountApprove, scoped)
        {
            Result = context => WorkInboxSourceResultV1.Found(context.CompanyId,
                [Item(scoped ? "inventory" : "finance", scoped ? "inventory.scoped.v1" : "finance.bank-account.v1", First, Early, Maker)
                    with { Scope = scoped ? new(null, outside, null) : null }], false),
        };
        WorkInboxFixture fixture = null!;
        void Revoke() => fixture.Authority.Scopes[source.ApproverPermission] = scoped ? Scoped(locations: [inside]) : PermissionScope.Denied;
        var holidays = new Holidays(new SettingsWorkHolidayCalendarsV1(Company, []));
        fixture = Fixture([source], Defaults, holidays, duringPolicy: phase == "policy" ? Revoke : null);
        if (scoped) fixture.Authority.Scopes[source.ApproverPermission] = Scoped(locations: [inside, outside]);
        if (phase == "measurement") fixture.Measurements.DuringObservation = Revoke;
        if (phase == "holiday") holidays.During = Revoke;
        var result = await fixture.Query.ListAsync(null, null, default);
        Assert.Equal(WorkInboxReadOutcomeV1.Unavailable, result.Outcome); Assert.Null(result.Resource);
        Assert.Equal(1, source.Calls); Assert.Equal(2, fixture.Authority.BatchReads);
        Assert.Equal(new[] { source.ApproverPermission }, fixture.Authority.LastBatchPermissions);
        if (phase == "holiday") Assert.NotNull(holidays.Asked);
    }

    [Fact]
    public async Task An_owner_optional_sensitive_permission_change_invalidates_the_native_authority_revision_without_a_permission_manifest()
    {
        WorkInboxFixture fixture = null!;
        const string kind = "sales.risk-exception.v1";
        const string approve = "sales.orders.risk-exception.approve";
        var source = new Source("sales", kind, approve)
        {
            Result = context =>
            {
                var item = Item("sales", kind, First, Early, Maker);
                if (fixture.Authority.Scopes.TryGetValue(ErpPermissions.SalesOrdersPriceRead, out var price) && !price.IsGranted)
                    item = item with { Rules = [new("sales.rule", null, null, null, null)], References = [] };
                return WorkInboxSourceResultV1.Found(context.CompanyId, [item], false);
            },
        };
        fixture = Fixture([source], Defaults, duringPolicy: () => fixture.Authority.Scopes[ErpPermissions.SalesOrdersPriceRead] = PermissionScope.Denied);
        var withheld = await fixture.Query.ListAsync(null, null, default);
        Assert.Equal(WorkInboxReadOutcomeV1.Unavailable, withheld.Outcome); Assert.Null(withheld.Resource);
        Assert.Equal(new[] { approve }, fixture.Authority.LastBatchPermissions); // The native revision covers other authority rows too.
        var fresh = await fixture.Query.ListAsync(null, null, default);
        Assert.Equal(WorkInboxReadOutcomeV1.Found, fresh.Outcome);
        var card = Assert.Single(fresh.Resource!.Items);
        Assert.Null(Assert.Single(card.Explanation.Rules).Actual); Assert.Empty(card.Explanation.References);
        Assert.Equal(2, source.Calls); Assert.Equal(4, fixture.Authority.BatchReads);
    }

    [Theory]
    [InlineData("unsupported")][InlineData("company")][InlineData("actor")][InlineData("membership")]
    [InlineData("missing")][InlineData("exception")][InlineData("denied")][InlineData("scope-with-stale-revision")]
    public async Task Final_native_image_is_required_and_bound_to_the_actual_actor_company_permission_and_scope(string fault)
    {
        var source = new Source("finance", "finance.bank-account.v1", ErpPermissions.FinanceBankAccountApprove)
        { Result = context => WorkInboxSourceResultV1.Found(context.CompanyId, [Item("finance", "finance.bank-account.v1", First, Early, Maker)], false) };
        WorkInboxFixture fixture = null!;
        void Fault()
        {
            if (fault == "unsupported") { fixture.Authority.BatchUnavailable = true; return; }
            fixture.Authority.BatchTransform = batch => fault switch
            {
                "company" => batch with { CompanyId = OtherCompany },
                "actor" => batch with { ActorId = Maker },
                "denied" => AuthorityRevalidationBatch.Denied(Company),
                "membership" => batch with { Snapshot = new(batch.Snapshot.Revision, new HashSet<Guid>(), batch.Snapshot.PermissionScopes) },
                "missing" => batch with { Snapshot = new(batch.Snapshot.Revision, new HashSet<Guid> { Company }, new Dictionary<string, PermissionScope>()) },
                "scope-with-stale-revision" => batch with { Snapshot = new(batch.Snapshot.Revision, new HashSet<Guid> { Company },
                    new Dictionary<string, PermissionScope> { [source.ApproverPermission] = Scoped(locations: [First]) }) },
                _ => throw new InvalidOperationException("SENTETIK final image unavailable"),
            };
        }
        fixture = Fixture([source], Defaults, duringPolicy: Fault);
        var result = await fixture.Query.ListAsync(null, null, default);
        Assert.Equal(fault is "membership" or "denied" or "scope-with-stale-revision" ? WorkInboxReadOutcomeV1.Denied : WorkInboxReadOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Resource); Assert.Equal(2, fixture.Authority.BatchReads); Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task Equivalent_scope_sets_remain_readable_while_a_context_change_in_the_final_image_await_stays_denied()
    {
        var inside = Guid.NewGuid(); var second = Guid.NewGuid();
        var source = new Source("inventory", "inventory.scoped.v1", "inventory.scoped.approve", true)
        { Result = context => WorkInboxSourceResultV1.Found(context.CompanyId, [Item("inventory", "inventory.scoped.v1", First, Early, Maker) with { Scope = new(null, inside, null) }], false) };
        WorkInboxFixture fixture = null!;
        fixture = Fixture([source], Defaults, duringPolicy: () => fixture.Authority.Scopes[source.ApproverPermission] = Scoped(locations: [second, inside]));
        fixture.Authority.Scopes[source.ApproverPermission] = Scoped(locations: [inside, second]);
        var result = await fixture.Query.ListAsync(null, null, default);
        Assert.Equal(WorkInboxReadOutcomeV1.Found, result.Outcome); Assert.Single(result.Resource!.Items);
        fixture.Authority.DuringBatch = () => { if (fixture.Authority.BatchReads == 4) fixture.Company.Set(OtherCompany); };
        var lostContext = await fixture.Query.ListAsync(null, null, default);
        Assert.Equal(WorkInboxReadOutcomeV1.Denied, lostContext.Outcome); Assert.Null(lostContext.Resource);
    }
}
