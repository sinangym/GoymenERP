using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductPurposeProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PurposeProposals",
                schema: "product",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpectedProfileVersion = table.Column<long>(type: "bigint", nullable: false),
                    RecordedProductVersion = table.Column<long>(type: "bigint", nullable: false),
                    Purchasable = table.Column<bool>(type: "bit", nullable: false),
                    Sellable = table.Column<bool>(type: "bit", nullable: false),
                    ProductionInput = table.Column<bool>(type: "bit", nullable: false),
                    ProductionOutput = table.Column<bool>(type: "bit", nullable: false),
                    BoughtForResale = table.Column<bool>(type: "bit", nullable: false),
                    CustomerGoodsProcessing = table.Column<bool>(type: "bit", nullable: false),
                    DefaultPurchasePurpose = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ProposedInCompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalAuthorityRevision = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ProposalCorrelationId = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedInCompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecisionAuthorityRevision = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DecisionCorrelationId = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurposeProposals", x => x.ProposalId);
                    table.CheckConstraint("CK_PurposeProposals_Attributes", "[Purchasable] = 1 OR [Sellable] = 1 OR [ProductionInput] = 1 OR [ProductionOutput] = 1 OR [CustomerGoodsProcessing] = 1 OR [BoughtForResale] = 1");
                    table.CheckConstraint("CK_PurposeProposals_Resale", "[BoughtForResale] = 0 OR ([Purchasable] = 1 AND [Sellable] = 1)");
                    table.CheckConstraint("CK_PurposeProposals_Decision", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedInCompanyId] IS NULL AND [DecisionAuthorityRevision] IS NULL AND [DecisionReason] IS NULL AND [DecisionCorrelationId] IS NULL AND [DecidedAtUtc] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedBy] <> [ProposedBy] AND [DecidedBy] <> '00000000-0000-0000-0000-000000000000' AND [DecidedInCompanyId] IS NOT NULL AND [DecidedInCompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([DecisionAuthorityRevision]) > 0 AND LEN([DecisionReason]) > 0 AND LEN([DecisionCorrelationId]) > 0 AND DATEPART(TZOFFSET,[DecidedAtUtc]) = 0)");
                    table.CheckConstraint("CK_PurposeProposals_Identity", "[ProposalId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [ProposedInCompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposedBy] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_PurposeProposals_Provenance", "LEN([ProposalAuthorityRevision]) > 0 AND LEN([Reason]) > 0 AND LEN([ProposalCorrelationId]) > 0 AND DATEPART(TZOFFSET,[ProposedAtUtc]) = 0");
                    table.CheckConstraint("CK_PurposeProposals_PurchasePurpose", "[DefaultPurchasePurpose] = 3 OR ([DefaultPurchasePurpose] = 1 AND [ProductionInput] = 1) OR ([DefaultPurchasePurpose] = 2 AND [BoughtForResale] = 1)");
                    table.CheckConstraint("CK_PurposeProposals_Version", "[ExpectedProfileVersion] >= 0 AND [RecordedProductVersion] >= 1");
                    table.ForeignKey(
                        name: "FK_PurposeProposals_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "product",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PurposeProposalWorkCenters",
                schema: "product",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkCenterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurposeProposalWorkCenters", x => new { x.ProposalId, x.CompanyId, x.WorkCenterId });
                    table.CheckConstraint("CK_PurposeProposalWorkCenters_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_PurposeProposalWorkCenters_PurposeProposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "product",
                        principalTable: "PurposeProposals",
                        principalColumn: "ProposalId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_PurposeProposals_OnePending",
                schema: "product",
                table: "PurposeProposals",
                column: "ProductId",
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateTable(
                name: "PurposeProfiles",
                schema: "product",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RecordedProductVersion = table.Column<long>(type: "bigint", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BoughtForResale = table.Column<bool>(type: "bit", nullable: false),
                    CustomerGoodsProcessing = table.Column<bool>(type: "bit", nullable: false),
                    DefaultPurchasePurpose = table.Column<int>(type: "int", nullable: false),
                    OriginCompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorityRevision = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CorrelationId = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurposeProfiles", x => new { x.ProductId, x.Version });
                    table.CheckConstraint("CK_PurposeProfiles_Identity", "[ProductId] <> '00000000-0000-0000-0000-000000000000' AND [OriginCompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ActorId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_PurposeProfiles_Provenance", "LEN([AuthorityRevision]) > 0 AND LEN([Reason]) > 0 AND LEN([CorrelationId]) > 0 AND DATEPART(TZOFFSET,[RecordedAtUtc]) = 0");
                    table.CheckConstraint("CK_PurposeProfiles_PurchasePurpose", "[DefaultPurchasePurpose] IN (1, 2, 3)");
                    table.CheckConstraint("CK_PurposeProfiles_Version", "[Version] >= 1 AND [RecordedProductVersion] >= 1");
                    table.ForeignKey(
                        name: "FK_PurposeProfiles_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "product",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurposeProfiles_PurposeProposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "product",
                        principalTable: "PurposeProposals",
                        principalColumn: "ProposalId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PurposeProfiles_ProposalId",
                schema: "product",
                table: "PurposeProfiles",
                column: "ProposalId",
                unique: true);

            migrationBuilder.CreateTable(
                name: "PurposeWorkCenters",
                schema: "product",
                columns: table => new
                {
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkCenterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurposeWorkCenters", x => new { x.ProductId, x.Version, x.CompanyId, x.WorkCenterId });
                    table.CheckConstraint("CK_PurposeWorkCenters_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [WorkCenterId] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_PurposeWorkCenters_PurposeProfiles_ProductId_Version",
                        columns: x => new { x.ProductId, x.Version },
                        principalSchema: "product",
                        principalTable: "PurposeProfiles",
                        principalColumns: new[] { "ProductId", "Version" },
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [product].[PurposeProposals] WITH (UPDLOCK, HOLDLOCK)) OR EXISTS (SELECT 1 FROM [product].[PurposeProfiles] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52749, 'Product purpose profile evidence exists; AddProductPurposeProfiles is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "PurposeWorkCenters",
                schema: "product");

            migrationBuilder.DropTable(
                name: "PurposeProposalWorkCenters",
                schema: "product");

            migrationBuilder.DropTable(
                name: "PurposeProfiles",
                schema: "product");

            migrationBuilder.DropTable(
                name: "PurposeProposals",
                schema: "product");
        }
    }
}
