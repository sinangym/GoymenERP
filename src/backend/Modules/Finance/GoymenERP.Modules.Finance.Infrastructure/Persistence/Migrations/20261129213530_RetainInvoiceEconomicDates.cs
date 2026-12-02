using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RetainInvoiceEconomicDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "EconomicDate",
                schema: "finance",
                table: "OpenItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_EconomicDate",
                schema: "finance",
                table: "OpenItems",
                sql: "[EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItems] WITH (UPDLOCK, HOLDLOCK) WHERE [EconomicDate] IS NOT NULL)
                    THROW 52450, 'Verified invoice economic dates must be retained; use a forward fix.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_EconomicDate",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.DropColumn(
                name: "EconomicDate",
                schema: "finance",
                table: "OpenItems");
        }
    }
}
