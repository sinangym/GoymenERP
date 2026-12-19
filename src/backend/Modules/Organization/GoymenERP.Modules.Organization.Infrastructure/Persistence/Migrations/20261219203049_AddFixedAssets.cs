using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFixedAssets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FixedAssets",
                schema: "organization",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FixedAssets", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_FixedAssets_Created", "LEN(LTRIM(RTRIM([CreatedBy]))) > 0");
                    table.CheckConstraint("CK_FixedAssets_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_FixedAssets_Number", "[Sequence] BETWEEN 1 AND 999999 AND LEN([Number]) = 10 AND LEFT([Number], 4) = 'DMB-' AND RIGHT([Number], 6) NOT LIKE '%[^0-9]%' AND TRY_CAST(RIGHT([Number], 6) AS int) = [Sequence]");
                });

            migrationBuilder.CreateTable(
                name: "FixedAssetVersions",
                schema: "organization",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FixedAssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClassId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Custodian = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SerialNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MikroCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AcquiredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    AcquisitionAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    AcquisitionCurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AcquisitionCurrencyCode = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true, collation: "Latin1_General_100_BIN2"),
                    MoneyProfileId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MoneyProfileVersion = table.Column<long>(type: "bigint", nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FixedAssetVersions", x => new { x.CompanyId, x.FixedAssetId, x.Version });
                    table.CheckConstraint("CK_FixedAssetVersions_Acquisition", "([AcquisitionAmountText] IS NULL AND [AcquisitionCurrencyId] IS NULL AND [AcquisitionCurrencyCode] IS NULL AND [MoneyProfileId] IS NULL AND [MoneyProfileVersion] IS NULL) OR ([AcquisitionAmountText] IS NOT NULL AND [AcquisitionCurrencyId] IS NOT NULL AND [AcquisitionCurrencyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([AcquisitionCurrencyCode]) = 3 AND [MoneyProfileId] IS NOT NULL AND [MoneyProfileVersion] > 0 AND [AcquiredOn] IS NOT NULL AND LEN([AcquisitionAmountText]) BETWEEN 1 AND 64 AND [AcquisitionAmountText] NOT LIKE '%[^0-9.]%' AND LEFT([AcquisitionAmountText], 1) <> '.' AND RIGHT([AcquisitionAmountText], 1) <> '.' AND LEN([AcquisitionAmountText]) - LEN(REPLACE([AcquisitionAmountText], '.', '')) <= 1 AND [AcquisitionAmountText] LIKE '%[1-9]%')");
                    table.CheckConstraint("CK_FixedAssetVersions_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [FixedAssetId] <> '00000000-0000-0000-0000-000000000000' AND [LocationId] <> '00000000-0000-0000-0000-000000000000' AND ([ClassId] IS NULL OR [ClassId] <> '00000000-0000-0000-0000-000000000000') AND [Version] > 0");
                    table.CheckConstraint("CK_FixedAssetVersions_Name", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_FixedAssetVersions_Optional", "([Custodian] IS NULL OR LEN(LTRIM(RTRIM([Custodian]))) > 0) AND ([SerialNumber] IS NULL OR LEN(LTRIM(RTRIM([SerialNumber]))) > 0) AND ([MikroCode] IS NULL OR LEN(LTRIM(RTRIM([MikroCode]))) > 0)");
                    table.CheckConstraint("CK_FixedAssetVersions_Recorded", "LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.CheckConstraint("CK_FixedAssetVersions_Status", "[Status] IN ('InUse','Faulty','Disposed')");
                    table.ForeignKey(
                        name: "FK_FixedAssetVersions_FixedAssets_CompanyId_FixedAssetId",
                        columns: x => new { x.CompanyId, x.FixedAssetId },
                        principalSchema: "organization",
                        principalTable: "FixedAssets",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FixedAssetVersions_Locations_CompanyId_LocationId",
                        columns: x => new { x.CompanyId, x.LocationId },
                        principalSchema: "organization",
                        principalTable: "Locations",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FixedAssets_CompanyId_Number",
                schema: "organization",
                table: "FixedAssets",
                columns: new[] { "CompanyId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FixedAssets_CompanyId_Sequence",
                schema: "organization",
                table: "FixedAssets",
                columns: new[] { "CompanyId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FixedAssetVersions_CompanyId_LocationId",
                schema: "organization",
                table: "FixedAssetVersions",
                columns: new[] { "CompanyId", "LocationId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [organization].[FixedAssets])
                BEGIN
                    THROW 52612, 'Fixed asset cards exist; AddFixedAssets is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "FixedAssetVersions",
                schema: "organization");

            migrationBuilder.DropTable(
                name: "FixedAssets",
                schema: "organization");
        }
    }
}
