using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A9 (K3 review p1-b P2-4): the AG-079/AG-109 migrations are forward fixes — each Down refuses FIRST (before any drop) with its own
/// THROW while a record exists (52621 bağlantı, 52622 shipment requests), then drops the tables children first. The real-SQL
/// evidence is SalesCommitmentRequestSqlServerRelationalAcceptanceTests.A9_*.
/// </summary>
public sealed partial class SalesPersistenceModelTests
{
    [Fact]
    public void The_bagglanti_migrations_down_refuses_with_52621_first_while_a_commitment_or_attempt_exists()
    {
        var down = new AddContractCommitments().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.Contains("THROW 52621,", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[sales].[ContractCommitments]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[sales].[ContractCommitmentAttempts]", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(["ContractCommitmentIncreases", "ContractAllocationRevisions", "ContractCommitmentAttempts", "ContractCommitments"],
            down.Skip(1).OfType<DropTableOperation>().Select(item => item.Name));
    }

    [Fact]
    public void The_shipment_request_migrations_down_refuses_with_52622_first_while_a_ledger_or_attempt_exists()
    {
        var down = new AddShipmentRequests().DownOperations;
        var guard = Assert.IsType<SqlOperation>(down[0]);
        Assert.Contains("THROW 52622,", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[sales].[ShipmentRequestLedgers]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[sales].[ShipmentRequestAttempts]", guard.Sql, StringComparison.Ordinal);
        Assert.Equal(["ShipmentRequestRevisions", "ShipmentRequestAttempts", "ShipmentRequestLedgers"],
            down.Skip(1).OfType<DropTableOperation>().Select(item => item.Name));
    }
}
