using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddForeignTaxIdentityChangeRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PartyForeignTaxIdentityChangeRequests",
                schema: "counterparty",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrentCountryCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: false),
                    CurrentTaxNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProposedCountryCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true),
                    ProposedTaxNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PartyVersionAtRequest = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartyForeignTaxIdentityChangeRequests", x => x.Id);
                    table.CheckConstraint("CK_PartyForeignTaxIdentityChangeRequests_Current", "[CurrentCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' AND [CurrentCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR' AND ([CurrentTaxNumber] IS NULL OR LEN(LTRIM(RTRIM([CurrentTaxNumber]))) > 0)");
                    table.CheckConstraint("CK_PartyForeignTaxIdentityChangeRequests_Decision", "([Status] = N'Pending' AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL) OR ([Status] <> N'Pending' AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2)");
                    table.CheckConstraint("CK_PartyForeignTaxIdentityChangeRequests_Differs", "[ProposedCountryCode] IS NULL OR [ProposedCountryCode] COLLATE Latin1_General_100_BIN2 <> [CurrentCountryCode] COLLATE Latin1_General_100_BIN2 OR ([ProposedTaxNumber] IS NULL AND [CurrentTaxNumber] IS NOT NULL) OR ([ProposedTaxNumber] IS NOT NULL AND [CurrentTaxNumber] IS NULL) OR ([ProposedTaxNumber] IS NOT NULL AND [CurrentTaxNumber] IS NOT NULL AND [ProposedTaxNumber] COLLATE Latin1_General_100_BIN2 <> [CurrentTaxNumber] COLLATE Latin1_General_100_BIN2)");
                    table.CheckConstraint("CK_PartyForeignTaxIdentityChangeRequests_Proposed", "([ProposedCountryCode] IS NULL AND [ProposedTaxNumber] IS NULL) OR ([ProposedCountryCode] IS NOT NULL AND ([ProposedTaxNumber] IS NULL OR LEN(LTRIM(RTRIM([ProposedTaxNumber]))) > 0) AND [ProposedCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' AND [ProposedCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')");
                    table.CheckConstraint("CK_PartyForeignTaxIdentityChangeRequests_Status", "[Status] IN (N'Pending', N'Approved', N'Rejected')");
                    table.CheckConstraint("CK_PartyForeignTaxIdentityChangeRequests_Text", "LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND [Version] >= 1 AND [PartyVersionAtRequest] >= 1");
                    table.ForeignKey(
                        name: "FK_PartyForeignTaxIdentityChangeRequests_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartyForeignTaxIdentityChangeRequests_Parties_PartyId",
                        column: x => x.PartyId,
                        principalSchema: "counterparty",
                        principalTable: "Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartyForeignTaxIdentityChangeRequests_CompanyId_PartyId_RequestedAtUtc",
                schema: "counterparty",
                table: "PartyForeignTaxIdentityChangeRequests",
                columns: new[] { "CompanyId", "PartyId", "RequestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PartyForeignTaxIdentityChangeRequests_PartyId",
                schema: "counterparty",
                table: "PartyForeignTaxIdentityChangeRequests",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "UX_PartyForeignTaxIdentityChangeRequests_Pending",
                schema: "counterparty",
                table: "PartyForeignTaxIdentityChangeRequests",
                columns: new[] { "CompanyId", "PartyId" },
                unique: true,
                filter: "[Status] = N'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (KIM-D80): a requested or decided foreign tax identity change or removal is the maker-checker
            // record of who asked and who approved; dropping it while one exists would silently erase that history.
            migrationBuilder.Sql("""IF EXISTS (SELECT 1 FROM [counterparty].[PartyForeignTaxIdentityChangeRequests]) BEGIN THROW 52544, 'Foreign tax identity change requests exist; AddForeignTaxIdentityChangeRequests is not rolled back (forward fix).', 1; END;""");

            migrationBuilder.DropTable(
                name: "PartyForeignTaxIdentityChangeRequests",
                schema: "counterparty");
        }
    }
}
