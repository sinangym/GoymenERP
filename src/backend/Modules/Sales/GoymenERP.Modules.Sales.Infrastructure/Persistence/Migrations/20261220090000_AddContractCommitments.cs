using System;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// AG-079 / AG-108 (SAT-D524, K-04): the bağlantı ledger, its append-only allocation revisions, the R6 increase proposals and the commitment attempts.
    /// Pure DDL in Up. Down is a forward fix: it refuses (THROW 52621) while any bağlantı is recorded, then drops.
    /// The target model and the <c>[DbContext]</c>/<c>[Migration]</c> attributes are in the generated <c>.Designer.cs</c> (R17).
    /// </summary>
    public partial class AddContractCommitments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContractCommitments",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommittedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    AllocatedQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractCommitments", x => new { x.CompanyId, x.ContractId });
                    table.CheckConstraint("CK_ContractCommitments_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ContractId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [UnitId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_ContractCommitments_Quantity", SalesDbContext.ContractCommitmentQuantityConstraint);
                    table.CheckConstraint("CK_ContractCommitments_Text", "LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.ForeignKey(
                        name: "FK_ContractCommitments_Contracts_CompanyId_ContractId",
                        columns: x => new { x.CompanyId, x.ContractId },
                        principalSchema: "sales",
                        principalTable: "Contracts",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractCommitments_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContractAllocationRevisions",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AllocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    ContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Delta = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Change = table.Column<int>(type: "int", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CoveredByOrderRevision = table.Column<int>(type: "int", nullable: true),
                    CoveredByApprover = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractAllocationRevisions", x => new { x.CompanyId, x.AllocationId, x.Revision });
                    table.CheckConstraint("CK_ContractAllocationRevisions_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [AllocationId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [ContractId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [OrderLineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_ContractAllocationRevisions_Facts", SalesDbContext.ContractAllocationRevisionFactsConstraint);
                    table.ForeignKey(
                        name: "FK_ContractAllocationRevisions_ContractCommitments_CompanyId_ContractId",
                        columns: x => new { x.CompanyId, x.ContractId },
                        principalSchema: "sales",
                        principalTable: "ContractCommitments",
                        principalColumns: new[] { "CompanyId", "ContractId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractAllocationRevisions_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContractCommitmentAttempts",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IdempotencyKeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    ContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RefusalJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractCommitmentAttempts", x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
                    table.CheckConstraint("CK_ContractCommitmentAttempts_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ContractId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
                    table.CheckConstraint("CK_ContractCommitmentAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
                    table.CheckConstraint("CK_ContractCommitmentAttempts_Command", SalesDbContext.ContractCommitmentAttemptCommandConstraint);
                    table.CheckConstraint("CK_ContractCommitmentAttempts_Outcome", SalesDbContext.ContractCommitmentAttemptOutcomeConstraint);
                    table.ForeignKey(
                        name: "FK_ContractCommitmentAttempts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContractCommitmentIncreases",
                schema: "sales",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContractId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProposalNo = table.Column<int>(type: "int", nullable: false),
                    FromQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ToQuantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    ProposedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ProposedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    DecidedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecisionReason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractCommitmentIncreases", x => new { x.CompanyId, x.ProposalId });
                    table.CheckConstraint("CK_ContractCommitmentIncreases_Identity",
                        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ProposalId] <> '00000000-0000-0000-0000-000000000000' "
                        + "AND [ContractId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ProposedBy]) > 0 AND LEN([CorrelationId]) > 0");
                    table.CheckConstraint("CK_ContractCommitmentIncreases_State", SalesDbContext.ContractCommitmentIncreaseStateConstraint);
                    table.CheckConstraint("CK_ContractCommitmentIncreases_MakerChecker",
                        SalesDbContext.ContractCommitmentIncreaseMakerCheckerConstraint);
                    table.ForeignKey(
                        name: "FK_ContractCommitmentIncreases_ContractCommitments_CompanyId_ContractId",
                        columns: x => new { x.CompanyId, x.ContractId },
                        principalSchema: "sales",
                        principalTable: "ContractCommitments",
                        principalColumns: new[] { "CompanyId", "ContractId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContractCommitmentIncreases_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_ContractCommitmentIncreases_No",
                schema: "sales",
                table: "ContractCommitmentIncreases",
                columns: new[] { "CompanyId", "ContractId", "ProposalNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ContractCommitmentIncreases_Pending",
                schema: "sales",
                table: "ContractCommitmentIncreases",
                columns: new[] { "CompanyId", "ContractId" },
                unique: true,
                filter: "[State] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_ContractAllocationRevisions_Sequence",
                schema: "sales",
                table: "ContractAllocationRevisions",
                columns: new[] { "CompanyId", "ContractId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ContractAllocationRevisions_Line",
                schema: "sales",
                table: "ContractAllocationRevisions",
                columns: new[] { "CompanyId", "OrderLineId" },
                unique: true,
                filter: "[Revision] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ContractAllocationRevisions_Order",
                schema: "sales",
                table: "ContractAllocationRevisions",
                columns: new[] { "CompanyId", "OrderId" });

            // A9: the revisions and attempts are append-only in SQL too.
            migrationBuilder.Sql("""
                CREATE TRIGGER [sales].[TR_ContractAllocationRevisions_RejectMutation]
                ON [sales].[ContractAllocationRevisions]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 52634, 'Sales contract allocation revisions are append-only.', 1;
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER [sales].[TR_ContractCommitmentAttempts_RejectMutation]
                ON [sales].[ContractCommitmentAttempts]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 52635, 'Sales contract commitment attempt records are immutable.', 1;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[ContractCommitments])
                    OR EXISTS (SELECT 1 FROM [sales].[ContractCommitmentAttempts])
                BEGIN
                    THROW 52621, 'Sales contract commitments (bağlantı) are recorded; AddContractCommitments is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(name: "ContractCommitmentIncreases", schema: "sales");
            migrationBuilder.DropTable(name: "ContractAllocationRevisions", schema: "sales");
            migrationBuilder.DropTable(name: "ContractCommitmentAttempts", schema: "sales");
            migrationBuilder.DropTable(name: "ContractCommitments", schema: "sales");
        }
    }
}
