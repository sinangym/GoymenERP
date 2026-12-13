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

            // SINAN-CEVAP Issue #1189: a foreign source closing a TRY item records the closed remainder (State 4).
            migrationBuilder.DropCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                sql: "[SourceKind] IN (1, 2) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FX-D (FNS-D159): a cross-currency allocation's open item side is the only record of how much of the item it
            // settled; dropping it would read the source amount as the item amount. Refuse while any such allocation exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[Allocations] WHERE [ItemCurrencyId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[PaymentAllocations] WHERE [ItemCurrencyId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[RealizedExchangeDifferences] WHERE [State] = 4)
                BEGIN
                    THROW 52583, 'A cross-currency allocation exists; AddCrossCurrencyAllocations is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                sql: "[SourceKind] IN (1, 2) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");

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
