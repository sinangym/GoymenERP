using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// AG-177 (ALS-D114, ALS-D116, R18 decision 5): the accepted excess of an order line, the explicit delivery slice link and the recorded
    /// overdelivery judgement of a receipt, and the separate overdelivery decision of a bulk receipt. Existing rows stay unknown (null);
    /// no link is invented for them. Down refuses (THROW 52626) while any of these facts exists.
    /// </summary>
    public partial class AddGoodsReceiptOverdelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_Shares",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Decision",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Variance",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.AddColumn<decimal>(
                name: "AcceptedExcess",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<long>(
                name: "DeliveryScheduleVersion",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeliverySliceId",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LineExcessQuantity",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryApprovalPercent",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OverdeliveryDecidedAtUtc",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverdeliveryDecidedBy",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverdeliveryDecisionReason",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryExcessQuantity",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryExpectedQuantity",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OverdeliveryOutcome",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OverdeliveryPolicyVersion",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryWarningPercent",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DeliveryScheduleVersion",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeliverySliceId",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LineExcessQuantity",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryApprovalPercent",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryExpectedQuantity",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OverdeliveryOutcome",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OverdeliveryPolicyVersion",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverdeliveryWarningPercent",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_Shares",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                sql: "[Ordered] > 0 AND [Technical] >= 0 AND [Accepted] >= 0 AND [Cancelled] >= 0 AND [Closed] >= 0 AND [DefinitiveReturned] >= 0 AND [AcceptedExcess] >= 0 AND [Technical] + [Accepted] + [Cancelled] + [Closed] + [DefinitiveReturned] <= [Ordered] + [AcceptedExcess] AND ([AcceptedExcess] = 0 OR [Technical] + [Accepted] + [Cancelled] + [Closed] + [DefinitiveReturned] = [Ordered] + [AcceptedExcess])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Decision",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                sql: "(([DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2)) AND (([OverdeliveryDecidedBy] IS NULL AND [OverdeliveryDecidedAtUtc] IS NULL AND [OverdeliveryDecisionReason] IS NULL) OR ([OverdeliveryDecidedBy] IS NOT NULL AND LEN([OverdeliveryDecidedBy]) > 0 AND [OverdeliveryDecidedAtUtc] IS NOT NULL AND [OverdeliveryOutcome] IS NOT NULL AND [OverdeliveryOutcome] = 4 AND [OverdeliveryDecidedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2)) AND (([Status] = 1 AND [DecisionReason] IS NULL AND [OverdeliveryDecisionReason] IS NULL AND (([DecidedBy] IS NULL AND [KilogramsPerUnit] IS NULL AND [VarianceOutcome] IN (3, 4)) OR ([OverdeliveryDecidedBy] IS NULL AND [OverdeliveryOutcome] IS NOT NULL AND [OverdeliveryOutcome] = 4))) OR ([Status] = 2 AND [DecisionReason] IS NULL AND [OverdeliveryDecisionReason] IS NULL AND ([OverdeliveryOutcome] IS NULL OR [OverdeliveryOutcome] <> 4 OR [OverdeliveryDecidedBy] IS NOT NULL)) OR ([Status] = 3 AND (([DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0 AND [OverdeliveryDecisionReason] IS NULL) OR ([DecisionReason] IS NULL AND [OverdeliveryDecisionReason] IS NOT NULL AND LEN([OverdeliveryDecisionReason]) > 0))))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Overdelivery",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                sql: "([OverdeliveryOutcome] IS NULL AND [OverdeliveryExpectedQuantity] IS NULL AND [OverdeliveryExcessQuantity] IS NULL AND [LineExcessQuantity] IS NULL AND [OverdeliveryWarningPercent] IS NULL AND [OverdeliveryApprovalPercent] IS NULL AND [OverdeliveryPolicyVersion] IS NULL) OR ([OverdeliveryOutcome] IS NOT NULL AND [OverdeliveryOutcome] IN (1, 2, 3, 4) AND [OverdeliveryExpectedQuantity] IS NOT NULL AND [OverdeliveryExpectedQuantity] >= 0 AND [OverdeliveryExcessQuantity] IS NOT NULL AND [LineExcessQuantity] IS NOT NULL AND [LineExcessQuantity] >= 0 AND [LineExcessQuantity] <= [OverdeliveryExcessQuantity] AND (([OverdeliveryOutcome] = 1 AND [OverdeliveryExcessQuantity] = 0) OR ([OverdeliveryOutcome] <> 1 AND [OverdeliveryExcessQuantity] > 0)) AND (([OverdeliveryWarningPercent] IS NULL AND [OverdeliveryApprovalPercent] IS NULL AND [OverdeliveryPolicyVersion] IS NULL) OR ([OverdeliveryWarningPercent] IS NOT NULL AND [OverdeliveryApprovalPercent] IS NOT NULL AND [OverdeliveryPolicyVersion] IS NOT NULL AND [OverdeliveryWarningPercent] >= 0 AND [OverdeliveryWarningPercent] <= [OverdeliveryApprovalPercent] AND [OverdeliveryApprovalPercent] <= 100 AND [OverdeliveryPolicyVersion] >= 1)) AND ([OverdeliveryOutcome] IN (1, 4) OR [OverdeliveryPolicyVersion] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_SliceLink",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                sql: "([DeliverySliceId] IS NULL AND [DeliveryScheduleVersion] IS NULL) OR ([DeliverySliceId] IS NOT NULL AND [DeliverySliceId] <> '00000000-0000-0000-0000-000000000000' AND [DeliveryScheduleVersion] IS NOT NULL AND [DeliveryScheduleVersion] >= 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Variance",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                sql: "[VarianceOutcome] IN (1, 2, 3, 4) AND [ReceivedQuantityKg] > 0 AND ([ExpectedQuantityKg] > 0 OR ([ExpectedQuantityKg] = 0 AND [OverdeliveryOutcome] IS NOT NULL AND [OverdeliveryOutcome] = 4)) AND ([TolerancePercent] IS NULL OR ([TolerancePercent] >= 0 AND [TolerancePercent] <= 100)) AND (([VarianceOutcome] = 4 AND [TolerancePercent] IS NULL) OR ([VarianceOutcome] IN (2, 3) AND [TolerancePercent] IS NOT NULL) OR [VarianceOutcome] = 1) AND (([KilogramsPerUnit] IS NULL AND ([VarianceOutcome] <> 2 OR [VarianceAcknowledged] = 1) AND ([Status] <> 2 OR [VarianceOutcome] IN (1, 2) OR [DecidedBy] IS NOT NULL)) OR ([KilogramsPerUnit] IS NOT NULL AND [KilogramsPerUnit] > 0 AND [DecidedBy] IS NULL AND ([Status] = 2 OR ([OverdeliveryOutcome] IS NOT NULL AND [OverdeliveryOutcome] = 4))))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseAcceptanceShares_Overdelivery",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                sql: "([OverdeliveryOutcome] IS NULL AND [OverdeliveryExpectedQuantity] IS NULL AND [LineExcessQuantity] IS NULL AND [OverdeliveryWarningPercent] IS NULL AND [OverdeliveryApprovalPercent] IS NULL AND [OverdeliveryPolicyVersion] IS NULL) OR ([OverdeliveryOutcome] IS NOT NULL AND [OverdeliveryOutcome] IN (1, 2, 3, 4) AND [OverdeliveryExpectedQuantity] IS NOT NULL AND [OverdeliveryExpectedQuantity] >= 0 AND [LineExcessQuantity] IS NOT NULL AND [LineExcessQuantity] >= 0 AND [LineExcessQuantity] <= [Quantity] AND ([OverdeliveryOutcome] <> 1 OR [LineExcessQuantity] = 0) AND (([OverdeliveryWarningPercent] IS NULL AND [OverdeliveryApprovalPercent] IS NULL AND [OverdeliveryPolicyVersion] IS NULL) OR ([OverdeliveryWarningPercent] IS NOT NULL AND [OverdeliveryApprovalPercent] IS NOT NULL AND [OverdeliveryPolicyVersion] IS NOT NULL AND [OverdeliveryWarningPercent] >= 0 AND [OverdeliveryWarningPercent] <= [OverdeliveryApprovalPercent] AND [OverdeliveryApprovalPercent] <= 100 AND [OverdeliveryPolicyVersion] >= 1)) AND ([OverdeliveryOutcome] IN (1, 4) OR [OverdeliveryPolicyVersion] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseAcceptanceShares_SliceLink",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares",
                sql: "([DeliverySliceId] IS NULL AND [DeliveryScheduleVersion] IS NULL) OR ([DeliverySliceId] IS NOT NULL AND [DeliverySliceId] <> '00000000-0000-0000-0000-000000000000' AND [DeliveryScheduleVersion] IS NOT NULL AND [DeliveryScheduleVersion] >= 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [purchasing].[PurchaseOrderLines] WITH (UPDLOCK, HOLDLOCK) WHERE [AcceptedExcess] <> 0)
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseAcceptanceShares] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DeliverySliceId] IS NOT NULL OR [OverdeliveryOutcome] IS NOT NULL)
                    OR EXISTS (SELECT 1 FROM [purchasing].[PurchaseGoodsReceiptBatches] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [DeliverySliceId] IS NOT NULL OR [OverdeliveryOutcome] IS NOT NULL OR [OverdeliveryDecidedBy] IS NOT NULL)
                BEGIN
                    THROW 52626, 'Judged, slice-linked or overdelivered goods receipts exist; AddGoodsReceiptOverdelivery is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseOrderLines_Shares",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Decision",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Overdelivery",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_SliceLink",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Variance",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseAcceptanceShares_Overdelivery",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PurchaseAcceptanceShares_SliceLink",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "AcceptedExcess",
                schema: "purchasing",
                table: "PurchaseOrderLines");

            migrationBuilder.DropColumn(
                name: "DeliveryScheduleVersion",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "DeliverySliceId",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "LineExcessQuantity",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryApprovalPercent",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryDecidedAtUtc",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryDecidedBy",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryDecisionReason",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryExcessQuantity",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryExpectedQuantity",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryOutcome",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryPolicyVersion",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "OverdeliveryWarningPercent",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches");

            migrationBuilder.DropColumn(
                name: "DeliveryScheduleVersion",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "DeliverySliceId",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "LineExcessQuantity",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "OverdeliveryApprovalPercent",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "OverdeliveryExpectedQuantity",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "OverdeliveryOutcome",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "OverdeliveryPolicyVersion",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.DropColumn(
                name: "OverdeliveryWarningPercent",
                schema: "purchasing",
                table: "PurchaseAcceptanceShares");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseOrderLines_Shares",
                schema: "purchasing",
                table: "PurchaseOrderLines",
                sql: "[Ordered] > 0 AND [Technical] >= 0 AND [Accepted] >= 0 AND [Cancelled] >= 0 AND [Closed] >= 0 AND [DefinitiveReturned] >= 0 AND [Technical] + [Accepted] + [Cancelled] + [Closed] + [DefinitiveReturned] <= [Ordered]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Decision",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                sql: "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecisionReason] IS NULL AND (([DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL) OR ([DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2))) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [PreparedBy] COLLATE Latin1_General_100_BIN2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PurchaseGoodsReceiptBatches_Variance",
                schema: "purchasing",
                table: "PurchaseGoodsReceiptBatches",
                sql: "[VarianceOutcome] IN (1, 2, 3, 4) AND [ExpectedQuantityKg] > 0 AND [ReceivedQuantityKg] > 0 AND ([TolerancePercent] IS NULL OR ([TolerancePercent] >= 0 AND [TolerancePercent] <= 100)) AND (([VarianceOutcome] = 4 AND [TolerancePercent] IS NULL) OR ([VarianceOutcome] IN (2, 3) AND [TolerancePercent] IS NOT NULL) OR [VarianceOutcome] = 1) AND (([KilogramsPerUnit] IS NULL AND ([VarianceOutcome] <> 2 OR [VarianceAcknowledged] = 1) AND ([Status] <> 2 OR [VarianceOutcome] IN (1, 2) OR [DecidedBy] IS NOT NULL)) OR ([KilogramsPerUnit] IS NOT NULL AND [KilogramsPerUnit] > 0 AND [Status] = 2 AND [DecidedBy] IS NULL))");
        }
    }
}
