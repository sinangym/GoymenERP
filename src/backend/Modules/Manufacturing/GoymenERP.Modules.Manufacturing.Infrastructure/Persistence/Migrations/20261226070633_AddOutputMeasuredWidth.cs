using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutputMeasuredWidth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "OutputWidthMm",
                schema: "manufacturing",
                table: "Facts",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Facts_OutputWidth",
                schema: "manufacturing",
                table: "Facts",
                sql: "[OutputWidthMm] IS NULL OR ([Kind] = 3 AND [OutputClass] IN (1, 2, 3) AND [OutputWidthMm] > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a measured width is written nowhere else.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [manufacturing].[Facts] WHERE [OutputWidthMm] IS NOT NULL)
                BEGIN
                    THROW 52804, 'A slit roll keeps its measured width; AddOutputMeasuredWidth is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Facts_OutputWidth",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "OutputWidthMm",
                schema: "manufacturing",
                table: "Facts");
        }
    }
}
