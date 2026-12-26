using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Q-04 B (YOL-D51, DEC-MIG-001): the cash/bank opening batches (batch, lines, command records) and, on
    /// <c>OpeningBalances</c>, the batch and source record an opening came from (<c>SourceBatchId</c>, <c>SourceId</c>; both
    /// NULL on the single-amount path, <c>CK_OpeningBalances_Source</c>). Pure DDL Up. Down refuses (THROW 52677) while any
    /// batch or any batch-recorded opening exists (forward fix); an empty store rolls back.
    /// </summary>
    public partial class AddTreasuryOpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceBatchId",
                schema: "finance",
                table: "OpeningBalances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceId",
                schema: "finance",
                table: "OpeningBalances",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "TreasuryOpeningBatches",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ContentSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    LineCount = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_TreasuryOpeningBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_TreasuryOpeningBatches_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_TreasuryOpeningBatches_State", "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedBy] <> [SubmittedBy])) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
                    table.CheckConstraint("CK_TreasuryOpeningBatches_Text", "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_TreasuryOpeningBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TreasuryOpeningBatchCommands",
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
                    table.PrimaryKey("PK_TreasuryOpeningBatchCommands", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_TreasuryOpeningBatchCommands_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_TreasuryOpeningBatchCommands_TreasuryOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "TreasuryOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TreasuryOpeningBatchLines",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    SourceSystem = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TargetKind = table.Column<int>(type: "int", nullable: false),
                    AccountCodeAsWritten = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OpeningBalanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TreasuryOpeningBatchLines", x => new { x.CompanyId, x.BatchId, x.LineNumber });
                    table.CheckConstraint("CK_TreasuryOpeningBatchLines_Facts", "[LineNumber] > 1 AND [TargetKind] IN (1, 2) AND [AccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [OpeningBalanceId] <> '00000000-0000-0000-0000-000000000000' AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([AccountCodeAsWritten]) > 0 AND LEN([AccountName]) > 0 AND LEN([CurrencyCode]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
                    table.ForeignKey(
                        name: "FK_TreasuryOpeningBatchLines_TreasuryOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "TreasuryOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBalances_SourceBatch",
                schema: "finance",
                table: "OpeningBalances",
                columns: new[] { "CompanyId", "SourceBatchId" },
                filter: "[SourceBatchId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBalances_Source",
                schema: "finance",
                table: "OpeningBalances",
                sql: "([SourceBatchId] IS NULL AND [SourceId] IS NULL) OR ([SourceBatchId] IS NOT NULL AND [SourceBatchId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] IS NOT NULL AND LEN([SourceId]) > 0 AND [TargetKind] IN (1, 2))");

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryOpeningBatchCommands_CompanyId_BatchId",
                schema: "finance",
                table: "TreasuryOpeningBatchCommands",
                columns: new[] { "CompanyId", "BatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryOpeningBatches_CompanyId_Status_SubmittedAtUtc",
                schema: "finance",
                table: "TreasuryOpeningBatches",
                columns: new[] { "CompanyId", "Status", "SubmittedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryOpeningBatchLines_CompanyId_OpeningBalanceId",
                schema: "finance",
                table: "TreasuryOpeningBatchLines",
                columns: new[] { "CompanyId", "OpeningBalanceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TreasuryOpeningBatchLines_CompanyId_TargetKind_AccountId_CurrencyId",
                schema: "finance",
                table: "TreasuryOpeningBatchLines",
                columns: new[] { "CompanyId", "TargetKind", "AccountId", "CurrencyId" });

            migrationBuilder.CreateIndex(
                name: "UX_TreasuryOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "TreasuryOpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.AddForeignKey(
                name: "FK_OpeningBalances_TreasuryOpeningBatches_CompanyId_SourceBatchId",
                schema: "finance",
                table: "OpeningBalances",
                columns: new[] { "CompanyId", "SourceBatchId" },
                principalSchema: "finance",
                principalTable: "TreasuryOpeningBatches",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[TreasuryOpeningBatches])
                    OR EXISTS (SELECT 1 FROM [finance].[OpeningBalances] WHERE [SourceBatchId] IS NOT NULL)
                BEGIN
                    THROW 52677, 'Cash/bank opening batches or batch-recorded openings exist; AddTreasuryOpeningBatches is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_OpeningBalances_TreasuryOpeningBatches_CompanyId_SourceBatchId",
                schema: "finance",
                table: "OpeningBalances");

            migrationBuilder.DropTable(
                name: "TreasuryOpeningBatchCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "TreasuryOpeningBatchLines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "TreasuryOpeningBatches",
                schema: "finance");

            migrationBuilder.DropIndex(
                name: "IX_OpeningBalances_SourceBatch",
                schema: "finance",
                table: "OpeningBalances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBalances_Source",
                schema: "finance",
                table: "OpeningBalances");

            migrationBuilder.DropColumn(
                name: "SourceBatchId",
                schema: "finance",
                table: "OpeningBalances");

            migrationBuilder.DropColumn(
                name: "SourceId",
                schema: "finance",
                table: "OpeningBalances");
        }
    }
}
