using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseOrderLineApprovalPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurchaseOrderLineApprovalPolicies",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    DepartmentLimit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    InvestmentUpperLimit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SecondManagerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrderLineApprovalPolicies", x => new { x.CompanyId, x.Version });
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Enabled", "[Enabled] = 0 OR ([DepartmentLimit] IS NOT NULL AND [InvestmentUpperLimit] IS NOT NULL AND [SecondManagerUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PolicyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] > 0");
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Publication", "LEN(LTRIM(RTRIM([PublishedBy]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0 AND DATEPART(TZOFFSET,[PublishedAtUtc]) = 0");
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalPolicies_Values", "([DepartmentLimit] IS NULL OR [DepartmentLimit] >= 0) AND ([InvestmentUpperLimit] IS NULL OR [InvestmentUpperLimit] >= 0) AND ([SecondManagerUserId] IS NULL OR [SecondManagerUserId] <> '00000000-0000-0000-0000-000000000000')");
                });

            migrationBuilder.CreateTable(
                name: "PurchaseOrderLineApprovalDepartments",
                schema: "settings",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ResponsibleUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseOrderLineApprovalDepartments", x => new { x.CompanyId, x.Version, x.DepartmentId });
                    table.CheckConstraint("CK_PurchaseOrderLineApprovalDepartments_Department", "[DepartmentId] <> '00000000-0000-0000-0000-000000000000' AND LEN(LTRIM(RTRIM([Name]))) > 0 AND ([ResponsibleUserId] IS NULL OR [ResponsibleUserId] <> '00000000-0000-0000-0000-000000000000')");
                    table.ForeignKey(
                        name: "FK_PurchaseOrderLineApprovalDepartments_PurchaseOrderLineApprovalPolicies_CompanyId_Version",
                        columns: x => new { x.CompanyId, x.Version },
                        principalSchema: "settings",
                        principalTable: "PurchaseOrderLineApprovalPolicies",
                        principalColumns: new[] { "CompanyId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLineApprovalDepartments_CompanyId_Version_Name",
                schema: "settings",
                table: "PurchaseOrderLineApprovalDepartments",
                columns: new[] { "CompanyId", "Version", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLineApprovalPolicies_CompanyId_PolicyId",
                schema: "settings",
                table: "PurchaseOrderLineApprovalPolicies",
                columns: new[] { "CompanyId", "PolicyId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a published version is the rule recorded line decisions were taken under; an empty store rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [settings].[PurchaseOrderLineApprovalPolicies] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52669, 'A published purchase order line approval policy exists; AddPurchaseOrderLineApprovalPolicies is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PurchaseOrderLineApprovalDepartments",
                schema: "settings");

            migrationBuilder.DropTable(
                name: "PurchaseOrderLineApprovalPolicies",
                schema: "settings");
        }
    }
}
