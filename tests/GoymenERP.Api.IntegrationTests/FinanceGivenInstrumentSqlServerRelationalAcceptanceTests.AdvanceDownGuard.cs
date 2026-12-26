using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D166/FNS-D253: the advance migration's rollback refuses on a chosen purpose alone (no advance
/// amount) and on an invoice's order row alone, not only on an advance amount (SENTETIK data only).
/// </summary>
public sealed partial class FinanceGivenInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task FNS_D166_the_advance_migrations_Down_refuses_on_a_purpose_without_advance_and_on_an_invoice_order_row()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddAdvanceAmountsAndOutgoingPurpose().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        // A cheque given as a supplier payment: purpose 1 is recorded, no advance part.
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var issued = await run.IssueAsync(owners);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.GivenInstruments WHERE Id = @i AND Purpose = 1 AND AdvanceAmountText IS NULL",
            ("@i", issued.Id)));
        Assert.Equal(52689, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        // inceleme: a purpose outside the contract's three values is refused by the store itself (CHECK, 547).
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.GivenInstruments SET Purpose = 4 WHERE Id = @i", ("@i", issued.Id)))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.GivenInstruments SET Purpose = 0 WHERE Id = @i", ("@i", issued.Id)))).Number);

        // Without that purpose, an invoice's order row alone still refuses.
        await run.ExecuteAsync("UPDATE finance.GivenInstruments SET Purpose = NULL WHERE Id = @i", ("@i", issued.Id));
        await run.ExecuteAsync(guard);
        await run.ExecuteAsync(
            "INSERT INTO finance.InvoicePurchaseOrders (CompanyId, InvoiceId, PurchaseOrderId) VALUES (@c, NEWID(), NEWID())",
            ("@c", CompanyA));
        Assert.Equal(52689, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.InvoicePurchaseOrders"));
    }
}
