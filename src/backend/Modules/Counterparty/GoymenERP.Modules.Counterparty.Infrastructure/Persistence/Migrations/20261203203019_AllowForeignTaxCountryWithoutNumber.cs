using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// KIM-D77 (Sinan 2026-12-03, Issue #1189 7390954286): a foreign Cari's country is required and its number optional,
    /// so the party and opening batch line checks allow the country alone; a number still never comes without a country.
    /// Down is a forward fix: it refuses (THROW 52542) while a party or a line carries a country without a number, because
    /// the earlier pair rule cannot hold them; an empty store rolls back freely.
    /// </summary>
    public partial class AllowForeignTaxCountryWithoutNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBatchLines_Text",
                schema: "counterparty",
                table: "OpeningBatchLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties",
                sql: "([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL AND ([ForeignTaxNumber] IS NULL OR LEN(LTRIM(RTRIM([ForeignTaxNumber]))) > 0) AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBatchLines_Text",
                schema: "counterparty",
                table: "OpeningBatchLines",
                sql: "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN(LTRIM(RTRIM([LegalName]))) > 0 AND ([TaxOffice] IS NULL OR [TaxIdentityNumber] IS NOT NULL) AND ([ForeignTaxNumber] IS NULL OR [ForeignTaxCountryCode] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[Parties]
                           WHERE [ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NULL)
                   OR EXISTS (SELECT 1 FROM [counterparty].[OpeningBatchLines]
                              WHERE [ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NULL)
                BEGIN
                    THROW 52542, 'A Cari or an opening batch line carries a foreign country without a tax number; AllowForeignTaxCountryWithoutNumber is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBatchLines_Text",
                schema: "counterparty",
                table: "OpeningBatchLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties",
                sql: "([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NOT NULL AND LEN(LTRIM(RTRIM([ForeignTaxNumber]))) > 0 AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBatchLines_Text",
                schema: "counterparty",
                table: "OpeningBatchLines",
                sql: "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN(LTRIM(RTRIM([LegalName]))) > 0 AND ([TaxOffice] IS NULL OR [TaxIdentityNumber] IS NOT NULL) AND (([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NOT NULL))");
        }
    }
}
