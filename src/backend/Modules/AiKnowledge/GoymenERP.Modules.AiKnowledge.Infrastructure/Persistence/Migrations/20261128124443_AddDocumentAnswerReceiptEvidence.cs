using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentAnswerReceiptEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiAnswerReceipts_Evidence",
                schema: "ai",
                table: "AnswerReceipts");

            migrationBuilder.AlterColumn<string>(
                name: "ModelDeployment",
                schema: "ai",
                table: "AnswerReceipts",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiAnswerReceipts_Evidence",
                schema: "ai",
                table: "AnswerReceipts",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AnswerId] <> '00000000-0000-0000-0000-000000000000' AND (DATALENGTH([AnswerSha256]) = 64 AND [AnswerSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%') AND (DATALENGTH([CitationsSha256]) = 64 AND [CitationsSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%') AND [Feature] IN ('Panel','Document') AND ([ModelDeployment] IS NOT NULL OR [Feature] = 'Document') AND ([ModelDeployment] IS NULL OR LEN(LTRIM(RTRIM([ModelDeployment]))) > 0) AND LEN(LTRIM(RTRIM([PolicyVersion]))) > 0 AND DATEPART(TZOFFSET,[CreatedAtUtc]) = 0 AND DATEPART(TZOFFSET,[RetainUntilUtc]) = 0 AND [RetainUntilUtc] = DATEADD(day,90,[CreatedAtUtc])");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ai].[AnswerReceipts] WHERE [Feature] <> 'Panel' OR [ModelDeployment] IS NULL)
                BEGIN
                    THROW 52314, 'Document answer evidence exists; AddDocumentAnswerReceiptEvidence is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiAnswerReceipts_Evidence",
                schema: "ai",
                table: "AnswerReceipts");

            migrationBuilder.AlterColumn<string>(
                name: "ModelDeployment",
                schema: "ai",
                table: "AnswerReceipts",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiAnswerReceipts_Evidence",
                schema: "ai",
                table: "AnswerReceipts",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AnswerId] <> '00000000-0000-0000-0000-000000000000' AND (DATALENGTH([AnswerSha256]) = 64 AND [AnswerSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%') AND (DATALENGTH([CitationsSha256]) = 64 AND [CitationsSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-f]%') AND [Feature] = 'Panel' AND LEN(LTRIM(RTRIM([ModelDeployment]))) > 0 AND LEN(LTRIM(RTRIM([PolicyVersion]))) > 0 AND DATEPART(TZOFFSET,[CreatedAtUtc]) = 0 AND DATEPART(TZOFFSET,[RetainUntilUtc]) = 0 AND [RetainUntilUtc] = DATEADD(day,90,[CreatedAtUtc])");
        }
    }
}
