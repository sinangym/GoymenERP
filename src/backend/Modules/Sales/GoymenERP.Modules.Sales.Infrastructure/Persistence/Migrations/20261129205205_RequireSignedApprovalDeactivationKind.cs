using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireSignedApprovalDeactivationKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL CHECK accepts UNKNOWN. Refuse existing passive rows with no kind before touching the retained constraint;
            // historical evidence is never inferred, rewritten, deleted or silently repaired by this forward fix.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[OrderSignedApprovals] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [State] = 2 AND [DeactivationKind] IS NULL)
                BEGIN
                    THROW 52385, 'A passive signed approval has no retained deactivation kind; explicit history remediation is required.', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderSignedApprovals_State",
                schema: "sales",
                table: "OrderSignedApprovals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderSignedApprovals_State",
                schema: "sales",
                table: "OrderSignedApprovals",
                sql: "([State] = 1 AND [Version] = 1 AND [DeactivationKind] IS NULL AND [DeactivatedBy] IS NULL AND [DeactivatedAtUtc] IS NULL AND [DeactivationReason] IS NULL AND [SupersededById] IS NULL) OR ([State] = 2 AND [Version] = 2 AND [DeactivationKind] IS NOT NULL AND [DeactivatedBy] IS NOT NULL AND LEN([DeactivatedBy]) > 0 AND [DeactivatedAtUtc] IS NOT NULL AND (([DeactivationKind] = 1 AND [DeactivationReason] IS NOT NULL AND LEN([DeactivationReason]) > 0 AND [SupersededById] IS NULL) OR ([DeactivationKind] = 2 AND [DeactivationReason] IS NULL AND [SupersededById] IS NOT NULL AND [SupersededById] <> [Id])))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderSignedApprovals_State",
                schema: "sales",
                table: "OrderSignedApprovals");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderSignedApprovals_State",
                schema: "sales",
                table: "OrderSignedApprovals",
                sql: "([State] = 1 AND [Version] = 1 AND [DeactivationKind] IS NULL AND [DeactivatedBy] IS NULL AND [DeactivatedAtUtc] IS NULL AND [DeactivationReason] IS NULL AND [SupersededById] IS NULL) OR ([State] = 2 AND [Version] = 2 AND [DeactivatedBy] IS NOT NULL AND LEN([DeactivatedBy]) > 0 AND [DeactivatedAtUtc] IS NOT NULL AND (([DeactivationKind] = 1 AND [DeactivationReason] IS NOT NULL AND LEN([DeactivationReason]) > 0 AND [SupersededById] IS NULL) OR ([DeactivationKind] = 2 AND [DeactivationReason] IS NULL AND [SupersededById] IS NOT NULL AND [SupersededById] <> [Id])))");
        }
    }
}
