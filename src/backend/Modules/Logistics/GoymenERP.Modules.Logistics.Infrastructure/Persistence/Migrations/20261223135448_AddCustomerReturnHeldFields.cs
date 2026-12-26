using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReturnHeldFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HeldLocation",
                schema: "logistics",
                table: "CustomerReturns",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeldResponsible",
                schema: "logistics",
                table: "CustomerReturns",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[CustomerReturns] WHERE [HeldLocation] IS NOT NULL OR [HeldResponsible] IS NOT NULL)
                BEGIN
                    THROW 52723, 'Refused customer returns carry a place and a person; AddCustomerReturnHeldFields is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropColumn(
                name: "HeldLocation",
                schema: "logistics",
                table: "CustomerReturns");

            migrationBuilder.DropColumn(
                name: "HeldResponsible",
                schema: "logistics",
                table: "CustomerReturns");
        }
    }
}
