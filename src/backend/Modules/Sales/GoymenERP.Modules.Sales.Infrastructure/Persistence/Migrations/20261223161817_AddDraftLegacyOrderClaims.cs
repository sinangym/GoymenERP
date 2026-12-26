using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDraftLegacyOrderClaims : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LegacyOrderNo",
                schema: "sales",
                table: "Drafts",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Drafts_LegacyOrderNo",
                schema: "sales",
                table: "Drafts",
                sql: "[LegacyOrderNo] IS NULL OR LEN([LegacyOrderNo]) > 0");

            migrationBuilder.CreateTable(
                name: "DraftLegacyLineClaims",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LegacyOrderNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LegacyLineNo = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    ClaimedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DraftLegacyLineClaims", x => new { x.CompanyId, x.DraftId, x.LineId });
                    table.CheckConstraint("CK_DraftLegacyLineClaims_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND LEN([LegacyOrderNo]) > 0 AND LEN([LegacyLineNo]) > 0");
                    table.ForeignKey(
                        name: "FK_DraftLegacyLineClaims_Drafts_CompanyId_DraftId",
                        columns: x => new { x.CompanyId, x.DraftId },
                        principalSchema: "sales",
                        principalTable: "Drafts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_DraftLegacyLineClaims_Active",
                schema: "sales",
                table: "DraftLegacyLineClaims",
                columns: new[] { "CompanyId", "LegacyOrderNo", "LegacyLineNo" },
                unique: true,
                filter: "[IsActive] = 1");

            // YOL-D259: a claim is never deleted and never changed, except the cancellation's release (IsActive 1 → 0, nothing else).
            migrationBuilder.Sql("""
                CREATE TRIGGER [sales].[TR_DraftLegacyLineClaims_RejectMutation]
                ON [sales].[DraftLegacyLineClaims]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted)
                        OR EXISTS (
                            SELECT 1 FROM deleted d
                            LEFT JOIN inserted i ON i.[CompanyId] = d.[CompanyId] AND i.[DraftId] = d.[DraftId] AND i.[LineId] = d.[LineId]
                            WHERE i.[LineId] IS NULL OR d.[IsActive] <> 1 OR i.[IsActive] <> 0
                                OR i.[LegacyOrderNo] <> d.[LegacyOrderNo] OR i.[LegacyLineNo] <> d.[LegacyLineNo]
                                OR i.[ClaimedAtUtc] <> d.[ClaimedAtUtc])
                    BEGIN
                        THROW 52731, 'Sales legacy order line claims are append-only; only a cancellation releases one (YOL-D259).', 1;
                    END;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[DraftLegacyLineClaims])
                    OR EXISTS (SELECT 1 FROM [sales].[Drafts] WHERE [LegacyOrderNo] IS NOT NULL)
                BEGIN
                    THROW 52731, 'Sales orders carry old order numbers; AddDraftLegacyOrderClaims is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [sales].[TR_DraftLegacyLineClaims_RejectMutation];");

            migrationBuilder.DropTable(
                name: "DraftLegacyLineClaims",
                schema: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Drafts_LegacyOrderNo",
                schema: "sales",
                table: "Drafts");

            migrationBuilder.DropColumn(
                name: "LegacyOrderNo",
                schema: "sales",
                table: "Drafts");
        }
    }
}
