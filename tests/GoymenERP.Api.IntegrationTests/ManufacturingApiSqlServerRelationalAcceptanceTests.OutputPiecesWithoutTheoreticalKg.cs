using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// URT-D112 against REAL SQL Server through the REAL host and the REAL Product owner: a flat bar is counted in pieces
/// whatever its card carries, and Product has no kg per piece for it. The output is recorded with the entered pieces and the
/// weighed kg, no theoretical figure is invented and the deviation is not calculable; a missing piece count is still refused.
/// An output with a figure is covered by the store and host piece tests.
/// </summary>
public sealed partial class ManufacturingApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_flat_bar_without_kg_per_piece_on_its_card_is_recorded_with_pieces_and_weighed_kg_and_no_deviation()
    {
        await using var run = await Run.StartAsync(useSqlSettings: true, clockAt: CatalogDay);
        var user = await run.GrantAsync(TestUsers.CompanyA, CompanyA, [.. AllWrites]);
        using var client = run.ClientFor(user, CompanyA);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "INSERT INTO product.ProductCardDimensions (ProductId, SectionKind, ThicknessMm, WidthMm, Version, UpdatedAtUtc, "
            + "UpdatedBy, UpdatedInCompanyId) VALUES (@p, 'FlatBar', 5, 50, 1, SYSDATETIMEOFFSET(), N'sql', @c); SELECT @@ROWCOUNT",
            ("@p", run.ProductFixture.ProductId), ("@c", CompanyA)));
        var (orderId, roll) = await run.OpenOrderAsync(user);
        var issued = await run.OkAsync(client, $"{Base}/orders/{orderId}/input-issues",
            Run.Issue(1, roll, "1000", CatalogDay.AddMinutes(-30)));

        var output = await run.OutputAsync(client, issued.Version, roll, "GoodProduct", "600", CatalogDay.AddMinutes(-20));
        using (var refused = await client.PostWithKeyAsync($"{Base}/orders/{orderId}/outputs", output))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal(ManufacturingRuleCodes.OutputPiecesRequired, (await Problem(refused)).Code);
        }

        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE OrderId = @o AND Kind = 3", ("@o", orderId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Labels WHERE Id = @l", ("@l", output.LabelId)));

        var counted = output with { PieceCount = 50 };
        var recorded = await run.OkAsync(client, $"{Base}/orders/{orderId}/outputs", counted, "flat-bar-50");
        AssertNotCalculable(recorded, counted.OutputId, "600", "12");
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @o AND MassKg = 600 AND OutputPieceCount = 50 "
            + "AND OutputTheoreticalKgPerPiece IS NULL AND OutputTheoreticalKgPerPieceSource IS NULL", ("@o", counted.OutputId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Balances WHERE LabelId = @l AND QuantityKg = 600 AND PieceCount = 50",
            ("@l", counted.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @o AND EventType = N'manufacturing.output.declared.v1' "
            + "AND AfterJson LIKE N'%\"pieceCount\":50%' AND AfterJson LIKE N'%\"deviationCalculable\":false%'",
            ("@o", orderId.ToString("D"))));

        // The same request again answers the first record and writes nothing.
        AssertNotCalculable(await run.OkAsync(client, $"{Base}/orders/{orderId}/outputs", counted, "flat-bar-50"),
            counted.OutputId, "600", "12");
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE OrderId = @o AND Kind = 3", ("@o", orderId)));

        // Scrap of the counted product follows the same rule.
        var scrap = (await run.OutputAsync(client, recorded.Version, roll, "Scrap", "10", CatalogDay.AddMinutes(-15)))
            with { PieceCount = 1 };
        var scrapped = await run.OkAsync(client, $"{Base}/orders/{orderId}/outputs", scrap);
        AssertNotCalculable(scrapped, scrap.OutputId, "10", "10");

        static void AssertNotCalculable(OrderViewV1 order, Guid outputId, string kg, string realKgPerPiece)
        {
            var view = order.OutputPieces!.Single(piece => piece.OutputId == outputId);
            Assert.Equal((kg, (string?)null, realKgPerPiece, (string?)null, (string?)null),
                (view.NetKg, view.TheoreticalKgPerPiece, view.RealKgPerPiece, view.DeviationKgPerPiece, view.DeviationPercent));
        }
    }
}
