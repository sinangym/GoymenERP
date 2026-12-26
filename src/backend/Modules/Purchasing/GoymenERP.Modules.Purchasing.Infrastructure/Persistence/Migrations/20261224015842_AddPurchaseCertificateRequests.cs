using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseCertificateRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CertificateRequest",
                schema: "purchasing",
                table: "PurchaseRequestLines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotSpecified");

            migrationBuilder.AddColumn<string>(
                name: "CertificateRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotSpecified");

            migrationBuilder.AddColumn<bool>(
                name: "CertificateFromRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_CertificateFromRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                sql: "[CertificateFromRequest] = 0 OR ([SourceRequestLineId] IS NOT NULL AND [CertificateRequest] <> N'NotSpecified')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseRequestLines_CertificateRequest",
                schema: "purchasing",
                table: "PurchaseRequestLines",
                sql: "[CertificateRequest] COLLATE Latin1_General_100_BIN2 IN (N'NotSpecified', N'NotRequired', N'Type31', N'Type32')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_CertificateRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                sql: "[CertificateRequest] COLLATE Latin1_General_100_BIN2 IN (N'NotSpecified', N'NotRequired', N'Type31', N'Type32')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[PurchaseRequestLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified')
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrderLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified')
                BEGIN
                    THROW 52761, 'Purchase lines that ask for a certificate exist; AddPurchaseCertificateRequests is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_CertificateFromRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "CertificateFromRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseRequestLines_CertificateRequest",
                schema: "purchasing",
                table: "PurchaseRequestLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_CertificateRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "CertificateRequest",
                schema: "purchasing",
                table: "PurchaseRequestLines");

            migrationBuilder.DropColumn(
                name: "CertificateRequest",
                schema: "purchasing",
                table: "PurchaseOrderLines");
        }
    }
}
