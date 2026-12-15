using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// FNS-D209 (E-35): the cash receipt (7) and cash payment (8) document number series beside the bank ones. Pure DDL up (the
    /// four identity checks admit 7 and 8); Down refuses (52588, used by no other migration) while a cash series format, counter,
    /// number or cancellation exists (forward fix). No format is seeded: each company records its own prefix.
    /// </summary>
    public partial class AddCashDocumentNumberSeries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberReservations_Identity",
                schema: "settings",
                table: "DocumentNumberReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberFormats_Identity",
                schema: "settings",
                table: "DocumentNumberFormats");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberCounters_Identity",
                schema: "settings",
                table: "DocumentNumberCounters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberCancellations_Identity",
                schema: "settings",
                table: "DocumentNumberCancellations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberReservations_Identity",
                schema: "settings",
                table: "DocumentNumberReservations",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6,7,8) AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [Year] = YEAR([BusinessDate]) AND [Sequence] > 0 AND [FormatVersion] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberFormats_Identity",
                schema: "settings",
                table: "DocumentNumberFormats",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6,7,8) AND [Version] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberCounters_Identity",
                schema: "settings",
                table: "DocumentNumberCounters",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6,7,8) AND [Year] BETWEEN 1 AND 9999 AND [LastSequence] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberCancellations_Identity",
                schema: "settings",
                table: "DocumentNumberCancellations",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6,7,8) AND [DocumentId] <> '00000000-0000-0000-0000-000000000000'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[DocumentNumberFormats] WHERE [Series] IN (7, 8))
                    OR EXISTS (SELECT 1 FROM [settings].[DocumentNumberCounters] WHERE [Series] IN (7, 8))
                    OR EXISTS (SELECT 1 FROM [settings].[DocumentNumberReservations] WHERE [Series] IN (7, 8))
                    OR EXISTS (SELECT 1 FROM [settings].[DocumentNumberCancellations] WHERE [Series] IN (7, 8))
                BEGIN
                    THROW 52588, 'A cash document number series is in use; AddCashDocumentNumberSeries is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberReservations_Identity",
                schema: "settings",
                table: "DocumentNumberReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberFormats_Identity",
                schema: "settings",
                table: "DocumentNumberFormats");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberCounters_Identity",
                schema: "settings",
                table: "DocumentNumberCounters");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SettingsDocumentNumberCancellations_Identity",
                schema: "settings",
                table: "DocumentNumberCancellations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberReservations_Identity",
                schema: "settings",
                table: "DocumentNumberReservations",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6) AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [Year] = YEAR([BusinessDate]) AND [Sequence] > 0 AND [FormatVersion] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberFormats_Identity",
                schema: "settings",
                table: "DocumentNumberFormats",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6) AND [Version] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberCounters_Identity",
                schema: "settings",
                table: "DocumentNumberCounters",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6) AND [Year] BETWEEN 1 AND 9999 AND [LastSequence] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SettingsDocumentNumberCancellations_Identity",
                schema: "settings",
                table: "DocumentNumberCancellations",
                sql: "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Series] IN (1,2,3,4,5,6) AND [DocumentId] <> '00000000-0000-0000-0000-000000000000'");
        }
    }
}
