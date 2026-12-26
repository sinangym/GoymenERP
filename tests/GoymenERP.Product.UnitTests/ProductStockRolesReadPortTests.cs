using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Product.UnitTests;

/// <summary>The card marks Inventory reads to suggest a stock class. All data is SENTETIK.</summary>
public sealed class ProductStockRolesReadPortTests
{
    private const int NotEvaluated = 0, Manual = 1, Derived = 2;
    private static readonly Guid Marked = Guid.NewGuid(), Unmarked = Guid.NewGuid(), Damaged = Guid.NewGuid(), Missing = Guid.NewGuid();

    [Fact]
    public async Task Each_product_answers_its_own_marks_and_an_unevaluated_mark_is_null_not_false()
    {
        var world = new World();
        var answers = await world.Port().ReadAsync([Missing, Marked, Unmarked, Damaged, Marked]);
        Assert.Equal(new ProductStockRolesAnswerV1[]
        {
            new(Missing, ProductStockRolesOutcomeV1.NotFound),
            new(Marked, ProductStockRolesOutcomeV1.Found, "7", Sellable: false, ProductionInput: true),
            new(Unmarked, ProductStockRolesOutcomeV1.Found, "3", Sellable: null, ProductionInput: null),
            new(Damaged, ProductStockRolesOutcomeV1.Unavailable),
        }, answers);
        Assert.Equal(1, world.Records.Reads);
        Assert.Empty(await world.Port().ReadAsync([]));
    }

    [Theory]
    [InlineData("company")]
    [InlineData("member")]
    [InlineData("login")]
    public async Task Without_a_current_company_context_nothing_is_read(string missing)
    {
        var world = new World();
        if (missing == "company") world.Company.Value = Guid.Empty;
        else if (missing == "member") world.User.Member = false;
        else world.User.SignedIn = false;
        Assert.Equal(new ProductStockRolesAnswerV1(Marked, ProductStockRolesOutcomeV1.Unavailable), Assert.Single(await world.Port().ReadAsync([Marked])));
        Assert.Equal(0, world.Records.Reads);
    }

    [Fact]
    public async Task A_changed_context_or_a_failed_read_is_unavailable_never_unmarked()
    {
        var changed = new World(); changed.Records.During = () => changed.Company.Value = Guid.NewGuid();
        Assert.Equal(ProductStockRolesOutcomeV1.Unavailable, Assert.Single(await changed.Port().ReadAsync([Marked])).Outcome);
        var failed = new World(); failed.Records.During = () => throw new TimeoutException("SENTETIK");
        Assert.Equal(ProductStockRolesOutcomeV1.Unavailable, Assert.Single(await failed.Port().ReadAsync([Marked])).Outcome);
        var stopped = new World(); stopped.Records.During = () => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => stopped.Port().ReadAsync([Marked]));
    }

    [Fact]
    public async Task At_most_two_hundred_named_products_are_read_and_a_disabled_runtime_answers_unavailable()
    {
        var world = new World();
        await Assert.ThrowsAsync<ArgumentException>(() => world.Port().ReadAsync([Guid.Empty]));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Port().ReadAsync([.. Enumerable.Range(0, 201).Select(_ => Guid.NewGuid())]));
        Assert.Equal(200, (await world.Port().ReadAsync([.. Enumerable.Range(0, 200).Select(_ => Guid.NewGuid())])).Count);

        var services = new ServiceCollection();
        services.AddProductStockDisplayReferences(_ => false);
        await using var provider = services.BuildServiceProvider();
        var port = Assert.Single(provider.GetServices<IProductStockRolesReadPortV1>());
        Assert.Equal(new ProductStockRolesAnswerV1(Marked, ProductStockRolesOutcomeV1.Unavailable), Assert.Single(await port.ReadAsync([Marked])));
        await Assert.ThrowsAsync<ArgumentException>(() => port.ReadAsync([Guid.Empty]));
    }

    private static ProductStoredRecord Card(Guid id, long version, (bool? Value, int Provenance) sellable, (bool? Value, int Provenance) input) =>
        new(id, "SENTETIK-1", "SENTETIK ürün", Guid.NewGuid(), null, null, new(null, NotEvaluated), new(sellable.Value, sellable.Provenance),
            new(input.Value, input.Provenance), new(null, NotEvaluated), 1, version, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "{}");

    private sealed class World
    {
        public Context Company { get; } = new();
        public Reader User { get; } = new();
        public Rows Records { get; } = new([Card(Marked, 7, (false, Manual), (true, Derived)),
            Card(Unmarked, 3, (null, NotEvaluated), (null, NotEvaluated)), Card(Damaged, 2, (null, Manual), (null, NotEvaluated))]);
        public ProductStockRolesReadPort Port() => new(Company, User, Records);
    }

    private sealed class Rows(IReadOnlyList<ProductStoredRecord> rows) : IProductStockDisplayRecordReader
    {
        public int Reads { get; private set; }
        public Action? During { get; set; }
        public Task<IReadOnlyList<ProductStoredRecord>> ReadForStockDisplayAsync(ProductStockDisplayReadScope scope, IReadOnlySet<Guid> productIds,
            CancellationToken cancellationToken)
        {
            Reads++; During?.Invoke();
            return Task.FromResult<IReadOnlyList<ProductStoredRecord>>([.. rows.Where(row => productIds.Contains(row.Id))]);
        }
    }

    private sealed class Context : ICompanyContext
    {
        public Guid Value { get; set; } = Guid.NewGuid();
        public Guid CompanyId => Value;
        public bool IsResolved => Value != Guid.Empty;
        public void Set(Guid companyId) => Value = companyId;
    }

    private sealed class Reader : ICurrentUser
    {
        public bool Member { get; set; } = true;
        public bool SignedIn { get; set; } = true;
        public string? UserId => "SENTETIK-okuyan";
        public bool IsAuthenticated => SignedIn;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>();
        public bool CanAccessCompany(Guid companyId) => Member;
    }
}
