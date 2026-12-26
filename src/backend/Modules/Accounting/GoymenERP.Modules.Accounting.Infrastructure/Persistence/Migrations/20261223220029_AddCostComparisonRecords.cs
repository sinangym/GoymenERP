using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCostComparisonRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CostComparisonRecords",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    ToMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    MikroLinesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ErpFiguresJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntryActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CostComparisonRecords", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CostComparisonRecords_Act", "([Kind] = 1 AND [EntryActorUserId] IS NULL AND [MikroLinesJson] IS NOT NULL AND ISJSON([MikroLinesJson]) = 1) OR ([Kind] = 2 AND [Sequence] >= 2 AND [MikroLinesJson] IS NULL AND [EntryActorUserId] IS NOT NULL AND [EntryActorUserId] <> [ActorUserId])");
                    table.CheckConstraint("CK_CostComparisonRecords_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [ActorUserId] <> '00000000-0000-0000-0000-000000000000' AND [Sequence] >= 1 AND DATEPART(DAY, [FromMonth]) = 1 AND DATEPART(DAY, [ToMonth]) = 1 AND [ToMonth] >= [FromMonth] AND ISJSON([ErpFiguresJson]) = 1");
                    table.ForeignKey(
                        name: "FK_CostComparisonRecords_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CostComparisonRecords_CompanyId_FromMonth_ToMonth_Sequence",
                schema: "accounting",
                table: "CostComparisonRecords",
                columns: new[] { "CompanyId", "FromMonth", "ToMonth", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The figures a person read in Mikro and another person's control are kept nowhere else.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[CostComparisonRecords] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52757, 'Cost comparison records exist; AddCostComparisonRecords is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "CostComparisonRecords",
                schema: "accounting");
        }
    }
}
