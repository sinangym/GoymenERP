using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddManualBankPaymentPurpose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                schema: "finance",
                table: "OutgoingMoneyEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                schema: "finance",
                table: "ManualBankPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OutgoingMoneyEvents_Purpose",
                schema: "finance",
                table: "OutgoingMoneyEvents",
                sql: "[Purpose] IS NULL OR [Purpose] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ManualBankPayments_Purpose",
                schema: "finance",
                table: "ManualBankPayments",
                sql: "[Purpose] IS NULL OR [Purpose] IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SINAN-CEVAP 7545246157: a recorded purpose decides how an outgoing payment's unlinked part reaches the customer
            // risk; dropping it would turn a supplier advance back into a refund. Refuse while any payment carries one.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ManualBankPayments] WHERE [Purpose] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[OutgoingMoneyEvents] WHERE [Purpose] IS NOT NULL)
                BEGIN
                    THROW 52570, 'A manual bank payment carries a purpose; AddManualBankPaymentPurpose is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OutgoingMoneyEvents_Purpose",
                schema: "finance",
                table: "OutgoingMoneyEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ManualBankPayments_Purpose",
                schema: "finance",
                table: "ManualBankPayments");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "finance",
                table: "OutgoingMoneyEvents");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "finance",
                table: "ManualBankPayments");
        }
    }
}
