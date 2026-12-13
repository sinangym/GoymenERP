using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRealizedExchangeDifferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RealizedExchangeCompletionCommands",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RealizedExchangeCompletionCommands", x => new { x.CompanyId, x.KeyHash });
                    table.CheckConstraint("CK_RealizedExchangeCompletionCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_RealizedExchangeCompletionCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RealizedExchangeDifferences",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceKind = table.Column<int>(type: "int", nullable: false),
                    AllocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventKind = table.Column<int>(type: "int", nullable: false),
                    ReversesId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OpenItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    InvoiceRateText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    SettlementDay = table.Column<DateOnly>(type: "date", nullable: false),
                    SettlementRateText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    BaseTryText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    SettledTryText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    Effect = table.Column<int>(type: "int", nullable: true),
                    DifferenceText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    EconomicDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RealizedExchangeDifferences", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_RealizedExchangeDifferences_Shape", "[SourceKind] IN (1, 2) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL)) AND ([EventKind] <> 3 OR [State] = 1) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
                    table.ForeignKey(
                        name: "FK_RealizedExchangeDifferences_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RealizedExchangeDifferences_CompanyId_PartyId_CompanyAccountId",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                columns: new[] { "CompanyId", "PartyId", "CompanyAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_RealizedExchangeDifferences_CompanyId_ReversesId",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                columns: new[] { "CompanyId", "ReversesId" },
                unique: true,
                filter: "[ReversesId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RealizedExchangeDifferences_CompanyId_SourceKind_AllocationId_EventKind",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                columns: new[] { "CompanyId", "SourceKind", "AllocationId", "EventKind" },
                unique: true);

            // FX-C: realized exchange difference facts and completion receipts are immutable; a release or a completion
            // writes its own row.
            migrationBuilder.Sql("""
                CREATE TRIGGER [finance].[TR_RealizedExchangeDifferences_Immutable]
                ON [finance].[RealizedExchangeDifferences] AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 52580, 'Realized exchange differences are immutable; a release or a completion writes its own row.', 1;
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER [finance].[TR_RealizedExchangeCompletionCommands_Immutable]
                ON [finance].[RealizedExchangeCompletionCommands] AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 52582, 'Realized exchange completion receipts are immutable.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[RealizedExchangeDifferences])
                    OR EXISTS (SELECT 1 FROM [finance].[RealizedExchangeCompletionCommands])
                    THROW 52581, 'Realized exchange difference facts exist; AddRealizedExchangeDifferences is not rolled back (forward fix).', 1;
                """);

            migrationBuilder.DropTable(
                name: "RealizedExchangeCompletionCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "RealizedExchangeDifferences",
                schema: "finance");
        }
    }
}
