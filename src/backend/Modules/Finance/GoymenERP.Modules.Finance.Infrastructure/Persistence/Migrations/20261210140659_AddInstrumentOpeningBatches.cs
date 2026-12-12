using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P2-f2 (YOL-D53, SINAN-CEVAP 7545199574 item 1, 7555933914 items 4-8): the cheque / note opening batches (batch, lines,
    /// command records), the opening facts of the instruments they record (<c>OpeningOn</c>, <c>OpeningStatus</c>), a
    /// customer instrument collected as a bank inflow only when its receivable the opening closed (no collection source),
    /// and the opening reversal status (customer 9, given 5; the identity index frees an opening reversal's serial). Down
    /// refuses (THROW 52575) while any opening batch or opening instrument exists (forward fix); an empty store rolls back.
    /// </summary>
    public partial class AddInstrumentOpeningBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_GivenInstruments_State",
                schema: "finance",
                table: "GivenInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GivenInstrumentMovements_Step",
                schema: "finance",
                table: "GivenInstrumentMovements");

            migrationBuilder.DropIndex(
                name: "UX_CustomerInstruments_Identity",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.AddColumn<DateOnly>(
                name: "OpeningOn",
                schema: "finance",
                table: "GivenInstruments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "OpeningOn",
                schema: "finance",
                table: "CustomerInstruments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OpeningStatus",
                schema: "finance",
                table: "CustomerInstruments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InstrumentOpeningBatches",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ContentSha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    LineCount = table.Column<int>(type: "int", nullable: false),
                    WarningCount = table.Column<int>(type: "int", nullable: false),
                    SubmittedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ApplyFailureCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstrumentOpeningBatches", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_InstrumentOpeningBatches_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_InstrumentOpeningBatches_State", "[Version] >= 1 AND [Status] IN (1, 2, 3) AND [LineCount] > 0 AND [WarningCount] >= 0 AND (([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] IN (2, 3) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] <> [SubmittedBy])) AND ([ApplyFailureCode] IS NULL OR [Status] = 2)");
                    table.CheckConstraint("CK_InstrumentOpeningBatches_Text", "LEN([ContentSha256]) = 64 AND LEN(LTRIM(RTRIM([FileName]))) > 0 AND LEN([SubmittedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_InstrumentOpeningBatches_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InstrumentOpeningBatchCommands",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstrumentOpeningBatchCommands", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_InstrumentOpeningBatchCommands_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [BatchId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
                    table.ForeignKey(
                        name: "FK_InstrumentOpeningBatchCommands_InstrumentOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "InstrumentOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InstrumentOpeningBatchLines",
                schema: "finance",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    SourceSystem = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    StatusText = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    SerialNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Drawer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    BankName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    BranchName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PartyCodeAsWritten = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PartyCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IssuedOrReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    AmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProfileId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: false),
                    ProfileVersion = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    ExchangeRateText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    FunctionalAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    MikroFunctionalAmountText = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    BankAccountName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    EndorseePartyCodeAsWritten = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    EndorseePartyCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    EndorseeLegalName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    EndorseePartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EndorseeCompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SerialKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Warnings = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Released = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstrumentOpeningBatchLines", x => new { x.CompanyId, x.BatchId, x.LineNumber });
                    table.CheckConstraint("CK_InstrumentOpeningBatchLines_Exchange", "([ExchangeRateText] IS NULL AND [FunctionalAmountText] IS NULL AND [MikroFunctionalAmountText] IS NULL) OR ([ExchangeRateText] IS NOT NULL AND [FunctionalAmountText] IS NOT NULL AND [MikroFunctionalAmountText] IS NOT NULL AND LEN([ExchangeRateText]) > 0 AND [ExchangeRateText] NOT LIKE '%[^0-9.]%' AND [ExchangeRateText] LIKE '%[1-9]%' AND LEN([FunctionalAmountText]) > 0 AND [FunctionalAmountText] NOT LIKE '%[^0-9.]%' AND LEN([MikroFunctionalAmountText]) > 0 AND [MikroFunctionalAmountText] NOT LIKE '%[^0-9.]%')");
                    table.CheckConstraint("CK_InstrumentOpeningBatchLines_Facts", "[LineNumber] > 1 AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' AND [Direction] IN (1, 2) AND [Kind] IN (1, 2) AND LEN([SourceSystem]) > 0 AND LEN([SourceId]) > 0 AND LEN([SerialNumber]) > 0 AND LEN([PartyCodeAsWritten]) > 0 AND LEN([PartyCode]) > 0 AND LEN([LegalName]) > 0 AND LEN([CurrencyCode]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([SerialKey]) = 64 AND [IssuedOrReceivedOn] <= [AsOfDate] AND LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] LIKE '%[1-9]%' AND (([Direction] = 1 AND [Drawer] IS NOT NULL AND ([Kind] = 2 OR [BankName] IS NOT NULL) AND [StatusText] IN ('InPortfolio', 'AtBank', 'Endorsed', 'Bounced', 'Protested') AND (([StatusText] = 'Endorsed' AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL AND [EndorseePartyCode] IS NOT NULL AND [EndorseeCompanyAccountId] <> [CompanyAccountId]) OR ([StatusText] <> 'Endorsed' AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL AND [EndorseePartyCode] IS NULL)) AND (([StatusText] = 'AtBank' AND [BankAccountId] IS NOT NULL) OR ([StatusText] <> 'AtBank' AND [BankAccountId] IS NULL))) OR ([Direction] = 2 AND [StatusText] = 'Issued' AND [Drawer] IS NULL AND [BankName] IS NULL AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL AND [BankAccountId] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_InstrumentOpeningBatchLines_InstrumentOpeningBatches_CompanyId_BatchId",
                        columns: x => new { x.CompanyId, x.BatchId },
                        principalSchema: "finance",
                        principalTable: "InstrumentOpeningBatches",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_GivenInstruments_State",
                schema: "finance",
                table: "GivenInstruments",
                sql: "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3, 4, 5) AND [StatusChangedOn] >= [IssuedOn] AND ([OpeningOn] IS NULL OR [IssuedOn] <= [OpeningOn]) AND ([Status] <> 5 OR [OpeningOn] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_GivenInstrumentMovements_Step",
                schema: "finance",
                table: "GivenInstrumentMovements",
                sql: "([Version] = 1 AND [FromStatus] IS NULL AND [ToStatus] = 1) OR ([Version] = 2 AND [FromStatus] = 1 AND [ToStatus] IN (2, 3, 4, 5))");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstruments_Identity",
                schema: "finance",
                table: "CustomerInstruments",
                columns: new[] { "CompanyId", "Kind", "SerialNumber", "Drawer", "BankName" },
                unique: true,
                filter: "[Status] <> 9");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_Opening",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([OpeningOn] IS NULL AND [OpeningStatus] IS NULL) OR ([OpeningOn] IS NOT NULL AND [ReceivedOn] <= [OpeningOn] AND (ISNULL([OpeningStatus], 0) IN (1, 2, 7) OR (ISNULL([OpeningStatus], 0) = 4 AND [Kind] = 1) OR (ISNULL([OpeningStatus], 0) = 5 AND [Kind] = 2)))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [EndorseePartyId] IS NULL AND (([CollectionSourceId] IS NOT NULL AND ([OpeningStatus] IS NULL OR [OpeningStatus] NOT IN (1, 2))) OR ([CollectionSourceId] IS NULL AND ISNULL([OpeningStatus], 0) IN (1, 2)))) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL) OR ([Status] = 9 AND [OpeningStatus] IS NOT NULL AND [CollectionSourceId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8, 9) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8))");

            migrationBuilder.CreateIndex(
                name: "IX_InstrumentOpeningBatchCommands_CompanyId_BatchId",
                schema: "finance",
                table: "InstrumentOpeningBatchCommands",
                columns: new[] { "CompanyId", "BatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_InstrumentOpeningBatches_CompanyId_Status_SubmittedAtUtc",
                schema: "finance",
                table: "InstrumentOpeningBatches",
                columns: new[] { "CompanyId", "Status", "SubmittedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_InstrumentOpeningBatchLines_CompanyId_InstrumentId",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                columns: new[] { "CompanyId", "InstrumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_InstrumentOpeningBatchLines_ActiveSerial",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                columns: new[] { "CompanyId", "Direction", "SerialKey" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_InstrumentOpeningBatchLines_ActiveSource",
                schema: "finance",
                table: "InstrumentOpeningBatchLines",
                columns: new[] { "CompanyId", "SourceSystem", "SourceId" },
                unique: true,
                filter: "[Released] = 0");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2) AND ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1', 'opening.instrument-reopened-receivable.v1') OR [Direction] = 1) AND ([SourceKind] NOT IN ('opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1') OR [Direction] = 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[InstrumentOpeningBatches])
                    OR EXISTS (SELECT 1 FROM [finance].[CustomerInstruments] WHERE [OpeningOn] IS NOT NULL OR [OpeningStatus] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[GivenInstruments] WHERE [OpeningOn] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[OpenItems] WHERE [SourceKind] = 'opening.instrument-reopened-receivable.v1')
                BEGIN
                    THROW 52575, 'Instrument opening batches or opening instruments exist; AddInstrumentOpeningBatches is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "InstrumentOpeningBatchCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "InstrumentOpeningBatchLines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "InstrumentOpeningBatches",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GivenInstruments_State",
                schema: "finance",
                table: "GivenInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GivenInstrumentMovements_Step",
                schema: "finance",
                table: "GivenInstrumentMovements");

            migrationBuilder.DropIndex(
                name: "UX_CustomerInstruments_Identity",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_Opening",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "OpeningOn",
                schema: "finance",
                table: "GivenInstruments");

            migrationBuilder.DropColumn(
                name: "OpeningOn",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropColumn(
                name: "OpeningStatus",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.AddCheckConstraint(
                name: "CK_GivenInstruments_State",
                schema: "finance",
                table: "GivenInstruments",
                sql: "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3, 4) AND [StatusChangedOn] >= [IssuedOn]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_GivenInstrumentMovements_Step",
                schema: "finance",
                table: "GivenInstrumentMovements",
                sql: "([Version] = 1 AND [FromStatus] IS NULL AND [ToStatus] = 1) OR ([Version] = 2 AND [FromStatus] = 1 AND [ToStatus] IN (2, 3, 4))");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstruments_Identity",
                schema: "finance",
                table: "CustomerInstruments",
                columns: new[] { "CompanyId", "Kind", "SerialNumber", "Drawer", "BankName" },
                unique: true,
                filter: "[CompanyId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NOT NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8))");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OpenItems_Direction",
                schema: "finance",
                table: "OpenItems",
                sql: "[Direction] IN (1, 2) AND ([SourceKind] <> 'official.invoice-installment.v1' OR [Direction] = 1) AND ([SourceKind] <> 'official.incoming-invoice-installment.v1' OR [Direction] = 2) AND ([SourceKind] NOT IN ('opening.receivable-invoice.v1', 'opening.supplier-advance.v1', 'opening.supplier-overpayment.v1') OR [Direction] = 1) AND ([SourceKind] NOT IN ('opening.payable-invoice.v1', 'opening.customer-advance.v1', 'opening.customer-overpayment.v1') OR [Direction] = 2)");
        }
    }
}
