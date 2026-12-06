using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>YOL-D76: customer credit limit opening batches. Down refuses while a batch exists (THROW 52546, forward fix).</summary>
    public partial class AddCreditLimitOpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CreditLimitOpeningBatches",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ContentSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    LineCount = table.Column<int>(type: "int", nullable: false),
                    WarningCount = table.Column<int>(type: "int", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ApplyFailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditLimitOpeningBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CreditLimitOpeningBatches_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_CreditLimitOpeningBatches_State", "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy])) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
                    table.CheckConstraint("CK_CreditLimitOpeningBatches_Text", "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_CreditLimitOpeningBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CreditLimitOpeningBatchCommands",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditLimitOpeningBatchCommands", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_CreditLimitOpeningBatchCommands_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_CreditLimitOpeningBatchCommands_CreditLimitOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "CreditLimitOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CreditLimitOpeningBatchLines",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    PartyCodeAsWritten = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PartyCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LegalNameAsWritten = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    WorkingTerms = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BaseRevision = table.Column<long>(type: "bigint", nullable: false),
                    PreviousCurrencyCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    PreviousAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    DeterminedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsZero = table.Column<bool>(type: "bit", nullable: false),
                    Warnings = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    LimitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditLimitOpeningBatchLines", x => new { x.CompanyId, x.BatchId, x.LineNumber });
                    table.CheckConstraint("CK_CreditLimitOpeningBatchLines_Identity", "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [LimitId] <> '00000000-0000-0000-0000-000000000000' AND [BaseRevision] >= 0");
                    table.CheckConstraint("CK_CreditLimitOpeningBatchLines_Text", "LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND [WorkingTerms] IN ('Vadeli', 'Pesin') AND LEN([CurrencyCode]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND ([IsZero] = 0 OR ([IsZero] = 1 AND [AmountText] NOT LIKE '%[1-9]%')) AND ([IsZero] = 1 OR [AmountText] LIKE '%[1-9]%') AND (([PreviousCurrencyCode] IS NULL AND [PreviousAmountText] IS NULL) OR ([PreviousCurrencyCode] IS NOT NULL AND [PreviousAmountText] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_CreditLimitOpeningBatchLines_CreditLimitOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "CreditLimitOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CreditLimitOpeningBatchCommands_CompanyId_BatchId",
                schema: "finance",
                table: "CreditLimitOpeningBatchCommands",
                columns: new[] { "CompanyId", "BatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditLimitOpeningBatches_CompanyId_Status_SubmittedAtUtc",
                schema: "finance",
                table: "CreditLimitOpeningBatches",
                columns: new[] { "CompanyId", "Status", "SubmittedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditLimitOpeningBatchLines_CompanyId_LimitId",
                schema: "finance",
                table: "CreditLimitOpeningBatchLines",
                columns: new[] { "CompanyId", "LimitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CreditLimitOpeningBatchLines_ActiveAccount",
                schema: "finance",
                table: "CreditLimitOpeningBatchLines",
                columns: new[] { "CompanyId", "CompanyAccountId" },
                unique: true,
                filter: "[Released] = 0 AND [IsZero] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (YOL-D76): a stored batch is the provenance of the opening limits it recorded (who prepared, who
            // approved, which file); dropping it would lose that trail. An empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CreditLimitOpeningBatches])
                BEGIN
                    THROW 52546, 'Credit limit opening batches exist; AddCreditLimitOpeningBatches is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CreditLimitOpeningBatchCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CreditLimitOpeningBatchLines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CreditLimitOpeningBatches",
                schema: "finance");
        }
    }
}
