using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// KIM-D114 (Sinan 2026-12-05): the Service role (flag 8) is removed; the roles are Customer (1), Supplier (2) and Tolling
    /// (4). KIM-D118: the Service flag is cleared and the account's Customer or Supplier role stays as it is. Up first refuses
    /// while an account (52546) or an opening batch line (52547) carries Service without Customer or Supplier, and the error
    /// lists them: their direction is Sinan's to give, never guessed here. Then one statement per table clears the flag (a
    /// cleared account gets a new version, so an editor holding the old one is refused; no audit event is written: a migration
    /// has no actor, as in AddCompanyPartyAccountPurchaseIntegrationCode) and the checks narrow to 0..7 and 1..7. Past audit
    /// payloads that name "Service" stay as they were written (history).
    /// Rollback: Down only widens the checks again; the cleared flag is not restored (forward fix).
    /// </summary>
    public partial class RemoveServicePartyRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // KIM-D118: a party with Service and no direction role stops the migration and is listed; nothing is changed.
            migrationBuilder.Sql("""
                DECLARE @accountCount int = (SELECT COUNT(*) FROM [counterparty].[CompanyPartyAccounts]
                                             WHERE ([Roles] & 8) <> 0 AND ([Roles] & 3) = 0);
                IF @accountCount > 0
                BEGIN
                    DECLARE @accounts nvarchar(max) = (
                        SELECT STRING_AGG(CONVERT(nvarchar(max), CONCAT(N'account ', [Id], N' (party ', [PartyId], N')')), N', ')
                               WITHIN GROUP (ORDER BY [Id])
                        FROM (SELECT TOP (15) [Id], [PartyId] FROM [counterparty].[CompanyPartyAccounts]
                              WHERE ([Roles] & 8) <> 0 AND ([Roles] & 3) = 0 ORDER BY [Id]) AS listed);
                    DECLARE @accountMessage nvarchar(2048) = LEFT(CONCAT(
                        N'Service role without Customer or Supplier (KIM-D118) on ', @accountCount, N' company party account(s): ',
                        @accounts, CASE WHEN @accountCount > 15 THEN N', ...' ELSE N'' END,
                        N'. RemoveServicePartyRole is not applied until each gets its direction role.'), 2048);
                    THROW 52546, @accountMessage, 1;
                END;

                DECLARE @lineCount int = (SELECT COUNT(*) FROM [counterparty].[OpeningBatchLines]
                                          WHERE ([Roles] & 8) <> 0 AND ([Roles] & 3) = 0);
                IF @lineCount > 0
                BEGIN
                    DECLARE @lines nvarchar(max) = (
                        SELECT STRING_AGG(CONVERT(nvarchar(max), CONCAT(N'batch ', [BatchId], N' line ', [LineNumber])), N', ')
                               WITHIN GROUP (ORDER BY [BatchId], [LineNumber])
                        FROM (SELECT TOP (15) [BatchId], [LineNumber] FROM [counterparty].[OpeningBatchLines]
                              WHERE ([Roles] & 8) <> 0 AND ([Roles] & 3) = 0 ORDER BY [BatchId], [LineNumber]) AS listed);
                    DECLARE @lineMessage nvarchar(2048) = LEFT(CONCAT(
                        N'Service role without Customer or Supplier (KIM-D118) on ', @lineCount, N' opening batch line(s): ',
                        @lines, CASE WHEN @lineCount > 15 THEN N', ...' ELSE N'' END,
                        N'. RemoveServicePartyRole is not applied until each gets its direction role.'), 2048);
                    THROW 52547, @lineMessage, 1;
                END;
                """);

            // KIM-D118: the Service flag goes; Customer, Supplier and Tolling stay as stored.
            migrationBuilder.Sql("""
                UPDATE [counterparty].[CompanyPartyAccounts]
                SET [Roles] = [Roles] & ~8,
                    [Version] = [Version] + 1,
                    [UpdatedAtUtc] = SYSUTCDATETIME()
                WHERE ([Roles] & 8) <> 0;

                UPDATE [counterparty].[OpeningBatchLines]
                SET [Roles] = [Roles] & ~8
                WHERE ([Roles] & 8) <> 0;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBatchLines_Identity",
                schema: "counterparty",
                table: "OpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyPartyAccounts_Roles",
                schema: "counterparty",
                table: "CompanyPartyAccounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBatchLines_Identity",
                schema: "counterparty",
                table: "OpeningBatchLines",
                sql: "[LineNumber] > 1 AND [GroupNumber] > 1 AND [GroupNumber] <= [LineNumber] AND [Action] IN (1, 2, 3) AND [PartyKind] IN (1, 2) AND [Roles] BETWEEN 1 AND 7 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [AccountId] <> '00000000-0000-0000-0000-000000000000'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyPartyAccounts_Roles",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                sql: "[Roles] BETWEEN 0 AND 7");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: the checks widen back to the former 0..15 and 1..15; no stored value loses its meaning, and the
            // Service flag cleared by Up is not restored.
            migrationBuilder.DropCheckConstraint(
                name: "CK_OpeningBatchLines_Identity",
                schema: "counterparty",
                table: "OpeningBatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CompanyPartyAccounts_Roles",
                schema: "counterparty",
                table: "CompanyPartyAccounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpeningBatchLines_Identity",
                schema: "counterparty",
                table: "OpeningBatchLines",
                sql: "[LineNumber] > 1 AND [GroupNumber] > 1 AND [GroupNumber] <= [LineNumber] AND [Action] IN (1, 2, 3) AND [PartyKind] IN (1, 2) AND [Roles] BETWEEN 1 AND 15 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [AccountId] <> '00000000-0000-0000-0000-000000000000'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CompanyPartyAccounts_Roles",
                schema: "counterparty",
                table: "CompanyPartyAccounts",
                sql: "[Roles] BETWEEN 0 AND 15");
        }
    }
}
