using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P2-e3 (YOL-D115, SINAN-CEVAP 7654029844): the open receivables file's <c>KarsiliksizEvrak</c> item kind (a line needs a
    /// due date and its own open item source kind) and that source kind's fixed receivable direction. Pure DDL up; Down refuses
    /// (52576) while such a line or open item exists (forward fix).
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

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2) AND ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.instrument-reopened-receivable.v1', 'opening.dishonoured-instrument-receivable.v1') OR [Direction] = 1) AND ([SourceKind] NOT IN ('opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1') OR [Direction] = 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Facts",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                sql: "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [ItemKind] IN ('Fatura', 'Avans', 'FazlaOdeme', 'KarsiliksizEvrak') AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND ([ItemKind] <> 'KarsiliksizEvrak' OR ([DueOn] IS NOT NULL AND [OpenItemSourceKind] = 'opening.dishonoured-instrument-receivable.v1')) AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND LEN([OpenItemSourceKind]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([CurrencyCode]) > 0 AND LEN([OriginalAmountText]) > 0 AND [OriginalAmountText] NOT LIKE '%[^0-9.]%' AND [OriginalAmountText] LIKE '%[1-9]%' AND LEN([OutstandingAmountText]) > 0 AND [OutstandingAmountText] NOT LIKE '%[^0-9.]%' AND [OutstandingAmountText] LIKE '%[1-9]%'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatchLines] WHERE [ItemKind] = 'KarsiliksizEvrak')
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItems] WHERE [SourceKind] = 'opening.dishonoured-instrument-receivable.v1')
                BEGIN
                    THROW 52576, 'Dishonoured instrument opening lines or open items exist; AddDishonouredInstrumentOpeningItems is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItemOpeningBatchLines_Facts",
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
        }
    }
}
