using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseCostReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurchaseCostReversals",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CancellationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReversedDifferenceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceOccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SourceCorrelationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseCostReversals", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_PurchaseCostReversals_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [CancellationId] <> '00000000-0000-0000-0000-000000000000' AND ([ReversedDifferenceEventId] IS NULL OR [ReversedDifferenceEventId] <> '00000000-0000-0000-0000-000000000000')");
                    table.CheckConstraint("CK_PurchaseCostReversals_Source", "ISJSON([SourceJson]) = 1 AND LEN([SourceHash]) = 64");
                    table.ForeignKey(
                        name: "FK_PurchaseCostReversals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseCostReversals_CompanyId_CancellationId",
                schema: "accounting",
                table: "PurchaseCostReversals",
                columns: new[] { "CompanyId", "CancellationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseCostReversals_CompanyId_InvoiceId",
                schema: "accounting",
                table: "PurchaseCostReversals",
                columns: new[] { "CompanyId", "InvoiceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseCostReversals_CompanyId_ReversedDifferenceEventId",
                schema: "accounting",
                table: "PurchaseCostReversals",
                columns: new[] { "CompanyId", "ReversedDifferenceEventId" },
                unique: true,
                filter: "[ReversedDifferenceEventId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The record is the only trace of what the cancellation did to sold goods; Inventory does not send it again.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[PurchaseCostReversals] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52758, 'Purchase cost reversals exist; AddPurchaseCostReversals is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "PurchaseCostReversals",
                schema: "accounting");
        }
    }
}
