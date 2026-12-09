using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGivenInstruments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims");

            migrationBuilder.CreateTable(
                name: "GivenInstruments",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SerialNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    ProfileId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: false),
                    ProfileVersion = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    StatusChangedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    IssuedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IssuedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GivenInstruments", x => x.Id);
                    table.UniqueConstraint("AK_GivenInstruments_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_GivenInstruments_Amount", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
                    table.CheckConstraint("CK_GivenInstruments_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_GivenInstruments_State", "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3, 4) AND [StatusChangedOn] >= [IssuedOn]");
                    table.CheckConstraint("CK_GivenInstruments_Text", "LEN([SerialNumber]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 AND LEN([IssuedBy]) > 0 AND LEN([UpdatedBy]) > 0");
                    table.CheckConstraint("CK_GivenInstruments_Version", "[Version] >= 1");
                    table.ForeignKey(
                        name: "FK_GivenInstruments_BankAccounts_CompanyId_BankAccountId",
                        columns: x => new { x.CompanyId, x.BankAccountId },
                        principalSchema: "finance",
                        principalTable: "BankAccounts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GivenInstruments_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GivenInstrumentCommands",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PayloadHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GivenInstrumentCommands", x => x.Id);
                    table.CheckConstraint("CK_GivenInstrumentCommands_Content", "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
                    table.CheckConstraint("CK_GivenInstrumentCommands_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND ([InstrumentId] IS NULL OR [InstrumentId] <> '00000000-0000-0000-0000-000000000000')");
                    table.ForeignKey(
                        name: "FK_GivenInstrumentCommands_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GivenInstrumentCommands_GivenInstruments_CompanyId_InstrumentId",
                        columns: x => new { x.CompanyId, x.InstrumentId },
                        principalSchema: "finance",
                        principalTable: "GivenInstruments",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GivenInstrumentMovements",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstrumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    FromStatus = table.Column<int>(type: "int", nullable: true),
                    ToStatus = table.Column<int>(type: "int", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountText = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ValueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GivenInstrumentMovements", x => x.Id);
                    table.CheckConstraint("CK_GivenInstrumentMovements_Amount", "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'");
                    table.CheckConstraint("CK_GivenInstrumentMovements_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_GivenInstrumentMovements_Step", "([Version] = 1 AND [FromStatus] IS NULL AND [ToStatus] = 1) OR ([Version] = 2 AND [FromStatus] = 1 AND [ToStatus] IN (2, 3, 4))");
                    table.CheckConstraint("CK_GivenInstrumentMovements_Text", "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_GivenInstrumentMovements_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GivenInstrumentMovements_GivenInstruments_CompanyId_InstrumentId",
                        columns: x => new { x.CompanyId, x.InstrumentId },
                        principalSchema: "finance",
                        principalTable: "GivenInstruments",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims",
                sql: "[Direction] IN (1,2) AND [SourceKind] IN (1,2,3,4,5,6,7) AND LEN([AmountText]) > 0 AND LEN([EvidenceVersion]) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstrumentCommands_CompanyId_CommandName_IdempotencyKeyHash",
                schema: "finance",
                table: "GivenInstrumentCommands",
                columns: new[] { "CompanyId", "CommandName", "IdempotencyKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstrumentCommands_CompanyId_InstrumentId",
                schema: "finance",
                table: "GivenInstrumentCommands",
                columns: new[] { "CompanyId", "InstrumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstrumentMovements_CompanyId_BankAccountId_ToStatus_OccurredOn",
                schema: "finance",
                table: "GivenInstrumentMovements",
                columns: new[] { "CompanyId", "BankAccountId", "ToStatus", "OccurredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstrumentMovements_CompanyId_InstrumentId_Version",
                schema: "finance",
                table: "GivenInstrumentMovements",
                columns: new[] { "CompanyId", "InstrumentId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstrumentMovements_CompanyId_PartyId_CompanyAccountId_OccurredOn",
                schema: "finance",
                table: "GivenInstrumentMovements",
                columns: new[] { "CompanyId", "PartyId", "CompanyAccountId", "OccurredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstruments_CompanyId_IssuedAtUtc_Id",
                schema: "finance",
                table: "GivenInstruments",
                columns: new[] { "CompanyId", "IssuedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_GivenInstruments_CompanyId_Status_DueOn",
                schema: "finance",
                table: "GivenInstruments",
                columns: new[] { "CompanyId", "Status", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "UX_GivenInstruments_LiveSerial",
                schema: "finance",
                table: "GivenInstruments",
                columns: new[] { "CompanyId", "BankAccountId", "Kind", "SerialNumber" },
                unique: true,
                filter: "[Status] IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a given instrument, its command receipts or a claimed payment are recorded Finance facts
            // (a closed supplier debt, a bank outflow); the rollback refuses before any drop while one exists.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[GivenInstruments])
                    OR EXISTS (SELECT 1 FROM [finance].[GivenInstrumentCommands])
                    OR EXISTS (SELECT 1 FROM [finance].[BankTransactionClaims] WHERE [SourceKind] = 7)
                BEGIN
                    THROW 52571, 'Given instruments, their command receipts or claimed given-instrument payments exist; AddGivenInstruments is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "GivenInstrumentCommands",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "GivenInstrumentMovements",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "GivenInstruments",
                schema: "finance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BankTransactionClaims_Facts",
                schema: "finance",
                table: "BankTransactionClaims",
                sql: "[Direction] IN (1,2) AND [SourceKind] IN (1,2,3,4,5,6) AND LEN([AmountText]) > 0 AND LEN([EvidenceVersion]) > 0");
        }
    }
}
