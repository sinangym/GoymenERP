using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanyCardCommands",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCardCommands", x => new { x.CompanyId, x.CommandName, x.KeyHash });
                    table.CheckConstraint("CK_CompanyCardCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_CompanyCardCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyCardProposals",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    BankPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentBankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LastFour = table.Column<string>(type: "char(4)", unicode: false, fixedLength: true, maxLength: 4, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    CardExpectedVersion = table.Column<long>(type: "bigint", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ProposedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCardProposals", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CompanyCardProposals_Decision", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedBy] <> [ProposedBy]) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)");
                    table.CheckConstraint("CK_CompanyCardProposals_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CardId] <> '00000000-0000-0000-0000-000000000000' AND [Kind] IN (1, 2, 3) AND [Version] >= 1 AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0 AND LEN([LastFour]) = 4 AND [LastFour] NOT LIKE '%[^0-9]%' AND LEN([Label]) > 0 AND (([Kind] = 1 AND [CardExpectedVersion] IS NULL AND [LimitAmountText] IS NOT NULL) OR ([Kind] = 2 AND [CardExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NOT NULL) OR ([Kind] = 3 AND [CardExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NULL)) AND ([LimitAmountText] IS NULL OR (LEN([LimitAmountText]) > 0 AND [LimitAmountText] NOT LIKE '%[^0-9.]%' AND [LimitAmountText] NOT LIKE '%.%.%' AND [LimitAmountText] NOT LIKE '.%' AND [LimitAmountText] NOT LIKE '%.' AND [LimitAmountText] LIKE '%[1-9]%'))");
                    table.ForeignKey(
                        name: "FK_CompanyCardProposals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyCards",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentBankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LastFour = table.Column<string>(type: "char(4)", unicode: false, fixedLength: true, maxLength: 4, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCards", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CompanyCards_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BankPartyId] <> '00000000-0000-0000-0000-000000000000' AND [BankCompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [PaymentBankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Status] IN (1, 2) AND [Version] >= 1 AND LEN([LastFour]) = 4 AND [LastFour] NOT LIKE '%[^0-9]%' AND LEN([Label]) > 0 AND LEN([LimitAmountText]) > 0 AND [LimitAmountText] NOT LIKE '%[^0-9.]%' AND [LimitAmountText] NOT LIKE '%.%.%' AND [LimitAmountText] NOT LIKE '.%' AND [LimitAmountText] NOT LIKE '%.' AND [LimitAmountText] LIKE '%[1-9]%'");
                    table.ForeignKey(
                        name: "FK_CompanyCards_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyCardStatements",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StatementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    TotalAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastPaymentBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    LastPaymentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCardStatements", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CompanyCardStatements_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CardId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND [DueDate] >= [StatementDate] AND LEN([CreatedBy]) > 0 AND LEN([TotalAmountText]) > 0 AND [TotalAmountText] NOT LIKE '%[^0-9.]%' AND [TotalAmountText] NOT LIKE '%.%.%' AND [TotalAmountText] NOT LIKE '.%' AND [TotalAmountText] NOT LIKE '%.' AND [TotalAmountText] LIKE '%[1-9]%' AND (([LastPaymentBy] IS NULL AND [LastPaymentAtUtc] IS NULL AND [Version] = 1) OR (LEN([LastPaymentBy]) > 0 AND [LastPaymentAtUtc] IS NOT NULL AND [Version] > 1))");
                    table.ForeignKey(
                        name: "FK_CompanyCardStatements_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyCardStatements_CompanyCards_CompanyId_CardId",
                        columns: x => new { x.CompanyId, x.CardId },
                        principalSchema: "finance",
                        principalTable: "CompanyCards",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyCardSpends",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpentOn = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    DocumentReference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SpenderUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ExpenseItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    StatementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CancelReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClosedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCardSpends", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CompanyCardSpends_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CardId] <> '00000000-0000-0000-0000-000000000000' AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND LEN([DocumentReference]) > 0 AND LEN([SpenderUserId]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%' AND (([Status] = 1 AND [CancelReason] IS NULL AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL) OR ([Status] = 2 AND [StatementId] IS NULL AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0 AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_CompanyCardSpends_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyCardSpends_CompanyCardStatements_CompanyId_StatementId",
                        columns: x => new { x.CompanyId, x.StatementId },
                        principalSchema: "finance",
                        principalTable: "CompanyCardStatements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyCardSpends_CompanyCards_CompanyId_CardId",
                        columns: x => new { x.CompanyId, x.CardId },
                        principalSchema: "finance",
                        principalTable: "CompanyCards",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompanyCardStatementPayments",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpensePaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StatementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyCardStatementPayments", x => new { x.CompanyId, x.ExpensePaymentId });
                    table.CheckConstraint("CK_CompanyCardStatementPayments_Shape", "[StatementId] <> '00000000-0000-0000-0000-000000000000' AND [ExpensePaymentId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CreatedBy]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
                    table.ForeignKey(
                        name: "FK_CompanyCardStatementPayments_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyCardStatementPayments_CompanyCardStatements_CompanyId_StatementId",
                        columns: x => new { x.CompanyId, x.StatementId },
                        principalSchema: "finance",
                        principalTable: "CompanyCardStatements",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompanyCardStatementPayments_ExpensePayments_ExpensePaymentId",
                        column: x => x.ExpensePaymentId,
                        principalSchema: "finance",
                        principalTable: "ExpensePayments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCardProposals_CompanyId_Status_ProposedAtUtc",
                schema: "finance",
                table: "CompanyCardProposals",
                columns: new[] { "CompanyId", "Status", "ProposedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_CompanyCardProposals_PendingCard",
                schema: "finance",
                table: "CompanyCardProposals",
                columns: new[] { "CompanyId", "CardId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_CompanyCards_Active",
                schema: "finance",
                table: "CompanyCards",
                columns: new[] { "CompanyId", "BankCompanyAccountId", "LastFour", "CurrencyId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCardSpends_CompanyId_CardId_Status_SpentOn",
                schema: "finance",
                table: "CompanyCardSpends",
                columns: new[] { "CompanyId", "CardId", "Status", "SpentOn" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCardSpends_CompanyId_StatementId",
                schema: "finance",
                table: "CompanyCardSpends",
                columns: new[] { "CompanyId", "StatementId" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCardStatementPayments_CompanyId_StatementId",
                schema: "finance",
                table: "CompanyCardStatementPayments",
                columns: new[] { "CompanyId", "StatementId" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanyCardStatementPayments_ExpensePaymentId",
                schema: "finance",
                table: "CompanyCardStatementPayments",
                column: "ExpensePaymentId");

            migrationBuilder.CreateIndex(
                name: "UX_CompanyCardStatements_CardDate",
                schema: "finance",
                table: "CompanyCardStatements",
                columns: new[] { "CompanyId", "CardId", "StatementDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D201 (E-42) forward-fix: company cards, their proposals, spends, statements, payment links and receipts are
            // the only record of the card limits and slips; dropping them loses that evidence, so the Down refuses while any row exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CompanyCards]) OR EXISTS (SELECT 1 FROM [finance].[CompanyCardProposals])
                    OR EXISTS (SELECT 1 FROM [finance].[CompanyCardSpends]) OR EXISTS (SELECT 1 FROM [finance].[CompanyCardStatements])
                    OR EXISTS (SELECT 1 FROM [finance].[CompanyCardStatementPayments]) OR EXISTS (SELECT 1 FROM [finance].[CompanyCardCommands])
                BEGIN
                    THROW 52592, 'A company card, proposal, spend, statement, payment link or receipt exists; AddCompanyCards is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CompanyCardCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CompanyCardProposals",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CompanyCardSpends",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CompanyCardStatementPayments",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CompanyCardStatements",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CompanyCards",
                schema: "finance");
        }
    }
}
