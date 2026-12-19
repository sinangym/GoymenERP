using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Printing.Infrastructure.Persistence.Migrations;

/// <summary>
/// AG-112: the print module's first schema — print jobs (one automatic job per company + trigger + document by the
/// filtered unique index <c>UX_PrintJobs_AutomaticTrigger</c>; at most one OPEN job per document by
/// <c>UX_PrintJobs_OpenPerDocument</c> (Sinan R8 (5)); reprints carry the job they repeat and a reason; a manual first print
/// carries a reason; a stopped queued job is Cancelled (R8 (4))), the
/// append-only job history (baskı geçmişi) and the ADR-011 command attempts. All are tenant tables keyed company-first;
/// companies are Organization's, referenced by key only, so this runs after Organization's migrations. Hand-written like
/// <c>InitialDocuments</c> (no <c>dotnet-ef</c> in the authoring environment): it must be compared with a generated one
/// before the train pins it. <c>Down</c> refuses (<c>THROW 52701</c>) while any print job exists — the print history is
/// an audit fact and is not dropped silently (forward fix). An empty schema rolls back freely.
/// </summary>
[DbContext(typeof(PrintingDbContext))]
[Migration("20261220090000_InitialPrinting")]
public sealed class InitialPrinting : Migration
{
    private const string NotEmptyGuid = "'00000000-0000-0000-0000-000000000000'";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "printing");

        migrationBuilder.CreateTable(
            name: "PrintJobs",
            schema: "printing",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Number = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                Origin = table.Column<int>(type: "int", nullable: false),
                Trigger = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                TriggerKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                SourceKind = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SourceVersion = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DocumentVersion = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                ContentMode = table.Column<int>(type: "int", nullable: false),
                Copies = table.Column<int>(type: "int", nullable: false),
                PrinterKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                AttemptCount = table.Column<int>(type: "int", nullable: false),
                DispatchClaimedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                FailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                ReprintOfJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ReprintReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                RequestedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                RequestedByType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                QueuedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                SentAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                PrintedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                FailedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancelledAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                CausationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PrintJobs", x => x.Id);
                table.UniqueConstraint("AK_PrintJobs_CompanyId_Id", x => new { x.CompanyId, x.Id });
                table.CheckConstraint("CK_PrintJobs_Content", "[ContentMode] = 1 AND [Copies] = 1");
                table.CheckConstraint("CK_PrintJobs_Identity", "[Id] <> " + NotEmptyGuid + " AND [CompanyId] <> " + NotEmptyGuid
                    + " AND [DocumentId] <> " + NotEmptyGuid + " AND [SourceId] <> " + NotEmptyGuid
                    + " AND LEN([Trigger]) > 0 AND LEN([SourceKind]) > 0 AND LEN([SourceVersion]) > 0 AND LEN([DocumentVersion]) > 0"
                    + " AND LEN([RequestedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [Version] >= 1 AND [AttemptCount] >= 0");
                table.CheckConstraint("CK_PrintJobs_Origin",
                    "([Origin] = 1 AND [TriggerKey] IS NOT NULL AND LEN([TriggerKey]) = 64 AND [ReprintOfJobId] IS NULL AND [ReprintReason] IS NULL) "
                    + "OR ([Origin] = 2 AND [TriggerKey] IS NULL AND [ReprintOfJobId] IS NOT NULL AND LEN([ReprintReason]) >= 3) "
                    + "OR ([Origin] = 3 AND [TriggerKey] IS NULL AND [ReprintOfJobId] IS NULL AND LEN([ReprintReason]) >= 3)");
                table.CheckConstraint("CK_PrintJobs_RequestedByType", "[RequestedByType] IN ('User', 'System')");
                table.CheckConstraint("CK_PrintJobs_Status", "[Status] IN (1, 2, 3, 4, 5)");
                table.CheckConstraint("CK_PrintJobs_StatusFacts",
                    "([Status] <> 2 OR [SentAtUtc] IS NOT NULL) AND ([Status] <> 3 OR ([SentAtUtc] IS NOT NULL AND [PrintedAtUtc] IS NOT NULL)) "
                    + "AND ([Status] <> 4 OR ([FailedAtUtc] IS NOT NULL AND [FailureCode] IS NOT NULL)) "
                    + "AND ([Status] <> 5 OR ([CancelledAtUtc] IS NOT NULL AND [FailureCode] IS NOT NULL AND [SentAtUtc] IS NULL))");
                table.ForeignKey(
                    name: "FK_PrintJobs_Companies_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "organization",
                    principalTable: "Companies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PrintJobs_PrintJobs_CompanyId_ReprintOfJobId",
                    columns: x => new { x.CompanyId, x.ReprintOfJobId },
                    principalSchema: "printing",
                    principalTable: "PrintJobs",
                    principalColumns: new[] { "CompanyId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PrintCommands",
            schema: "printing",
            columns: table => new
            {
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Command = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false, collation: "Latin1_General_100_BIN2"),
                KeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PrintCommands", x => new { x.CompanyId, x.Command, x.KeyHash });
                table.CheckConstraint("CK_PrintCommands_Identity", "[CompanyId] <> " + NotEmptyGuid
                    + " AND LEN([Command]) > 0 AND LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([ResultJson]) > 0");
                table.ForeignKey(
                    name: "FK_PrintCommands_Companies_CompanyId",
                    column: x => x.CompanyId,
                    principalSchema: "organization",
                    principalTable: "Companies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PrintJobEvents",
            schema: "printing",
            columns: table => new
            {
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Sequence = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<int>(type: "int", nullable: false),
                StatusAfter = table.Column<int>(type: "int", nullable: false),
                ActorType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                AtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PrintJobEvents", x => new { x.CompanyId, x.JobId, x.Sequence });
                table.CheckConstraint("CK_PrintJobEvents_Kind", "[Kind] IN (1, 2, 3, 4, 5, 6, 7, 8) AND [StatusAfter] IN (1, 2, 3, 4, 5)");
                table.CheckConstraint("CK_PrintJobEvents_Text",
                    "[Sequence] >= 1 AND LEN([ActorType]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
                table.ForeignKey(
                    name: "FK_PrintJobEvents_PrintJobs_CompanyId_JobId",
                    columns: x => new { x.CompanyId, x.JobId },
                    principalSchema: "printing",
                    principalTable: "PrintJobs",
                    principalColumns: new[] { "CompanyId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "UX_PrintJobs_AutomaticTrigger",
            schema: "printing",
            table: "PrintJobs",
            columns: new[] { "CompanyId", "TriggerKey" },
            unique: true,
            filter: "[TriggerKey] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_PrintJobs_OpenPerDocument",
            schema: "printing",
            table: "PrintJobs",
            columns: new[] { "CompanyId", "DocumentId" },
            unique: true,
            filter: "[Status] IN (1, 2)");

        migrationBuilder.CreateIndex(
            name: "IX_PrintJobs_CompanyId_Number",
            schema: "printing",
            table: "PrintJobs",
            columns: new[] { "CompanyId", "Number" });

        migrationBuilder.CreateIndex(
            name: "IX_PrintJobs_CompanyId_Status_Number",
            schema: "printing",
            table: "PrintJobs",
            columns: new[] { "CompanyId", "Status", "Number" });

        migrationBuilder.CreateIndex(
            name: "IX_PrintJobs_CompanyId_DocumentId",
            schema: "printing",
            table: "PrintJobs",
            columns: new[] { "CompanyId", "DocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_PrintJobs_CompanyId_ReprintOfJobId",
            schema: "printing",
            table: "PrintJobs",
            columns: new[] { "CompanyId", "ReprintOfJobId" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Forward fix: the print queue and its history are audit facts; an existing job is never dropped silently.
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM [printing].[PrintJobs])
                THROW 52701, 'Print jobs exist; InitialPrinting is not rolled back (forward fix).', 1;
            """);

        migrationBuilder.DropTable(name: "PrintJobEvents", schema: "printing");
        migrationBuilder.DropTable(name: "PrintCommands", schema: "printing");
        migrationBuilder.DropTable(name: "PrintJobs", schema: "printing");
    }
}
