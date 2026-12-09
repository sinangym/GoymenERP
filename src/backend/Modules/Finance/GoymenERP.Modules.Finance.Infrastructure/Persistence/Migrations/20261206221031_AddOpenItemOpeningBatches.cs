using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// P2-e: open receivables/payables opening batches and the six opening open item kinds' fixed directions. Down refuses
    /// while a batch or an opening open item exists (THROW 52548, forward fix).
    /// </summary>
    public partial class AddOpenItemOpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.CreateTable(
                name: "OpenItemOpeningBatches",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemplateKind = table.Column<int>(type: "int", nullable: false),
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
                    ReceiptId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ApplyFailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpenItemOpeningBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_OpenItemOpeningBatches_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_OpenItemOpeningBatches_State", "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [TemplateKind] IN (1, 2) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL AND [ReceiptId] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [ReceiptId] IS NOT NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy] AND [ReceiptId] IS NULL)) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
                    table.CheckConstraint("CK_OpenItemOpeningBatches_Text", "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_OpenItemOpeningBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OpenItemOpeningBatches_OpenItemSourceBatches_CompanyId_ReceiptId",
                        columns: x => new { x.CompanyId, x.ReceiptId },
                        principalSchema: "finance",
                        principalTable: "OpenItemSourceBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpenItemOpeningBatchCommands",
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
                    table.PrimaryKey("PK_OpenItemOpeningBatchCommands", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_OpenItemOpeningBatchCommands_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_OpenItemOpeningBatchCommands_OpenItemOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "OpenItemOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpenItemOpeningBatchLines",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    SourceSystem = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PartyCodeAsWritten = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PartyCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    OpenItemSourceKind = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    OriginalAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OutstandingAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Warnings = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    OpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpenItemOpeningBatchLines", x => new { x.CompanyId, x.BatchId, x.LineNumber });
                    table.CheckConstraint("CK_OpenItemOpeningBatchLines_Facts", "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [ItemKind] IN ('Fatura', 'Avans', 'FazlaOdeme') AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND LEN([OpenItemSourceKind]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([CurrencyCode]) > 0 AND LEN([OriginalAmountText]) > 0 AND [OriginalAmountText] NOT LIKE '%[^0-9.]%' AND [OriginalAmountText] LIKE '%[1-9]%' AND LEN([OutstandingAmountText]) > 0 AND [OutstandingAmountText] NOT LIKE '%[^0-9.]%' AND [OutstandingAmountText] LIKE '%[1-9]%'");
                    table.ForeignKey(
                        name: "FK_OpenItemOpeningBatchLines_OpenItemOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "OpenItemOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2) AND ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1') OR [Direction] = 1) AND ([SourceKind] NOT IN ('opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1') OR [Direction] = 2)");

            migrationBuilder.CreateIndex(
                name: "IX_OpenItemOpeningBatchCommands_CompanyId_BatchId",
                schema: "finance",
                table: "OpenItemOpeningBatchCommands",
                columns: new[] { "CompanyId", "BatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_OpenItemOpeningBatches_CompanyId_ReceiptId",
                schema: "finance",
                table: "OpenItemOpeningBatches",
                columns: new[] { "CompanyId", "ReceiptId" });

            migrationBuilder.CreateIndex(
                name: "IX_OpenItemOpeningBatches_CompanyId_Status_SubmittedAtUtc",
                schema: "finance",
                table: "OpenItemOpeningBatches",
                columns: new[] { "CompanyId", "Status", "SubmittedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OpenItemOpeningBatchLines_CompanyId_OpenItemId",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "OpenItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveDocument",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "CompanyAccountId", "OpenItemSourceKind", "DocumentNumber" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_OpenItemOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "OpenItemOpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (P2-e): a stored batch is the provenance of the opening open items it recorded (who prepared, who
            // approved, which file), and an opening open item's direction rests on the widened check. An empty store rolls
            // back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[OpenItemOpeningBatches])
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItems] WHERE [SourceKind] LIKE 'opening.%')
                BEGIN
                    THROW 52548, 'Open item opening batches or opening open items exist; AddOpenItemOpeningBatches is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "OpenItemOpeningBatchCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "OpenItemOpeningBatchLines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "OpenItemOpeningBatches",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2)");
        }
    }
}
