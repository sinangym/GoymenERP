using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D538 (Soru 12) on a REAL SQL Server with the REAL host: a credit ("vadeli") customer's approved order is converted to cash
/// through the REAL Sales store (one save: the conversion row, the header version, the attempt and the audit), restored from the
/// database, and the REAL payment participant then treats every vehicle carrying it — a mixed vehicle with another, unconverted
/// order of the same account included — as cash, whatever Finance's working terms say. The table is append-only (52683) and its
/// rollback refuses with 52683 while a conversion is recorded. SYNTHETIC: the customer, the orders and the Settings cap.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit ConvertedToCash = new("sales.order-draft.converted-to-cash.v1", "ConvertToCash",
        "SENTETIK peşine çevrildi");

    [SqlServerFact]
    public async Task Cash_conversion_makes_a_credit_orders_vehicles_and_a_mixed_vehicle_cash_once_and_for_good_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, party, account, cash: false);
        await CashCapAsync(run);
        var converted = await CashOrder(run, party, account, "12000", "25", "conv-a");
        var credit = await CashOrder(run, party, account, "12000", "25", "conv-b");

        // The rollback guard passes while nothing is recorded (an empty store rolls back freely).
        var guard = Assert.IsType<SqlOperation>(new AddDraftCashConversions().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));

        // Before the conversion the credit account's vehicle is not a cash shipment.
        Assert.Equal(SalesShipmentPaymentResultV1.NotApplicable, (await CashStageAsync(run, Vehicle(converted, "12000"))).Result);

        await using (var scope = run.SalesStore(CompanyA))
        {
            var result = await scope.Store.ConvertDraftToCashAsync(run.SalesEnvelope("conv-a-cash"), Hash("conv-a-cash"),
                SalesDraftCommands.ConvertToCashV1, converted.Id,
                (order, now) => order.ConvertToCash(converted.Version, run.Actor, "SENTETIK ödeme gecikti", now), ConvertedToCash,
                (_, _) => Task.CompletedTask);
            Assert.Equal((SalesDraftWriteOutcome.Recorded, converted.Version + 1), (result!.Outcome, result.Draft.Version));

            // The same key and content replays; nothing is written twice.
            var replay = await scope.Store.ConvertDraftToCashAsync(run.SalesEnvelope("conv-a-cash"), Hash("conv-a-cash"),
                SalesDraftCommands.ConvertToCashV1, converted.Id,
                (order, now) => order.ConvertToCash(converted.Version, run.Actor, "SENTETIK ödeme gecikti", now), ConvertedToCash,
                (_, _) => Task.CompletedTask);
            Assert.Equal(SalesDraftWriteOutcome.Replayed, replay!.Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftCashConversions WHERE DraftId = @d AND Reason = N'SENTETIK ödeme gecikti' "
            + "AND DraftVersion = @v AND Revision = 0", ("@d", converted.Id), ("@v", converted.Version + 1)));
        Assert.Equal(converted.Version + 1, await run.ScalarAsync<long>("SELECT Version FROM sales.Drafts WHERE Id = @d", ("@d", converted.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @d AND EventType = N'sales.order-draft.converted-to-cash.v1'",
            ("@d", converted.Id.ToString("D"))));

        await using (var scope = run.SalesStore(CompanyA))
        {
            // Restored from the database: the conversion, the version floor and the order still live and approved.
            var stored = (await scope.Store.FindDraftAsync(converted.Id))!;
            Assert.Equal(("SENTETIK ödeme gecikti", SalesDraftState.Draft, InternalApprovalState.Approved),
                (stored.CashConversion!.Reason, stored.State, stored.ApprovalState));

            // No way back: a second conversion is refused by the domain and nothing is written.
            await Assert.ThrowsAsync<SalesRuleException>(() => scope.Store.ConvertDraftToCashAsync(run.SalesEnvelope("conv-a-cash-2"),
                Hash("conv-a-cash-2"), SalesDraftCommands.ConvertToCashV1, converted.Id,
                (order, now) => order.ConvertToCash(stored.Version, run.Actor, "yine", now), ConvertedToCash, (_, _) => Task.CompletedTask));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftCashConversions"));

        // The converted order's vehicle is cash now: without a collection it holds (the credit terms do not let it pass).
        var cash = await CashStageAsync(run, Vehicle(converted, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.NoCollection), (cash.Result, cash.HoldReason));
        // The other order alone is still credit; carried with the converted one, the WHOLE vehicle is cash.
        Assert.Equal(SalesShipmentPaymentResultV1.NotApplicable, (await CashStageAsync(run, Vehicle(credit, "12000"))).Result);
        var mixed = Vehicle(converted, "6000");
        var creditLine = credit.Lines[0];
        mixed = mixed with
        {
            Lines = [.. mixed.Lines, new SalesShipmentPaymentGateLineV1(Guid.NewGuid(), credit.Id, creditLine.Id, creditLine.OrderUnit.UnitId,
                "6000", null, null, "6000", null)],
        };
        var whole = await CashStageAsync(run, mixed);
        Assert.Equal((SalesShipmentPaymentResultV1.Hold, SalesShipmentPaymentHoldReasonV1.NoCollection), (whole.Result, whole.HoldReason));

        // Paid in full for the mixed vehicle (2 × 6 000 kg × 25 TL + 20 % VAT = 360 000): covered as cash.
        await CashReceipt(run, converted, "360000.00");
        Assert.Equal(SalesShipmentPaymentResultV1.Covered, (await CashStageAsync(run, mixed with { ShipmentId = Guid.NewGuid() })).Result);

        // Append-only (52683) and the rollback refuses while a conversion is recorded; the row stays.
        var update = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE sales.DraftCashConversions SET Reason = N'x'; SELECT 1"));
        Assert.Equal(52683, update.Number);
        var delete = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>("DELETE FROM sales.DraftCashConversions; SELECT 1"));
        Assert.Equal(52683, delete.Number);
        var down = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52683, down.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.DraftCashConversions"));
    }
}
