using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// E-35 / FNS-D211: the rejection of a recorded cash receipt, written with its own reversal by the one rejecting person
    /// (never the recorder). Pure DDL up. The Down refuses (52589) while any rejection exists (forward fix).
    /// </summary>
    public partial class AddCashReceiptRejections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReceiptRejections",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReversalSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RejectedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RejectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptRejections", x => x.Id);
                    table.CheckConstraint("CK_ReceiptRejections_Shape", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalSourceId] <> '00000000-0000-0000-0000-000000000000' AND [ReversalSourceId] <> '00000000-0000-0000-0000-000000000000' AND [ReversalSourceId] <> [OriginalSourceId] AND LEN([Reason]) > 0 AND LEN([RecordedBy]) > 0 AND LEN([RejectedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2");
                    table.ForeignKey(
                        name: "FK_ReceiptRejections_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceiptRejections_ReceiptDrafts_CompanyId_OriginalSourceId",
                        columns: x => new { x.CompanyId, x.OriginalSourceId },
                        principalSchema: "finance",
                        principalTable: "ReceiptDrafts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceiptRejections_ReceiptDrafts_CompanyId_ReversalSourceId",
                        columns: x => new { x.CompanyId, x.ReversalSourceId },
                        principalSchema: "finance",
                        principalTable: "ReceiptDrafts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_ReceiptRejections_Original",
                schema: "finance",
                table: "ReceiptRejections",
                columns: new[] { "CompanyId", "OriginalSourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ReceiptRejections_Reversal",
                schema: "finance",
                table: "ReceiptRejections",
                columns: new[] { "CompanyId", "ReversalSourceId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[ReceiptRejections])
                BEGIN
                    THROW 52589, 'A cash receipt rejection exists; AddCashReceiptRejections is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "ReceiptRejections",
                schema: "finance");
        }
    }
}
