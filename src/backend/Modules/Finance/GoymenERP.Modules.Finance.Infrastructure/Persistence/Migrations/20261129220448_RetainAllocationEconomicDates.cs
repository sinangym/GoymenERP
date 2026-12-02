using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RetainAllocationEconomicDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "EconomicDate",
                schema: "finance",
                table: "PaymentAllocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReleaseEconomicDate",
                schema: "finance",
                table: "PaymentAllocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EconomicDate",
                schema: "finance",
                table: "Allocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReleaseEconomicDate",
                schema: "finance",
                table: "Allocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentAllocations_EconomicDates",
                schema: "finance",
                table: "PaymentAllocations",
                sql: "([EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01') AND ([ReleaseEconomicDate] IS NULL OR ([ReleaseEconomicDate] > '0001-01-01' AND [Status] = 2))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Allocations_EconomicDates",
                schema: "finance",
                table: "Allocations",
                sql: "([EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01') AND ([ReleaseEconomicDate] IS NULL OR ([ReleaseEconomicDate] > '0001-01-01' AND [Status] = 2))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[Allocations] WITH (UPDLOCK, HOLDLOCK)
                           WHERE [EconomicDate] IS NOT NULL OR [ReleaseEconomicDate] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[PaymentAllocations] WITH (UPDLOCK, HOLDLOCK)
                               WHERE [EconomicDate] IS NOT NULL OR [ReleaseEconomicDate] IS NOT NULL)
                    THROW 52453, 'Verified allocation economic dates exist; use a forward fix.', 1;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_EconomicDates",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Allocations_EconomicDates",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "EconomicDate",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "ReleaseEconomicDate",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "EconomicDate",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "ReleaseEconomicDate",
                schema: "finance",
                table: "Allocations");
        }
    }
}
