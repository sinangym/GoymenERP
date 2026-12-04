using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// KIM-D79 (Sinan 2026-12-04, Issue #1189 7401837931): a Cari carries a VKN/TCKN or a foreign tax identity, never both.
    /// Up first refuses (THROW 52543) while a Cari already carries both: which one stays is a business correction made by
    /// hand, never chosen here. Down drops the check only; no stored value loses its meaning, so it rolls back freely.
    /// </summary>
    public partial class RequireSingleTaxIdentityKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[Parties]
                           WHERE [TaxIdentityNumber] IS NOT NULL AND [ForeignTaxCountryCode] IS NOT NULL)
                BEGIN
                    THROW 52543, 'A Cari carries both a VKN/TCKN and a foreign tax identity (KIM-D79); RequireSingleTaxIdentityKind is not applied until it is corrected.', 1;
                END;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Parties_SingleTaxIdentity",
                schema: "counterparty",
                table: "Parties",
                sql: "[TaxIdentityNumber] IS NULL OR [ForeignTaxCountryCode] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Parties_SingleTaxIdentity",
                schema: "counterparty",
                table: "Parties");
        }
    }
}
