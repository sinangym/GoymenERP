using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFixedAssetClassReferenceList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsReferenceListEntries_Kind",
                schema: "settings",
                table: "ReferenceListEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsReferenceListEntries_Kind",
                schema: "settings",
                table: "ReferenceListEntries",
                sql: "[Kind] IN ('ExpenseType','ServiceType','PaintColor','ScrapKind','FixedAssetClass')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[ReferenceListEntries] WHERE [Kind] = 'FixedAssetClass')
                BEGIN
                    THROW 52611, 'Fixed asset class entries exist; AddFixedAssetClassReferenceList is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsReferenceListEntries_Kind",
                schema: "settings",
                table: "ReferenceListEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsReferenceListEntries_Kind",
                schema: "settings",
                table: "ReferenceListEntries",
                sql: "[Kind] IN ('ExpenseType','ServiceType','PaintColor','ScrapKind')");
        }
    }
}
