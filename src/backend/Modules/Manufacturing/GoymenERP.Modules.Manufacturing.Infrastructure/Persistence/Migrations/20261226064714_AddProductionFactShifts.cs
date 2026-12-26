using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionFactShifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ShiftCalendarVersion",
                schema: "manufacturing",
                table: "Facts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ShiftDay",
                schema: "manufacturing",
                table: "Facts",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ShiftEnd",
                schema: "manufacturing",
                table: "Facts",
                type: "time(0)",
                precision: 0,
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ShiftStart",
                schema: "manufacturing",
                table: "Facts",
                type: "time(0)",
                precision: 0,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Facts_CompanyId_ShiftDay",
                schema: "manufacturing",
                table: "Facts",
                columns: new[] { "CompanyId", "ShiftDay" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Facts_Shift",
                schema: "manufacturing",
                table: "Facts",
                sql: "([ShiftCalendarVersion] IS NULL AND [ShiftDay] IS NULL AND [ShiftStart] IS NULL AND [ShiftEnd] IS NULL) OR ([ShiftCalendarVersion] IS NOT NULL AND [ShiftCalendarVersion] >= 0 AND [ShiftDay] IS NOT NULL AND (([ShiftStart] IS NULL AND [ShiftEnd] IS NULL) OR ([ShiftStart] IS NOT NULL AND [ShiftEnd] IS NOT NULL AND [ShiftStart] <> [ShiftEnd])))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: the calendar may have changed since, so a recorded shift cannot be found again.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [manufacturing].[Facts] WHERE [ShiftCalendarVersion] IS NOT NULL)
                BEGIN
                    THROW 52803, 'A production fact keeps its shift; AddProductionFactShifts is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Facts_CompanyId_ShiftDay",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Facts_Shift",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "ShiftCalendarVersion",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "ShiftDay",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "ShiftEnd",
                schema: "manufacturing",
                table: "Facts");

            migrationBuilder.DropColumn(
                name: "ShiftStart",
                schema: "manufacturing",
                table: "Facts");
        }
    }
}
