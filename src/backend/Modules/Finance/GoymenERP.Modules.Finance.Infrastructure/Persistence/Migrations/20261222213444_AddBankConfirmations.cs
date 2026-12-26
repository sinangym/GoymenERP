using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// S02: the bank confirmation of a source's bank leg and its command answers. Up is DDL only;
    /// Down refuses with THROW 52659 while any confirmation or command answer exists (forward fix).
    /// </summary>
    public partial class AddBankConfirmations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BankConfirmationCommands",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankConfirmationCommands", x => x.Id);
                    table.CheckConstraint("CK_BankConfirmationCommands_Content", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
                });

            migrationBuilder.CreateTable(
                name: "BankConfirmations",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    SourceKind = table.Column<int>(type: "int", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    TransactionOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    ReferenceNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LineNo = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ReuseRequested = table.Column<bool>(type: "bit", nullable: false),
                    ReuseOpened = table.Column<bool>(type: "bit", nullable: false),
                    ReuseReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReuseOpenedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RejectionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UseSequence = table.Column<int>(type: "int", nullable: false),
                    LooseKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RevokedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SimilarReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankConfirmations", x => x.Id);
                    table.CheckConstraint("CK_BankConfirmations_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceKind] IN (1,2,3,4,5,6,7) AND [Direction] IN (1,2)");
                    table.CheckConstraint("CK_BankConfirmations_People", "([Status] <> 2 OR [DecidedBy] <> [RecordedBy]) AND (([RevokedBy] IS NULL AND [RevokedAtUtc] IS NULL) OR ([Status] = 3 AND [RevokedBy] IS NOT NULL AND [RevokedAtUtc] IS NOT NULL AND [RevokedBy] <> [RecordedBy]))");
                    table.CheckConstraint("CK_BankConfirmations_Reuse", "(([ReuseOpened] = 0 AND [ReuseReason] IS NULL AND [ReuseOpenedBy] IS NULL) OR ([ReuseOpened] = 1 AND [ReuseRequested] = 1 AND LEN([ReuseReason]) > 0 AND [ReuseOpenedBy] IS NOT NULL AND [ReuseOpenedBy] <> [RecordedBy])) AND (([ReuseRequested] = 0 AND [UseSequence] = 0) OR ([ReuseRequested] = 1 AND [UseSequence] > 0))");
                    table.CheckConstraint("CK_BankConfirmations_State", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([RejectionReason]) > 0)");
                    table.CheckConstraint("CK_BankConfirmations_Text", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND LEN([ReferenceNo]) > 0 AND LEN([RecordedBy]) > 0 AND ([LineNo] IS NULL OR [LineNo] > 0)");
                    table.ForeignKey(
                        name: "FK_BankConfirmations_BankAccounts_CompanyId_BankAccountId",
                        columns: x => new { x.CompanyId, x.BankAccountId },
                        principalSchema: "finance",
                        principalTable: "BankAccounts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BankConfirmationCommands_CompanyId_CommandName_IdempotencyKeyHash",
                schema: "finance",
                table: "BankConfirmationCommands",
                columns: new[] { "CompanyId", "CommandName", "IdempotencyKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankConfirmations_CompanyId_BankAccountId_ReferenceNo",
                schema: "finance",
                table: "BankConfirmations",
                columns: new[] { "CompanyId", "BankAccountId", "ReferenceNo" });

            migrationBuilder.CreateIndex(
                name: "IX_BankConfirmations_CompanyId_BankAccountId_LooseKey",
                schema: "finance",
                table: "BankConfirmations",
                columns: new[] { "CompanyId", "BankAccountId", "LooseKey" });

            migrationBuilder.CreateIndex(
                name: "IX_BankConfirmations_CompanyId_SourceKind_SourceId_BankAccountId_Status",
                schema: "finance",
                table: "BankConfirmations",
                columns: new[] { "CompanyId", "SourceKind", "SourceId", "BankAccountId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_BankConfirmations_StandingUse",
                schema: "finance",
                table: "BankConfirmations",
                columns: new[] { "CompanyId", "BankAccountId", "ReferenceNo", "LineNo", "UseSequence" },
                unique: true,
                filter: "[Status] IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (S02): a recorded bank number is evidence of a money movement; it is never dropped with the table.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[BankConfirmations] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [finance].[BankConfirmationCommands] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52659, 'Bank confirmations exist; AddBankConfirmations is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "BankConfirmationCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "BankConfirmations",
                schema: "finance");
        }
    }
}
