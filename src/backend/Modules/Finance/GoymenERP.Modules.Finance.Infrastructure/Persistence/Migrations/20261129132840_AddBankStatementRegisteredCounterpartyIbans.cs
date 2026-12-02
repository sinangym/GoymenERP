using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBankStatementRegisteredCounterpartyIbans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BankStatementLines_Content",
                schema: "finance",
                table: "BankStatementLines");

            migrationBuilder.AlterColumn<string>(
                name: "CounterpartyIban",
                schema: "finance",
                table: "BankStatementLines",
                type: "varchar(34)",
                unicode: false,
                maxLength: 34,
                nullable: true,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "varchar(26)",
                oldUnicode: false,
                oldMaxLength: 26,
                oldNullable: true,
                oldCollation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankStatementLines_Content",
                schema: "finance",
                table: "BankStatementLines",
                sql: "[Id] <> '00000000-0000-0000-0000-000000000000' AND [ImportId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [LineNumber] >= 0 AND [Occurrence] >= 1 AND LEN([Fingerprint]) = 64 AND [Direction] IN (1,2) AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND LEN([Description]) > 0 AND ([CounterpartyIban] IS NULL OR ([CounterpartyIban] NOT LIKE '%[^A-Z0-9]%' AND SUBSTRING([CounterpartyIban], 3, 2) NOT LIKE '%[^0-9]%' AND ((LEFT([CounterpartyIban], 2) = 'AD' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'AE' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'AL' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'AT' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'AZ' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'BA' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'BE' AND LEN([CounterpartyIban]) = 16) OR (LEFT([CounterpartyIban], 2) = 'BG' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'BH' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'BI' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'BR' AND LEN([CounterpartyIban]) = 29) OR (LEFT([CounterpartyIban], 2) = 'BY' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'CH' AND LEN([CounterpartyIban]) = 21) OR (LEFT([CounterpartyIban], 2) = 'CR' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'CY' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'CZ' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'DE' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'DJ' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'DK' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'DO' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'EE' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'EG' AND LEN([CounterpartyIban]) = 29) OR (LEFT([CounterpartyIban], 2) = 'ES' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'FI' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'FK' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'FO' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'FR' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'GB' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'GE' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'GI' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'GL' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'GR' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'GT' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'HN' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'HR' AND LEN([CounterpartyIban]) = 21) OR (LEFT([CounterpartyIban], 2) = 'HU' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'IE' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'IL' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'IQ' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'IS' AND LEN([CounterpartyIban]) = 26) OR (LEFT([CounterpartyIban], 2) = 'IT' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'JO' AND LEN([CounterpartyIban]) = 30) OR (LEFT([CounterpartyIban], 2) = 'KW' AND LEN([CounterpartyIban]) = 30) OR (LEFT([CounterpartyIban], 2) = 'KZ' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'LB' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'LC' AND LEN([CounterpartyIban]) = 32) OR (LEFT([CounterpartyIban], 2) = 'LI' AND LEN([CounterpartyIban]) = 21) OR (LEFT([CounterpartyIban], 2) = 'LT' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'LU' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'LV' AND LEN([CounterpartyIban]) = 21) OR (LEFT([CounterpartyIban], 2) = 'LY' AND LEN([CounterpartyIban]) = 25) OR (LEFT([CounterpartyIban], 2) = 'MC' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'MD' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'ME' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'MK' AND LEN([CounterpartyIban]) = 19) OR (LEFT([CounterpartyIban], 2) = 'MN' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'MR' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'MT' AND LEN([CounterpartyIban]) = 31) OR (LEFT([CounterpartyIban], 2) = 'MU' AND LEN([CounterpartyIban]) = 30) OR (LEFT([CounterpartyIban], 2) = 'NI' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'NL' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'NO' AND LEN([CounterpartyIban]) = 15) OR (LEFT([CounterpartyIban], 2) = 'OM' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'PK' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'PL' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'PS' AND LEN([CounterpartyIban]) = 29) OR (LEFT([CounterpartyIban], 2) = 'PT' AND LEN([CounterpartyIban]) = 25) OR (LEFT([CounterpartyIban], 2) = 'QA' AND LEN([CounterpartyIban]) = 29) OR (LEFT([CounterpartyIban], 2) = 'RO' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'RS' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'RU' AND LEN([CounterpartyIban]) = 33) OR (LEFT([CounterpartyIban], 2) = 'SA' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'SC' AND LEN([CounterpartyIban]) = 31) OR (LEFT([CounterpartyIban], 2) = 'SD' AND LEN([CounterpartyIban]) = 18) OR (LEFT([CounterpartyIban], 2) = 'SE' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'SI' AND LEN([CounterpartyIban]) = 19) OR (LEFT([CounterpartyIban], 2) = 'SK' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'SM' AND LEN([CounterpartyIban]) = 27) OR (LEFT([CounterpartyIban], 2) = 'SO' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'ST' AND LEN([CounterpartyIban]) = 25) OR (LEFT([CounterpartyIban], 2) = 'SV' AND LEN([CounterpartyIban]) = 28) OR (LEFT([CounterpartyIban], 2) = 'TL' AND LEN([CounterpartyIban]) = 23) OR (LEFT([CounterpartyIban], 2) = 'TN' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'TR' AND LEN([CounterpartyIban]) = 26) OR (LEFT([CounterpartyIban], 2) = 'UA' AND LEN([CounterpartyIban]) = 29) OR (LEFT([CounterpartyIban], 2) = 'VA' AND LEN([CounterpartyIban]) = 22) OR (LEFT([CounterpartyIban], 2) = 'VG' AND LEN([CounterpartyIban]) = 24) OR (LEFT([CounterpartyIban], 2) = 'XK' AND LEN([CounterpartyIban]) = 20) OR (LEFT([CounterpartyIban], 2) = 'YE' AND LEN([CounterpartyIban]) = 30)) AND (LEFT([CounterpartyIban], 2) <> 'TR' OR SUBSTRING([CounterpartyIban], 3, 24) NOT LIKE '%[^0-9]%')))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [finance].[BankStatementLines] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [CounterpartyIban] IS NOT NULL
                        AND (LEN([CounterpartyIban]) <> 26 OR DATALENGTH([CounterpartyIban]) > 26)
                )
                BEGIN
                    THROW 52421, 'Registered statement IBANs cannot fit the legacy constraint; AddBankStatementRegisteredCounterpartyIbans is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankStatementLines_Content",
                schema: "finance",
                table: "BankStatementLines");

            migrationBuilder.AlterColumn<string>(
                name: "CounterpartyIban",
                schema: "finance",
                table: "BankStatementLines",
                type: "varchar(26)",
                unicode: false,
                maxLength: 26,
                nullable: true,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "varchar(34)",
                oldUnicode: false,
                oldMaxLength: 34,
                oldNullable: true,
                oldCollation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankStatementLines_Content",
                schema: "finance",
                table: "BankStatementLines",
                sql: "[Id] <> '00000000-0000-0000-0000-000000000000' AND [ImportId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [LineNumber] >= 0 AND [Occurrence] >= 1 AND LEN([Fingerprint]) = 64 AND [Direction] IN (1,2) AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND LEN([Description]) > 0 AND ([CounterpartyIban] IS NULL OR LEN([CounterpartyIban]) = 26)");
        }
    }
}
