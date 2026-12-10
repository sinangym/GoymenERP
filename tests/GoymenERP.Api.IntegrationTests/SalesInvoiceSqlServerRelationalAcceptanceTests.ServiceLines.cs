using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2 and 7592231410) against a REAL SQL Server: a service (HZM) line is stored as
/// an invoice line without dispatch facts, beside a shipment share; the invoice counter serialises two sessions so the cap is never
/// decided on a stale sum; a rejected, cancelled or officially cancelled invoice releases the quantity; the forward-fix Down (52556)
/// refuses while a service line exists. The invoices are built by the domain from SYNTHETIC lines of a stored order: the facts prove
/// the store and the schema, not the order owner's rule. Every identity is SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesInvoiceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_service_line_is_stored_without_dispatch_facts_beside_a_shipment_share_and_its_cap_holds_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var order = await OrderDraftAsync(run, CompanyA, "svc-order");
        var line = order.Lines[0].Id;
        var shipment = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        await using (var scope = run.Store(CompanyA))
        {
            var stored = await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-create"), Hash('a'),
                number => ServiceInvoice(invoiceId, number, run.Actor, order.Id, line, "4", shipment),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 4m)]);
            Assert.Equal(SalesDraftWriteOutcome.Recorded, stored.Outcome);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.InvoiceLines WHERE InvoiceId = @id AND ShipmentId IS NULL AND DispatchNoteId IS NULL "
            + "AND DispatchNoteNumber IS NULL AND NoteLineNo IS NULL AND ServiceUnitIsKilogram = 1 AND Quantity = 4 AND SalesOrderLineId = @line",
            ("@id", invoiceId), ("@line", line)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.InvoiceLines WHERE InvoiceId = @id AND ShipmentId = @shipment AND ServiceUnitIsKilogram IS NULL",
            ("@id", invoiceId), ("@shipment", shipment)));

        await using (var scope = run.Store(CompanyA))
        {
            // The stored service line is rebuilt as a service share (no dispatch facts) with the same frozen amounts.
            var reloaded = await scope.Invoices.FindInvoiceAsync(invoiceId);
            var service = Assert.Single(reloaded!.Lines, item => item.Share.IsServiceLine);
            Assert.Equal((null, true, 4m), (service.Share.DispatchNoteNumber, service.Share.ServiceUnitIsKilogram, service.Share.Quantity));
            Assert.Equal(new Dictionary<Guid, decimal> { [line] = 4m }, await scope.Invoices.FindActiveServiceInvoicedQuantitiesAsync([line, Guid.NewGuid()]));
            // The cap: 4 held of 10, so 7 more is the over-invoiced rule and nothing of the second invoice is stored.
            var over = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-over"), Hash('b'),
                number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, order.Id, line, "7"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 4m, 10m, 7m)]));
            Assert.Equal(SalesRuleCodes.InvoiceServiceLineOverInvoiced, over.Code);
        }

        await using (var scope = run.Store(CompanyA))
        {
            // A stale read (the service saw nothing invoiced yet) is a concurrent change, not a silent second claim.
            var stale = await Assert.ThrowsAsync<SalesDraftStoreException>(() => scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-stale"),
                Hash('c'), number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, order.Id, line, "6"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 6m)]));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, stale.Code);
            var staleOrder = await Assert.ThrowsAsync<SalesDraftStoreException>(() => scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-version"),
                Hash('d'), number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, order.Id, line, "6"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version + 1, line, 4m, 10m, 6m)]));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, staleOrder.Code);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Invoices"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.InvoiceAttempts"));

        // The schema refuses half a source: a shipment-less line keeping dispatch facts, a kg flag on a shipment share, and a
        // service line that lost its kg flag; the line guard keeps the flag immutable.
        foreach (var sql in new[]
        {
            "UPDATE sales.InvoiceLines SET ServiceUnitIsKilogram = NULL WHERE InvoiceId = @id AND ShipmentId IS NULL",
            "UPDATE sales.InvoiceLines SET ServiceUnitIsKilogram = 1 WHERE InvoiceId = @id AND ShipmentId IS NOT NULL",
            "UPDATE sales.InvoiceLines SET DispatchNoteNumber = N'IRS-HACK' WHERE InvoiceId = @id AND ShipmentId IS NULL",
        })
        {
            var half = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(sql, ("@id", invoiceId)));
            Assert.Contains("CK_InvoiceLines_Source", half.Message, StringComparison.Ordinal);
        }

        var flag = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE sales.InvoiceLines SET ServiceUnitIsKilogram = 0 WHERE InvoiceId = @id AND ShipmentId IS NULL", ("@id", invoiceId)));
        Assert.Equal(51224, flag.Number);

        // Another company sees neither the service quantity nor the invoice.
        await using (var scope = run.Store(CompanyB))
        {
            Assert.Empty(await scope.Invoices.FindActiveServiceInvoicedQuantitiesAsync([line]));
            Assert.Null(await scope.Invoices.FindInvoiceAsync(invoiceId));
        }
    }

    [SqlServerFact]
    public async Task Two_sessions_invoicing_the_same_service_line_meet_on_the_invoice_counter_and_only_one_commits_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var order = await OrderDraftAsync(run, CompanyA, "svc-race-order");
        var line = order.Lines[0].Id;
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-race-first"), Hash('a'),
                number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, order.Id, line, "2"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 2m)]);
        }

        // Session B reads the counter and the held quantity (2), then session A commits 6 of the same line before B saves:
        // B's counter update meets A's version, so B is a concurrent change and the line never holds 2 + 6 + 6 = 14 of 10.
        var winner = Guid.NewGuid();
        var loser = Guid.NewGuid();
        await using (var sessionB = run.Store(CompanyA))
        {
            var race = await Assert.ThrowsAsync<SalesDraftStoreException>(() => sessionB.Invoices.StoreInvoiceAsync(run.Envelope("svc-race-b"),
                Hash('b'), number =>
                {
                    StoreInAnotherSessionAsync().GetAwaiter().GetResult();
                    return ServiceInvoice(loser, number, run.Actor, order.Id, line, "6");
                },
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 2m, 10m, 6m)]));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, race.Code);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Invoices WHERE Id = @id", ("@id", winner)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Invoices WHERE Id = @id", ("@id", loser)));
        Assert.Equal(8m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Quantity) FROM sales.InvoiceLines WHERE SalesOrderLineId = @line AND ReleasedAtUtc IS NULL AND ShipmentId IS NULL",
            ("@line", line)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.InvoiceAttempts WHERE InvoiceId = @id", ("@id", loser)));

        async Task StoreInAnotherSessionAsync()
        {
            await using var sessionA = run.Store(CompanyA);
            await sessionA.Invoices.StoreInvoiceAsync(run.Envelope("svc-race-a"), Hash('c'),
                number => ServiceInvoice(winner, number, run.Actor, order.Id, line, "6"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 2m, 10m, 6m)]);
        }
    }

    [SqlServerFact]
    public async Task A_rejected_a_cancelled_and_an_officially_cancelled_invoice_release_their_service_quantity_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var order = await OrderDraftAsync(run, CompanyA, "svc-release-order");
        var line = order.Lines[0].Id;
        var approver = "SENTETIK-approver-" + Guid.NewGuid().ToString("N");

        async Task<decimal> HeldAsync()
        {
            await using var scope = run.Store(CompanyA);
            return (await scope.Invoices.FindActiveServiceInvoicedQuantitiesAsync([line])).GetValueOrDefault(line);
        }

        // Rejected: the whole cap is taken, the approver rejects, the quantity is free again.
        var rejectedId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-rej-create"), Hash('a'),
                number => ServiceInvoice(rejectedId, number, run.Actor, order.Id, line, "10"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 10m)]);
            await scope.Invoices.DecideInvoiceAsync(run.Envelope("svc-rej-submit"), Hash('b'), SalesInvoiceCommands.SubmitV1, rejectedId,
                (invoice, now) => invoice.Submit(1, run.Actor, now), new SalesDraftStateAudit("sales.invoice.submitted.v1", "Submit", "SENTETIK"));
        }

        Assert.Equal(10m, await HeldAsync());
        await using (var scope = run.Store(CompanyA))
        {
            var rejected = await scope.Invoices.DecideInvoiceAsync(run.Envelope("svc-rej", actor: approver,
                permission: SalesPermissionManifestV1.InvoicesApprove), Hash('c'), SalesInvoiceCommands.RejectV1, rejectedId,
                (invoice, now) => invoice.Reject(2, approver, "SENTETIK red", now),
                new SalesDraftStateAudit("sales.invoice.rejected.v1", "Reject", "SENTETIK"));
            Assert.Equal(SalesInvoiceState.Rejected, rejected!.Invoice.State);
        }

        Assert.Equal(0m, await HeldAsync());

        // Cancelled draft: the same line is taken again (the cap counts only active invoices) and then given back.
        var cancelledId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-can-create"), Hash('d'),
                number => ServiceInvoice(cancelledId, number, run.Actor, order.Id, line, "10"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 10m)]);
        }

        Assert.Equal(10m, await HeldAsync());
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.DecideInvoiceAsync(run.Envelope("svc-can"), Hash('e'), SalesInvoiceCommands.CancelV1, cancelledId,
                (invoice, now) => invoice.Cancel(1, run.Actor, "SENTETIK vazgecildi", now),
                new SalesDraftStateAudit("sales.invoice.cancelled.v1", "Cancel", "SENTETIK"));
        }

        Assert.Equal(0m, await HeldAsync());

        // Officially cancelled: a finalized invoice keeps the quantity until the proved official cancellation releases it.
        var finalizer = Guid.NewGuid().ToString("D");
        var finalized = await FinalizedAsync(run, "svc-off", "SENTETIK-SVC-OC", Guid.NewGuid().ToString("D"), approver, finalizer,
            (id, number) => ServiceInvoice(id, number, run.Actor, order.Id, line, "10"),
            [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 10m)]);
        Assert.Equal(SalesInvoiceState.Finalized, finalized.State);
        Assert.Equal(10m, await HeldAsync());
        Assert.Contains("\"serviceLineSource\"", await run.ScalarAsync<string>(
            "SELECT PayloadJson FROM sales.OutboxMessages WHERE EventType = N'sales.invoice.finalized.v1' AND AggregateId = @id",
            ("@id", finalized.Id)), StringComparison.Ordinal);
        await using (var scope = run.OfficialStore(CompanyA))
        {
            await scope.Store.RecordAsync(run.Envelope("svc-off-cancel", actor: finalizer, permission: SalesPermissionManifestV1.InvoicesFinalize),
                Hash('f'), SalesOfficialInvoiceKindV1.Normal, finalized.Id, finalized.Version, "SENTETIK", OfficialProof(finalized),
                _ => Task.CompletedTask);
        }

        Assert.Equal(0m, await HeldAsync());
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.InvoiceLines WHERE SalesOrderLineId = @line AND ShipmentId IS NULL AND ReleasedAtUtc IS NOT NULL",
            ("@line", line)));
    }

    [SqlServerFact]
    public async Task The_service_line_invoicing_migrations_Down_passes_without_a_service_line_and_refuses_52556_while_one_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AllowServiceLineInvoicing().DownOperations[0]).Sql;
        Assert.Contains("52556", guard, StringComparison.Ordinal);
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-down-stock"), Hash('a'),
                number => Invoice(Guid.NewGuid(), number, run.Actor, Guid.NewGuid(), Guid.NewGuid()));
        }

        // Shipment-only invoices lose nothing: the guard passes.
        await run.ExecuteAsync(guard);

        var order = await OrderDraftAsync(run, CompanyA, "svc-down-order");
        var invoiceId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-down"), Hash('b'),
                number => ServiceInvoice(invoiceId, number, run.Actor, order.Id, order.Lines[0].Id, "1"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, order.Lines[0].Id, 0m, 10m, 1m)]);
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52556, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sales.InvoiceLines WHERE InvoiceId = @id AND ShipmentId IS NULL", ("@id", invoiceId)));
    }

    /// <summary>A USD invoice (34.5678) of one kg service line of <paramref name="orderId"/> at 12.50, optionally beside one shipment share.</summary>
    private static SalesInvoice ServiceInvoice(Guid id, string number, string actor, Guid orderId, Guid orderLineId, string quantity,
        Guid? shipment = null)
    {
        var tax = new SalesLineTaxSnapshot(Product, Day, "Normal", "Steel", "Resolved", null, "Record", Guid.NewGuid(), 1, "Resolved", 20m,
            "NotRequired", null, null, "NotApplied", null, "NotRequired", null, null, null, 0, "Normal", false);
        var shares = new List<SalesInvoiceShareInput>
        {
            SalesInvoiceShareInput.ServiceLine(Guid.NewGuid(), Day, orderId, orderLineId, 0, Product, Kg, true,
                decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), quantity, new CommercialDraftFields("12.50", Kg, null), tax),
        };
        if (shipment is { } shipmentId)
        {
            shares.Add(new(Guid.NewGuid(), shipmentId, Guid.NewGuid(), "IRS-2026-000001", 1, Day, orderId, Guid.NewGuid(), 0, Product, Kg, 3m, "3",
                new CommercialDraftFields("33.33", Kg, null), tax));
        }

        var terms = SalesDueTerms.Create([new SalesDueInstalment(1, SalesDueBasis.OrderDate, 30, "100")]);
        return SalesInvoice.Create(id, CompanyA, number,
            new SalesInvoiceHeader(Guid.NewGuid(), Guid.NewGuid(), Usd, Guid.NewGuid(), "1", 2, Day,
                new SalesInvoiceRateSnapshot(34.5678m, Day, Day.AddDays(-1), Try, 2)),
            shares, SalesDueDateCalculator.Compute(terms, Day, Day).DueDates, terms, actor, DateTimeOffset.UtcNow);
    }
}
