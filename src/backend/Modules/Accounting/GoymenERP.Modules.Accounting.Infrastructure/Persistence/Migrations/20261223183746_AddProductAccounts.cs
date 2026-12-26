using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.AddColumn<Guid>(
                name: "ProductFamilyId",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccountPostingMarks",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsClosed = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ProposedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountPostingMarks", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_AccountPostingMarks_Decision", "([Status] = 1 AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL) OR ([Status] IN (2, 3, 4) AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedByUserId] <> [ProposedByUserId])");
                    table.CheckConstraint("CK_AccountPostingMarks_Mark", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AccountId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND LEN([Reason]) > 0 AND LEN([AccountCode]) > 0");
                    table.ForeignKey(
                        name: "FK_AccountPostingMarks_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductAccountRules",
                schema: "accounting",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BranchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Effect = table.Column<int>(type: "int", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AccountCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ProposedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductAccountRules", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_ProductAccountRules_Decision", "([Status] = 1 AND [DecidedByUserId] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL) OR ([Status] IN (2, 3, 4) AND [DecidedByUserId] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedByUserId] <> [ProposedByUserId])");
                    table.CheckConstraint("CK_ProductAccountRules_Rule", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 AND LEN([Reason]) > 0 AND [Role] IN (N'150', N'151', N'152', N'153') AND ([LocationId] IS NULL OR [BranchId] IS NULL) AND (([Effect] = 1 AND [AccountId] IS NOT NULL AND [AccountCode] IS NOT NULL) OR ([Effect] IN (2, 3) AND [AccountId] IS NULL AND [AccountCode] IS NULL))");
                    table.ForeignKey(
                        name: "FK_ProductAccountRules_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                columns: new[] { "CompanyId", "MappingVersion", "Purpose", "MappingKey", "ItemType", "LinePurpose", "IsExport", "VatRateCode", "TreasuryAccountId", "ExpenseItemId", "CostCenterDepartmentId", "ProductFamilyId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance') OR ([Purpose] = N'party-advance' AND [MappingKey] IN (N'customer-advance', N'supplier-advance', N'customer-receivable', N'supplier-payable')) OR ([Purpose] = N'rejected-expense' AND [MappingKey] = N'rejected-expense-receivable') OR ([Purpose] = N'weighing-difference' AND [MappingKey] IN (N'weighing-difference-stock', N'weighing-difference-counter')) OR ([Purpose] = N'product-stock' AND [MappingKey] IN (N'150', N'151', N'152', N'153')) OR ([Purpose] = N'production-cost' AND [MappingKey] IN (N'material-expense', N'reflection', N'scrap-value', N'scrap-expense'))) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_ProductFamily",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "[ProductFamilyId] IS NULL OR ([Purpose] = N'product-stock' AND [ProductFamilyId] <> '00000000-0000-0000-0000-000000000000')");

            migrationBuilder.CreateIndex(
                name: "UX_AccountPostingMarks_InForce",
                schema: "accounting",
                table: "AccountPostingMarks",
                columns: new[] { "CompanyId", "AccountId" },
                unique: true,
                filter: "[Status] = 2");

            migrationBuilder.CreateIndex(
                name: "UX_ProductAccountRules_InForce",
                schema: "accounting",
                table: "ProductAccountRules",
                columns: new[] { "CompanyId", "ProductId", "Role", "LocationId", "BranchId", "ValidFrom" },
                unique: true,
                filter: "[Status] = 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Proposals and decisions are two people's words; no other place holds them.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[ProductAccountRules] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[AccountPostingMarks] WITH (UPDLOCK, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [accounting].[PostingAccountMappingRows] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [Purpose] IN (N'product-stock', N'production-cost') OR [ProductFamilyId] IS NOT NULL)
                BEGIN
                    THROW 52741, 'Product account rules, posting marks or product mapping rows exist; AddProductAccounts is not rolled back (forward fix).', 1;
                END;
                """);
            migrationBuilder.DropTable(
                name: "AccountPostingMarks",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "ProductAccountRules",
                schema: "accounting");

            migrationBuilder.DropIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PostingAccountMappingRows_ProductFamily",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.DropColumn(
                name: "ProductFamilyId",
                schema: "accounting",
                table: "PostingAccountMappingRows");

            migrationBuilder.CreateIndex(
                name: "UX_PostingAccountMappingRows_Selector",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                columns: new[] { "CompanyId", "MappingVersion", "Purpose", "MappingKey", "ItemType", "LinePurpose", "IsExport", "VatRateCode", "TreasuryAccountId", "ExpenseItemId", "CostCenterDepartmentId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PostingAccountMappingRows_Key",
                schema: "accounting",
                table: "PostingAccountMappingRows",
                sql: "([Purpose] = N'sales-invoice' AND [MappingKey] IN (N'receivable', N'revenue', N'vat-output', N'withholding-receivable')) OR ([Purpose] = N'purchase-invoice' AND [MappingKey] IN (N'payable', N'inventory', N'vat-input', N'withholding-payable', N'expense')) OR ([Purpose] = N'cost-of-goods-sold' AND [MappingKey] IN (N'trade-goods', N'manufactured') AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ([Purpose] IN (N'customer-instrument', N'given-instrument') AND [MappingKey] IN (N'finance-debit', N'finance-credit') AND [LinePurpose] IS NOT NULL AND [ItemType] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL) OR ((([Purpose] = N'party-offset' AND [MappingKey] IN (N'finance-debit', N'finance-credit')) OR ([Purpose] = N'treasury' AND [MappingKey] IN (N'cash', N'bank', N'card')) OR ([Purpose] = N'expense-item' AND [MappingKey] = N'expense') OR ([Purpose] = N'party-bank-receipt' AND [MappingKey] IN (N'party', N'pos-commission')) OR ([Purpose] IN (N'party-cash-receipt', N'party-payment') AND [MappingKey] = N'party') OR ([Purpose] = N'cash-exchange' AND [MappingKey] IN (N'realized-gain', N'realized-loss')) OR ([Purpose] = N'credit' AND [MappingKey] IN (N'principal', N'interest', N'bsmv', N'kkdf', N'commission', N'fee', N'vat', N'accrued-total')) OR ([Purpose] = N'employee-advance' AND [MappingKey] = N'employee-advance') OR ([Purpose] = N'party-advance' AND [MappingKey] IN (N'customer-advance', N'supplier-advance', N'customer-receivable', N'supplier-payable')) OR ([Purpose] = N'rejected-expense' AND [MappingKey] = N'rejected-expense-receivable') OR ([Purpose] = N'weighing-difference' AND [MappingKey] IN (N'weighing-difference-stock', N'weighing-difference-counter'))) AND [ItemType] IS NULL AND [LinePurpose] IS NULL AND [IsExport] IS NULL AND [VatRateCode] IS NULL)");
        }
    }
}
