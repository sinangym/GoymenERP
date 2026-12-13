using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPartyOffsets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PartyOffsetCommands",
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
                    table.PrimaryKey("PK_PartyOffsetCommands", x => new { x.CompanyId, x.CommandName, x.KeyHash });
                    table.CheckConstraint("CK_PartyOffsetCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_PartyOffsetCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartyOffsets",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivableOpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PayableOpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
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
                    table.PrimaryKey("PK_PartyOffsets", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_PartyOffsets_Amount", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%' AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0");
                    table.CheckConstraint("CK_PartyOffsets_Decision", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedBy] <> [ProposedBy]) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)");
                    table.CheckConstraint("CK_PartyOffsets_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [ReceivableOpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [PayableOpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [ReceivableOpenItemId] <> [PayableOpenItemId] AND [Version] >= 1");
                    table.ForeignKey(
                        name: "FK_PartyOffsets_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartyOffsets_OpenItems_CompanyId_PayableOpenItemId",
                        columns: x => new { x.CompanyId, x.PayableOpenItemId },
                        principalSchema: "finance",
                        principalTable: "OpenItems",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartyOffsets_OpenItems_CompanyId_ReceivableOpenItemId",
                        columns: x => new { x.CompanyId, x.ReceivableOpenItemId },
                        principalSchema: "finance",
                        principalTable: "OpenItems",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartyOffsets_CompanyId_PayableOpenItemId_Status",
                schema: "finance",
                table: "PartyOffsets",
                columns: new[] { "CompanyId", "PayableOpenItemId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PartyOffsets_CompanyId_ReceivableOpenItemId_Status",
                schema: "finance",
                table: "PartyOffsets",
                columns: new[] { "CompanyId", "ReceivableOpenItemId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PartyOffsets_CompanyId_Status_ProposedAtUtc",
                schema: "finance",
                table: "PartyOffsets",
                columns: new[] { "CompanyId", "Status", "ProposedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_PartyOffsets_PendingPayable",
                schema: "finance",
                table: "PartyOffsets",
                columns: new[] { "CompanyId", "PayableOpenItemId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_PartyOffsets_PendingReceivable",
                schema: "finance",
                table: "PartyOffsets",
                columns: new[] { "CompanyId", "ReceivableOpenItemId" },
                unique: true,
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FX-F (FNS-D157): an approved offset is the only record of why two open items' outstanding went down without a
            // money movement, and a proposal is a pending maker-checker decision. Refuse while any offset or receipt exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[PartyOffsets])
                    OR EXISTS (SELECT 1 FROM [finance].[PartyOffsetCommands])
                BEGIN
                    THROW 52584, 'A party offset exists; AddPartyOffsets is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PartyOffsetCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PartyOffsets",
                schema: "finance");
        }
    }
}
