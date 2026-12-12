using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P2-e3 (YOL-D115, SINAN-CEVAP 7654029844 and 7655514554): the open receivables file's <c>KarsiliksizEvrak</c> item kind (a
    /// line needs a due date and its own open item source kind), that source kind's fixed receivable direction, the line's
    /// link to its opening bounced / protested instrument (<c>LinkedInstrumentId</c>, one live line per instrument) and the
    /// instrument's <c>DishonouredSettled</c> (10) status with its movements (only from and back to 4 / 5). Pure DDL up; Down
    /// refuses (52576) while such a line, open item, settled instrument or settlement movement exists (forward fix).
    /// </summary>
    public partial class AddDishonouredInstrumentOpeningItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Facts",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.AddColumn<Guid>(
                name: "LinkedInstrumentId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2) AND ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.instrument-reopened-receivable.v1', 'opening.dishonoured-instrument-receivable.v1') OR [Direction] = 1) AND ([SourceKind] NOT IN ('opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1') OR [Direction] = 2)");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_LinkedInstrument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "LinkedInstrumentId" },
                unique: true,
                filter: "[LinkedInstrumentId] IS NOT NULL AND [Released] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Facts",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [ItemKind] IN ('Fatura', 'Avans', 'FazlaOdeme', 'KarsiliksizEvrak') AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND ([ItemKind] <> 'KarsiliksizEvrak' OR ([DueOn] IS NOT NULL AND [OpenItemSourceKind] = 'opening.dishonoured-instrument-receivable.v1')) AND ([LinkedInstrumentId] IS NULL OR [ItemKind] = 'KarsiliksizEvrak') AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND LEN([OpenItemSourceKind]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([CurrencyCode]) > 0 AND LEN([OriginalAmountText]) > 0 AND [OriginalAmountText] NOT LIKE '%[^0-9.]%' AND [OriginalAmountText] LIKE '%[1-9]%' AND LEN([OutstandingAmountText]) > 0 AND [OutstandingAmountText] NOT LIKE '%[^0-9.]%' AND [OutstandingAmountText] LIKE '%[1-9]%'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [EndorseePartyId] IS NULL AND (([CollectionSourceId] IS NOT NULL AND ([OpeningStatus] IS NULL OR [OpeningStatus] NOT IN (1, 2))) OR ([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2)))) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL) OR ([Status] = 9 AND [OpeningStatus] IS NOT NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (4, 5) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 9, 10) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 10)) AND ([ToStatus] <> 10 OR ISNULL([FromStatus], 0) IN (4, 5)) AND (ISNULL([FromStatus], 0) <> 10 OR [ToStatus] IN (4, 5))");

            migrationBuilder.AddForeignKey(
                name: "FK_OpenItemOpeningBatchLines_CustomerInstruments_CompanyId_LinkedInstrumentId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "LinkedInstrumentId" },
                principalSchema: "finance",
                principalTable: "CustomerInstruments",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatchLines] WHERE [ItemKind] = 'KarsiliksizEvrak' OR [LinkedInstrumentId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItems] WHERE [SourceKind] = 'opening.dishonoured-instrument-receivable.v1')
                    OR EXISTS (SELECT 1 FROM [finance].[CustomerInstruments] WHERE [Status] = 10)
                    OR EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentMovements] WHERE [ToStatus] = 10 OR [FromStatus] = 10)
                BEGIN
                    THROW 52576, 'Dishonoured instrument opening lines, open items or settlements exist; AddDishonouredInstrumentOpeningItems is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_OpenItemOpeningBatchLines_CustomerInstruments_CompanyId_LinkedInstrumentId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.DropIndex(
                name: "UX_OpenItemOpeningBatchLines_LinkedInstrument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Facts",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "LinkedInstrumentId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2) AND ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.instrument-reopened-receivable.v1') OR [Direction] = 1) AND ([SourceKind] NOT IN ('opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1') OR [Direction] = 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Facts",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [ItemKind] IN ('Fatura', 'Avans', 'FazlaOdeme') AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND LEN([OpenItemSourceKind]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([CurrencyCode]) > 0 AND LEN([OriginalAmountText]) > 0 AND [OriginalAmountText] NOT LIKE '%[^0-9.]%' AND [OriginalAmountText] LIKE '%[1-9]%' AND LEN([OutstandingAmountText]) > 0 AND [OutstandingAmountText] NOT LIKE '%[^0-9.]%' AND [OutstandingAmountText] LIKE '%[1-9]%'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [EndorseePartyId] IS NULL AND (([CollectionSourceId] IS NOT NULL AND ([OpeningStatus] IS NULL OR [OpeningStatus] NOT IN (1, 2))) OR ([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2)))) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL) OR ([Status] = 9 AND [OpeningStatus] IS NOT NULL AND [CollectionSourceId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 9) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8))");
        }
    }
}
