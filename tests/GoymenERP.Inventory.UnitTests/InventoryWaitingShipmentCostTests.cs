using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>Who may read the shipments without a cost, and the table that keeps the stock they left. SENTETIK.</summary>
public sealed class InventoryWaitingShipmentCostTests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000006f1");

    [Fact]
    public async Task Only_a_signed_in_holder_of_the_company_wide_cost_permission_reaches_the_read()
    {
        Assert.Equal((401, null), await RefusalAsync(new Authority(), signedIn: false));
        Assert.Equal((403, null), await RefusalAsync(new Authority { Grant = PermissionScope.Denied }));
        Assert.Equal((403, null), await RefusalAsync(new Authority { Grant = Scope(companyWide: false) }));
        Assert.Equal((403, null), await RefusalAsync(new Authority(), companyResolved: false));
        Assert.Equal((503, InventoryWaitingShipmentCostCodesV1.Unavailable),
            await RefusalAsync(new Authority { Failure = new InvalidOperationException("SENTETIK") }));

        var allowed = new Authority();
        // The database does not answer here: the read was reached, and its failure is a closed 503.
        Assert.Equal((503, InventoryWaitingShipmentCostCodesV1.Unavailable), await RefusalAsync(allowed));
        Assert.Equal([(ErpPermissions.InventoryAverageCostRead, Company)], allowed.Measured);
        Assert.Equal((400, InventoryWaitingShipmentCostCodesV1.InvalidQuery), await RefusalAsync(new Authority(), after: Guid.Empty));
    }

    [Fact]
    public void The_migration_only_adds_the_table_and_its_Down_refuses_first()
    {
        var migration = new AddShipmentCostBases();

        Assert.Equal("ShipmentCostBases", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52664", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Equal(InventoryDbContext.ShipmentCostBasisStateCheck,
            Assert.Single(migration.UpOperations.OfType<CreateTableOperation>().Single().CheckConstraints).Sql);
    }

    [Fact]
    public void The_completion_migration_only_adds_its_table_and_its_Down_refuses_first()
    {
        var migration = new AddShipmentCostCompletions();

        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("ShipmentCostCompletions", table.Name);
        Assert.Equal(["CompanyId", "MovementId"], table.PrimaryKey!.Columns);
        Assert.Equal(InventoryDbContext.ShipmentCostCompletionCheck, Assert.Single(table.CheckConstraints).Sql);
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52678", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    private static async Task<(int Status, string? Code)> RefusalAsync(Authority authority, bool signedIn = true,
        bool companyResolved = true, Guid? after = null)
    {
        var company = new CompanyContext();
        if (companyResolved)
        {
            company.Set(Company);
        }

        await using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer("Server=127.0.0.1,1;Database=SENTETIK;Connect Timeout=1;ConnectRetryCount=0;Encrypt=false").Options, company);
        var refused = await Assert.ThrowsAsync<InventoryWaitingShipmentCostException>(() =>
            new InventoryWaitingShipmentCostService(company, new User(signedIn), authority, db).ReadAsync(after));
        return (refused.StatusCode, refused.Code);
    }

    private static PermissionScope Scope(bool companyWide) => new(true, companyWide, new HashSet<string>(), new HashSet<Guid>(),
        new HashSet<Guid>(), new HashSet<Guid>());

    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public PermissionScope Grant { get; init; } = Scope(companyWide: true);
        public Exception? Failure { get; init; }
        public List<(string Permission, Guid Company)> Measured { get; } = [];

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Measured.Add((permission, companyId));
            return Failure is null ? Task.FromResult(Grant) : Task.FromException<PermissionScope>(Failure);
        }
    }

    private sealed class User(bool authenticated) : ICurrentUser
    {
        public bool IsAuthenticated => authenticated;
        public string? UserId => "SENTETIK-actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
