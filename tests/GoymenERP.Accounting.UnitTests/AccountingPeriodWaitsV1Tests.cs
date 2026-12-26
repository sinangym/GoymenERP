using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Xunit;
using Rules = GoymenERP.Modules.Accounting.Application.AccountingPeriodWaitsRulesV1;

namespace GoymenERP.Accounting.UnitTests;

public sealed class AccountingPeriodWaitsV1Tests
{
    private static readonly Guid Company = Guid.Parse("a7990000-0000-4000-8000-000000000001");
    private static readonly Guid Document = Guid.Parse("a7990000-0000-4000-8000-000000000002");
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    [Fact]
    public void A_held_document_belongs_to_the_day_it_says_and_an_unreadable_one_to_no_day()
    {
        var held = AccountingWaitingSourceDocumentV1.Freeze(new AccountingSourceDocumentAdmissionRequestV1(Company, "SENTETIK", "SENTETIK", null, "SENTETIK", "sales-invoice", Document,
            Document, 1, Document, Document, Document, null, new DateOnly(2026, 12, 31), null, new("1.00", "0.00", "0.00", "1.00"), new("1.00", "0.00", "0.00", "1.00"), []));
        Assert.Equal(new DateOnly(2026, 12, 31), Rules.Day("sales-invoice", held, Company, Document));
        Assert.Null(Rules.Day("sales-invoice", held, Guid.NewGuid(), Document));
        foreach (var broken in new[] { null, "", "{", "{}" }) Assert.Null(Rules.Day("sales-invoice", broken, Company, Document));

        // 31 December 22:30 UTC is already 1 January in the company's day.
        var sale = AccountingWaitingInventoryCostV1.Freeze(new WorkInboxEventV1(AccountingInventoryCostInboxV1.SalesSourceName, Guid.NewGuid(), Company,
            AccountingInventoryCostInboxV1.SalesEventType, 1, "{}", new DateTimeOffset(2026, 12, 31, 22, 30, 0, TimeSpan.Zero), "SENTETIK", null));
        Assert.Equal(new DateOnly(2027, 1, 1), Rules.Day(AccountingWaitingInventoryCostV1.DocumentKind, sale, Company, Document));
        Assert.Null(Rules.Day(AccountingWaitingInventoryCostV1.DocumentKind, "{}", Company, Document));
    }

    [Fact]
    public void A_stored_cost_belongs_to_its_prepared_day_and_else_to_the_invoice_day()
    {
        var view = new AccountingInventoryCostProposalV1(Document, Company, Document, AccountingInventoryCostKindV1.SalesInvoicedShipment, Document, 1, Document, To, null,
            new("SENTETIK", Document, Document, 1, null, new("1", "1"), "{}", "SENTETIK"), 1, "AwaitingPreparation", DateTimeOffset.UnixEpoch);
        Assert.Equal(To, Rules.CostDay(Json(view), Company, Document));
        var prepared = new AccountingInventoryCostPreparationV1(Document, From, From, Document, "1.00", Document, 1, 2, null!, null!, Document, 1, null, "SENTETIK", "SENTETIK", Document, DateTimeOffset.UnixEpoch, "SENTETIK");
        Assert.Equal(From, Rules.CostDay(Json(view with { Preparation = prepared }), Company, Document));
        Assert.Null(Rules.CostDay(Json(view), Document, Document));
        Assert.Null(Rules.CostDay(Json(view), Company, Company));
        Assert.Null(Rules.CostDay(Json(view with { InvoiceDate = default }), Company, Document));
        foreach (var broken in new[] { null, "", "{", "{}", "null" }) Assert.Null(Rules.CostDay(broken, Company, Document));

        static string Json(AccountingInventoryCostProposalV1 value) => System.Text.Json.JsonSerializer.Serialize(value, System.Text.Json.JsonSerializerOptions.Web);
    }

    [Fact]
    public void Inventory_numbers_count_only_for_this_company_and_these_days()
    {
        var answer = new AccountingInventoryPeriodWaitsV1(Company, From, To, 0, 2);
        Assert.Same(answer, Rules.Trusted(answer, Company, From, To));
        foreach (var other in new[] { null, answer with { CompanyId = Document }, answer with { From = From.AddDays(1) }, answer with { To = To.AddDays(1) },
            answer with { InvoicesAwaitingDifference = -1 }, answer with { ReceiptsWithoutClass = -1 } }) Assert.Null(Rules.Trusted(other, Company, From, To));
    }

    [Fact]
    public async Task The_counts_are_read_only_with_the_period_read_permission_before_and_after()
    {
        var run = new Run();
        Assert.Equal((AccountingApiStatus.Ok, 3), await run.ReadAsync() is var answer ? (answer.Status, answer.Resource!.DocumentsWithoutVoucher) : default);
        Assert.Equal([AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsRead], run.Asked);
        run.Row = null;
        Assert.Equal(AccountingApiStatus.NotFound, (await run.ReadAsync()).Status);
        run.Row = Run.View(Document);
        Assert.Equal(AccountingApiStatus.Denied, (await run.ReadAsync()).Status);
        run.Row = Run.View(Company); run.Asked.Clear(); run.GrantedReads = 1;
        var late = await run.ReadAsync();
        Assert.Equal((AccountingApiStatus.Denied, null), (late.Status, late.Resource));
        run.Asked.Clear(); run.GrantedReads = 0; run.Reads = 0;
        Assert.Equal((AccountingApiStatus.Denied, 0), ((await run.ReadAsync()).Status, run.Reads));
    }

    private sealed class Run : IAccountingPeriodWaitsStoreV1, IErpAuthorityRevalidationService
    {
        public AccountingPeriodWaitsViewV1? Row { get; set; } = View(Company);
        public int GrantedReads { get; set; } = 99;
        public int Reads { get; set; }
        public List<string> Asked { get; } = [];

        public static AccountingPeriodWaitsViewV1 View(Guid company) => new(company, Document, From, To, 3, 0, 0, null, null, 0, null);

        public Task<AccountingApiResult<AccountingPeriodWaitsViewV1>> ReadAsync()
        {
            var company = new CompanyContext(); company.Set(Company);
            return new AccountingPeriodWaitsServiceV1(this, this, company, new User()).ReadAsync(Document);
        }

        Task<AccountingPeriodWaitsViewV1?> IAccountingPeriodWaitsStoreV1.ReadAsync(Guid periodId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Row);
        }

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Asked.Add(permission);
            return Task.FromResult(new PermissionScope(Asked.Count <= GrantedReads, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => "a7990000-0000-4000-8000-000000000003";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
