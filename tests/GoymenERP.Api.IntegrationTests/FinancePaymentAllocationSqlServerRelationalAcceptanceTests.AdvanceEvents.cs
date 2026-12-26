using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D150/D166 over real SQL (SENTETIK data only): an advance to the supplier bound to invoices writes one applied event
/// per allocation for the part it takes out of the advance, its release gives exactly that back, and the migration's Down
/// refuses while an advance amount is recorded (THROW 52689).
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private static readonly JsonSerializerOptions AdvanceJson = new(JsonSerializerDefaults.Web);

    [SqlServerFact]
    public async Task FNS_D150_a_supplier_advance_bound_to_two_invoices_writes_applied_per_part_and_its_release_gives_it_back()
    {
        await using var run = await Run.StartAsync();
        var advance = await run.RecordPaymentAsync("1000.00");
        // The advance as its recording save froze it (SupplierPayment, no invoice document: all 1,000.00 is the advance).
        await run.ScalarAsync<int>("UPDATE finance.ManualBankPayments SET Purpose = 1, AdvanceAmountText = '1000.00' "
            + "WHERE Id = @p; SELECT 1", ("@p", advance));
        var first = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "600.00");
        var second = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "500.00");

        var one = await run.CreateAsync("d150-one", Allocate(advance, first.Installments[0].OpenItemId, "600.00"));
        var two = await run.CreateAsync("d150-two", Allocate(advance, second.Installments[0].OpenItemId, "400.00"));
        Assert.Equal((CommandOutcome.Succeeded, CommandOutcome.Succeeded), (one.Outcome, two.Outcome));
        var applied = await EventsAsync(run, FinanceAdvanceAllocationEventsV1.Applied);
        Assert.Equal(["400.00", "600.00"], applied.Select(x => x.Money.Amount).Order(StringComparer.Ordinal));
        Assert.All(applied, x => Assert.Equal((FinanceAdvanceAllocationEventsV1.PaymentSource, advance,
            FinanceAdvanceAllocationEventsV1.SupplierAdvance), (x.Source.Kind, x.Source.Id, x.Direction)));
        var firstApplied = Assert.Single(applied, x => x.OpenItemId == first.Installments[0].OpenItemId);
        Assert.Equal((first.InvoiceId, one.Resource!.Id), (firstApplied.InvoiceId, firstApplied.AllocationId));

        // Nothing of the advance is left: a further allocation (here the unallocated rest of nothing) writes no applied.
        Assert.Equal(2, applied.Count);

        var released = await run.ReleaseAsync("d150-release",
            new ReleaseFinanceAllocationRequest(one.Resource.Id, "1", "2", "SENTETIK yanlis dagitim"));
        Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        var back = Assert.Single(await EventsAsync(run, FinanceAdvanceAllocationEventsV1.Released));
        Assert.Equal(("600.00", (Guid?)one.Resource.Id, "2"), (back.Money.Amount, back.ReleasesAllocationId, back.AllocationVersion));
    }

    [SqlServerFact]
    public async Task FNS_D150_an_unreadable_stored_advance_amount_stops_the_allocation_as_unavailable_and_saves_nothing()
    {
        // inceleme: the advance is not taken as "nothing" (it would stay in 159 in silence).
        await using var run = await Run.StartAsync();
        var advance = await run.RecordPaymentAsync("1000.00");
        await run.ScalarAsync<int>("UPDATE finance.ManualBankPayments SET Purpose = 1, AdvanceAmountText = 'bozuk' "
            + "WHERE Id = @p; SELECT 1", ("@p", advance));
        var invoice = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "600.00");
        var refused = await run.CreateAsync("p3-2-unreadable", Allocate(advance, invoice.Installments[0].OpenItemId, "600.00"));
        Assert.Equal((CommandOutcome.Unavailable, "finance_advance_amount_unreadable"),
            (refused.Outcome, Assert.Single(refused.Issues).Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations"));
        Assert.Empty(await EventsAsync(run, FinanceAdvanceAllocationEventsV1.Applied));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Version = 1", ("@id", invoice.Installments[0].OpenItemId)));
    }

    [SqlServerFact]
    public async Task FNS_D150_an_invoice_payment_or_an_unspecified_payment_writes_no_applied_event()
    {
        await using var run = await Run.StartAsync();
        var invoicePayment = await run.RecordPaymentAsync("100.00");
        await run.ScalarAsync<int>("UPDATE finance.ManualBankPayments SET Purpose = 1, LinkedDocumentId = NEWID(), "
            + "LinkedDocumentVersion = '1', AdvanceAmountText = '0' WHERE Id = @p; SELECT 1", ("@p", invoicePayment));
        var unspecified = await run.RecordPaymentAsync("100.00");
        var item = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "200.00");
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CreateAsync("d150-inv", Allocate(invoicePayment, item.Installments[0].OpenItemId, "100.00"))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("d150-uns", Allocate(unspecified,
            item.Installments[0].OpenItemId, "100.00") with { ExpectedOpenItemVersion = "2" })).Outcome);
        Assert.Empty(await EventsAsync(run, FinanceAdvanceAllocationEventsV1.Applied));
    }

    [SqlServerFact]
    public async Task FNS_D166_the_advance_amount_migrations_Down_passes_empty_and_refuses_while_an_advance_amount_is_recorded()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddAdvanceAmountsAndOutgoingPurpose().DownOperations[0]).Sql;
        Assert.Equal(-1, await run.ScalarAsync<int>(guard + "; SELECT -1"));
        var payment = await run.RecordPaymentAsync("10.00");
        await run.ScalarAsync<int>("UPDATE finance.ManualBankPayments SET AdvanceAmountText = '10.00' WHERE Id = @p; SELECT 1",
            ("@p", payment));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT -1"));
        Assert.Equal(52689, refused.Number);
        Assert.Equal("10.00", await run.ScalarAsync<string>(
            "SELECT AdvanceAmountText FROM finance.ManualBankPayments WHERE Id = @p", ("@p", payment)));
    }

    private static async Task<List<FinanceAdvanceAllocationEventV1>> EventsAsync(Run run, string eventType)
    {
        var count = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType = @t", ("@t", eventType));
        var events = new List<FinanceAdvanceAllocationEventV1>();
        for (var index = 0; index < count; index++)
        {
            var json = await run.ScalarAsync<string>("SELECT PayloadJson FROM finance.OutboxMessages WHERE EventType = @t "
                + "ORDER BY Id OFFSET @n ROWS FETCH NEXT 1 ROWS ONLY", ("@t", eventType), ("@n", index));
            events.Add(JsonSerializer.Deserialize<FinanceAdvanceAllocationEventV1>(json, AdvanceJson)!);
        }
        return events;
    }
}
