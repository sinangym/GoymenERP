using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// AG-046: the account's responsible person, additive and empty for every existing account. Rollback: Down refuses
    /// (52641) while any person is recorded, so after an assignment the way back is a forward fix.
    /// </summary>
    public partial class AddCompanyPartyAccountResponsibleUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ResponsibleUserId",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanyPartyAccounts_ResponsibleUserId",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                columns: new[] { "CompanyId", "ResponsibleUserId" },
                filter: "[ResponsibleUserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[CompanyPartyAccounts] WHERE [ResponsibleUserId] IS NOT NULL)
                BEGIN
                    THROW 52641, 'A company party account holds a responsible user; AddCompanyPartyAccountResponsibleUser is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropIndex(
                name: "IX_CompanyPartyAccounts_ResponsibleUserId",
                schema: "counterparty",
                table: "CompanyPartyAccounts");

            migrationBuilder.DropColumn(
                name: "ResponsibleUserId",
                schema: "counterparty",
                table: "CompanyPartyAccounts");
        }
    }
}
