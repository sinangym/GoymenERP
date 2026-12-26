using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLotTraces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LotTraceReservations",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LotId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LotTraceReservations", x => new { x.CompanyId, x.AcceptanceId });
                    table.CheckConstraint("CK_LotTraceReservations_Values", "ISJSON([RequestJson], OBJECT) = 1 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0 AND ([LinkedAtUtc] IS NULL OR [LinkedAtUtc] >= [RecordedAtUtc])");
                    table.ForeignKey(
                        name: "FK_LotTraceReservations_Lots_CompanyId_LotId",
                        columns: x => new { x.CompanyId, x.LotId },
                        principalSchema: "inventory",
                        principalTable: "Lots",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LotTraces",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LotId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    OriginCountryCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true),
                    DeclaredQuality = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TraceHold = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    HeldLabelIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsRelease = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LotTraces", x => new { x.CompanyId, x.LotId, x.Version });
                    table.CheckConstraint("CK_LotTraces_Values", "[Version] >= 1 AND ([OriginCountryCode] IS NULL OR [OriginCountryCode] COLLATE Latin1_General_100_BIN2 LIKE '[A-Z][A-Z]') AND ([DeclaredQuality] IS NULL OR LEN(LTRIM(RTRIM([DeclaredQuality]))) > 0) AND (([TraceHold] IS NULL AND (([OriginCountryCode] IS NULL AND [DeclaredQuality] IS NULL) OR ([OriginCountryCode] IS NOT NULL AND [DeclaredQuality] IS NOT NULL))) OR [TraceHold] = N'DocumentsPending' OR ([TraceHold] = N'QualityControlPending' AND [OriginCountryCode] IS NOT NULL AND [DeclaredQuality] IS NOT NULL)) AND ISJSON([HeldLabelIdsJson], ARRAY) = 1 AND ([TraceHold] IS NOT NULL OR [HeldLabelIdsJson] = N'[]') AND ([IsRelease] = 0 OR [TraceHold] IS NULL) AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND LEN([RecordedBy]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_LotTraces_Lots_CompanyId_LotId",
                        columns: x => new { x.CompanyId, x.LotId },
                        principalSchema: "inventory",
                        principalTable: "Lots",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LotTraceReservations_CompanyId_LotId",
                schema: "inventory",
                table: "LotTraceReservations",
                columns: new[] { "CompanyId", "LotId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[LotTraces]) OR EXISTS (SELECT 1 FROM [inventory].[LotTraceReservations])
                BEGIN
                    THROW 52789, 'The origin and declared quality of received lots are recorded; AddLotTraces is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "LotTraceReservations",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "LotTraces",
                schema: "inventory");
        }
    }
}
