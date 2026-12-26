using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCashShipmentWeighingDifferenceCap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CashShipmentWeighingDifferenceCapVersions",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CapAmount = table.Column<decimal>(type: "decimal(28,8)", precision: 28, scale: 8, nullable: false),
                    CapAmountScale = table.Column<byte>(type: "tinyint", nullable: false),
                    SourceKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    DecisionReference = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashShipmentWeighingDifferenceCapVersions", x => new { x.CompanyId, x.Version });
                    table.CheckConstraint("CK_SettingsCashShipmentWeighingDifferenceCapVersions_Amount", "[CapAmount] > 0 AND [CapAmountScale] <= 8");
                    table.CheckConstraint("CK_SettingsCashShipmentWeighingDifferenceCapVersions_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
                    table.CheckConstraint("CK_SettingsCashShipmentWeighingDifferenceCapVersions_Recorded", "LEN(LTRIM(RTRIM([RecordedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.CheckConstraint("CK_SettingsCashShipmentWeighingDifferenceCapVersions_Source", "[SourceKind] IN ('CompiledBaselineV0','UserMaintained')");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Peşin müşteri kuralı: forward fix. A recorded cash shipment weighbridge
            // difference cap would be lost; the rollback refuses while any version exists. An empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[CashShipmentWeighingDifferenceCapVersions])
                BEGIN
                    THROW 52656, 'Cash shipment weighing difference cap versions exist; AddCashShipmentWeighingDifferenceCap is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CashShipmentWeighingDifferenceCapVersions",
                schema: "settings");
        }
    }
}
