using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006 / ROL-D60 on REAL SQL: two representatives and one manager in two companies. The "all sales records" name is not
/// catalogued yet, so the service is bound to a catalogued one here. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesQuoteSqlServerRelationalAcceptanceTests
{
    private const string AllRecords = ErpPermissions.OrganizationSitesRead;
    private const string FirstRep = "SENTETIK-rep-1";
    private const string SecondRep = "SENTETIK-rep-2";
    private const string Manager = "SENTETIK-manager";

    [SqlServerFact]
    public async Task Two_representatives_and_a_manager_in_two_companies_see_only_their_quotes_and_pages_do_not_reveal_hidden_ones()
    {
        await using var run = await Run.StartAsync();
        async Task<Guid> CreateAsync(Guid company, string actor, string key)
        {
            await using var scope = run.Store(company);
            return (await VisibleService(run, scope, company, actor).CreateQuoteAsync(CreateQuote(Guid.NewGuid(), Guid.NewGuid(), [], "10"),
                run.Metadata(key))).Detail.Quote.Id;
        }

        async Task<SalesQuoteListResponse> ListAsync(Guid company, string actor, int pageSize, string? cursor = null, string? state = null)
        {
            await using var scope = run.Store(company);
            return await VisibleService(run, scope, company, actor).GetQuoteListAsync(new SalesQuoteListQuery(pageSize, cursor, state));
        }

        var first = new List<Guid>();
        var second = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            first.Add(await CreateAsync(CompanyA, FirstRep, $"vis-1-{index}"));
            if (index < 2) second.Add(await CreateAsync(CompanyA, SecondRep, $"vis-2-{index}"));
        }

        var firstInB = await CreateAsync(CompanyB, FirstRep, "vis-b-1");
        var secondInB = await CreateAsync(CompanyB, SecondRep, "vis-b-2");

        // The page is cut from the visible rows: a full first page, then the rest; and no cursor hints at hidden rows.
        var page = await ListAsync(CompanyA, FirstRep, 2);
        Assert.Equal(2, page.Items.Count);
        Assert.NotNull(page.NextCursor);
        var rest = await ListAsync(CompanyA, FirstRep, 2, page.NextCursor);
        Assert.Null(rest.NextCursor);
        Assert.Equal(first.Order(), page.Items.Concat(rest.Items).Select(item => item.Id).Order());
        var other = await ListAsync(CompanyA, SecondRep, 2, state: "Open");
        Assert.Null(other.NextCursor);
        Assert.Equal(second.Order(), other.Items.Select(item => item.Id).Order());
        Assert.Equal(first.Concat(second).Order(), (await ListAsync(CompanyA, Manager, 50)).Items.Select(item => item.Id).Order());

        // The same people in the other company: the company filter stays under every scope.
        Assert.Equal(firstInB, Assert.Single((await ListAsync(CompanyB, FirstRep, 50)).Items).Id);
        Assert.Equal(new[] { firstInB, secondInB }.Order(), (await ListAsync(CompanyB, Manager, 50)).Items.Select(item => item.Id).Order());

        // By id: another representative's quote, another company's quote and no quote at all are one answer.
        foreach (var hidden in new[] { second[0], firstInB, Guid.NewGuid() })
        {
            await using var scope = run.Store(CompanyA);
            await AssertNotFoundAsync(() => VisibleService(run, scope, CompanyA, FirstRep).GetQuoteDetailAsync(hidden));
        }

        await using (var scope = run.Store(CompanyA))
        {
            Assert.Equal(second[0], (await VisibleService(run, scope, CompanyA, Manager).GetQuoteDetailAsync(second[0])).Quote.Id);
        }
    }

    [SqlServerFact]
    public async Task A_hidden_quote_refuses_every_command_and_its_conversion_requests_like_a_missing_one_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        Guid id;
        await using (var scope = run.Store(CompanyA))
        {
            id = (await VisibleService(run, scope, CompanyA, FirstRep).CreateQuoteAsync(CreateQuote(Guid.NewGuid(), Guid.NewGuid(), [], "10"),
                run.Metadata("hid-create"))).Detail.Quote.Id;
        }

        run.Clock = IstanbulMorning(Day.AddDays(21));
        await using (var scope = run.Store(CompanyA))
        {
            var requested = await VisibleService(run, scope, CompanyA, FirstRep).RequestQuoteConversionAsync(id, new("1", "SENTETIK"), run.Metadata("hid-request"));
            Assert.Equal(1, requested.Request.RequestNo);
        }

        const string written = "SELECT (SELECT COUNT(*) FROM sales.QuoteAttempts) + (SELECT COUNT(*) FROM sales.DraftAttempts) + (SELECT COUNT(*) FROM audit.AuditEvents)";
        var before = await run.ScalarAsync<int>(written);
        var acts = new Func<SalesDraftService, Guid, string, Task>[]
        {
            (service, quote, key) => service.ReviseQuoteAsync(quote, new SalesQuoteRevisionRequest("9", [Line("13.00")], Day.AddDays(40)), run.Metadata(key)),
            (service, quote, key) => service.RecordQuoteLossV2Async(quote, new SalesQuoteLossRequestV2("9", PriceReason), run.Metadata(key)),
            (service, quote, key) => service.ConvertQuoteAsync(quote, new SalesQuoteConversionRequest("9", Day), run.Metadata(key)),
            (service, quote, key) => service.ApproveExpiredQuoteConversionAsync(quote, new SalesQuoteExpiryApprovalRequest("9"), run.Metadata(key)),
            (service, quote, key) => service.RequestQuoteConversionAsync(quote, new("9", null), run.Metadata(key)),
            (service, quote, key) => service.RejectQuoteConversionRequestAsync(quote, 1, new("9", "SENTETIK"), run.Metadata(key)),
            (service, quote, _) => service.GetQuoteConversionRequestsAsync(quote),
        };
        for (var index = 0; index < acts.Length; index++)
        {
            foreach (var target in new[] { id, Guid.NewGuid() })
            {
                await using var scope = run.Store(CompanyA);
                await AssertNotFoundAsync(() => acts[index](VisibleService(run, scope, CompanyA, SecondRep), target, $"hid-{index}-{target:N}"));
            }
        }

        Assert.Equal(before, await run.ScalarAsync<int>(written));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Quotes WHERE Id = @q AND State = 1 AND Version = 1 AND Revision = 0", ("@q", id)));
        await using (var scope = run.Store(CompanyA))
        {
            Assert.Single((await VisibleService(run, scope, CompanyA, Manager).GetQuoteConversionRequestsAsync(id)).Items);
        }
    }

    private static async Task AssertNotFoundAsync(Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(act);
        Assert.Equal((404, "not_found", 0, false), (refused.Status, refused.Code, refused.Errors.Count, refused.IsReplay));
    }

    private static SalesDraftService VisibleService(Run run, StoreScope scope, Guid company, string actor)
    {
        var companyContext = new CompanyContext();
        companyContext.Set(company);
        var owners = new SyntheticOwners(ownerCompany: company);
        var links = new NoOwnerLinks();
        return new SalesDraftService(companyContext, new FixedUser(actor, company), new PersonAuthority(actor), new NoRoles(),
            new FixedCorrelation(run.Correlation), owners, owners, owners, scope.Drafts,
            new SalesDraftServiceBindings(RecordsAllReadPermission: AllRecords), run.Clock, allocations: links, loadings: links,
            requests: scope.Requests, quotes: scope.Quotes, quotePolicies: new SyntheticQuotePolicies(), allocationsV2: links);
    }

    /// <summary>Every Sales name for everyone; the "all records" name only for the manager.</summary>
    private sealed class PersonAuthority(string actor) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(permission == AllRecords && actor != Manager
                ? PermissionScope.Denied
                : PermissionScope.Denied with { IsGranted = true, IsCompanyWide = true });
    }
}
