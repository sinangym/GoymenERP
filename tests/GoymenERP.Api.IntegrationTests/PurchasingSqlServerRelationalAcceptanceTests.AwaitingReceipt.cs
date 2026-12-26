using System.Net;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The goods-receipt queue on real SQL: only the approved orders' lines with something left to receive are listed — a fully received,
/// a closed, a cancelled order's and a draft order's line never — kilograms and pieces each in their own row, the earliest date of the
/// line's CURRENT delivery schedule, one SQL page with a company-bound cursor; company B sees none of company A's lines, and a reader
/// without <c>purchasing.orders.read</c> is a 403. SENTETIK data only.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Awaiting_receipt_lists_only_open_lines_of_approved_orders_per_unit_with_the_current_delivery_date_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (open, openLine, _) = await ApprovedAcceptanceOrderAsync(run, 10m);
        var (received, receivedLine, _) = await ApprovedAcceptanceOrderAsync(run, 5m);
        var (closed, closedLine, _) = await ApprovedAcceptanceOrderAsync(run, 5m);
        var (cancelled, _, _) = await ApprovedAcceptanceOrderAsync(run, 5m);
        var (draft, _) = await FutureSupplyDraftOrderAsync(run, 5m, DateOnly.FromDateTime(AcceptanceTime.UtcDateTime));

        // 4 kg of 10 received; 5 of 5 received; 5 of 5 closed; the cancelled order is no longer approved.
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET Accepted = 4 WHERE OrderId = @o AND LineId = @l", ("@o", open), ("@l", openLine));
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET Accepted = 5 WHERE OrderId = @o AND LineId = @l", ("@o", received), ("@l", receivedLine));
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET Closed = 5 WHERE OrderId = @o AND LineId = @l", ("@o", closed), ("@l", closedLine));
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrders SET Status = 3, CancelledBy = N'SENTETIK', CancelledAtUtc = SYSUTCDATETIME(), "
            + "CancellationReason = N'SENTETIK iptal' WHERE Id = @o", ("@o", cancelled));

        // A second, piece line on the open order: 3 pieces, none received — never added to the kilograms.
        var pieceLine = Guid.NewGuid();
        await run.ExecuteAsync(
            "INSERT INTO purchasing.PurchaseOrderLines (CompanyId, OrderId, [LineNo], LineId, Kind, ParentLineId, SourceRequestLineId, ProductId, "
            + "ProductVersion, UnitId, UnitIsKilogram, Ordered, Technical, Accepted, Cancelled) "
            + "VALUES (@company, @order, 2, @line, 1, NULL, NULL, @product, N'product-v1', @unit, 0, 3, 0, 0, 0);",
            ("@company", CompanyA), ("@order", open), ("@line", pieceLine), ("@product", AcceptanceProduct), ("@unit", Guid.NewGuid()));

        // The kilogram line's schedule: the revision at version 2 had 1 Jan; the current one (version 3) has 5 Jan and 20 Jan → 5 Jan.
        foreach (var (version, date, quantity) in new[] { (2L, new DateOnly(2027, 1, 1), 10m), (3L, new DateOnly(2027, 1, 20), 6m), (3L, new DateOnly(2027, 1, 5), 4m) })
        {
            await run.ExecuteAsync(
                "INSERT INTO purchasing.PurchaseOrderLineDeliverySlices (CompanyId, OrderId, LineId, OrderVersionAfter, SliceNo, SliceId, Quantity, "
                + "DeliveryDate, RecordedBy, RecordedAtUtc, CorrelationId) VALUES (@company, @order, @line, @version, "
                + "(SELECT COUNT(*) + 1 FROM purchasing.PurchaseOrderLineDeliverySlices WHERE OrderId = @order AND OrderVersionAfter = @version), "
                + "NEWID(), @quantity, @date, N'SENTETIK', SYSUTCDATETIME(), N'SENTETIK-schedule');",
                ("@company", CompanyA), ("@order", open), ("@line", openLine), ("@version", version), ("@quantity", quantity), ("@date", date));
        }

        var page = await AwaitingReceiptAsync(run, CompanyA, 100, null);
        Assert.Null(page.NextCursor);
        Assert.Equal([(open, 1), (open, 2)], page.Items.Select(item => (item.OrderId, item.LineNo)));
        var kilograms = page.Items[0];
        Assert.Equal(("Kilogram", "10", "4", "6", new DateOnly(2027, 1, 5)),
            (kilograms.UnitKind, kilograms.Ordered, kilograms.Received, kilograms.Remaining, kilograms.DeliveryDate));
        var pieces = page.Items[1];
        Assert.Equal(("Piece", "3", "0", "3", (DateOnly?)null), (pieces.UnitKind, pieces.Ordered, pieces.Received, pieces.Remaining, pieces.DeliveryDate));
        Assert.DoesNotContain(page.Items, item => item.OrderId == received || item.OrderId == closed || item.OrderId == cancelled || item.OrderId == draft);

        // Paged in SQL: one row, then the next from the cursor; the cursor is bound to company A.
        var first = await AwaitingReceiptAsync(run, CompanyA, 1, null);
        var second = await AwaitingReceiptAsync(run, CompanyA, 1, Assert.IsType<string>(first.NextCursor));
        Assert.Equal([1, 2], first.Items.Concat(second.Items).Select(item => item.LineNo));
        Assert.Null(second.NextCursor);
        await Assert.ThrowsAsync<ArgumentException>(() => AwaitingReceiptAsync(run, CompanyB, 1, first.NextCursor));

        // Company B sees none of company A's lines, on the port and on the HTTP route; without the order read it is a 403.
        Assert.Empty((await AwaitingReceiptAsync(run, CompanyB, 100, null)).Items);
        // A SENTETIK test role with the order read in company B only (no real role is granted anything).
        await GrantOrdersReadAsync(run, TestUsers.CompanyB, CompanyB);
        using (var clientB = run.Factory.CreateClientFor(TestUsers.CompanyB, CompanyB))
        using (var responseB = await clientB.GetAsync($"{PurchasingApiV1.OrdersPath}/awaiting-receipt"))
        {
            Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);
            var payload = await responseB.Content.ReadAsStringAsync();
            Assert.DoesNotContain(open.ToString("D"), payload, StringComparison.OrdinalIgnoreCase);
            using var document = JsonDocument.Parse(payload);
            Assert.Equal(0, document.RootElement.GetProperty("items").GetArrayLength());
            Assert.True(responseB.Headers.CacheControl?.NoStore);
        }

        using (var stranger = run.Factory.CreateClientFor(TestUsers.NoAssignment, CompanyA))
        using (var refused = await stranger.GetAsync($"{PurchasingApiV1.OrdersPath}/awaiting-receipt"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.DoesNotContain(open.ToString("D"), await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }

        using (var client = run.Factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
        using (var unknownQuery = await client.GetAsync($"{PurchasingApiV1.OrdersPath}/awaiting-receipt?status=Approved"))
            Assert.Equal(HttpStatusCode.BadRequest, unknownQuery.StatusCode);
    }

    private static async Task<PurchaseAwaitingReceiptPageV1> AwaitingReceiptAsync(Run run, Guid companyId, int pageSize, string? cursor)
    {
        CompanyContext company = new CompanyContext();
        company.Set(companyId);
        await using PurchasingDbContext context = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PurchasingDbContext.Schema))
            .Options, company);
        return await new PurchaseAwaitingReceiptReadPort(context, company).ListAsync(pageSize, cursor);
    }
}
