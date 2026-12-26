using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <summary>KIM-D63: a cari may be opened as a draft; every stored cari is a regular (not draft) cari.</summary>
    public partial class AddPartyDraftLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDraft",
                schema: "counterparty",
                table: "Parties",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[Parties] WITH (UPDLOCK, HOLDLOCK) WHERE [IsDraft] = 1)
                BEGIN
                    THROW 52799, 'Draft cari evidence exists; AddPartyDraftLifecycle is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropColumn(
                name: "IsDraft",
                schema: "counterparty",
                table: "Parties");
        }
    }
}
