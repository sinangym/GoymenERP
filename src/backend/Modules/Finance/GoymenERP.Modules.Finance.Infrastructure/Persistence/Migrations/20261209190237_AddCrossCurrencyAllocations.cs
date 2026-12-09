using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCrossCurrencyAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExchangeRateText",
                schema: "finance",
                table: "PaymentAllocations",
                type: "varchar(64)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ItemAmountText",
                schema: "finance",
                table: "PaymentAllocations",
                type: "varchar(64)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ItemCurrencyId",
                schema: "finance",
                table: "PaymentAllocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RateDay",
                schema: "finance",
                table: "PaymentAllocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExchangeRateText",
                schema: "finance",
                table: "Allocations",
                type: "varchar(64)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ItemAmountText",
                schema: "finance",
                table: "Allocations",
                type: "varchar(64)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ItemCurrencyId",
                schema: "finance",
                table: "Allocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RateDay",
                schema: "finance",
                table: "Allocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentAllocations_CrossCurrency",
                schema: "finance",
                table: "PaymentAllocations",
                sql: "([ItemCurrencyId] IS NULL AND [ItemAmountText] IS NULL AND [ExchangeRateText] IS NULL AND [RateDay] IS NULL) OR ([ItemCurrencyId] IS NOT NULL AND [ItemCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ItemCurrencyId] <> [CurrencyId] AND [ItemAmountText] IS NOT NULL AND LEN([ItemAmountText]) > 0 AND [ExchangeRateText] IS NOT NULL AND LEN([ExchangeRateText]) > 0 AND [RateDay] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Allocations_CrossCurrency",
                schema: "finance",
                table: "Allocations",
                sql: "([ItemCurrencyId] IS NULL AND [ItemAmountText] IS NULL AND [ExchangeRateText] IS NULL AND [RateDay] IS NULL) OR ([ItemCurrencyId] IS NOT NULL AND [ItemCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ItemCurrencyId] <> [CurrencyId] AND [ItemAmountText] IS NOT NULL AND LEN([ItemAmountText]) > 0 AND [ExchangeRateText] IS NOT NULL AND LEN([ExchangeRateText]) > 0 AND [RateDay] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FX-D (FNS-D159): a cross-currency allocation's open item side is the only record of how much of the item it
            // settled; dropping it would read the source amount as the item amount. Refuse while any such allocation exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[Allocations] WHERE [ItemCurrencyId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[PaymentAllocations] WHERE [ItemCurrencyId] IS NOT NULL)
                BEGIN
                    THROW 52583, 'A cross-currency allocation exists; AddCrossCurrencyAllocations is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentAllocations_CrossCurrency",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Allocations_CrossCurrency",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "ExchangeRateText",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "ItemAmountText",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "ItemCurrencyId",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "RateDay",
                schema: "finance",
                table: "PaymentAllocations");

            migrationBuilder.DropColumn(
                name: "ExchangeRateText",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "ItemAmountText",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "ItemCurrencyId",
                schema: "finance",
                table: "Allocations");

            migrationBuilder.DropColumn(
                name: "RateDay",
                schema: "finance",
                table: "Allocations");
        }
    }
}
