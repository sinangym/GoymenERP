using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeAdvanceMovements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmployeeAdvanceMovements",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdvanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    SourceKind = table.Column<int>(type: "int", nullable: false),
                    TreasuryAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DocumentNumberFormatVersion = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RejectionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReversalOn = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAdvanceMovements", x => x.Id);
                    table.CheckConstraint("CK_EmployeeAdvanceMovements_Decision", "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn])");
                    table.CheckConstraint("CK_EmployeeAdvanceMovements_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AdvanceId] <> '00000000-0000-0000-0000-000000000000' AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_EmployeeAdvanceMovements_Kind", "[Kind] IN (1, 2) AND [SourceKind] = 1 AND [Version] IN (1, 2)");
                    table.CheckConstraint("CK_EmployeeAdvanceMovements_Text", "LEN([AmountText]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([DocumentNumberFormatVersion]) > 0 AND LEN([RecordedBy]) > 0");
                    table.ForeignKey(
                        name: "FK_EmployeeAdvanceMovements_EmployeeAdvances_CompanyId_AdvanceId",
                        columns: x => new { x.CompanyId, x.AdvanceId },
                        principalSchema: "finance",
                        principalTable: "EmployeeAdvances",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeAdvanceOffsets",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    AdvanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAdvanceOffsets", x => new { x.CompanyId, x.ClaimId, x.Sequence });
                    table.CheckConstraint("CK_EmployeeAdvanceOffsets_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ClaimId] <> '00000000-0000-0000-0000-000000000000' AND [AdvanceId] <> '00000000-0000-0000-0000-000000000000' AND [Sequence] >= 1");
                    table.CheckConstraint("CK_EmployeeAdvanceOffsets_Text", "LEN([AmountText]) > 0 AND LEN([RecordedBy]) > 0");
                    table.ForeignKey(
                        name: "FK_EmployeeAdvanceOffsets_EmployeeAdvances_CompanyId_AdvanceId",
                        columns: x => new { x.CompanyId, x.AdvanceId },
                        principalSchema: "finance",
                        principalTable: "EmployeeAdvances",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeAdvanceOffsets_ExpenseClaims_CompanyId_ClaimId",
                        columns: x => new { x.CompanyId, x.ClaimId },
                        principalSchema: "finance",
                        principalTable: "ExpenseClaims",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseClaimCashPayments",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    SourceKind = table.Column<int>(type: "int", nullable: false),
                    TreasuryAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DocumentNumberFormatVersion = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RejectionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReversalOn = table.Column<DateOnly>(type: "date", nullable: true),
                    LinesJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseClaimCashPayments", x => x.Id);
                    table.CheckConstraint("CK_ExpenseClaimCashPayments_Decision", "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 2 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [ReversalOn] IS NULL) OR ([Status] = 3 AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN(LTRIM(RTRIM([RejectionReason]))) > 0 AND [ReversalOn] IS NOT NULL AND [ReversalOn] >= [OccurredOn])");
                    table.CheckConstraint("CK_ExpenseClaimCashPayments_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ClaimId] <> '00000000-0000-0000-0000-000000000000' AND [TreasuryAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [SourceKind] = 1");
                    table.CheckConstraint("CK_ExpenseClaimCashPayments_Text", "LEN([AmountText]) > 0 AND LEN([DocumentNumber]) > 0 AND LEN([DocumentNumberFormatVersion]) > 0 AND LEN([RecordedBy]) > 0 AND ISJSON([LinesJson]) = 1");
                    table.ForeignKey(
                        name: "FK_ExpenseClaimCashPayments_ExpenseClaims_CompanyId_ClaimId",
                        columns: x => new { x.CompanyId, x.ClaimId },
                        principalSchema: "finance",
                        principalTable: "ExpenseClaims",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceMovements_CompanyId_AdvanceId_Kind_Status",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                columns: new[] { "CompanyId", "AdvanceId", "Kind", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceMovements_CompanyId_DocumentNumber",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                columns: new[] { "CompanyId", "DocumentNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceMovements_CompanyId_SourceKind_TreasuryAccountId",
                schema: "finance",
                table: "EmployeeAdvanceMovements",
                columns: new[] { "CompanyId", "SourceKind", "TreasuryAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceOffsets_CompanyId_AdvanceId",
                schema: "finance",
                table: "EmployeeAdvanceOffsets",
                columns: new[] { "CompanyId", "AdvanceId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceOffsets_CompanyId_ClaimId_AdvanceId",
                schema: "finance",
                table: "EmployeeAdvanceOffsets",
                columns: new[] { "CompanyId", "ClaimId", "AdvanceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimCashPayments_CompanyId_ClaimId_Status",
                schema: "finance",
                table: "ExpenseClaimCashPayments",
                columns: new[] { "CompanyId", "ClaimId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimCashPayments_CompanyId_DocumentNumber",
                schema: "finance",
                table: "ExpenseClaimCashPayments",
                columns: new[] { "CompanyId", "DocumentNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimCashPayments_CompanyId_SourceKind_TreasuryAccountId",
                schema: "finance",
                table: "ExpenseClaimCashPayments",
                columns: new[] { "CompanyId", "SourceKind", "TreasuryAccountId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // İP-15 3b-2 c/d and FNS-D142: forward fix. While an employee advance cash movement, an offset or a claim cash
            // payment exists nothing is dropped (the treasury ledger reads movements and payments as money).
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceMovements]) OR EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceOffsets])
                    OR EXISTS (SELECT 1 FROM [finance].[ExpenseClaimCashPayments])
                BEGIN
                    THROW 52653, 'Employee advance money exists; AddEmployeeAdvanceMovements is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "EmployeeAdvanceMovements",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "EmployeeAdvanceOffsets",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ExpenseClaimCashPayments",
                schema: "finance");
        }
    }
}
