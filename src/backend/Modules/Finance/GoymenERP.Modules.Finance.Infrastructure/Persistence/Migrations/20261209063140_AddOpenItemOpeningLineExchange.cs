using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P2-e2a (YOL-D103, YOL-D105, FNS-D164): an open-item opening line keeps a foreign-currency item's own invoice rate, the
    /// TL value the ERP computed from it and the file's Mikro TL value. Down is a forward-fix guard (THROW 52551, used by no
    /// other migration): it refuses while any line carries those facts, since dropping them would lose what was approved.
    /// </summary>
    public partial class AddOpenItemOpeningLineExchange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExchangeRateText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "FunctionalAmountText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "MikroFunctionalAmountText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Exchange",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "([ExchangeRateText] IS NULL AND [FunctionalAmountText] IS NULL AND [MikroFunctionalAmountText] IS NULL) OR ([ExchangeRateText] IS NOT NULL AND [FunctionalAmountText] IS NOT NULL AND [MikroFunctionalAmountText] IS NOT NULL AND LEN([ExchangeRateText]) > 0 AND [ExchangeRateText] NOT LIKE '%[^0-9.]%' AND [ExchangeRateText] LIKE '%[1-9]%' AND LEN([FunctionalAmountText]) > 0 AND [FunctionalAmountText] NOT LIKE '%[^0-9.]%' AND LEN([MikroFunctionalAmountText]) > 0 AND [MikroFunctionalAmountText] NOT LIKE '%[^0-9.]%')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatchLines] WHERE [ExchangeRateText] IS NOT NULL)
                BEGIN
                    THROW 52551, 'Open item opening lines carry an invoice rate; AddOpenItemOpeningLineExchange is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Exchange",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "ExchangeRateText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "FunctionalAmountText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropColumn(
                name: "MikroFunctionalAmountText",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");
        }
    }
}
