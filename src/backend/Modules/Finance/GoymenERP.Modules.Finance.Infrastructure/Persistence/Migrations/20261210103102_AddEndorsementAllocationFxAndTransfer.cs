using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P2-f1d (SINAN-CEVAP 7578572430 items 1 and 2): a cross-currency endorsement allocation's item side, rate and rate day
    /// and its beneficiary account (the receipt allocation's shape and checks), the realized exchange difference source kind
    /// 5 (an endorsement allocation) and the balance-assignment kind 4 (an endorsement's unallocated credit). Pure DDL Up;
    /// the Down refuses (THROW 52574) while any such row exists (forward fix).
    /// </summary>
    public partial class AddEndorsementAllocationFxAndTransfer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PartyBalanceAssignments_Identity",
                schema: "finance",
                table: "PartyBalanceAssignments");

            migrationBuilder.AddColumn<Guid>(
                name: "AllocationAccountId",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AllocationPartyId",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExchangeRateText",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                type: "varchar(64)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ItemAmountText",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                type: "varchar(64)",
                unicode: false,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ItemCurrencyId",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RateDay",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                sql: "[SourceKind] IN (1, 2, 3, 4, 5) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PartyBalanceAssignments_Identity",
                schema: "finance",
                table: "PartyBalanceAssignments",
                sql: "[Kind] IN (1,2,3,4) AND [Version] >= 1 AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalPartyId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrentPartyId] <> '00000000-0000-0000-0000-000000000000' AND [CurrentAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrentAccountId] <> [OriginalAccountId] AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([AvailableAmountText]) > 0 AND [AvailableAmountText] NOT LIKE '%[^0-9.]%' AND [AvailableAmountText] NOT LIKE '%.%.%' AND [AvailableAmountText] NOT LIKE '.%' AND [AvailableAmountText] NOT LIKE '%.'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentAllocations_Beneficiary",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                sql: "([AllocationPartyId] IS NULL AND [AllocationAccountId] IS NULL) OR ([AllocationPartyId] IS NOT NULL AND [AllocationAccountId] IS NOT NULL AND [AllocationPartyId] <> '00000000-0000-0000-0000-000000000000' AND [AllocationAccountId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentAllocations_CrossCurrency",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                sql: "([ItemCurrencyId] IS NULL AND [ItemAmountText] IS NULL AND [ExchangeRateText] IS NULL AND [RateDay] IS NULL) OR ([ItemCurrencyId] IS NOT NULL AND [ItemCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ItemCurrencyId] <> [CurrencyId] AND [ItemAmountText] IS NOT NULL AND LEN([ItemAmountText]) > 0 AND [ExchangeRateText] IS NOT NULL AND LEN([ExchangeRateText]) > 0 AND [RateDay] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentAllocations]
                        WHERE [ItemCurrencyId] IS NOT NULL OR [AllocationAccountId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[RealizedExchangeDifferences] WHERE [SourceKind] = 5)
                    OR EXISTS (SELECT 1 FROM [finance].[PartyBalanceAssignments] WHERE [Kind] = 4)
                BEGIN
                    THROW 52574, 'A cross-currency or beneficiary endorsement allocation, an endorsement exchange difference or a transferred endorsement credit exists; AddEndorsementAllocationFxAndTransfer is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PartyBalanceAssignments_Identity",
                schema: "finance",
                table: "PartyBalanceAssignments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentAllocations_Beneficiary",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentAllocations_CrossCurrency",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropColumn(
                name: "AllocationAccountId",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropColumn(
                name: "AllocationPartyId",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropColumn(
                name: "ExchangeRateText",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropColumn(
                name: "ItemAmountText",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropColumn(
                name: "ItemCurrencyId",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.DropColumn(
                name: "RateDay",
                schema: "finance",
                table: "CustomerInstrumentAllocations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RealizedExchangeDifferences_Shape",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                sql: "[SourceKind] IN (1, 2, 3, 4) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PartyBalanceAssignments_Identity",
                schema: "finance",
                table: "PartyBalanceAssignments",
                sql: "[Kind] IN (1,2,3) AND [Version] >= 1 AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalPartyId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrentPartyId] <> '00000000-0000-0000-0000-000000000000' AND [CurrentAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrentAccountId] <> [OriginalAccountId] AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([AvailableAmountText]) > 0 AND [AvailableAmountText] NOT LIKE '%[^0-9.]%' AND [AvailableAmountText] NOT LIKE '%.%.%' AND [AvailableAmountText] NOT LIKE '.%' AND [AvailableAmountText] NOT LIKE '%.'");
        }
    }
}
