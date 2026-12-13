using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerInstrumentAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerInstrumentAllocations",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    EconomicDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReleaseKind = table.Column<int>(type: "int", nullable: true),
                    ReleasedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ReleasedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReleaseReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReleaseEconomicDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReleaseCancellationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerInstrumentAllocations", x => x.Id);
                    table.UniqueConstraint("AK_CustomerInstrumentAllocations_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_CustomerInstrumentAllocations_Amount", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
                    table.CheckConstraint("CK_CustomerInstrumentAllocations_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_CustomerInstrumentAllocations_Release", "([Status] = 1 AND [ReleaseKind] IS NULL AND [ReleaseEconomicDate] IS NULL AND [ReleaseCancellationId] IS NULL) OR ([Status] = 2 AND [ReleaseEconomicDate] IS NOT NULL AND [ReleaseEconomicDate] >= [EconomicDate] AND (([ReleaseKind] = 3 AND [ReleaseCancellationId] IS NOT NULL AND [ReleaseCancellationId] <> '00000000-0000-0000-0000-000000000000') OR ([ReleaseKind] IN (1, 2) AND [ReleaseCancellationId] IS NULL)))");
                    table.CheckConstraint("CK_CustomerInstrumentAllocations_Status", "([Status] = 1 AND [ReleasedBy] IS NULL AND [ReleasedAtUtc] IS NULL AND [ReleaseReason] IS NULL) OR ([Status] = 2 AND [ReleasedBy] IS NOT NULL AND LEN([ReleasedBy]) > 0 AND [ReleasedAtUtc] IS NOT NULL AND [ReleaseReason] IS NOT NULL AND LEN([ReleaseReason]) > 0)");
                    table.CheckConstraint("CK_CustomerInstrumentAllocations_Text", "LEN([Reason]) > 0 AND LEN([CreatedBy]) > 0 AND [EconomicDate] > '0001-01-01'");
                    table.CheckConstraint("CK_CustomerInstrumentAllocations_Version", "[Version] >= 1");
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentAllocations_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentAllocations_CustomerInstruments_CompanyId_InstrumentId",
                        columns: x => new { x.CompanyId, x.InstrumentId },
                        principalSchema: "finance",
                        principalTable: "CustomerInstruments",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentAllocations_InvoiceCancellationItems_CompanyId_OpenItemId_ReleaseCancellationId",
                        columns: x => new { x.CompanyId, x.OpenItemId, x.ReleaseCancellationId },
                        principalSchema: "finance",
                        principalTable: "InvoiceCancellationItems",
                        principalColumns: new[] { "CompanyId", "OpenItemId", "CancellationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentAllocations_OpenItems_CompanyId_OpenItemId",
                        columns: x => new { x.CompanyId, x.OpenItemId },
                        principalSchema: "finance",
                        principalTable: "OpenItems",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerInstrumentAllocationStates",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalAmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    UnallocatedAmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerInstrumentAllocationStates", x => new { x.CompanyId, x.InstrumentId });
                    table.CheckConstraint("CK_CustomerInstrumentAllocationStates_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_CustomerInstrumentAllocationStates_Text", "LEN([OriginalAmountText]) > 0 AND LEN([UnallocatedAmountText]) > 0 AND LEN([UpdatedBy]) > 0");
                    table.CheckConstraint("CK_CustomerInstrumentAllocationStates_Version", "[Version] >= 1");
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentAllocationStates_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentAllocationStates_CustomerInstruments_CompanyId_InstrumentId",
                        columns: x => new { x.CompanyId, x.InstrumentId },
                        principalSchema: "finance",
                        principalTable: "CustomerInstruments",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerInstrumentBulkSettlements",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ItemCount = table.Column<int>(type: "int", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerInstrumentBulkSettlements", x => new { x.CompanyId, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_CustomerInstrumentBulkSettlements_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
                    table.CheckConstraint("CK_CustomerInstrumentBulkSettlements_Items", "[ItemCount] BETWEEN 1 AND 100");
                    table.ForeignKey(
                        name: "FK_CustomerInstrumentBulkSettlements_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerInstrumentAllocations_CompanyId_InstrumentId_Status",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                columns: new[] { "CompanyId", "InstrumentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerInstrumentAllocations_CompanyId_OpenItemId_ReleaseCancellationId",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                columns: new[] { "CompanyId", "OpenItemId", "ReleaseCancellationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerInstrumentAllocations_CompanyId_OpenItemId_Status",
                schema: "finance",
                table: "CustomerInstrumentAllocations",
                columns: new[] { "CompanyId", "OpenItemId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (P2-f1c): an endorsement allocation closed (or, released, re-opened) a customer invoice item, its
            // state fences the endorsement's dishonour, and a bulk settlement record holds a request's idempotency; the
            // rollback refuses before any drop while any of them exists. A store with none rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentAllocations])
                    OR EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentAllocationStates])
                    OR EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentBulkSettlements])
                BEGIN
                    THROW 52573, 'Customer instrument endorsement allocations exist; AddCustomerInstrumentAllocations is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "CustomerInstrumentAllocations",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CustomerInstrumentAllocationStates",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CustomerInstrumentBulkSettlements",
                schema: "finance");
        }
    }
}
