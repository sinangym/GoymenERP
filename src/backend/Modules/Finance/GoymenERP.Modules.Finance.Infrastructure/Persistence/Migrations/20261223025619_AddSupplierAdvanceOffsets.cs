using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierAdvanceOffsets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupplierAdvanceCommands",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierAdvanceCommands", x => new { x.CompanyId, x.CommandName, x.KeyHash });
                    table.CheckConstraint("CK_SupplierAdvanceCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_SupplierAdvanceCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierAdvanceLinks",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurchaseOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurchaseOrderVersion = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ProformaDocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    LinkedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierAdvanceLinks", x => new { x.CompanyId, x.PaymentId });
                    table.CheckConstraint("CK_SupplierAdvanceLinks_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_SupplierAdvanceLinks_Text", "LEN([PurchaseOrderVersion]) > 0 AND LEN([LinkedBy]) > 0");
                    table.CheckConstraint("CK_SupplierAdvanceLinks_Version", "[Version] >= 1");
                    table.ForeignKey(
                        name: "FK_SupplierAdvanceLinks_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierAdvanceOffsetProposals",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PurchaseOrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposedAmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ApprovedAmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: true),
                    AllocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProposedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierAdvanceOffsetProposals", x => x.Id);
                    table.CheckConstraint("CK_SupplierAdvanceOffsetProposals_Amount", "LEN([ProposedAmountText]) > 0 AND [ProposedAmountText] NOT LIKE '%[^0-9.]%' AND [ProposedAmountText] NOT LIKE '%.%.%' AND [ProposedAmountText] NOT LIKE '.%' AND [ProposedAmountText] NOT LIKE '%.' AND [ProposedAmountText] LIKE '%[1-9]%'");
                    table.CheckConstraint("CK_SupplierAdvanceOffsetProposals_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_SupplierAdvanceOffsetProposals_State", "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [ApprovedAmountText] IS NULL AND [AllocationId] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [ApprovedAmountText] IS NOT NULL AND [AllocationId] IS NOT NULL AND [DecidedBy] <> [ProposedBy] COLLATE Latin1_General_100_BIN2) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [ApprovedAmountText] IS NULL AND [AllocationId] IS NULL AND LEN([DecisionReason]) > 0)");
                    table.CheckConstraint("CK_SupplierAdvanceOffsetProposals_Version", "[Version] >= 1");
                    table.ForeignKey(
                        name: "FK_SupplierAdvanceOffsetProposals_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierAdvanceLinks_Order",
                schema: "finance",
                table: "SupplierAdvanceLinks",
                columns: new[] { "CompanyId", "PurchaseOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierAdvanceOffsetProposals_Queue",
                schema: "finance",
                table: "SupplierAdvanceOffsetProposals",
                columns: new[] { "CompanyId", "Status", "ProposedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_SupplierAdvanceOffsetProposals_Pending",
                schema: "finance",
                table: "SupplierAdvanceOffsetProposals",
                columns: new[] { "CompanyId", "PaymentId", "OpenItemId" },
                unique: true,
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // AG-043 forward fix: an advance link, an offset proposal or its command receipt is a business fact (which
            // order an advance paid, what accounting decided); it is never dropped with its table. An empty store rolls
            // back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[SupplierAdvanceLinks])
                   OR EXISTS (SELECT 1 FROM [finance].[SupplierAdvanceOffsetProposals])
                   OR EXISTS (SELECT 1 FROM [finance].[SupplierAdvanceCommands])
                BEGIN
                    THROW 52666, 'A supplier advance link, offset proposal or command receipt exists; AddSupplierAdvanceOffsets is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "SupplierAdvanceCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "SupplierAdvanceLinks",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "SupplierAdvanceOffsetProposals",
                schema: "finance");
        }
    }
}
