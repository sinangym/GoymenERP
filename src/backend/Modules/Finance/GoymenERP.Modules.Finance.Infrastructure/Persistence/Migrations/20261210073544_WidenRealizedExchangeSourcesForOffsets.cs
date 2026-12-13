using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WidenRealizedExchangeSourcesForOffsets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                sql: "[SourceKind] IN (1, 2, 3, 4) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FX-F1b (SINAN-CEVAP #1189 7578712468): an offset leg's realized exchange difference is the only TL measurement of
            // a foreign offset; the narrower check would reject it. Refuse while any offset fact exists (forward fix).
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[RealizedExchangeDifferences] WHERE [SourceKind] IN (3, 4))
                BEGIN
                    THROW 52585, 'A party offset exchange difference exists; WidenRealizedExchangeSourcesForOffsets is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                sql: "[SourceKind] IN (1, 2) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
        }
    }
}
