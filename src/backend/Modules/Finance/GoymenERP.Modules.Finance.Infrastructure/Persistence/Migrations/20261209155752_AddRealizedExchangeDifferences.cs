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
                    table.CheckConstraint("CK_RealizedExchangeDifferences_Shape", "[SourceKind] IN (1, 2) AND [EventKind] IN (1, 2) AND [State] IN (1, 2, 3) AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] = 2 AND [ReversesId] IS NOT NULL)) AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL) OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL) OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL)) AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0");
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
                name: "IX_RealizedExchangeDifferences_CompanyId_SourceKind_AllocationId_EventKind",
                schema: "finance",
                table: "RealizedExchangeDifferences",
                columns: new[] { "CompanyId", "SourceKind", "AllocationId", "EventKind" },
                unique: true);

            // FX-C: a realized exchange difference is an immutable fact; a release writes its own reversing row.
            migrationBuilder.Sql("""
                CREATE TRIGGER [finance].[TR_RealizedExchangeDifferences_Immutable]
                ON [finance].[RealizedExchangeDifferences] AFTER UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 52580, 'Realized exchange differences are immutable; a release writes a reversing row.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[RealizedExchangeDifferences])
                    THROW 52581, 'Realized exchange difference facts exist; AddRealizedExchangeDifferences is not rolled back (forward fix).', 1;
                """);

            migrationBuilder.DropTable(
                name: "RealizedExchangeDifferences",
                schema: "finance");
        }
    }
}
