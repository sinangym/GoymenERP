using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P2-e3c (SINAN-CEVAP 7696971544 item 1, "Evet, aynı kural"): <c>CK_CustomerInstruments_State</c> also admits the
    /// <c>DishonouredSettled</c> (10) status of an instrument whose receivable the opening closed (opening status 1, 2 or 7),
    /// settled by its fully collected re-opened receivable item; it may keep the endorsee it came back from. Pure DDL up; Down
    /// refuses (52578, used by no other migration) while such a settled instrument exists (forward fix).
    /// </summary>
    public partial class AddReopenedReceivableInstrumentSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [EndorseePartyId] IS NULL AND (([CollectionSourceId] IS NOT NULL AND ([OpeningStatus] IS NULL OR [OpeningStatus] NOT IN (1, 2))) OR ([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2)))) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL) OR ([Status] = 9 AND [OpeningStatus] IS NOT NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (4, 5) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (1, 2, 7) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CustomerInstruments] WHERE [Status] = 10 AND ISNULL([OpeningStatus], 0) IN (1, 2, 7))
                BEGIN
                    THROW 52578, 'A settled instrument whose receivable the opening closed exists; AddReopenedReceivableInstrumentSettlement is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [EndorseePartyId] IS NULL AND (([CollectionSourceId] IS NOT NULL AND ([OpeningStatus] IS NULL OR [OpeningStatus] NOT IN (1, 2))) OR ([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2)))) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL) OR ([Status] = 9 AND [OpeningStatus] IS NOT NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 10 AND ISNULL([OpeningStatus], 0) IN (4, 5) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL)");
        }
    }
}
