using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStockClassTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StockClassTransfers",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChangeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceOccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SourceCorrelationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockClassTransfers", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_StockClassTransfers_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ChangeId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_StockClassTransfers_Source", "ISJSON([SourceJson]) = 1 AND LEN([SourceHash]) = 64");
                    table.ForeignKey(
                        name: "FK_StockClassTransfers_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockClassTransfers_CompanyId_ChangeId",
                schema: "accounting",
                table: "StockClassTransfers",
                columns: new[] { "CompanyId", "ChangeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The record is the only trace of the amounts of a class change; Inventory does not send it again.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[StockClassTransfers] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52725, 'Stock class transfers exist; AddStockClassTransfers is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "StockClassTransfers",
                schema: "accounting");
        }
    }
}
