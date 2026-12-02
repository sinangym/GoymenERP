using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RetainCancellationEconomicDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_EconomicDates",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Allocations_EconomicDates",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.AddColumn<Guid>(
                name: "ReleaseCancellationId",
                schema: "finance",
                table: "PaymentAllocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EconomicDate",
                schema: "finance",
                table: "InvoiceCancellations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReleaseCancellationId",
                schema: "finance",
                table: "Allocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_InvoiceCancellationItems_CompanyId_OpenItemId_CancellationId",
                schema: "finance",
                table: "InvoiceCancellationItems",
                columns: new[] { "CompanyId", "OpenItemId", "CancellationId" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "PaymentAllocations",
                columns: new[] { "CompanyId", "OpenItemId", "ReleaseCancellationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentAllocations_EconomicDates",
                schema: "finance",
                table: "PaymentAllocations",
                sql: "([EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01') AND ([ReleaseEconomicDate] IS NULL OR ([ReleaseEconomicDate] > '0001-01-01' AND [Status] = 2)) AND ([ReleaseCancellationId] IS NULL OR ([ReleaseCancellationId] <> '00000000-0000-0000-0000-000000000000' AND [Status] = 2))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InvoiceCancellations_EconomicDate",
                schema: "finance",
                table: "InvoiceCancellations",
                sql: "[EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01'");

            migrationBuilder.CreateIndex(
                name: "IX_Allocations_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "Allocations",
                columns: new[] { "CompanyId", "OpenItemId", "ReleaseCancellationId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Allocations_EconomicDates",
                schema: "finance",
                table: "Allocations",
                sql: "([EconomicDate] IS NULL OR [EconomicDate] > '0001-01-01') AND ([ReleaseEconomicDate] IS NULL OR ([ReleaseEconomicDate] > '0001-01-01' AND [Status] = 2)) AND ([ReleaseCancellationId] IS NULL OR ([ReleaseCancellationId] <> '00000000-0000-0000-0000-000000000000' AND [Status] = 2))");

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_InvoiceCancellationItems_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "Allocations",
                columns: new[] { "CompanyId", "OpenItemId", "ReleaseCancellationId" },
                principalSchema: "finance",
                principalTable: "InvoiceCancellationItems",
                principalColumns: new[] { "CompanyId", "OpenItemId", "CancellationId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentAllocations_InvoiceCancellationItems_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "PaymentAllocations",
                columns: new[] { "CompanyId", "OpenItemId", "ReleaseCancellationId" },
                principalSchema: "finance",
                principalTable: "InvoiceCancellationItems",
                principalColumns: new[] { "CompanyId", "OpenItemId", "CancellationId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[InvoiceCancellations] WITH (UPDLOCK, HOLDLOCK)
                           WHERE [EconomicDate] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[Allocations] WITH (UPDLOCK, HOLDLOCK)
                               WHERE [ReleaseCancellationId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[PaymentAllocations] WITH (UPDLOCK, HOLDLOCK)
                               WHERE [ReleaseCancellationId] IS NOT NULL)
                    THROW 52454, 'Verified cancellation economic dates or release links exist; use a forward fix.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_InvoiceCancellationItems_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentAllocations_InvoiceCancellationItems_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropIndex(
                name: "IX_PaymentAllocations_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_EconomicDates",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InvoiceCancellations_EconomicDate",
                schema: "finance",
                table: "InvoiceCancellations");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_InvoiceCancellationItems_CompanyId_OpenItemId_CancellationId",
                schema: "finance",
                table: "InvoiceCancellationItems");

            migrationBuilder.DropIndex(
                name: "IX_Allocations_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Allocations_EconomicDates",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "ReleaseCancellationId",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "EconomicDate",
                schema: "finance",
                table: "InvoiceCancellations");

            migrationBuilder.DropColumn(
                name: "ReleaseCancellationId",
                schema: "finance",
                table: "Allocations");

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
    }
}
