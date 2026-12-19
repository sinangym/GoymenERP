using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReferenceListEntryPurpose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Purpose",
                schema: "settings",
                table: "ReferenceListEntries",
                type: "varchar(32)",
                unicode: false,
                maxLength: 32,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateIndex(
                name: "UX_SettingsReferenceListEntries_Purpose",
                schema: "settings",
                table: "ReferenceListEntries",
                columns: new[] { "CompanyId", "Kind", "Purpose" },
                unique: true,
                filter: "[Purpose] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsReferenceListEntries_Purpose",
                schema: "settings",
                table: "ReferenceListEntries",
                sql: "[Purpose] IS NULL OR ([Kind] = 'ExpenseType' AND [Purpose] IN ('CardStatementPayment'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // FNS-D201 (E-42) forward-fix: the marked card statement payment expense type decides which expense payments pay a
            // company card statement; dropping the mark loses that, so the Down refuses while any entry carries a purpose.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[ReferenceListEntries] WHERE [Purpose] IS NOT NULL)
                BEGIN
                    THROW 52593, 'A reference list entry carries a reserved purpose; AddReferenceListEntryPurpose is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "UX_SettingsReferenceListEntries_Purpose",
                schema: "settings",
                table: "ReferenceListEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsReferenceListEntries_Purpose",
                schema: "settings",
                table: "ReferenceListEntries");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "settings",
                table: "ReferenceListEntries");
        }
    }
}
