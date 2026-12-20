using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// KK-1c (FNS-D201; SINAN-CEVAP Issue #1189 7876968218 item 2): a foreign payable closed by a company card records its
    /// realized exchange difference as source kind 6. Up widens the shape check only; the Down refuses (THROW 52595) while any
    /// such fact exists (forward fix).
    /// </summary>
    public partial class AddCompanyCardPayableExchangeDifferences : Migration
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
                sql: "[SourceKind] IN (1, 2, 3, 4, 5, 6) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[RealizedExchangeDifferences] WHERE [SourceKind] = 6)
                BEGIN
                    THROW 52595, 'A company card payable exchange difference exists; AddCompanyCardPayableExchangeDifferences is not rolled back (forward fix).', 1;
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
                sql: "[SourceKind] IN (1, 2, 3, 4, 5) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
        }
    }
}
