using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfficialCancellationDeclarations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OfficialCancellationDeclarations",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeclarationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    OfficialInvoiceNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Ettn = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: false),
                    CancelledOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentReference = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    EnteredBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EnteredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ConfirmedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ConfirmedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawnBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WithdrawnAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WithdrawalReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    EnterKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EnterRequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ConfirmKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ConfirmRequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WithdrawKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WithdrawRequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfficialCancellationDeclarations", x => new { x.CompanyId, x.DeclarationId });
                    table.CheckConstraint("CK_OfficialCancellationDeclarations_State", "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3) AND [Version] > 0 AND LEN([DocumentReference]) > 0 AND LEN([EnteredBy]) > 0 AND ([Status] <> 2 OR [ConfirmedBy] IS NOT NULL) AND ([Status] <> 3 OR ([WithdrawnBy] IS NOT NULL AND [WithdrawalReason] IS NOT NULL))");
                    table.CheckConstraint("CK_OfficialCancellationDeclarations_TwoPeople", "[ConfirmedBy] IS NULL OR [ConfirmedBy] <> [EnteredBy]");
                    table.ForeignKey(
                        name: "FK_OfficialCancellationDeclarations_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfficialCancellationDeclarations_CompanyId_EnterKeyHash",
                schema: "sales",
                table: "OfficialCancellationDeclarations",
                columns: new[] { "CompanyId", "EnterKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfficialCancellationDeclarations_CompanyId_Kind_InvoiceId",
                schema: "sales",
                table: "OfficialCancellationDeclarations",
                columns: new[] { "CompanyId", "Kind", "InvoiceId" },
                unique: true,
                filter: "[Status] <> 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[OfficialCancellationDeclarations])
                    THROW 52747, 'Official cancellation declarations exist; AddOfficialCancellationDeclarations is not rolled back (forward fix).', 1;
                """);

            migrationBuilder.DropTable(
                name: "OfficialCancellationDeclarations",
                schema: "sales");
        }
    }
}
