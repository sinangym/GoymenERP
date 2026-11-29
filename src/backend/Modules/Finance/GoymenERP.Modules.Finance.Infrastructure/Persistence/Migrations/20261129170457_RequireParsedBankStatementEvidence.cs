using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireParsedBankStatementEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [finance].[BankStatementImports] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [State] = 2 AND (
                        [DocumentVersion] IS NULL OR [DocumentSha256] IS NULL
                        OR [LastTransactionOn] IS NULL OR [ParsedBy] IS NULL
                        OR ([Format] = 1 AND [CsvMappingProfileVersion] IS NULL)))
                BEGIN
                    THROW 52493, 'Parsed bank statement evidence is incomplete; RequireParsedBankStatementEvidence refuses without backfill.', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankStatementImports_State",
                schema: "finance",
                table: "BankStatementImports");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankStatementImports_State",
                schema: "finance",
                table: "BankStatementImports",
                sql: "([State] = 1 AND [DocumentId] IS NULL AND [DocumentVersion] IS NULL AND [DocumentSha256] IS NULL AND [CsvMappingProfileId] IS NULL AND [CsvMappingProfileVersion] IS NULL AND [LineCount] = 0 AND [DuplicateLineCount] = 0 AND [FirstTransactionOn] IS NULL AND [LastTransactionOn] IS NULL AND [ParsedBy] IS NULL AND [ParsedAtUtc] IS NULL) OR ([State] = 2 AND [DocumentId] IS NOT NULL AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [DocumentVersion] IS NOT NULL AND [DocumentVersion] >= 1 AND [DocumentSha256] IS NOT NULL AND LEN([DocumentSha256]) = 64 AND [LineCount] >= 0 AND [DuplicateLineCount] >= 0 AND [LineCount] + [DuplicateLineCount] >= 1 AND [FirstTransactionOn] IS NOT NULL AND [LastTransactionOn] IS NOT NULL AND [LastTransactionOn] >= [FirstTransactionOn] AND [ParsedBy] IS NOT NULL AND LEN([ParsedBy]) > 0 AND [ParsedAtUtc] IS NOT NULL AND (([Format] = 1 AND [CsvMappingProfileId] IS NOT NULL AND [CsvMappingProfileVersion] IS NOT NULL AND [CsvMappingProfileVersion] >= 1) OR ([Format] <> 1 AND [CsvMappingProfileId] IS NULL AND [CsvMappingProfileVersion] IS NULL)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[BankStatementImports] WITH (UPDLOCK, HOLDLOCK) WHERE [State] = 2)
                BEGIN
                    THROW 52494, 'Parsed bank statement evidence must stay enforced; RequireParsedBankStatementEvidence requires a forward fix.', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankStatementImports_State",
                schema: "finance",
                table: "BankStatementImports");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankStatementImports_State",
                schema: "finance",
                table: "BankStatementImports",
                sql: "([State] = 1 AND [DocumentId] IS NULL AND [DocumentVersion] IS NULL AND [DocumentSha256] IS NULL AND [CsvMappingProfileId] IS NULL AND [CsvMappingProfileVersion] IS NULL AND [LineCount] = 0 AND [DuplicateLineCount] = 0 AND [FirstTransactionOn] IS NULL AND [LastTransactionOn] IS NULL AND [ParsedBy] IS NULL AND [ParsedAtUtc] IS NULL) OR ([State] = 2 AND [DocumentId] IS NOT NULL AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [DocumentVersion] >= 1 AND LEN([DocumentSha256]) = 64 AND [LineCount] >= 0 AND [DuplicateLineCount] >= 0 AND [LineCount] + [DuplicateLineCount] >= 1 AND [FirstTransactionOn] IS NOT NULL AND [LastTransactionOn] >= [FirstTransactionOn] AND LEN([ParsedBy]) > 0 AND [ParsedAtUtc] IS NOT NULL AND (([Format] = 1 AND [CsvMappingProfileId] IS NOT NULL AND [CsvMappingProfileVersion] >= 1) OR ([Format] <> 1 AND [CsvMappingProfileId] IS NULL AND [CsvMappingProfileVersion] IS NULL)))");
        }
    }
}
