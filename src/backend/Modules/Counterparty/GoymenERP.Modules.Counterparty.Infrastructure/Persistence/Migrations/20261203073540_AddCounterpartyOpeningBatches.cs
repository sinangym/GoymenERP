using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCounterpartyOpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ForeignTaxCountryCode",
                schema: "counterparty",
                table: "Parties",
                type: "char(2)",
                unicode: false,
                fixedLength: true,
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ForeignTaxNumber",
                schema: "counterparty",
                table: "Parties",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxOffice",
                schema: "counterparty",
                table: "Parties",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OpeningBatches",
                schema: "counterparty",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ContentSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    LineCount = table.Column<int>(type: "int", nullable: false),
                    GroupCount = table.Column<int>(type: "int", nullable: false),
                    CreateCount = table.Column<int>(type: "int", nullable: false),
                    LinkCount = table.Column<int>(type: "int", nullable: false),
                    MapCount = table.Column<int>(type: "int", nullable: false),
                    WarningCount = table.Column<int>(type: "int", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ApplyFailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_OpeningBatches_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_OpeningBatches_State", "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [GroupCount] > 0 AND [CreateCount] >= 0 AND [LinkCount] >= 0 AND [MapCount] >= 0 AND [WarningCount] >= 0 AND [CreateCount] + [LinkCount] + [MapCount] = [GroupCount] AND [GroupCount] <= [LineCount] AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
                    table.CheckConstraint("CK_OpeningBatches_Text", "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_OpeningBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpeningBatchLines",
                schema: "counterparty",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    SourceSystem = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IntegrationCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    PartyKind = table.Column<int>(type: "int", nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    TradeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TaxIdentityNumber = table.Column<string>(type: "varchar(11)", unicode: false, maxLength: 11, nullable: true),
                    TaxOffice = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ForeignTaxCountryCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true),
                    ForeignTaxNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Roles = table.Column<int>(type: "int", nullable: false),
                    AddressPurpose = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true),
                    AddressLine1 = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    AddressLine2 = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    District = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PostalCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    CountryCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    GroupNumber = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Warnings = table.Column<string>(type: "varchar(400)", unicode: false, maxLength: 400, nullable: true),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningBatchLines", x => new { x.CompanyId, x.BatchId, x.LineNumber });
                    table.CheckConstraint("CK_OpeningBatchLines_Identity", "[LineNumber] > 1 AND [GroupNumber] > 1 AND [GroupNumber] <= [LineNumber] AND [Action] IN (1, 2, 3) AND [PartyKind] IN (1, 2) AND [Roles] BETWEEN 1 AND 15 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [AccountId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_OpeningBatchLines_TaxIdentityNumber", "[TaxIdentityNumber] IS NULL OR (LEN([TaxIdentityNumber]) IN (10, 11) AND DATALENGTH([TaxIdentityNumber]) = LEN([TaxIdentityNumber]) AND [TaxIdentityNumber] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");
                    table.CheckConstraint("CK_OpeningBatchLines_Text", "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN(LTRIM(RTRIM([LegalName]))) > 0 AND ([TaxOffice] IS NULL OR [TaxIdentityNumber] IS NOT NULL) AND (([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_OpeningBatchLines_OpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "counterparty",
                        principalTable: "OpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartySourceIdentities",
                schema: "counterparty",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceSystem = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyPartyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    IntegrationCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartySourceIdentities", x => new { x.CompanyId, x.SourceSystem, x.SourceId });
                    table.CheckConstraint("CK_PartySourceIdentities_Text", "LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [LineNumber] > 1");
                    table.ForeignKey(
                        name: "FK_PartySourceIdentities_CompanyPartyAccounts_CompanyId_CompanyPartyAccountId",
                        columns: x => new { x.CompanyId, x.CompanyPartyAccountId },
                        principalSchema: "counterparty",
                        principalTable: "CompanyPartyAccounts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartySourceIdentities_OpeningBatchLines_CompanyId_BatchId_LineNumber",
                        columns: x => new { x.CompanyId, x.BatchId, x.LineNumber },
                        principalSchema: "counterparty",
                        principalTable: "OpeningBatchLines",
                        principalColumns: new[] { "CompanyId", "BatchId", "LineNumber" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties",
                columns: new[] { "ForeignTaxCountryCode", "ForeignTaxNumber" },
                filter: "[ForeignTaxCountryCode] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties",
                sql: "([ForeignTaxCountryCode] IS NULL AND [ForeignTaxNumber] IS NULL) OR ([ForeignTaxCountryCode] IS NOT NULL AND [ForeignTaxNumber] IS NOT NULL AND LEN(LTRIM(RTRIM([ForeignTaxNumber]))) > 0 AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 LIKE N'[A-Z][A-Z]' AND [ForeignTaxCountryCode] COLLATE Latin1_General_100_BIN2 <> N'TR')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_TaxOffice",
                schema: "counterparty",
                table: "Parties",
                sql: "[TaxOffice] IS NULL OR LEN(LTRIM(RTRIM([TaxOffice]))) > 0");

            migrationBuilder.CreateIndex(
                name: "UX_CompanyPartyAccounts_ExternalIntegrationCode",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                columns: new[] { "CompanyId", "ExternalIntegrationCode" },
                unique: true,
                filter: "[ExternalIntegrationCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBatches_CompanyId_ContentSha256",
                schema: "counterparty",
                table: "OpeningBatches",
                columns: new[] { "CompanyId", "ContentSha256" });

            migrationBuilder.CreateIndex(
                name: "IX_OpeningBatchLines_CompanyId_BatchId_GroupNumber",
                schema: "counterparty",
                table: "OpeningBatchLines",
                columns: new[] { "CompanyId", "BatchId", "GroupNumber" });

            migrationBuilder.CreateIndex(
                name: "UX_OpeningBatchLines_ActiveSource",
                schema: "counterparty",
                table: "OpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PartySourceIdentities_CompanyId_BatchId_LineNumber",
                schema: "counterparty",
                table: "PartySourceIdentities",
                columns: new[] { "CompanyId", "BatchId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PartySourceIdentities_CompanyId_CompanyPartyAccountId",
                schema: "counterparty",
                table: "PartySourceIdentities",
                columns: new[] { "CompanyId", "CompanyPartyAccountId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: an opening batch, a recorded source identity, a tax office or a foreign tax identity would be lost.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[OpeningBatches])
                    OR EXISTS (SELECT 1 FROM [counterparty].[PartySourceIdentities])
                    OR EXISTS (SELECT 1 FROM [counterparty].[Parties]
                        WHERE [TaxOffice] IS NOT NULL OR [ForeignTaxCountryCode] IS NOT NULL OR [ForeignTaxNumber] IS NOT NULL)
                BEGIN
                    THROW 52541, 'Cari opening batches, source identities, tax offices or foreign tax identities exist; AddCounterpartyOpeningBatches is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PartySourceIdentities",
                schema: "counterparty");

            migrationBuilder.DropTable(
                name: "OpeningBatchLines",
                schema: "counterparty");

            migrationBuilder.DropTable(
                name: "OpeningBatches",
                schema: "counterparty");

            migrationBuilder.DropIndex(
                name: "IX_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Parties_ForeignTaxIdentity",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Parties_TaxOffice",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropIndex(
                name: "UX_CompanyPartyAccounts_ExternalIntegrationCode",
                schema: "counterparty",
                table: "CompanyPartyAccounts");

            migrationBuilder.DropColumn(
                name: "ForeignTaxCountryCode",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "ForeignTaxNumber",
                schema: "counterparty",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "TaxOffice",
                schema: "counterparty",
                table: "Parties");
        }
    }
}
