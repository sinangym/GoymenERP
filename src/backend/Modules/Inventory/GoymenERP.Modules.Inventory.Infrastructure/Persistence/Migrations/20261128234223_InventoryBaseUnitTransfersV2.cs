using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InventoryBaseUnitTransfersV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TransferReceipts_TransferAcceptances_CompanyId_TransferId_LineId",
                schema: "inventory",
                table: "TransferReceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferReversalLines_TransferAcceptances_CompanyId_OriginalTransferId_OriginalLineId",
                schema: "inventory",
                table: "TransferReversalLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferLines_CompanyId_LabelId",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferLines_State",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferDispatchLines_State",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferBuckets_PieceCount",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferBuckets_State",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TransferAcceptances",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "Transfers",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "AcceptanceSequence",
                schema: "inventory",
                table: "TransferReversalLines",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "AcceptanceSequence",
                schema: "inventory",
                table: "TransferReceipts",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AlterColumn<decimal>(
                name: "PlannedKg",
                schema: "inventory",
                table: "TransferLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "PlannedBaseQuantity",
                schema: "inventory",
                table: "TransferLines",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferLines",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "TransferLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferLines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "DifferenceKg",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AlterColumn<decimal>(
                name: "ActualKg",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "ActualBaseQuantity",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DifferenceBaseQuantity",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "TransferBuckets",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseQuantity",
                schema: "inventory",
                table: "TransferBuckets",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferBuckets",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferBuckets",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "TransferBuckets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferBuckets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferBuckets",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<decimal>(
                name: "AcceptedBaseQuantity",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "decimal(38,18)",
                precision: 38,
                scale: 18,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AcceptedBucketsJson",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LabelVersionAfterAcceptance",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferAcceptances",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Transfers_CompanyId_Id_QuantityKind",
                schema: "inventory",
                table: "Transfers",
                columns: new[] { "CompanyId", "Id", "QuantityKind" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_TransferAcceptances",
                schema: "inventory",
                table: "TransferAcceptances",
                columns: new[] { "CompanyId", "TransferId", "LineId", "Sequence" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transfers_QuantityKind",
                schema: "inventory",
                table: "Transfers",
                sql: "[QuantityKind] IN (1,2)");

            migrationBuilder.CreateIndex(
                name: "IX_TransferReversalLines_CompanyId_OriginalTransferId_OriginalLineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReversalLines",
                columns: new[] { "CompanyId", "OriginalTransferId", "OriginalLineId", "AcceptanceSequence" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferReceipts_CompanyId_TransferId_LineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReceipts",
                columns: new[] { "CompanyId", "TransferId", "LineId", "AcceptanceSequence" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferLines_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferLines_CompanyId_TransferId_QuantityKind",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "CompanyId", "TransferId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferLines_State",
                schema: "inventory",
                table: "TransferLines",
                sql: "[Sequence] >= 1 AND [ExpectedLabelVersion] >= 1 AND (([QuantityKind]=1 AND [PlannedKg] IS NOT NULL AND [PlannedKg]>0 AND [PlannedBaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind]=2 AND [PlannedKg] IS NULL AND [PlannedBaseQuantity] IS NOT NULL AND [PlannedBaseQuantity]>0 AND [PlannedBaseQuantity]<100000000000000000000 AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([PlannedBaseQuantity],[QuantityScale])=[PlannedBaseQuantity]))");

            migrationBuilder.CreateIndex(
                name: "IX_TransferDispatchLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferDispatchLines",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferDispatchLines_State",
                schema: "inventory",
                table: "TransferDispatchLines",
                sql: "[LabelVersionAfterDispatch] >= 2 AND (([QuantityKind]=1 AND [ActualKg] IS NOT NULL AND [ActualKg]>0 AND [ActualBaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind]=2 AND [ActualKg] IS NULL AND [ActualBaseQuantity] IS NOT NULL AND [ActualBaseQuantity]>0 AND [ActualBaseQuantity]<100000000000000000000 AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([ActualBaseQuantity],[QuantityScale])=[ActualBaseQuantity])) AND (([QuantityKind]=1 AND [DifferenceKg] IS NOT NULL AND [DifferenceBaseQuantity] IS NULL) OR ([QuantityKind]=2 AND [DifferenceKg] IS NULL AND [DifferenceBaseQuantity] IS NOT NULL AND ROUND([DifferenceBaseQuantity],[QuantityScale])=[DifferenceBaseQuantity]))");

            migrationBuilder.CreateIndex(
                name: "IX_TransferBuckets_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferBuckets",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferBuckets_PieceCount",
                schema: "inventory",
                table: "TransferBuckets",
                sql: "([QuantityKind]=1 AND ([PieceCount] IS NULL OR [PieceCount] > 0)) OR ([QuantityKind]=2 AND [PieceCount] IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferBuckets_State",
                schema: "inventory",
                table: "TransferBuckets",
                sql: "[Sequence] >= 1 AND [OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND (([QuantityKind]=1 AND [QuantityKg] IS NOT NULL AND [QuantityKg]>0 AND [BaseQuantity] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind]=2 AND [QuantityKg] IS NULL AND [BaseQuantity] IS NOT NULL AND [BaseQuantity]>0 AND [BaseQuantity]<100000000000000000000 AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([BaseQuantity],[QuantityScale])=[BaseQuantity]))");

            migrationBuilder.CreateIndex(
                name: "IX_TransferAcceptances_CompanyId_DocumentId_DocumentLineId",
                schema: "inventory",
                table: "TransferAcceptances",
                columns: new[] { "CompanyId", "DocumentId", "DocumentLineId" },
                unique: true,
                filter: "[AcceptedBaseQuantity] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TransferAcceptances_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferAcceptances",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferAcceptances_BaseQuantity",
                schema: "inventory",
                table: "TransferAcceptances",
                sql: "[Sequence]>=1 AND (([QuantityKind]=1 AND [Sequence]=1 AND [AcceptedBaseQuantity] IS NULL AND [LabelVersionAfterAcceptance] IS NULL AND [UnitId] IS NULL AND [UnitProfileId] IS NULL AND [UnitProfileVersion] IS NULL AND [QuantityScale] IS NULL) OR ([QuantityKind]=2 AND [AcceptedBaseQuantity] IS NOT NULL AND [AcceptedBaseQuantity]>0 AND [AcceptedBaseQuantity]<100000000000000000000 AND [LabelVersionAfterAcceptance] IS NOT NULL AND [LabelVersionAfterAcceptance]>=2 AND [UnitId] IS NOT NULL AND [UnitId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileId] IS NOT NULL AND [UnitProfileId]<>'00000000-0000-0000-0000-000000000000' AND [UnitProfileVersion] IS NOT NULL AND [UnitProfileVersion]>0 AND [QuantityScale] IS NOT NULL AND [QuantityScale] BETWEEN 0 AND 28 AND ROUND([AcceptedBaseQuantity],[QuantityScale])=[AcceptedBaseQuantity]))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferAcceptances_Buckets",
                schema: "inventory",
                table: "TransferAcceptances",
                sql: "([QuantityKind]=1 AND [AcceptedBucketsJson] IS NULL) OR ([QuantityKind]=2 AND ([AcceptedBucketsJson] IS NULL OR (ISJSON([AcceptedBucketsJson])=1 AND LEFT([AcceptedBucketsJson],1)='[')))");

            migrationBuilder.AddForeignKey(
                name: "FK_TransferAcceptances_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferAcceptances",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "TransferLines",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferBuckets_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferBuckets",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "TransferLines",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferDispatchLines_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferDispatchLines",
                columns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "TransferLines",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId", "QuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferLines_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "CompanyId", "LabelId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Labels",
                principalColumns: new[] { "CompanyId", "Id", "StockQuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferLines_Transfers_CompanyId_TransferId_QuantityKind",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "CompanyId", "TransferId", "QuantityKind" },
                principalSchema: "inventory",
                principalTable: "Transfers",
                principalColumns: new[] { "CompanyId", "Id", "QuantityKind" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferReceipts_TransferAcceptances_CompanyId_TransferId_LineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReceipts",
                columns: new[] { "CompanyId", "TransferId", "LineId", "AcceptanceSequence" },
                principalSchema: "inventory",
                principalTable: "TransferAcceptances",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId", "Sequence" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferReversalLines_TransferAcceptances_CompanyId_OriginalTransferId_OriginalLineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReversalLines",
                columns: new[] { "CompanyId", "OriginalTransferId", "OriginalLineId", "AcceptanceSequence" },
                principalSchema: "inventory",
                principalTable: "TransferAcceptances",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId", "Sequence" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(InventoryTransferPhysicalMigrationGuardV2.CommandText);
            migrationBuilder.DropForeignKey(
                name: "FK_TransferAcceptances_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferBuckets_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferDispatchLines_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferLines_Labels_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferLines_Transfers_CompanyId_TransferId_QuantityKind",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferReceipts_TransferAcceptances_CompanyId_TransferId_LineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_TransferReversalLines_TransferAcceptances_CompanyId_OriginalTransferId_OriginalLineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReversalLines");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Transfers_CompanyId_Id_QuantityKind",
                schema: "inventory",
                table: "Transfers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transfers_QuantityKind",
                schema: "inventory",
                table: "Transfers");

            migrationBuilder.DropIndex(
                name: "IX_TransferReversalLines_CompanyId_OriginalTransferId_OriginalLineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReversalLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferReceipts_CompanyId_TransferId_LineId_AcceptanceSequence",
                schema: "inventory",
                table: "TransferReceipts");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_TransferLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferLines_CompanyId_LabelId_QuantityKind",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferLines_CompanyId_TransferId_QuantityKind",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferLines_State",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferDispatchLines_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferDispatchLines_State",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropIndex(
                name: "IX_TransferBuckets_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferBuckets_PieceCount",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferBuckets_State",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TransferAcceptances",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropIndex(
                name: "IX_TransferAcceptances_CompanyId_DocumentId_DocumentLineId",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropIndex(
                name: "IX_TransferAcceptances_CompanyId_TransferId_LineId_QuantityKind",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferAcceptances_BaseQuantity",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TransferAcceptances_Buckets",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "Transfers");

            migrationBuilder.DropColumn(
                name: "AcceptanceSequence",
                schema: "inventory",
                table: "TransferReversalLines");

            migrationBuilder.DropColumn(
                name: "AcceptanceSequence",
                schema: "inventory",
                table: "TransferReceipts");

            migrationBuilder.DropColumn(
                name: "PlannedBaseQuantity",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferLines");

            migrationBuilder.DropColumn(
                name: "ActualBaseQuantity",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "DifferenceBaseQuantity",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferDispatchLines");

            migrationBuilder.DropColumn(
                name: "BaseQuantity",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferBuckets");

            migrationBuilder.DropColumn(
                name: "Sequence",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "AcceptedBaseQuantity",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "AcceptedBucketsJson",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "LabelVersionAfterAcceptance",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "QuantityKind",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "QuantityScale",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "UnitId",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "UnitProfileId",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.DropColumn(
                name: "UnitProfileVersion",
                schema: "inventory",
                table: "TransferAcceptances");

            migrationBuilder.AlterColumn<decimal>(
                name: "PlannedKg",
                schema: "inventory",
                table: "TransferLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "DifferenceKg",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ActualKg",
                schema: "inventory",
                table: "TransferDispatchLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "QuantityKg",
                schema: "inventory",
                table: "TransferBuckets",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldPrecision: 18,
                oldScale: 3,
                oldNullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_TransferAcceptances",
                schema: "inventory",
                table: "TransferAcceptances",
                columns: new[] { "CompanyId", "TransferId", "LineId" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferLines_CompanyId_LabelId",
                schema: "inventory",
                table: "TransferLines",
                columns: new[] { "CompanyId", "LabelId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferLines_State",
                schema: "inventory",
                table: "TransferLines",
                sql: "[Sequence] >= 1 AND [ExpectedLabelVersion] >= 1 AND [PlannedKg] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferDispatchLines_State",
                schema: "inventory",
                table: "TransferDispatchLines",
                sql: "[LabelVersionAfterDispatch] >= 2 AND [ActualKg] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferBuckets_PieceCount",
                schema: "inventory",
                table: "TransferBuckets",
                sql: "[PieceCount] IS NULL OR [PieceCount] > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TransferBuckets_State",
                schema: "inventory",
                table: "TransferBuckets",
                sql: "[Sequence] >= 1 AND [OwnerKind] IN (1, 2) AND [CustodianKind] IN (1, 2) AND [Block] IN (1, 2) AND [QuantityKg] > 0");

            migrationBuilder.AddForeignKey(
                name: "FK_TransferReceipts_TransferAcceptances_CompanyId_TransferId_LineId",
                schema: "inventory",
                table: "TransferReceipts",
                columns: new[] { "CompanyId", "TransferId", "LineId" },
                principalSchema: "inventory",
                principalTable: "TransferAcceptances",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransferReversalLines_TransferAcceptances_CompanyId_OriginalTransferId_OriginalLineId",
                schema: "inventory",
                table: "TransferReversalLines",
                columns: new[] { "CompanyId", "OriginalTransferId", "OriginalLineId" },
                principalSchema: "inventory",
                principalTable: "TransferAcceptances",
                principalColumns: new[] { "CompanyId", "TransferId", "LineId" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
