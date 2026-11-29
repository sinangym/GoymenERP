using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireInactivePartyIbanEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[PartyIbans] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [IsActive] = 0 AND ([DeactivatedBy] IS NULL OR [DeactivationReason] IS NULL))
                BEGIN
                    THROW 52495, 'Inactive party IBAN evidence is incomplete; RequireInactivePartyIbanEvidence refuses without backfill.', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PartyIbans_State",
                schema: "counterparty",
                table: "PartyIbans");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PartyIbans_State",
                schema: "counterparty",
                table: "PartyIbans",
                sql: "([IsActive] = 1 AND [Version] = 1 AND [DeactivatedBy] IS NULL AND [DeactivatedAtUtc] IS NULL AND [DeactivationReason] IS NULL) OR ([IsActive] = 0 AND [Version] = 2 AND [DeactivatedBy] IS NOT NULL AND LEN([DeactivatedBy]) > 0 AND [DeactivatedAtUtc] IS NOT NULL AND [DeactivationReason] IS NOT NULL AND LEN([DeactivationReason]) > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [counterparty].[PartyIbans] WITH (UPDLOCK, HOLDLOCK) WHERE [IsActive] = 0)
                BEGIN
                    THROW 52496, 'Inactive party IBAN evidence must stay enforced; RequireInactivePartyIbanEvidence requires a forward fix.', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PartyIbans_State",
                schema: "counterparty",
                table: "PartyIbans");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PartyIbans_State",
                schema: "counterparty",
                table: "PartyIbans",
                sql: "([IsActive] = 1 AND [Version] = 1 AND [DeactivatedBy] IS NULL AND [DeactivatedAtUtc] IS NULL AND [DeactivationReason] IS NULL) OR ([IsActive] = 0 AND [Version] = 2 AND LEN([DeactivatedBy]) > 0 AND [DeactivatedAtUtc] IS NOT NULL AND LEN([DeactivationReason]) > 0)");
        }
    }
}
