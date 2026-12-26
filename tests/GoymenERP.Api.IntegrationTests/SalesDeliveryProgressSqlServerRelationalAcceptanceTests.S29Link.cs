using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S29 recorded request–shipment link against a REAL SQL Server: the Logistics instruction line stores
/// the Sales request id (or the independent declaration) it was opened for, the Logistics-owned delivery and loading ports answer the
/// shipped part per request beside the line total, and the Sales ledger's floor over that answer is the decision's: 8 shipped then a
/// 10 request → 18; 18 with 8 linked → 18; 10 with 8 linked → 10; 10 with 8 for another request or independent → 18; 10 with 10
/// linked → 10. A line shipped before the link existed counts as independent and only then raises the legacy note. SENTETIK.
/// </summary>
public sealed partial class SalesDeliveryProgressSqlServerRelationalAcceptanceTests
{
    private static readonly Guid S29RequestA = Guid.Parse("a5290000-0000-4000-8000-00000000000a");
    private static readonly Guid S29RequestB = Guid.Parse("a5290000-0000-4000-8000-00000000000b");

    [SqlServerFact]
    public async Task S29_the_five_floor_examples_hold_over_the_recorded_link_read_through_the_real_owner_ports_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var cases = new (string Key, decimal Requested, decimal Shipped, LoadingRequestLink Link, decimal Floor, decimal Open)[]
        {
            ("s29-1", 10m, 8m, LoadingRequestLink.Independent, 18m, 10m),
            ("s29-2", 18m, 8m, LoadingRequestLink.ToRequest(S29RequestA), 18m, 10m),
            ("s29-3", 10m, 8m, LoadingRequestLink.ToRequest(S29RequestA), 10m, 2m),
            ("s29-4", 10m, 8m, LoadingRequestLink.ToRequest(S29RequestB), 18m, 10m),
            ("s29-5", 10m, 10m, LoadingRequestLink.ToRequest(S29RequestA), 10m, 0m),
        };
        foreach (var (key, requested, shipped, link, floor, open) in cases)
        {
            var draft = await run.ApprovedDraftAsync(CompanyA, key, "30");
            await run.ShippedInstructionAsync(CompanyA, draft, key, shipped, link);
            var (line, linked) = await S29ReadAsync(run, draft);
            var ledger = S29Ledger(draft, (S29RequestA, requested));

            Assert.Equal((shipped, floor, open), (linked.Total, ledger.Floor(linked), ledger.OpenQuantity(linked)));
            Assert.False(linked.HasUnmarked);
            Assert.Equal(link.SalesShipmentRequestId is { } id ? [(id, shipped)] : Array.Empty<(Guid, decimal)>(),
                line.ShippedByRequest!.Select(part => (part.RequestId, part.ShippedQuantity)).ToArray());
            Assert.Equal(link.SalesShipmentRequestId?.ToString().ToUpperInvariant() ?? (link.IsIndependentShipment ? "independent" : "-"),
                await run.ScalarAsync<string>("SELECT COALESCE(CONVERT(nvarchar(36), [SalesShipmentRequestId]), "
                    + "CASE WHEN [IsIndependentShipment] = 1 THEN N'independent' ELSE N'-' END) "
                    + "FROM [logistics].[LoadingInstructionLines] WHERE [SourceOrderId] = @o", ("@o", draft.Id)));
        }
    }

    [SqlServerFact]
    public async Task S29_a_half_migrated_line_counts_only_the_linked_shipment_for_the_request_and_raises_the_legacy_note_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var draft = await run.ApprovedDraftAsync(CompanyA, "s29-mixed", "30");
        // 5 kg shipped before the link existed (unmarked), 4 kg for request A, 3 kg declared independent; a second request B.
        await run.ShippedInstructionAsync(CompanyA, draft, "s29-mixed-old", 5m);
        await run.ShippedInstructionAsync(CompanyA, draft, "s29-mixed-a", 4m, LoadingRequestLink.ToRequest(S29RequestA));
        await run.ShippedInstructionAsync(CompanyA, draft, "s29-mixed-free", 3m, LoadingRequestLink.Independent);
        var (line, linked) = await S29ReadAsync(run, draft);
        var ledger = S29Ledger(draft, (S29RequestA, 10m), (S29RequestB, 6m));

        Assert.Equal((12m, 5m, true), (line.ShippedQuantity, line.UnmarkedShippedQuantity, linked.HasUnmarked));
        // A: 4 shipped, 6 open; B: nothing shipped for it, 6 open (one shipment never serves two requests).
        Assert.Equal([(4m, 6m), (0m, 6m)], ledger.Statuses(linked).Select(status => (status.Shipped, status.Open)));
        Assert.Equal(24m, ledger.Floor(linked));

        // The loading port answers the same linked part (the remainder and revision checks read it).
        await using (var read = run.LogisticsContext(CompanyA))
        {
            var loading = Assert.Single((await new LogisticsSalesOrderLoadingReadPort(read.Context, read.Company)
                .ReadOrderLoadingAsync(draft.Id)).Lines);
            Assert.Equal((12m, S29RequestA, 4m), (loading.Shipped, Assert.Single(loading.ShippedByRequest!).RequestId,
                loading.ShippedByRequest![0].ShippedQuantity));
        }

        // The request id is immutable: an UPDATE of the stored link is refused by the store's own modified-column guard, and the
        // database refuses a row that is both linked and independent (CK_LoadingInstructionLines_RequestLink, 547).
        var both = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE [logistics].[LoadingInstructionLines] SET [IsIndependentShipment] = 1 WHERE [SourceOrderId] = @o "
            + "AND [SalesShipmentRequestId] IS NOT NULL; SELECT 1", ("@o", draft.Id)));
        Assert.Equal(547, both.Number);

        // Forward fix: the migration's Down refuses while a link or a declaration exists (52638), and leaves the rows as they were.
        var guard = Assert.IsType<SqlOperation>(new AddLoadingInstructionLineRequestLink().DownOperations[0]).Sql;
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "; SELECT 1"));
        Assert.Equal(52638, refused.Number);
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [logistics].[LoadingInstructionLines] WHERE [SalesShipmentRequestId] IS NOT NULL OR [IsIndependentShipment] = 1"));
    }

    [SqlServerFact]
    public async Task S29_the_migration_down_guard_passes_while_only_lines_older_than_the_link_exist_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var draft = await run.ApprovedDraftAsync(CompanyA, "s29-down", "30");
        await run.ShippedInstructionAsync(CompanyA, draft, "s29-down", 2m);

        var guard = Assert.IsType<SqlOperation>(new AddLoadingInstructionLineRequestLink().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + "; SELECT 1"));
    }

    private static async Task<(GoymenERP.Modules.Sales.Application.Contracts.SalesOrderLineDeliveryV1 Line, SalesLineShipped Linked)>
        S29ReadAsync(Run run, SalesOrderDraft draft)
    {
        await using var read = run.LogisticsContext(CompanyA);
        var answer = await new LogisticsSalesOrderDeliveryReadPort(read.Context, read.Company).ReadOrderDeliveriesAsync(draft.Id);
        var orderLine = Assert.Single(draft.Lines);
        var linked = (await SalesShippedInUnit.SumLinkedAsync(CompanyA, [answer],
            new Dictionary<Guid, Guid> { [orderLine.Id] = KgUnit }, null, CancellationToken.None))[orderLine.Id]!.Value;
        return (Assert.Single(answer.Lines), linked);
    }

    private static SalesShipmentRequestLedger S29Ledger(SalesOrderDraft draft, params (Guid Request, decimal Quantity)[] requests)
    {
        var orderLine = Assert.Single(draft.Lines);
        var ledger = SalesShipmentRequestLedger.Empty(CompanyA, draft.Id, orderLine.Id, KgUnit, T0);
        var line = new SalesShipmentRequestLine(CompanyA, draft.Id, orderLine.Id, KgUnit, 30m, 3, true);
        foreach (var (request, quantity) in requests)
        {
            ledger.Request(ledger.Version, request, line, quantity, Day, null, 0m, "SENTETIK-seller", T0);
        }

        return ledger;
    }
}
