using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using ProcessingCodes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingCodesV1;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>Goods a subcontractor processed (URT-D127, KLN-D123): shape, shares and who may do it. SENTETIK.</summary>
public sealed class InventorySubcontractProcessingTests
{
    private static readonly Guid CompanyId = Guid.NewGuid();
    private static readonly DateOnly Today = InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow);

    [Theory]
    [InlineData("50000", "6000,3000", "33333.33,16666.67")]
    [InlineData("100", "1,1,1", "33.33,33.33,33.34")]
    [InlineData("0.01", "1,1", "0,0.01")]
    [InlineData("0", "5", "0")]
    public void The_shares_of_a_service_go_by_returned_kilograms_and_make_the_whole(string net, string kilograms, string expected)
    {
        var parts = InventorySubcontractServiceSharesV1.Split(Number(net), [.. kilograms.Split(',').Select(Number)]);
        Assert.Equal(expected.Split(',').Select(Number), parts);
        Assert.Equal(Number(net), parts.Sum());

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Shares_need_returned_goods()
    {
        Assert.Throws<ArgumentException>(() => InventorySubcontractServiceSharesV1.Split(1m, []));
        Assert.Throws<ArgumentException>(() => InventorySubcontractServiceSharesV1.Split(1m, [1m, 0m]));
        Assert.Throws<ArgumentException>(() => InventorySubcontractServiceSharesV1.Split(-1m, [1m]));
    }

    [Fact]
    public void A_request_out_of_shape_is_refused_before_anybody_is_asked()
    {
        var good = Request();
        Assert.True(InventorySubcontractProcessingRequestV1.IsWellFormed(good, Today));
        foreach (var bad in new[]
        {
            good with { ProcessingId = Guid.Empty },
            good with { SubcontractOrderId = Guid.Empty },
            good with { DocumentNumber = " " },
            good with { Process = "Kaplama" },
            good with { ReceivedOn = Today.AddDays(1) },
            good with { Inputs = [] },
            good with { Inputs = [good.Inputs[0], good.Inputs[0]] },
            good with { Outputs = [] },
            good with { Outputs = [good.Outputs[0], good.Outputs[0] with { LabelCode = good.Outputs[0].LabelCode.ToLowerInvariant() }] },
            good with { Outputs = [good.Outputs[0] with { OutputClass = "Remnant" }] },
            good with { Outputs = [good.Outputs[0] with { OutputClass = "Scrap", AccountClass = InventoryAccountClassV1.FinishedProduced }] },
            good with { Outputs = [good.Outputs[0] with { AccountClass = InventoryAccountClassV1.Trade }] },
            good with { Outputs = [good.Outputs[0] with { PieceCount = 0 }] },
            good with { LossReason = "satir\nsonu" },
        })
            Assert.False(InventorySubcontractProcessingRequestV1.IsWellFormed(bad, Today));
    }

    [Fact]
    public async Task Recording_uses_the_published_tolerance_and_a_missing_owner_is_unavailable_not_a_guess()
    {
        var store = new Store();
        await Service(store).RecordAsync(Request(), Transport);
        Assert.Equal((3.5m, "KAPLI"), (store.Facts!.TolerancePercent, store.Facts.Products.Single().Value.Code));

        await RefusedAsync(503, InventoryTransferCodesV1.Unavailable, () => Service(store, tolerance: null).RecordAsync(Request(), Transport));
        await RefusedAsync(409, ProcessingCodes.LocationNotUsable,
            () => Service(store, location: InventoryLocationStatus.Inactive).RecordAsync(Request(), Transport));
        await RefusedAsync(409, ProcessingCodes.ProductNotUsable, () => Service(store, product: new(false, [])).RecordAsync(Request(), Transport));
        await RefusedAsync(409, ProcessingCodes.PieceCountRequired,
            () => Service(store, product: new(true, [], "KAPLI", "SENTETIK", TracksPieces: true)).RecordAsync(Request(), Transport));
        await RefusedAsync(400, InventoryTransferCodesV1.ValidationFailed, () => Service(store).RecordAsync(Request() with { Inputs = [] }, Transport));
        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task Each_step_needs_its_own_permission()
    {
        const string write = ErpPermissions.InventoryStockTransferWrite, approve = ErpPermissions.ManufacturingOrdersCloseExceptionApprove,
            cost = ErpPermissions.InventoryAverageCostRead;
        var store = new Store();
        await ForbiddenAsync([approve, cost], service => service.RecordAsync(Request(), Transport));
        await ForbiddenAsync([write, cost], service => service.DecideAsync(Guid.NewGuid(), new(true, "SENTETIK"), Transport));
        await ForbiddenAsync([approve, cost], service => service.ReverseAsync(Guid.NewGuid(), new("SENTETIK"), Transport));
        await ForbiddenAsync([write], service => service.LinkServiceCostAsync(new(Guid.NewGuid(), [Guid.NewGuid()], [Guid.NewGuid()]), Transport));
        await ForbiddenAsync([cost], service => service.ReadAsync(Guid.NewGuid()));
        await ForbiddenAsync([write, cost], service => service.ReadWaitingAsync());
        Assert.Equal(0, store.Calls);

        // Whoever approves may read, and sees no amount without the sight of costs.
        await Service(store, [approve]).ReadAsync(Guid.NewGuid());
        Assert.False(store.WithCost);
        await Service(store, [write, cost]).ReadAsync(Guid.NewGuid());
        Assert.True(store.WithCost);

        Task ForbiddenAsync(string[] held, Func<InventorySubcontractProcessingService, Task> act) =>
            RefusedAsync(403, InventoryTransferCodesV1.Forbidden, () => act(Service(store, held)));
    }

    [Fact]
    public async Task A_calculator_that_is_missing_or_fails_has_no_answer_and_stops_no_return()
    {
        var store = new Store();
        await Service(store).RecordAsync(Request(), Transport);
        Assert.Equal(InventorySubcontractCostOutcomeV1.Calculated, (await store.Calculate!(new(Today, [], [], 0m), default)).Outcome);
        await Service(store, outcome: null).RecordAsync(Request(), Transport);
        Assert.Equal(InventorySubcontractCostOutcomeV1.Unavailable, (await store.Calculate!(new(Today, [], [], 0m), default)).Outcome);
        Assert.Equal(2, store.Calls);
    }

    [Fact]
    public void The_new_tables_are_bound_to_the_company_and_a_used_store_is_not_rolled_back()
    {
        var company = new CompanyContext();
        company.Set(CompanyId);
        using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
        var model = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<IDesignTimeModel>(db).Model;
        foreach (var type in new[] { typeof(SubcontractProcessingRow), typeof(SubcontractProcessingLineRow), typeof(SubcontractProcessingServiceRow),
            typeof(SubcontractServiceInvoiceLineRow) })
        {
            var entity = model.FindEntityType(type)!;
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.NotNull(entity.FindProperty("CompanyId"));
            Assert.All(entity.GetForeignKeys(), key => Assert.Equal("CompanyId", key.Properties[0].Name));
            Assert.All(entity.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        }

        var row = new SubcontractProcessingRow { CompanyId = CompanyId, Id = Guid.NewGuid(), DocumentNumber = "IRS-1" };
        db.Attach(row);
        row.DocumentNumber = "IRS-2";
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());

        var migration = new AddSubcontractProcessings();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52748", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    private static InventoryCommandMetadata Transport { get; } = new("SENTETIK", "SENTETIK", [], Guid.NewGuid().ToString("D"), null, "SENTETIK-key", "Web");

    private static RecordInventorySubcontractProcessingV1 Request() => new(Guid.NewGuid(), Guid.NewGuid(), "IRS-1", SettingsManufacturingProcessesV1.Paint, Today,
        Guid.NewGuid(), [new(Guid.NewGuid(), "1", "100")], [new("GoodProduct", Guid.NewGuid(), "1", "SYN-A", "100")], "0", null);

    private static async Task RefusedAsync(int status, string code, Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<InventoryTransferException>(act);
        Assert.Equal((status, code), (refused.Status, refused.Code));
    }

    private static InventorySubcontractProcessingService Service(Store store, string[]? held = null, decimal? tolerance = 3.5m,
        InventoryLocationStatus location = InventoryLocationStatus.Active, InventoryProductStockAnswer? product = null,
        InventorySubcontractCostOutcomeV1? outcome = InventorySubcontractCostOutcomeV1.Calculated)
    {
        var company = new CompanyContext();
        company.Set(CompanyId);
        return new(company, new User(), new Authority(held), store, TimeProvider.System, new Locations(location),
            new Products(product ?? new(true, [], "KAPLI", "SENTETIK kapli sac")), new Tolerances(tolerance), new Calculator(outcome));
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyId };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class Authority(string[]? held) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(held?.Contains(permission) ?? true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(),
                new HashSet<Guid>()));
    }

    private sealed class Locations(InventoryLocationStatus status) : IInventoryLocationStatusPort
    {
        public Task<InventoryLocationStatus> ReadAsync(Guid companyId, Guid locationId, CancellationToken cancellationToken) => Task.FromResult(status);
    }

    private sealed class Products(InventoryProductStockAnswer answer) : IInventoryProductStockPort
    {
        public Task<InventoryProductStockAnswer> EvaluateAsync(Guid productId, string productVersion, DateOnly effectiveOn, CancellationToken cancellationToken) =>
            Task.FromResult(answer);
    }

    private sealed class Tolerances(decimal? percent) : ISettingsManufacturingToleranceProviderV1
    {
        public Task<ManufacturingToleranceProfileV1> GetManufacturingToleranceAsync(string process, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ManufacturingToleranceProfileV1(CompanyId, process, new(Guid.NewGuid(), 4), 5m, true, effectiveOn, null)
            { MassBalanceDifferenceTolerancePercent = percent });
    }

    private sealed class Calculator(InventorySubcontractCostOutcomeV1? outcome) : IInventorySubcontractCostCalculatorV1
    {
        public Task<InventorySubcontractCostAnswerV1> CalculateAsync(Guid companyId, InventorySubcontractCostInputV1 input, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InventorySubcontractCostAnswerV1(outcome ?? throw new TimeoutException()));
    }

    private sealed class Store : IInventorySubcontractProcessingStoreV1
    {
        public int Calls { get; private set; }
        public bool WithCost { get; private set; }
        public InventorySubcontractProcessingFactsV1? Facts { get; private set; }
        public Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>>? Calculate { get; private set; }

        public Task<InventorySubcontractProcessingsV1> ReadSubcontractProcessingsAsync(Guid subcontractOrderId, string actorId, bool withCost,
            CancellationToken cancellationToken = default)
        {
            WithCost = withCost;
            return Task.FromResult<InventorySubcontractProcessingsV1>(null!);
        }

        public Task<InventorySubcontractProcessingsWaitingV1> ReadWaitingSubcontractProcessingsAsync(string actorId, bool withCost,
            CancellationToken cancellationToken = default) => Task.FromResult(new InventorySubcontractProcessingsWaitingV1([]));

        public Task<Guid?> ReadWaitingSubcontractLocationAsync(Guid processingId, CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);

        public Task<InventorySubcontractProcessingResultV1> RecordSubcontractProcessingAsync(RecordInventorySubcontractProcessingV1 request,
            InventorySubcontractProcessingFactsV1 facts, Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate,
            bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
        {
            (Facts, Calculate) = (facts, calculate);
            return DoneAsync(freshAuthorityFence);
        }

        public Task<InventorySubcontractProcessingResultV1> DecideSubcontractProcessingAsync(Guid processingId, DecideInventorySubcontractProcessingV1 request,
            Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
            DoneAsync(freshAuthorityFence);

        public Task<InventorySubcontractProcessingResultV1> ReverseSubcontractProcessingAsync(Guid processingId, ReverseInventorySubcontractProcessingV1 request,
            bool withCost, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
            DoneAsync(freshAuthorityFence);

        public async Task<InventorySubcontractServiceCostResultV1> LinkSubcontractServiceCostAsync(LinkInventorySubcontractServiceCostV1 request,
            Func<InventorySubcontractCostInputV1, CancellationToken, Task<InventorySubcontractCostAnswerV1>> calculate, InventoryCommandMetadata metadata,
            Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
        {
            await DoneAsync(freshAuthorityFence);
            return null!;
        }

        private async Task<InventorySubcontractProcessingResultV1> DoneAsync(Func<CancellationToken, Task> fence)
        {
            await fence(default);
            Calls++;
            return null!;
        }
    }
}
