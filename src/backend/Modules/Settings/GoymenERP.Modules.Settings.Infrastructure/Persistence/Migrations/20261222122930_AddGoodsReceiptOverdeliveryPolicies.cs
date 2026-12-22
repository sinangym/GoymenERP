using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGoodsReceiptOverdeliveryPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GoodsReceiptOverdeliveryPolicies",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarningPercent = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    ApprovalPercent = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    PublishedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoodsReceiptOverdeliveryPolicies", x => new { x.CompanyId, x.Version });
                    table.CheckConstraint("CK_GoodsReceiptOverdeliveryPolicies_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PolicyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
                    table.CheckConstraint("CK_GoodsReceiptOverdeliveryPolicies_Publication", "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0");
                    table.CheckConstraint("CK_GoodsReceiptOverdeliveryPolicies_Values", "[WarningPercent] >= 0 AND [WarningPercent] <= [ApprovalPercent] AND [ApprovalPercent] <= 100");
                });

            migrationBuilder.CreateIndex(
                name: "IX_GoodsReceiptOverdeliveryPolicies_CompanyId_PolicyId",
                schema: "settings",
                table: "GoodsReceiptOverdeliveryPolicies",
                columns: new[] { "CompanyId", "PolicyId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a published threshold version is judged history of recorded receipts; an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[GoodsReceiptOverdeliveryPolicies] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52627, 'A published goods receipt overdelivery policy exists; AddGoodsReceiptOverdeliveryPolicies is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "GoodsReceiptOverdeliveryPolicies",
                schema: "settings");
        }
    }
}
