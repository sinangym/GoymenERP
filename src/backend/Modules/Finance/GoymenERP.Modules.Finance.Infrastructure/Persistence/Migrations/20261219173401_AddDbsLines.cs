using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDbsLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DbsCommands",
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
                    table.PrimaryKey("PK_DbsCommands", x => new { x.CompanyId, x.CommandName, x.KeyHash });
                    table.CheckConstraint("CK_DbsCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_DbsCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DbsLines",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    BankPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CounterpartyPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CounterpartyCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("PK_DbsLines", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_DbsLines_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BankPartyId] <> '00000000-0000-0000-0000-000000000000' AND [BankCompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Direction] IN (1, 2) AND [Status] IN (1, 2) AND [Version] >= 1 AND (([CounterpartyPartyId] IS NULL AND [CounterpartyCompanyAccountId] IS NULL AND [Direction] = 2) OR ([CounterpartyPartyId] IS NOT NULL AND [CounterpartyCompanyAccountId] IS NOT NULL AND [CounterpartyPartyId] <> '00000000-0000-0000-0000-000000000000' AND [CounterpartyCompanyAccountId] <> '00000000-0000-0000-0000-000000000000')) AND LEN([LimitAmountText]) > 0 AND [LimitAmountText] NOT LIKE '%[^0-9.]%' AND [LimitAmountText] NOT LIKE '%.%.%' AND [LimitAmountText] NOT LIKE '.%' AND [LimitAmountText] NOT LIKE '%.' AND [LimitAmountText] LIKE '%[1-9]%'");
                    table.ForeignKey(
                        name: "FK_DbsLines_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DbsProposals",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    BankPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CounterpartyPartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CounterpartyCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    LineExpectedVersion = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_DbsProposals", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_DbsProposals_Decision", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedBy] <> [ProposedBy]) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)");
                    table.CheckConstraint("CK_DbsProposals_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [Direction] IN (1, 2) AND [Kind] IN (1, 2, 3) AND [Version] >= 1 AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0 AND (([CounterpartyPartyId] IS NULL AND [CounterpartyCompanyAccountId] IS NULL AND [Direction] = 2) OR ([CounterpartyPartyId] IS NOT NULL AND [CounterpartyCompanyAccountId] IS NOT NULL AND [CounterpartyPartyId] <> '00000000-0000-0000-0000-000000000000' AND [CounterpartyCompanyAccountId] <> '00000000-0000-0000-0000-000000000000')) AND (([Kind] = 1 AND [LineExpectedVersion] IS NULL AND [LimitAmountText] IS NOT NULL) OR ([Kind] = 2 AND [LineExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NOT NULL) OR ([Kind] = 3 AND [LineExpectedVersion] IS NOT NULL AND [LimitAmountText] IS NULL)) AND ([LimitAmountText] IS NULL OR (LEN([LimitAmountText]) > 0 AND [LimitAmountText] NOT LIKE '%[^0-9.]%' AND [LimitAmountText] NOT LIKE '%.%.%' AND [LimitAmountText] NOT LIKE '.%' AND [LimitAmountText] NOT LIKE '%.' AND [LimitAmountText] LIKE '%[1-9]%'))");
                    table.ForeignKey(
                        name: "FK_DbsProposals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DbsAssignments",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    SettlementAllocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClosedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DbsAssignments", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_DbsAssignments_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND LEN([CreatedBy]) > 0 AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%' AND (([Status] = 1 AND [SettlementAllocationId] IS NULL AND [CancelReason] IS NULL AND [ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL) OR ([Status] = 2 AND [SettlementAllocationId] IS NOT NULL AND [CancelReason] IS NULL AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL) OR ([Status] = 3 AND [SettlementAllocationId] IS NULL AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0 AND [ClosedBy] IS NOT NULL AND [ClosedAtUtc] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_DbsAssignments_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DbsAssignments_DbsLines_CompanyId_LineId",
                        columns: x => new { x.CompanyId, x.LineId },
                        principalSchema: "finance",
                        principalTable: "DbsLines",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DbsAssignments_OpenItems_CompanyId_OpenItemId",
                        columns: x => new { x.CompanyId, x.OpenItemId },
                        principalSchema: "finance",
                        principalTable: "OpenItems",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DbsAssignments_CompanyId_LineId_Status_DueDate",
                schema: "finance",
                table: "DbsAssignments",
                columns: new[] { "CompanyId", "LineId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "UX_DbsAssignments_Allocation",
                schema: "finance",
                table: "DbsAssignments",
                columns: new[] { "CompanyId", "SettlementAllocationId" },
                unique: true,
                filter: "[SettlementAllocationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_DbsAssignments_OpenItem",
                schema: "finance",
                table: "DbsAssignments",
                columns: new[] { "CompanyId", "OpenItemId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_DbsLines_CompanyId_Direction_Status",
                schema: "finance",
                table: "DbsLines",
                columns: new[] { "CompanyId", "Direction", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_DbsLines_Active",
                schema: "finance",
                table: "DbsLines",
                columns: new[] { "CompanyId", "BankCompanyAccountId", "Direction", "CounterpartyCompanyAccountId", "CurrencyId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_DbsProposals_CompanyId_Status_ProposedAtUtc",
                schema: "finance",
                table: "DbsProposals",
                columns: new[] { "CompanyId", "Status", "ProposedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_DbsProposals_PendingLine",
                schema: "finance",
                table: "DbsProposals",
                columns: new[] { "CompanyId", "LineId" },
                unique: true,
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D201 forward-fix: DBS lines, proposals, assignments and their receipts are the only record of the bank DBS
            // limits and registered items; dropping them loses that evidence, so the Down refuses while any row exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[DbsLines]) OR EXISTS (SELECT 1 FROM [finance].[DbsProposals])
                    OR EXISTS (SELECT 1 FROM [finance].[DbsAssignments]) OR EXISTS (SELECT 1 FROM [finance].[DbsCommands])
                BEGIN
                    THROW 52590, 'A DBS line, proposal, assignment or receipt exists; AddDbsLines is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "DbsAssignments",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "DbsCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "DbsProposals",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "DbsLines",
                schema: "finance");
        }
    }
}
