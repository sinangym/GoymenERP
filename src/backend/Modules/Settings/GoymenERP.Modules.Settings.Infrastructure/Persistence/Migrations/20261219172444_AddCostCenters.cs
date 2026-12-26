using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCostCenters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CostCenters",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Level = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DepartmentKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ParentEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Code = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CostCenters", x => new { x.CompanyId, x.EntryId });
                    table.CheckConstraint("CK_SettingsCostCenters_Code", "LEN([Code]) BETWEEN 1 AND 32 AND [Code] NOT LIKE '%[^A-Z0-9._-]%' AND LEFT([Code], 1) LIKE '[A-Z0-9]'");
                    table.CheckConstraint("CK_SettingsCostCenters_Created", "LEN(LTRIM(RTRIM([CreatedBy]))) > 0");
                    table.CheckConstraint("CK_SettingsCostCenters_DepartmentKind", "([Level] = 'Department' AND [DepartmentKind] IS NOT NULL AND [DepartmentKind] IN ('Production','Warehouse','Sales','Purchasing','FinanceAccounting','Management','Maintenance')) OR ([Level] = 'Line' AND [DepartmentKind] IS NULL)");
                    table.CheckConstraint("CK_SettingsCostCenters_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EntryId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_SettingsCostCenters_Level", "[Level] IN ('Department','Line')");
                    table.CheckConstraint("CK_SettingsCostCenters_Parent", "([Level] = 'Department' AND [ParentEntryId] IS NULL) OR ([Level] = 'Line' AND [ParentEntryId] IS NOT NULL AND [ParentEntryId] <> [EntryId])");
                    table.ForeignKey(
                        name: "FK_CostCenters_CostCenters_CompanyId_ParentEntryId",
                        columns: x => new { x.CompanyId, x.ParentEntryId },
                        principalSchema: "settings",
                        principalTable: "CostCenters",
                        principalColumns: new[] { "CompanyId", "EntryId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CostCenterVersions",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CostCenterVersions", x => new { x.CompanyId, x.EntryId, x.Version });
                    table.CheckConstraint("CK_SettingsCostCenterVersions_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [EntryId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
                    table.CheckConstraint("CK_SettingsCostCenterVersions_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_SettingsCostCenterVersions_Recorded", "LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_CostCenterVersions_CostCenters_CompanyId_EntryId",
                        columns: x => new { x.CompanyId, x.EntryId },
                        principalSchema: "settings",
                        principalTable: "CostCenters",
                        principalColumns: new[] { "CompanyId", "EntryId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CostCenters_CompanyId_Code",
                schema: "settings",
                table: "CostCenters",
                columns: new[] { "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CostCenters_CompanyId_ParentEntryId",
                schema: "settings",
                table: "CostCenters",
                columns: new[] { "CompanyId", "ParentEntryId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[CostCenters])
                BEGIN
                    THROW 52610, 'Cost centers exist; AddCostCenters is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CostCenterVersions",
                schema: "settings");

            migrationBuilder.DropTable(
                name: "CostCenters",
                schema: "settings");
        }
    }
}
