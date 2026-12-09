using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerInstrumentEndorsement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.AddColumn<Guid>(
                name: "EndorseeCompanyAccountId",
                schema: "finance",
                table: "CustomerInstruments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EndorseePartyId",
                schema: "finance",
                table: "CustomerInstruments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EndorseeCompanyAccountId",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EndorseePartyId",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_Endorsee",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL) OR ([EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [EndorseeCompanyAccountId] <> [CompanyAccountId])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 6 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NOT NULL AND [EndorseePartyId] IS NULL) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] IN (7, 8) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL AND [EndorseePartyId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerInstrumentMovements_CompanyId_EndorseePartyId_EndorseeCompanyAccountId",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                columns: new[] { "CompanyId", "EndorseePartyId", "EndorseeCompanyAccountId" },
                filter: "[EndorseePartyId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstrumentMovements_EndorsedDishonour",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                columns: new[] { "CompanyId", "InstrumentId" },
                unique: true,
                filter: "[FromStatus] = 7 AND [ToStatus] IN (4, 5)");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerInstrumentMovements_Endorsement",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                columns: new[] { "CompanyId", "InstrumentId" },
                unique: true,
                filter: "[ToStatus] = 7");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Endorsee",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "(((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] IN (4, 5))) AND [EndorseePartyId] IS NOT NULL AND [EndorseeCompanyAccountId] IS NOT NULL AND [EndorseePartyId] <> '00000000-0000-0000-0000-000000000000' AND [EndorseeCompanyAccountId] <> '00000000-0000-0000-0000-000000000000') OR (NOT ((ISNULL([FromStatus], 0) = 1 AND [ToStatus] = 7) OR (ISNULL([FromStatus], 0) = 7 AND [ToStatus] IN (4, 5))) AND [EndorseePartyId] IS NULL AND [EndorseeCompanyAccountId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[ToStatus] IN (1, 2, 3, 4, 5, 6, 7, 8) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6, 7, 8))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix (P2-f1a): an endorsed instrument or an endorsement step is a recorded party fact (a closed
            // receivable and a closed supplier debt, or their re-opening); the rollback refuses before any drop while one
            // exists. A store with no endorsement rolls back freely.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [finance].[CustomerInstruments]
                        WHERE [Status] IN (7, 8) OR [EndorseePartyId] IS NOT NULL OR [EndorseeCompanyAccountId] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [finance].[CustomerInstrumentMovements]
                        WHERE [ToStatus] IN (7, 8) OR [FromStatus] IN (7, 8) OR [EndorseePartyId] IS NOT NULL
                            OR [EndorseeCompanyAccountId] IS NOT NULL)
                BEGIN
                    THROW 52572, 'Customer instrument endorsements exist; AddCustomerInstrumentEndorsement is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_Endorsee",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropIndex(
                name: "IX_CustomerInstrumentMovements_CompanyId_EndorseePartyId_EndorseeCompanyAccountId",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropIndex(
                name: "UX_CustomerInstrumentMovements_EndorsedDishonour",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropIndex(
                name: "UX_CustomerInstrumentMovements_Endorsement",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Endorsee",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EndorseeCompanyAccountId",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropColumn(
                name: "EndorseePartyId",
                schema: "finance",
                table: "CustomerInstruments");

            migrationBuilder.DropColumn(
                name: "EndorseeCompanyAccountId",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.DropColumn(
                name: "EndorseePartyId",
                schema: "finance",
                table: "CustomerInstrumentMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstruments_State",
                schema: "finance",
                table: "CustomerInstruments",
                sql: "([Status] IN (1, 6) AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 2 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 3 AND [TreasuryAccountId] IS NOT NULL AND [CollectionSourceId] IS NOT NULL) OR ([Status] = 4 AND [Kind] = 1 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL) OR ([Status] = 5 AND [Kind] = 2 AND [TreasuryAccountId] IS NULL AND [CollectionSourceId] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerInstrumentMovements_Status",
                schema: "finance",
                table: "CustomerInstrumentMovements",
                sql: "[ToStatus] IN (1, 2, 3, 4, 5, 6) AND ([FromStatus] IS NULL OR [FromStatus] IN (1, 2, 3, 4, 5, 6))");
        }
    }
}
