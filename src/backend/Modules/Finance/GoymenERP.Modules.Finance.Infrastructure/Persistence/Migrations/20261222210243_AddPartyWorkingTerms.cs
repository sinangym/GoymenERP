using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPartyWorkingTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "WorkingTermsBaseRevision",
                schema: "finance",
                table: "CreditLimitOpeningBatchLines",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "PartyWorkingTerms",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Terms = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<int>(type: "int", nullable: false),
                    SourceReference = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    BaseRevision = table.Column<long>(type: "bigint", nullable: false),
                    AccountRevision = table.Column<long>(type: "bigint", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    LimitFence = table.Column<long>(type: "bigint", nullable: false),
                    ProposedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RejectionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SupersededAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartyWorkingTerms", x => x.Id);
                    table.UniqueConstraint("AK_PartyWorkingTerms_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_PartyWorkingTerms_Decision", "([Status] = 1 AND [Source] = 2 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NULL) OR ([Status] IN (2, 4) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [AccountRevision] IS NOT NULL AND [RejectionReason] IS NULL AND (([Status] = 2 AND [SupersededAtUtc] IS NULL) OR ([Status] = 4 AND [SupersededAtUtc] IS NOT NULL)) AND (([Source] IN (1, 3) AND [DecidedBy] COLLATE Latin1_General_100_BIN2 = [ProposedBy] COLLATE Latin1_General_100_BIN2) OR ([Source] = 2 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2))) OR ([Status] = 3 AND [Source] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NULL) OR ([Status] = 4 AND [Source] = 2 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_PartyWorkingTerms_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ProposedBy]) > 0");
                    table.CheckConstraint("CK_PartyWorkingTerms_Payload", "[Terms] IN (1, 2) AND [Source] IN (1, 2, 3) AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND (([Source] = 3 AND [SourceReference] IS NOT NULL AND LEN([SourceReference]) > 0) OR ([Source] IN (1, 2) AND [SourceReference] IS NULL))");
                    table.CheckConstraint("CK_PartyWorkingTerms_Revision", "[Version] >= 1 AND [LimitFence] >= 0 AND [BaseRevision] >= 0 AND ([AccountRevision] IS NULL OR [AccountRevision] > [BaseRevision])");
                    table.ForeignKey(
                        name: "FK_PartyWorkingTerms_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PartyWorkingTermsCommands",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    PartyWorkingTermsId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartyWorkingTermsCommands", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_PartyWorkingTermsCommands_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
                    table.CheckConstraint("CK_PartyWorkingTermsCommands_Target", "([PartyWorkingTermsId] IS NOT NULL AND [PartyWorkingTermsId] <> '00000000-0000-0000-0000-000000000000') OR ([PartyWorkingTermsId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') IN ('ValidationFailed', 'VersionConflict'))");
                    table.ForeignKey(
                        name: "FK_PartyWorkingTermsCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PartyWorkingTermsCommands_PartyWorkingTerms_CompanyId_PartyWorkingTermsId",
                        columns: x => new { x.CompanyId, x.PartyWorkingTermsId },
                        principalSchema: "finance",
                        principalTable: "PartyWorkingTerms",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartyWorkingTerms_History",
                schema: "finance",
                table: "PartyWorkingTerms",
                columns: new[] { "CompanyId", "CompanyAccountId", "ProposedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_PartyWorkingTerms_Live",
                schema: "finance",
                table: "PartyWorkingTerms",
                columns: new[] { "CompanyId", "CompanyAccountId", "Status" },
                unique: true,
                filter: "[Status] IN (1, 2)");

            migrationBuilder.CreateIndex(
                name: "UX_PartyWorkingTerms_Revision",
                schema: "finance",
                table: "PartyWorkingTerms",
                columns: new[] { "CompanyId", "CompanyAccountId", "AccountRevision" },
                unique: true,
                filter: "[AccountRevision] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PartyWorkingTermsCommands_CompanyId_PartyWorkingTermsId",
                schema: "finance",
                table: "PartyWorkingTermsCommands",
                columns: new[] { "CompanyId", "PartyWorkingTermsId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Peşin müşteri kuralı: forward fix. A recorded working terms decision (or its
            // command record) would lose its meaning; the rollback refuses while any exists. An empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[PartyWorkingTerms]) OR EXISTS (SELECT 1 FROM [finance].[PartyWorkingTermsCommands])
                BEGIN
                    THROW 52654, 'Working terms records exist; AddPartyWorkingTerms is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PartyWorkingTermsCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PartyWorkingTerms",
                schema: "finance");

            migrationBuilder.DropColumn(
                name: "WorkingTermsBaseRevision",
                schema: "finance",
                table: "CreditLimitOpeningBatchLines");
        }
    }
}
