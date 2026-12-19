using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMikroExport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MikroExportBatches",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContractVersion = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CanonicalJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CanonicalSha256 = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EntryCount = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MikroExportBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_MikroExportBatches_Record", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [CreatedBy] <> '00000000-0000-0000-0000-000000000000' AND ISJSON([CanonicalJson]) = 1 AND LEN([CanonicalSha256]) = 64 AND [EntryCount] >= 1 AND LEN([ContractVersion]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_MikroExportBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MikroExportOwners",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Owner = table.Column<int>(type: "int", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MikroExportOwners", x => new { x.CompanyId, x.SourceKind });
                    table.CheckConstraint("CK_MikroExportOwners_Record", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([SourceKind]) > 0 AND [Owner] IN (1,2) AND [Version] >= 1 AND [UpdatedBy] <> '00000000-0000-0000-0000-000000000000' AND LEN([Reason]) > 0");
                    table.ForeignKey(
                        name: "FK_MikroExportOwners_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MikroExportRows",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JournalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    JournalKind = table.Column<int>(type: "int", nullable: false),
                    LinkedJournalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AccountingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    QueueReason = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MikroVoucherNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    RejectionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MikroExportRows", x => new { x.CompanyId, x.JournalId });
                    table.CheckConstraint("CK_MikroExportRows_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [JournalId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND [UpdatedBy] <> '00000000-0000-0000-0000-000000000000' AND (([JournalKind] = 1 AND [LinkedJournalId] IS NULL) OR ([JournalKind] IN (2,3) AND [LinkedJournalId] IS NOT NULL)) AND ([SourceKind] IS NOT NULL OR [Status] = 5) AND ([SourceKind] IS NULL OR LEN([SourceKind]) > 0) AND ([MikroVoucherNo] IS NULL OR LEN([MikroVoucherNo]) > 0) AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0)");
                    table.CheckConstraint("CK_MikroExportRows_State", "([Status] = 1 AND [QueueReason] IS NULL AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 5 AND [QueueReason] IN (N'source_kind_unclassified', N'owner_undefined', N'owner_is_mikro', N'owner_not_effective', N'account_plan_missing', N'account_unmapped', N'counterparty_code_missing') AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 2 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR ([Status] = 3 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NOT NULL AND [RejectionReason] IS NULL) OR ([Status] = 4 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_MikroExportRows_Journals_CompanyId_JournalId",
                        columns: x => new { x.CompanyId, x.JournalId },
                        principalSchema: "accounting",
                        principalTable: "Journals",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MikroExportRows_MikroExportBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "accounting",
                        principalTable: "MikroExportBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MikroExportRows_CompanyId_BatchId",
                schema: "accounting",
                table: "MikroExportRows",
                columns: new[] { "CompanyId", "BatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_MikroExportRows_CompanyId_Status_AccountingDate",
                schema: "accounting",
                table: "MikroExportRows",
                columns: new[] { "CompanyId", "Status", "AccountingDate" });

            migrationBuilder.CreateIndex(
                name: "UX_MikroExportRows_MikroVoucherNo",
                schema: "accounting",
                table: "MikroExportRows",
                columns: new[] { "CompanyId", "MikroVoucherNo" },
                unique: true,
                filter: "[MikroVoucherNo] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[MikroExportRows] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[MikroExportBatches] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[MikroExportOwners] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52672, 'Mikro export rows, batches or owners exist; AddMikroExport is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "MikroExportOwners",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "MikroExportRows",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "MikroExportBatches",
                schema: "accounting");
        }
    }
}
