using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddToleratedWeighingExcess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingInstructionLines_Shares",
                schema: "logistics",
                table: "LoadingInstructionLines");

            migrationBuilder.AddColumn<decimal>(
                name: "ToleratedWeighingExcess",
                schema: "logistics",
                table: "LoadingInstructionLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingInstructionLines_Shares",
                schema: "logistics",
                table: "LoadingInstructionLines",
                sql: "[Instructed] > 0 AND [Loaded] >= 0 AND [Shipped] >= 0 AND [Delivered] >= 0 AND [ApprovedPlanExcess]>=0 AND [ToleratedWeighingExcess]>=0 AND [Loaded] <= [Instructed]+[ApprovedPlanExcess]+[ToleratedWeighingExcess] AND [Shipped] <= [Loaded] AND [Delivered] <= [Shipped]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A tolerated excess is the only record of why a line holds more than its instruction without an approval.
            migrationBuilder.Sql("""IF EXISTS (SELECT 1 FROM [logistics].[LoadingInstructionLines] WHERE [ToleratedWeighingExcess] <> 0) BEGIN THROW 52657, 'A loading line holds a tolerated weighing excess; AddToleratedWeighingExcess is not rolled back (forward fix).', 1; END;""");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingInstructionLines_Shares",
                schema: "logistics",
                table: "LoadingInstructionLines");

            migrationBuilder.DropColumn(
                name: "ToleratedWeighingExcess",
                schema: "logistics",
                table: "LoadingInstructionLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingInstructionLines_Shares",
                schema: "logistics",
                table: "LoadingInstructionLines",
                sql: "[Instructed] > 0 AND [Loaded] >= 0 AND [Shipped] >= 0 AND [Delivered] >= 0 AND [ApprovedPlanExcess]>=0 AND [Loaded] <= [Instructed]+[ApprovedPlanExcess] AND [Shipped] <= [Loaded] AND [Delivered] <= [Shipped]");
        }
    }
}
