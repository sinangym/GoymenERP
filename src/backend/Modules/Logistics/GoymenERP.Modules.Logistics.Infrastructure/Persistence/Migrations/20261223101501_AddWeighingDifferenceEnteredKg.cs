using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWeighingDifferenceEnteredKg : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WeighingDifferenceProducts_Quantities",
                schema: "logistics",
                table: "WeighingDifferenceProducts");

            migrationBuilder.AddColumn<decimal>(
                name: "EnteredKg",
                schema: "logistics",
                table: "WeighingDifferenceProducts",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WeighingDifferenceProducts_Quantities",
                schema: "logistics",
                table: "WeighingDifferenceProducts",
                sql: "[NoteKg] > 0 AND [ScaleKg] >= 0 AND [RemainingPhysicalKg] >= 0 AND [PhysicallyCoveredKg] >= 0 AND [ExcessKg] >= 0 AND [DifferenceKg] = [ScaleKg] - [NoteKg] AND [PhysicallyCoveredKg] <= [RemainingPhysicalKg] AND [EnteredKg] >= 0 AND [EnteredKg] <= [NoteKg] AND [PhysicallyCoveredKg] + [ExcessKg] = CASE WHEN [DifferenceKg] > 0 THEN [DifferenceKg] ELSE 0 END + [EnteredKg]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[WeighingDifferenceProducts] WHERE [EnteredKg] > 0)
                BEGIN
                    THROW 52685, 'Weighing kilograms entered into stock are recorded; AddWeighingDifferenceEnteredKg is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_WeighingDifferenceProducts_Quantities",
                schema: "logistics",
                table: "WeighingDifferenceProducts");

            migrationBuilder.DropColumn(
                name: "EnteredKg",
                schema: "logistics",
                table: "WeighingDifferenceProducts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WeighingDifferenceProducts_Quantities",
                schema: "logistics",
                table: "WeighingDifferenceProducts",
                sql: "[NoteKg] > 0 AND [ScaleKg] >= 0 AND [RemainingPhysicalKg] >= 0 AND [PhysicallyCoveredKg] >= 0 AND [ExcessKg] >= 0 AND [DifferenceKg] = [ScaleKg] - [NoteKg] AND [PhysicallyCoveredKg] <= [RemainingPhysicalKg] AND [PhysicallyCoveredKg] + [ExcessKg] = CASE WHEN [DifferenceKg] > 0 THEN [DifferenceKg] ELSE 0 END");
        }
    }
}
