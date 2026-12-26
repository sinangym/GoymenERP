using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Q-19: one opening journal per company and currency (<c>UX_Journals_Opening</c>). YOL-D151 /
    /// kural (same migration, not yet on main): the purpose chosen per Mikro stock code (<c>OpeningStockPurposes</c>), its
    /// append-only history (<c>OpeningStockPurposeChanges</c>) and the account-root table (<c>AccountRoots</c>, two-person).
    /// Up is pure DDL. Down first refuses, in one reviewed guard: THROW 52661 while an opening journal exists (dropping the
    /// index would allow a second one) and THROW 52698 while any purpose, purpose change or root row exists (dropping the
    /// tables would lose the people's decisions). Both are deliberate forward fixes; an empty store rolls back freely.
    /// </summary>
    public partial class AddOpeningJournalUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountRoots",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RootCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RootClass = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PendingIsActive = table.Column<bool>(type: "bit", nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ApprovedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedRequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountRoots", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_AccountRoots_Approval", "(([PendingIsActive] IS NULL AND [RequestedByUserId] IS NULL AND [RequestedAtUtc] IS NULL) OR ([PendingIsActive] IS NOT NULL AND [PendingIsActive] <> [IsActive] AND [RequestedByUserId] IS NOT NULL AND [RequestedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [RequestedAtUtc] IS NOT NULL)) AND (([ApprovedByUserId] IS NULL AND [ApprovedAtUtc] IS NULL AND [ApprovedRequestedByUserId] IS NULL AND [IsActive] = 0) OR ([ApprovedByUserId] IS NOT NULL AND [ApprovedAtUtc] IS NOT NULL AND [ApprovedRequestedByUserId] IS NOT NULL AND [ApprovedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [ApprovedByUserId] <> [ApprovedRequestedByUserId]))");
                    table.CheckConstraint("CK_AccountRoots_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [CreatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND [UpdatedByUserId] <> '00000000-0000-0000-0000-000000000000' AND LEN([RootCode]) > 0 AND [RootCode] NOT LIKE N'% %' AND [Version] >= 1 AND [RootClass] IN (N'Stock', N'Customer', N'Supplier')");
                    table.ForeignKey(
                        name: "FK_AccountRoots_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpeningStockPurposeChanges",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MikroCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Purpose = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PreviousPurpose = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ChosenByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChosenAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningStockPurposeChanges", x => new { x.CompanyId, x.Id });
                    table.CheckConstraint("CK_OpeningStockPurposeChanges_Values", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' AND LEN([MikroCode]) > 0 AND [MikroCode] = LTRIM(RTRIM([MikroCode])) AND [Purpose] IN (N'production-input', N'resale') AND ([PreviousPurpose] IS NULL OR ([PreviousPurpose] IN (N'production-input', N'resale') AND [PreviousPurpose] <> [Purpose])) AND [Version] >= 1 AND [ChosenByUserId] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_OpeningStockPurposeChanges_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpeningStockPurposes",
                schema: "accounting",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MikroCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Purpose = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ChosenByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChosenAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpeningStockPurposes", x => new { x.CompanyId, x.MikroCode });
                    table.CheckConstraint("CK_OpeningStockPurposes_Values", "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([MikroCode]) > 0 AND [MikroCode] = LTRIM(RTRIM([MikroCode])) AND [Purpose] IN (N'production-input', N'resale') AND [Version] >= 1 AND [ChosenByUserId] <> '00000000-0000-0000-0000-000000000000'");
                    table.ForeignKey(
                        name: "FK_OpeningStockPurposes_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "organization",
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Journals_Opening",
                schema: "accounting",
                table: "Journals",
                columns: new[] { "CompanyId", "CurrencyId" },
                unique: true,
                filter: "[Kind] = 1 AND [PostingPurpose] = N'accounting.opening-balance'");

            migrationBuilder.CreateIndex(
                name: "UX_AccountRoots_ActiveRoot",
                schema: "accounting",
                table: "AccountRoots",
                columns: new[] { "CompanyId", "RootCode" },
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_OpeningStockPurposeChanges_CodeVersion",
                schema: "accounting",
                table: "OpeningStockPurposeChanges",
                columns: new[] { "CompanyId", "MikroCode", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounting].[Journals] WITH (UPDLOCK, HOLDLOCK)
                           WHERE [Kind] = 1 AND [PostingPurpose] = N'accounting.opening-balance')
                BEGIN
                    THROW 52661, 'An opening journal exists; its one-per-currency index is kept. AddOpeningJournalUniqueness is not rolled back (forward fix).', 1;
                END;
                IF EXISTS (SELECT 1 FROM [accounting].[OpeningStockPurposes] WITH (UPDLOCK, HOLDLOCK))
                   OR EXISTS (SELECT 1 FROM [accounting].[OpeningStockPurposeChanges] WITH (UPDLOCK, HOLDLOCK))
                   OR EXISTS (SELECT 1 FROM [accounting].[AccountRoots] WITH (UPDLOCK, HOLDLOCK))
                BEGIN
                    THROW 52698, 'Opening stock purposes or account roots exist; their tables are kept. AddOpeningJournalUniqueness is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "AccountRoots",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "OpeningStockPurposeChanges",
                schema: "accounting");

            migrationBuilder.DropTable(
                name: "OpeningStockPurposes",
                schema: "accounting");

            migrationBuilder.DropIndex(
                name: "UX_Journals_Opening",
                schema: "accounting",
                table: "Journals");
        }
    }
}
