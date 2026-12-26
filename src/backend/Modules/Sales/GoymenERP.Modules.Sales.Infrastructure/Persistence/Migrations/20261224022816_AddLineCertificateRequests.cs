using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// SAT-D556: the certificate request of quote, order and archived order revision lines. Every existing line reads
    /// "NotSpecified" (Belirtilmedi); the CHECK lists exactly the four shared codes (MaterialCertificateRequestsV1). Down is a forward
    /// fix: it refuses with THROW 52766 while any line holds a real choice, so a rollback never erases a customer's request.
    /// </summary>
    public partial class AddLineCertificateRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CertificateRequest",
                schema: "sales",
                table: "QuoteLines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotSpecified");

            migrationBuilder.AddColumn<string>(
                name: "CertificateRequest",
                schema: "sales",
                table: "DraftRevisionLines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotSpecified");

            migrationBuilder.AddColumn<string>(
                name: "CertificateRequest",
                schema: "sales",
                table: "DraftLines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "NotSpecified");

            migrationBuilder.AddCheckConstraint(
                name: "CK_QuoteLines_CertificateRequest",
                schema: "sales",
                table: "QuoteLines",
                sql: "[CertificateRequest] IN (N'NotSpecified', N'NotRequired', N'Type31', N'Type32')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DraftRevisionLines_CertificateRequest",
                schema: "sales",
                table: "DraftRevisionLines",
                sql: "[CertificateRequest] IN (N'NotSpecified', N'NotRequired', N'Type31', N'Type32')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DraftLines_CertificateRequest",
                schema: "sales",
                table: "DraftLines",
                sql: "[CertificateRequest] IN (N'NotSpecified', N'NotRequired', N'Type31', N'Type32')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(SalesLineCertificateRequestGuards.DownGuardSql);

            migrationBuilder.DropCheckConstraint(
                name: "CK_QuoteLines_CertificateRequest",
                schema: "sales",
                table: "QuoteLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DraftRevisionLines_CertificateRequest",
                schema: "sales",
                table: "DraftRevisionLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DraftLines_CertificateRequest",
                schema: "sales",
                table: "DraftLines");

            migrationBuilder.DropColumn(
                name: "CertificateRequest",
                schema: "sales",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "CertificateRequest",
                schema: "sales",
                table: "DraftRevisionLines");

            migrationBuilder.DropColumn(
                name: "CertificateRequest",
                schema: "sales",
                table: "DraftLines");
        }
    }
}
