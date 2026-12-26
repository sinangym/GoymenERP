using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExpenseClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExpenseClaims",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    LinesRevision = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TotalText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    PreparedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PreparedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastSavedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LastSavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawnBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WithdrawnAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseClaims", x => x.Id);
                    table.UniqueConstraint("AK_ExpenseClaims_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_ExpenseClaims_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND ([EmployeeUserId] IS NULL OR [EmployeeUserId] <> '00000000-0000-0000-0000-000000000000')");
                    table.CheckConstraint("CK_ExpenseClaims_Status", "[Status] IN (0, 1, 2)");
                    table.CheckConstraint("CK_ExpenseClaims_Submitted", "([Status] = 0 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([Status] = 1 AND [SubmittedBy] IS NOT NULL AND [SubmittedAtUtc] IS NOT NULL) OR [Status] = 2");
                    table.CheckConstraint("CK_ExpenseClaims_Text", "LEN([TotalText]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([LastSavedBy]) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0");
                    table.CheckConstraint("CK_ExpenseClaims_Version", "[Version] >= 1 AND [LinesRevision] >= 1");
                    table.CheckConstraint("CK_ExpenseClaims_Withdrawn", "([Status] = 2 AND [WithdrawnBy] IS NOT NULL AND [WithdrawnAtUtc] IS NOT NULL AND [WithdrawReason] IS NOT NULL AND LEN(LTRIM(RTRIM([WithdrawReason]))) > 0) OR ([Status] <> 2 AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL AND [WithdrawReason] IS NULL)");
                    table.ForeignKey(
                        name: "FK_ExpenseClaims_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseClaimCommands",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseClaimCommands", x => x.Id);
                    table.CheckConstraint("CK_ExpenseClaimCommands_Content", "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
                    table.CheckConstraint("CK_ExpenseClaimCommands_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND ([ClaimId] IS NULL OR [ClaimId] <> '00000000-0000-0000-0000-000000000000')");
                    table.ForeignKey(
                        name: "FK_ExpenseClaimCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExpenseClaimCommands_ExpenseClaims_CompanyId_ClaimId",
                        columns: x => new { x.CompanyId, x.ClaimId },
                        principalSchema: "finance",
                        principalTable: "ExpenseClaims",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseClaimLines",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false),
                    ExpenseItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CostCenterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpentOn = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ProfileId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: false),
                    ProfileVersion = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    ReceiptDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceiptVersionNo = table.Column<int>(type: "int", nullable: true),
                    ReceiptSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseClaimLines", x => new { x.CompanyId, x.ClaimId, x.Revision, x.LineNo });
                    table.CheckConstraint("CK_ExpenseClaimLines_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ClaimId] <> '00000000-0000-0000-0000-000000000000' AND [ExpenseItemId] <> '00000000-0000-0000-0000-000000000000' AND [CostCenterId] <> '00000000-0000-0000-0000-000000000000' AND [Revision] >= 1 AND [LineNo] >= 1");
                    table.CheckConstraint("CK_ExpenseClaimLines_Receipt", "([ReceiptDocumentId] IS NULL AND [ReceiptVersionNo] IS NULL AND [ReceiptSha256] IS NULL) OR ([ReceiptDocumentId] IS NOT NULL AND [ReceiptDocumentId] <> '00000000-0000-0000-0000-000000000000' AND [ReceiptVersionNo] IS NOT NULL AND [ReceiptVersionNo] >= 1 AND [ReceiptSha256] IS NOT NULL AND LEN([ReceiptSha256]) = 64)");
                    table.CheckConstraint("CK_ExpenseClaimLines_Text", "LEN([AmountText]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0");
                    table.ForeignKey(
                        name: "FK_ExpenseClaimLines_ExpenseClaims_CompanyId_ClaimId",
                        columns: x => new { x.CompanyId, x.ClaimId },
                        principalSchema: "finance",
                        principalTable: "ExpenseClaims",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimLines_CompanyId_ReceiptSha256",
                schema: "finance",
                table: "ExpenseClaimLines",
                columns: new[] { "CompanyId", "ReceiptSha256" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimCommands_CompanyId_ClaimId_ActorId",
                schema: "finance",
                table: "ExpenseClaimCommands",
                columns: new[] { "CompanyId", "ClaimId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaimCommands_CompanyId_CommandName_IdempotencyKeyHash",
                schema: "finance",
                table: "ExpenseClaimCommands",
                columns: new[] { "CompanyId", "CommandName", "IdempotencyKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_CompanyId_EmployeeId_Status",
                schema: "finance",
                table: "ExpenseClaims",
                columns: new[] { "CompanyId", "EmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_CompanyId_PreparedAtUtc_Id",
                schema: "finance",
                table: "ExpenseClaims",
                columns: new[] { "CompanyId", "PreparedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ExpenseClaims]) OR EXISTS (SELECT 1 FROM [finance].[ExpenseClaimCommands])
                BEGIN
                    THROW 52614, 'Expense claims exist; AddExpenseClaims is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ExpenseClaimCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ExpenseClaimLines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ExpenseClaims",
                schema: "finance");
        }
    }
}
