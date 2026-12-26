using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionCostFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProductionCostFacts",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    SourceHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceOccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SourceCorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionCostFacts", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_ProductionCostFacts_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [SubjectId] <> '00000000-0000-0000-0000-000000000000' AND [Kind] IN (1, 2) AND [Revision] >= 1");
                    table.CheckConstraint("CK_ProductionCostFacts_Source", "ISJSON([SourceJson]) = 1 AND LEN([SourceHash]) = 64");
                    table.ForeignKey(
                        name: "FK_ProductionCostFacts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionCostFacts_CompanyId_Kind_SubjectId_Revision",
                schema: "accounting",
                table: "ProductionCostFacts",
                columns: new[] { "CompanyId", "Kind", "SubjectId", "Revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The facts are the only record of what Accounting was told; Inventory does not send them again.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[ProductionCostFacts] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52726, 'Production cost facts exist; AddProductionCostFacts is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "ProductionCostFacts",
                schema: "accounting");
        }
    }
}
