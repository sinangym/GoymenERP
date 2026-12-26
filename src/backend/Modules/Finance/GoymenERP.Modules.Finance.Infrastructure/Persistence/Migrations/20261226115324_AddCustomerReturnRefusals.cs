using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReturnRefusals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerReturnRefusals",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    DocumentVersion = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    OriginalInvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    Permanence = table.Column<int>(type: "int", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RefusedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerReturnRefusals", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CustomerReturnRefusals_Permanence", "([Permanence] = 1 AND [Code] = 'finance_customer_return_invoice_cancelled') OR ([Permanence] = 2 AND [Code] <> 'finance_customer_return_invoice_cancelled')");
                    table.CheckConstraint("CK_CustomerReturnRefusals_Text", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalInvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [Sequence] >= 1 AND LEN([DocumentVersion]) > 0 AND LEN([Code]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_CustomerReturnRefusals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerReturnRefusals_CompanyId_DocumentId_Sequence",
                schema: "finance",
                table: "CustomerReturnRefusals",
                columns: new[] { "CompanyId", "DocumentId", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: Sales closes a return on a refusal stored here; without the row that decision has no ground.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CustomerReturnRefusals] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52702, 'A refusal of a customer return is stored; AddCustomerReturnRefusals is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerReturnRefusals",
                schema: "finance");
        }
    }
}
