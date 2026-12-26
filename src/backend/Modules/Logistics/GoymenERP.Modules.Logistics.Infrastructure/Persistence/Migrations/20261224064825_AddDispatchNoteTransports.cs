using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDispatchNoteTransports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DispatchNoteTransports",
                schema: "logistics",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstructionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DispatchNoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    VehiclePlate = table.Column<string>(type: "varchar(15)", unicode: false, maxLength: 15, nullable: true),
                    TrailerPlate = table.Column<string>(type: "varchar(15)", unicode: false, maxLength: 15, nullable: true),
                    CarrierName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DriverName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DriverPhone = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true),
                    DriverNationalId = table.Column<string>(type: "varchar(11)", unicode: false, maxLength: 11, nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DispatchNoteTransports", x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId, x.Version });
                    table.CheckConstraint("CK_DispatchNoteTransports_Content", "[VehiclePlate] IS NOT NULL OR [TrailerPlate] IS NOT NULL OR [CarrierName] IS NOT NULL OR [DriverName] IS NOT NULL OR [DriverPhone] IS NOT NULL OR [DriverNationalId] IS NOT NULL");
                    table.CheckConstraint("CK_DispatchNoteTransports_Identity", "[Version] >= 1 AND LEN([RecordedBy]) > 0 AND ([DriverNationalId] IS NULL OR (LEN([DriverNationalId]) = 11 AND [DriverNationalId] NOT LIKE '%[^0-9]%'))");
                    table.ForeignKey(
                        name: "FK_DispatchNoteTransports_DispatchNotes_CompanyId_InstructionId_DispatchNoteId",
                        columns: x => new { x.CompanyId, x.InstructionId, x.DispatchNoteId },
                        principalSchema: "logistics",
                        principalTable: "DispatchNotes",
                        principalColumns: new[] { "CompanyId", "InstructionId", "DispatchNoteId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_DispatchNoteTransports_Key",
                schema: "logistics",
                table: "DispatchNoteTransports",
                columns: new[] { "CompanyId", "KeyHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [logistics].[DispatchNoteTransports] WITH (UPDLOCK, HOLDLOCK))
                BEGIN THROW 52779, 'Dispatch note transport records exist; AddDispatchNoteTransports is not rolled back (forward fix).', 1; END;
                """);

            migrationBuilder.DropTable(
                name: "DispatchNoteTransports",
                schema: "logistics");
        }
    }
}
