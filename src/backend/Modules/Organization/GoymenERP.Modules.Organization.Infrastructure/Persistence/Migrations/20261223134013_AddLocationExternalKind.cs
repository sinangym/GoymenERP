using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLocationExternalKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalKind",
                schema: "organization",
                table: "Locations",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LocationExternalKindChanges",
                schema: "organization",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationVersion = table.Column<long>(type: "bigint", nullable: false),
                    PreviousKind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ChangedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocationExternalKindChanges", x => new { x.CompanyId, x.LocationId, x.LocationVersion });
                    table.CheckConstraint("CK_LocationExternalKindChanges_Change", "[LocationVersion] > 0 AND [Kind] IN ('Subcontractor', 'Storage') AND ([PreviousKind] IS NULL OR ([PreviousKind] IN ('Subcontractor', 'Storage') AND [PreviousKind] <> [Kind])) AND LEN(LTRIM(RTRIM([ChangedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_LocationExternalKindChanges_Locations_CompanyId_LocationId",
                        columns: x => new { x.CompanyId, x.LocationId },
                        principalSchema: "organization",
                        principalTable: "Locations",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Locations_ExternalKind",
                schema: "organization",
                table: "Locations",
                sql: "[ExternalKind] IS NULL OR ([IsExternal] = 1 AND [ExternalKind] IN ('Subcontractor', 'Storage'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [organization].[LocationExternalKindChanges])
                    OR EXISTS (SELECT 1 FROM [organization].[Locations] WHERE [ExternalKind] IS NOT NULL)
                BEGIN
                    THROW 52717, 'The kind of an external warehouse has been chosen; AddLocationExternalKind is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "LocationExternalKindChanges",
                schema: "organization");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Locations_ExternalKind",
                schema: "organization",
                table: "Locations");

            migrationBuilder.DropColumn(
                name: "ExternalKind",
                schema: "organization",
                table: "Locations");
        }
    }
}
