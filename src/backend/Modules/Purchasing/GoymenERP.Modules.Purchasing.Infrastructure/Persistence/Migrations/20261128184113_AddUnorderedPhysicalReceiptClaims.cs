using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnorderedPhysicalReceiptClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UnorderedPhysicalReceipts",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnorderedPhysicalReceipts", x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId });
                    table.CheckConstraint("CK_UnorderedPhysicalReceipts_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceId] <> '00000000-0000-0000-0000-000000000000' AND [AcceptanceLineId] <> '00000000-0000-0000-0000-000000000000' AND [ReceiptId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_UnorderedPhysicalReceipts_Record", "ISJSON([RecordJson]) = 1 AND LEN([RecordHash]) = 64");
                    table.ForeignKey(
                        name: "FK_UnorderedPhysicalReceipts_UnorderedAcceptanceFacts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedAcceptanceFacts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UnorderedPhysicalReceiptAttempts",
                schema: "purchasing",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnorderedPhysicalReceiptAttempts", x => new { x.CompanyId, x.KeyHash });
                    table.CheckConstraint("CK_UnorderedPhysicalReceiptAttempts_Record", "LEN([KeyHash]) = 64 AND LEN([RequestHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_UnorderedPhysicalReceiptAttempts_UnorderedPhysicalReceipts_CompanyId_AcceptanceId_AcceptanceLineId",
                        columns: x => new { x.CompanyId, x.AcceptanceId, x.AcceptanceLineId },
                        principalSchema: "purchasing",
                        principalTable: "UnorderedPhysicalReceipts",
                        principalColumns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedPhysicalReceiptAttempts_CompanyId_AcceptanceId_AcceptanceLineId",
                schema: "purchasing",
                table: "UnorderedPhysicalReceiptAttempts",
                columns: new[] { "CompanyId", "AcceptanceId", "AcceptanceLineId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnorderedPhysicalReceipts_CompanyId_ReceiptId",
                schema: "purchasing",
                table: "UnorderedPhysicalReceipts",
                columns: new[] { "CompanyId", "ReceiptId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[UnorderedPhysicalReceipts] WITH (UPDLOCK, HOLDLOCK))
                   OR EXISTS (SELECT 1 FROM [purchasing].[UnorderedPhysicalReceiptAttempts] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52371, 'Unordered physical receipt or replay history exists; AddUnorderedPhysicalReceiptClaims is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "UnorderedPhysicalReceiptAttempts",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "UnorderedPhysicalReceipts",
                schema: "purchasing");
        }
    }
}
