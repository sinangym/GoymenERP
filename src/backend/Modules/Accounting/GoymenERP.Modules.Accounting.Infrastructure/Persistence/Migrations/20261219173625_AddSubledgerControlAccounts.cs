using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSubledgerControlAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubledgerControlAccounts",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubledgerKind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PendingIsActive = table.Column<bool>(type: "bit", nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedRequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubledgerControlAccounts", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_SubledgerControlAccounts_Approval", "(([PendingIsActive] IS NULL AND [RequestedByUserId] IS NULL AND [RequestedAtUtc] IS NULL) OR ([PendingIsActive] IS NOT NULL AND [PendingIsActive] <> [IsActive] AND [RequestedByUserId] IS NOT NULL AND [RequestedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [RequestedAtUtc] IS NOT NULL)) AND (([ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedRequestedByUserId] IS NULL AND [IsActive] = 0) OR ([ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedRequestedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ApprovedByUserId] <> [ApprovedRequestedByUserId]))");
                    table.CheckConstraint("CK_SubledgerControlAccounts_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [AccountId] <> '00000000-0000-0000-0000-000000000000' AND [CreatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [UpdatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND ([CurrencyId] IS NULL OR [CurrencyId] <> '00000000-0000-0000-0000-000000000000') AND LEN([AccountCode]) > 0 AND [Version] >= 1");
                    table.CheckConstraint("CK_SubledgerControlAccounts_Kind", "([SubledgerKind] IN (N'Bank', N'Cash') AND [ScopeId] IS NOT NULL AND [ScopeId] <> '00000000-0000-0000-0000-000000000000') OR ([SubledgerKind] IN (N'Party', N'Stock') AND [ScopeId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_SubledgerControlAccounts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_SubledgerControlAccounts_ActiveAccount",
                schema: "accounting",
                table: "SubledgerControlAccounts",
                columns: new[] { "CompanyId", "AccountId" },
                unique: true,
                filter: "[IsActive] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a stored control-account row is the company's reconciliation setup, its maker-checker
            // trace and its audit subject.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[SubledgerControlAccounts] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52671, 'Sub-ledger control accounts exist; AddSubledgerControlAccounts is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "SubledgerControlAccounts",
                schema: "accounting");
        }
    }
}
