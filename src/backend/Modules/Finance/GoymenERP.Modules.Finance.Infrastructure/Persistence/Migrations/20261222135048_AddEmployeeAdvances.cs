using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeAdvances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmployeeAdvances",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    RemainingText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    PreparedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PreparedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastSavedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LastSavedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ApprovedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    PolicyVersion = table.Column<long>(type: "bigint", nullable: true),
                    PolicyLimitText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    PolicyOpenDays = table.Column<int>(type: "int", nullable: true),
                    OpenBalanceAtApprovalText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    WithdrawnBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WithdrawnAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAdvances", x => x.Id);
                    table.UniqueConstraint("AK_EmployeeAdvances_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_EmployeeAdvances_Approved", "([Status] = 1 AND [ApprovedBy] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedOn] IS NOT NULL AND [DueOn] IS NOT NULL AND [DueOn] > [ApprovedOn] AND [PolicyVersion] IS NOT NULL AND [PolicyVersion] >= 1 AND [PolicyLimitText] IS NOT NULL AND LEN([PolicyLimitText]) > 0 AND [PolicyOpenDays] IS NOT NULL AND [PolicyOpenDays] >= 1 AND [OpenBalanceAtApprovalText] IS NOT NULL AND LEN([OpenBalanceAtApprovalText]) > 0) OR ([Status] <> 1 AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedOn] IS NULL AND [DueOn] IS NULL AND [PolicyVersion] IS NULL AND [PolicyLimitText] IS NULL AND [PolicyOpenDays] IS NULL AND [OpenBalanceAtApprovalText] IS NULL)");
                    table.CheckConstraint("CK_EmployeeAdvances_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EmployeeId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND ([EmployeeUserId] IS NULL OR [EmployeeUserId] <> '00000000-0000-0000-0000-000000000000')");
                    table.CheckConstraint("CK_EmployeeAdvances_Status", "[Status] IN (0, 1, 2)");
                    table.CheckConstraint("CK_EmployeeAdvances_Text", "LEN([AmountText]) > 0 AND LEN([RemainingText]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([LastSavedBy]) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0");
                    table.CheckConstraint("CK_EmployeeAdvances_Version", "[Version] >= 1");
                    table.CheckConstraint("CK_EmployeeAdvances_Withdrawn", "([Status] = 2 AND [WithdrawnBy] IS NOT NULL AND [WithdrawnAtUtc] IS NOT NULL AND [WithdrawReason] IS NOT NULL AND LEN(LTRIM(RTRIM([WithdrawReason]))) > 0) OR ([Status] <> 2 AND [WithdrawnBy] IS NULL AND [WithdrawnAtUtc] IS NULL AND [WithdrawReason] IS NULL)");
                    table.ForeignKey(
                        name: "FK_EmployeeAdvances_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeAdvanceCommands",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    AdvanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAdvanceCommands", x => x.Id);
                    table.CheckConstraint("CK_EmployeeAdvanceCommands_Content", "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
                    table.CheckConstraint("CK_EmployeeAdvanceCommands_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND ([AdvanceId] IS NULL OR [AdvanceId] <> '00000000-0000-0000-0000-000000000000')");
                    table.ForeignKey(
                        name: "FK_EmployeeAdvanceCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeAdvanceCommands_EmployeeAdvances_CompanyId_AdvanceId",
                        columns: x => new { x.CompanyId, x.AdvanceId },
                        principalSchema: "finance",
                        principalTable: "EmployeeAdvances",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceCommands_CompanyId_AdvanceId_ActorId",
                schema: "finance",
                table: "EmployeeAdvanceCommands",
                columns: new[] { "CompanyId", "AdvanceId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvanceCommands_CompanyId_CommandName_IdempotencyKeyHash",
                schema: "finance",
                table: "EmployeeAdvanceCommands",
                columns: new[] { "CompanyId", "CommandName", "IdempotencyKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvances_CompanyId_EmployeeId_CurrencyId_Status",
                schema: "finance",
                table: "EmployeeAdvances",
                columns: new[] { "CompanyId", "EmployeeId", "CurrencyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdvances_CompanyId_PreparedAtUtc_Id",
                schema: "finance",
                table: "EmployeeAdvances",
                columns: new[] { "CompanyId", "PreparedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // İP-15 3b-2: forward fix. While an advance or its command receipt exists the ledger is not dropped.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[EmployeeAdvances]) OR EXISTS (SELECT 1 FROM [finance].[EmployeeAdvanceCommands])
                BEGIN
                    THROW 52617, 'Employee advances exist; AddEmployeeAdvances is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "EmployeeAdvanceCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "EmployeeAdvances",
                schema: "finance");
        }
    }
}
