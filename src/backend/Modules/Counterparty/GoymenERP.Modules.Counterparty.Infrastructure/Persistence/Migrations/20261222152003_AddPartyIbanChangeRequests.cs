using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPartyIbanChangeRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PartyIbanChangeRequests",
                schema: "counterparty",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    IbanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Iban = table.Column<string>(type: "varchar(34)", unicode: false, maxLength: 34, nullable: false, collation: "Latin1_General_100_BIN2"),
                    BankName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TargetVersion = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartyIbanChangeRequests", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_PartyIbanChangeRequests_Action", "([Action] = 1 AND [TargetVersion] IS NULL) OR ([Action] = 2 AND [TargetVersion] IS NOT NULL AND [TargetVersion] >= 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0)");
                    table.CheckConstraint("CK_PartyIbanChangeRequests_Content", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [IbanId] <> '00000000-0000-0000-0000-000000000000' AND LEN([Iban]) BETWEEN 15 AND 34 AND LEFT([Iban], 2) NOT LIKE '%[^A-Z]%' AND SUBSTRING([Iban], 3, 2) NOT LIKE '%[^0-9]%' AND [Iban] NOT LIKE '%[^A-Z0-9]%' AND (LEFT([Iban], 2) <> 'TR' OR (LEN([Iban]) = 26 AND SUBSTRING([Iban], 3, 24) NOT LIKE '%[^0-9]%')) AND LEN([BankName]) > 0 AND LEN([RequestedBy]) > 0");
                    table.CheckConstraint("CK_PartyIbanChangeRequests_Decision", "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL) OR ([Status] IN (2, 3) AND [Version] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2 AND ([Status] = 2 OR ([DecisionNote] IS NOT NULL AND LEN([DecisionNote]) > 0)))");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartyIbanChangeRequests_Party",
                schema: "counterparty",
                table: "PartyIbanChangeRequests",
                columns: new[] { "CompanyId", "PartyId", "RequestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_PartyIbanChangeRequests_PendingIbanId",
                schema: "counterparty",
                table: "PartyIbanChangeRequests",
                columns: new[] { "CompanyId", "IbanId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_PartyIbanChangeRequests_PendingPartyIban",
                schema: "counterparty",
                table: "PartyIbanChangeRequests",
                columns: new[] { "CompanyId", "PartyId", "Iban" },
                unique: true,
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // KIM-D64 / CARI-DEC-004 (AG-034) forward fix: IBAN change requests are audited maker-checker evidence (who asked,
            // who decided); dropping them would lose it and would leave pending adds unreachable. An empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[PartyIbanChangeRequests])
                BEGIN
                    THROW 52651, 'Cari IBAN change requests exist; AddPartyIbanChangeRequests is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PartyIbanChangeRequests",
                schema: "counterparty");
        }
    }
}
