using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FNS-D276: the endorsee's collection verified with a document. The settlement step (7 → 8) carries the
    /// evidence (<c>CK_CustomerInstrumentMovements_Evidence</c>, complete or absent; earlier settlements stay unverified, no
    /// backfill) and one document verifies one settlement in a company (<c>UX_CustomerInstrumentMovements_Evidence</c>, filtered
    /// unique). The revoked settlement (8 → 4 / 5) is a party step naming the endorsee (<c>CK_CustomerInstrumentMovements_Endorsee</c>
    /// widened), once per instrument, and opens one Finance review (<c>CustomerInstrumentSettlementReviews</c>). Pure DDL up;
    /// Down refuses (52734, used by no other migration) while a document, a revocation step or a review exists (forward fix).
    /// </summary>
    public partial class AddEndorsementSettlementEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Endorsee",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.AddColumn<string>(
                name: "EvidenceDescription",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EvidenceDocumentOn",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EvidenceKind",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EvidenceReference",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EvidenceReferenceKey",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "nvarchar(140)",
                maxLength: 140,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "CustomerInstrumentSettlementReviews",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentVersion = table.Column<long>(type: "bigint", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsedAmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    UnusedAmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RevokedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerInstrumentSettlementReviews", x => x.Id);
                    table.CheckConstraint("CK_CustomerInstrumentSettlementReviews_Amount", "LEN([UsedAmountText]) > 0 AND [UsedAmountText] NOT LIKE '%[^0-9.]%' AND [UsedAmountText] NOT LIKE '%.%.%' AND [UsedAmountText] NOT LIKE '.%' AND [UsedAmountText] NOT LIKE '%.' AND LEN([UnusedAmountText]) > 0 AND [UnusedAmountText] NOT LIKE '%[^0-9.]%' AND [UnusedAmountText] NOT LIKE '%.%.%' AND [UnusedAmountText] NOT LIKE '.%' AND [UnusedAmountText] NOT LIKE '%.'");
                    table.CheckConstraint("CK_CustomerInstrumentSettlementReviews_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentVersion] >= 2");
                    table.CheckConstraint("CK_CustomerInstrumentSettlementReviews_Status", "[Status] IN (1)");
                    table.CheckConstraint("CK_CustomerInstrumentSettlementReviews_Text", "LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [RevokedOn] > '0001-01-01'");
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentSettlementReviews_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentSettlementReviews_CustomerInstruments_CompanyId_InstrumentId",
                        columns: x => new { x.CompanyId, x.InstrumentId },
                        principalSchema: "finance",
                        principalTable: "CustomerInstruments",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstrumentMovements_Evidence",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                columns: new[] { "CompanyId", "EvidenceReferenceKey" },
                unique: true,
                filter: "[EvidenceReferenceKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstrumentMovements_SettlementRevocation",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                columns: new[] { "CompanyId", "InstrumentId" },
                unique: true,
                filter: "[FromStatus] = 8 AND [ToStatus] IN (4, 5)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Endorsee",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "(((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) IN (7, 8) AND [ToStatus] IN (4, 5))) AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL AND [EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000') OR (NOT ((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) IN (7, 8) AND [ToStatus] IN (4, 5))) AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Evidence",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "([EvidenceKind] IS NULL AND [EvidenceReference] IS NULL AND [EvidenceReferenceKey] IS NULL AND [EvidenceDocumentOn] IS NULL AND [EvidenceDescription] IS NULL) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] = 8 AND [EvidenceKind] IN (1, 2, 3) AND [EvidenceReference] IS NOT NULL AND LEN([EvidenceReference]) > 0 AND [EvidenceReferenceKey] IS NOT NULL AND LEN([EvidenceReferenceKey]) > 2 AND [EvidenceDocumentOn] IS NOT NULL AND [EvidenceDocumentOn] <= [OccurredOn] AND ([EvidenceKind] <> 3 OR ([EvidenceDescription] IS NOT NULL AND LEN([EvidenceDescription]) > 0)))");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerInstrumentSettlementReviews_CompanyId_Status_RecordedAtUtc",
                schema: "finance",
                table: "CustomerInstrumentSettlementReviews",
                columns: new[] { "CompanyId", "Status", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstrumentSettlementReviews_Instrument",
                schema: "finance",
                table: "CustomerInstrumentSettlementReviews",
                columns: new[] { "CompanyId", "InstrumentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentMovements]
                           WHERE [EvidenceReferenceKey] IS NOT NULL OR ([FromStatus] = 8 AND [ToStatus] IN (4, 5)))
                   OR EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentSettlementReviews])
                BEGIN
                    THROW 52734, 'A settlement document, a revoked settlement or a settlement review is recorded; AddEndorsementSettlementEvidence is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerInstrumentSettlementReviews",
                schema: "finance");

            migrationBuilder.DropIndex(
                name: "UX_CustomerInstrumentMovements_Evidence",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropIndex(
                name: "UX_CustomerInstrumentMovements_SettlementRevocation",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Endorsee",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Evidence",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EvidenceDescription",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EvidenceDocumentOn",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EvidenceKind",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EvidenceReference",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EvidenceReferenceKey",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Endorsee",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "(((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] IN (4, 5))) AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL AND [EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000') OR (NOT ((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] IN (4, 5))) AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL)");
        }
    }
}
