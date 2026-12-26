using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReturnFinanceRefusalClosure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_Facts",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_MakerChecker",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_State",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturnAttempts_Command",
                schema: "sales",
                table: "CustomerReturnAttempts");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FinanceClosedAtUtc",
                schema: "sales",
                table: "CustomerReturns",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FinanceClosedBy",
                schema: "sales",
                table: "CustomerReturns",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FinanceClosureReason",
                schema: "sales",
                table: "CustomerReturns",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FinanceRefusalCode",
                schema: "sales",
                table: "CustomerReturns",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FinanceRefusalId",
                schema: "sales",
                table: "CustomerReturns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_Facts",
                schema: "sales",
                table: "CustomerReturns",
                sql: "([RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL AND [FinanceClosedBy] IS NULL AND [FinanceClosedAtUtc] IS NULL AND [FinanceClosureReason] IS NULL AND [FinanceRefusalId] IS NULL AND [FinanceRefusalCode] IS NULL AND (([State] = 1 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 1) OR ([State] = 2 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 2) OR ([State] = 3 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 3) OR ([State] = 4 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NOT NULL AND LEN([FinalizedBy]) > 0 AND [FinalizedAtUtc] IS NOT NULL AND [FinalizationSequence] >= 1 AND [Version] >= 4))) OR ([State] = 5 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [RejectedBy] IS NOT NULL AND LEN([RejectedBy]) > 0 AND [RejectedAtUtc] IS NOT NULL AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0) AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL AND [FinanceClosedBy] IS NULL AND [FinanceClosedAtUtc] IS NULL AND [FinanceClosureReason] IS NULL AND [FinanceRefusalId] IS NULL AND [FinanceRefusalCode] IS NULL AND [Version] >= 3) OR ([State] = 6 AND (([SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL)) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [CancelledBy] IS NOT NULL AND LEN([CancelledBy]) > 0 AND [CancelledAtUtc] IS NOT NULL AND ([CancellationReason] IS NULL OR LEN([CancellationReason]) > 0) AND [FinanceClosedBy] IS NULL AND [FinanceClosedAtUtc] IS NULL AND [FinanceClosureReason] IS NULL AND [FinanceRefusalId] IS NULL AND [FinanceRefusalCode] IS NULL AND [Version] >= 2) OR ([State] = 7 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL AND [FinanceClosedBy] IS NOT NULL AND LEN([FinanceClosedBy]) > 0 AND [FinanceClosedAtUtc] IS NOT NULL AND [FinanceClosureReason] IS NOT NULL AND LEN([FinanceClosureReason]) > 0 AND [FinanceRefusalId] IS NOT NULL AND [FinanceRefusalId] <> '00000000-0000-0000-0000-000000000000' AND [FinanceRefusalCode] IS NOT NULL AND LEN([FinanceRefusalCode]) > 0 AND [Version] >= 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_MakerChecker",
                schema: "sales",
                table: "CustomerReturns",
                sql: "([ApprovedBy] IS NULL OR ([ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) AND ([RejectedBy] IS NULL OR ([RejectedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) AND ([FinanceClosedBy] IS NULL OR ([FinanceClosedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 AND [FinanceClosedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2 AND [FinanceClosedBy] COLLATE Latin1_General_100_BIN2 <> [ApprovedBy] COLLATE Latin1_General_100_BIN2))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_State",
                schema: "sales",
                table: "CustomerReturns",
                sql: "[State] IN (1, 2, 3, 4, 5, 6, 7)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturnAttempts_Command",
                schema: "sales",
                table: "CustomerReturnAttempts",
                sql: "[CommandName] IN (N'sales.customer-return.create.v1', N'sales.customer-return.submit.v1', N'sales.customer-return.approve.v1', N'sales.customer-return.finalize.v1', N'sales.customer-return.reject.v1', N'sales.customer-return.cancel.v1', N'sales.customer-return.close-after-finance-refusal.v1')");

            // KT-16 / YOL-D153: one more allowed step, Approved (3) -> FinanceRefusedClosed (7); 7 is terminal (d.State >= 4).
            migrationBuilder.Sql("""
                ALTER TRIGGER [sales].[TR_CustomerReturns_Guard]
                ON [sales].[CustomerReturns]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (
                        SELECT 1
                        FROM deleted AS d
                        LEFT JOIN inserted AS i ON i.[Id] = d.[Id]
                        WHERE i.[Id] IS NULL
                           OR d.[State] >= 4
                           OR NOT ((d.[State] = 1 AND i.[State] IN (2, 6))
                                   OR (d.[State] = 2 AND i.[State] IN (3, 5, 6))
                                   OR (d.[State] = 3 AND i.[State] IN (4, 7)))
                           OR i.[Version] <> d.[Version] + 1
                           OR EXISTS (
                               SELECT d.[CompanyId], d.[OriginalInvoiceId], d.[OriginalDocumentNo] COLLATE Latin1_General_100_BIN2, d.[PartyId],
                                      d.[CompanyAccountId], d.[CurrencyId], d.[AmountScale], d.[ExchangeRate], d.[FunctionalCurrencyId],
                                      d.[FunctionalScale], d.[ShipmentId], d.[CustomerDocumentNo], d.[CustomerDocumentDate],
                                      d.[CreatedBy] COLLATE Latin1_General_100_BIN2, d.[CreatedAtUtc], d.[NetAmount], d.[VatAmount],
                                      d.[WithholdingAmount], d.[LineTotalAmount], d.[FunctionalNetAmount], d.[FunctionalVatAmount],
                                      d.[FunctionalWithholdingAmount], d.[FunctionalLineTotalAmount], d.[NeedsReview], d.[LineCount],
                                      d.[LinesJson] COLLATE Latin1_General_100_BIN2, d.[CorrelationId] COLLATE Latin1_General_100_BIN2
                               EXCEPT
                               SELECT i.[CompanyId], i.[OriginalInvoiceId], i.[OriginalDocumentNo] COLLATE Latin1_General_100_BIN2, i.[PartyId],
                                      i.[CompanyAccountId], i.[CurrencyId], i.[AmountScale], i.[ExchangeRate], i.[FunctionalCurrencyId],
                                      i.[FunctionalScale], i.[ShipmentId], i.[CustomerDocumentNo], i.[CustomerDocumentDate],
                                      i.[CreatedBy] COLLATE Latin1_General_100_BIN2, i.[CreatedAtUtc], i.[NetAmount], i.[VatAmount],
                                      i.[WithholdingAmount], i.[LineTotalAmount], i.[FunctionalNetAmount], i.[FunctionalVatAmount],
                                      i.[FunctionalWithholdingAmount], i.[FunctionalLineTotalAmount], i.[NeedsReview], i.[LineCount],
                                      i.[LinesJson] COLLATE Latin1_General_100_BIN2, i.[CorrelationId] COLLATE Latin1_General_100_BIN2)
                           OR (d.[State] >= 2 AND EXISTS (
                               SELECT d.[SubmittedBy] COLLATE Latin1_General_100_BIN2, d.[SubmittedAtUtc]
                               EXCEPT
                               SELECT i.[SubmittedBy] COLLATE Latin1_General_100_BIN2, i.[SubmittedAtUtc]))
                           OR (d.[State] >= 3 AND EXISTS (
                               SELECT d.[ApprovedBy] COLLATE Latin1_General_100_BIN2, d.[ApprovedAtUtc]
                               EXCEPT
                               SELECT i.[ApprovedBy] COLLATE Latin1_General_100_BIN2, i.[ApprovedAtUtc])))
                    BEGIN
                        THROW 51255, 'A sales customer return keeps its document, lines and totals and takes one allowed step only.', 1;
                    END;
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a return closed after Finance's refusal, or an attempt of the new command, is evidence the previous model
            // cannot hold. The guard refuses (52703) before anything is dropped; then the earlier trigger comes back.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[CustomerReturns] WHERE [State] = 7 OR [FinanceClosedBy] IS NOT NULL)
                   OR EXISTS (SELECT 1 FROM [sales].[CustomerReturnAttempts]
                              WHERE [CommandName] = N'sales.customer-return.close-after-finance-refusal.v1')
                BEGIN
                    THROW 52703, 'Sales customer returns were closed after a Finance refusal; AddCustomerReturnFinanceRefusalClosure is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.Sql("""
                ALTER TRIGGER [sales].[TR_CustomerReturns_Guard]
                ON [sales].[CustomerReturns]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (
                        SELECT 1
                        FROM deleted AS d
                        LEFT JOIN inserted AS i ON i.[Id] = d.[Id]
                        WHERE i.[Id] IS NULL
                           OR d.[State] >= 4
                           OR NOT ((d.[State] = 1 AND i.[State] IN (2, 6))
                                   OR (d.[State] = 2 AND i.[State] IN (3, 5, 6))
                                   OR (d.[State] = 3 AND i.[State] = 4))
                           OR i.[Version] <> d.[Version] + 1
                           OR EXISTS (
                               SELECT d.[CompanyId], d.[OriginalInvoiceId], d.[OriginalDocumentNo] COLLATE Latin1_General_100_BIN2, d.[PartyId],
                                      d.[CompanyAccountId], d.[CurrencyId], d.[AmountScale], d.[ExchangeRate], d.[FunctionalCurrencyId],
                                      d.[FunctionalScale], d.[ShipmentId], d.[CustomerDocumentNo], d.[CustomerDocumentDate],
                                      d.[CreatedBy] COLLATE Latin1_General_100_BIN2, d.[CreatedAtUtc], d.[NetAmount], d.[VatAmount],
                                      d.[WithholdingAmount], d.[LineTotalAmount], d.[FunctionalNetAmount], d.[FunctionalVatAmount],
                                      d.[FunctionalWithholdingAmount], d.[FunctionalLineTotalAmount], d.[NeedsReview], d.[LineCount],
                                      d.[LinesJson] COLLATE Latin1_General_100_BIN2, d.[CorrelationId] COLLATE Latin1_General_100_BIN2
                               EXCEPT
                               SELECT i.[CompanyId], i.[OriginalInvoiceId], i.[OriginalDocumentNo] COLLATE Latin1_General_100_BIN2, i.[PartyId],
                                      i.[CompanyAccountId], i.[CurrencyId], i.[AmountScale], i.[ExchangeRate], i.[FunctionalCurrencyId],
                                      i.[FunctionalScale], i.[ShipmentId], i.[CustomerDocumentNo], i.[CustomerDocumentDate],
                                      i.[CreatedBy] COLLATE Latin1_General_100_BIN2, i.[CreatedAtUtc], i.[NetAmount], i.[VatAmount],
                                      i.[WithholdingAmount], i.[LineTotalAmount], i.[FunctionalNetAmount], i.[FunctionalVatAmount],
                                      i.[FunctionalWithholdingAmount], i.[FunctionalLineTotalAmount], i.[NeedsReview], i.[LineCount],
                                      i.[LinesJson] COLLATE Latin1_General_100_BIN2, i.[CorrelationId] COLLATE Latin1_General_100_BIN2)
                           OR (d.[State] >= 2 AND EXISTS (
                               SELECT d.[SubmittedBy] COLLATE Latin1_General_100_BIN2, d.[SubmittedAtUtc]
                               EXCEPT
                               SELECT i.[SubmittedBy] COLLATE Latin1_General_100_BIN2, i.[SubmittedAtUtc]))
                           OR (d.[State] >= 3 AND EXISTS (
                               SELECT d.[ApprovedBy] COLLATE Latin1_General_100_BIN2, d.[ApprovedAtUtc]
                               EXCEPT
                               SELECT i.[ApprovedBy] COLLATE Latin1_General_100_BIN2, i.[ApprovedAtUtc])))
                    BEGIN
                        THROW 51255, 'A sales customer return keeps its document, lines and totals and takes one allowed step only.', 1;
                    END;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_Facts",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_MakerChecker",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturns_State",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CustomerReturnAttempts_Command",
                schema: "sales",
                table: "CustomerReturnAttempts");

            migrationBuilder.DropColumn(
                name: "FinanceClosedAtUtc",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropColumn(
                name: "FinanceClosedBy",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropColumn(
                name: "FinanceClosureReason",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropColumn(
                name: "FinanceRefusalCode",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.DropColumn(
                name: "FinanceRefusalId",
                schema: "sales",
                table: "CustomerReturns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_Facts",
                schema: "sales",
                table: "CustomerReturns",
                sql: "([RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL AND (([State] = 1 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 1) OR ([State] = 2 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 2) OR ([State] = 3 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 3) OR ([State] = 4 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NOT NULL AND LEN([FinalizedBy]) > 0 AND [FinalizedAtUtc] IS NOT NULL AND [FinalizationSequence] >= 1 AND [Version] >= 4))) OR ([State] = 5 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [RejectedBy] IS NOT NULL AND LEN([RejectedBy]) > 0 AND [RejectedAtUtc] IS NOT NULL AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0) AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL AND [Version] >= 3) OR ([State] = 6 AND (([SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL)) AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [CancelledBy] IS NOT NULL AND LEN([CancelledBy]) > 0 AND [CancelledAtUtc] IS NOT NULL AND ([CancellationReason] IS NULL OR LEN([CancellationReason]) > 0) AND [Version] >= 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_MakerChecker",
                schema: "sales",
                table: "CustomerReturns",
                sql: "([ApprovedBy] IS NULL OR ([ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) AND ([RejectedBy] IS NULL OR ([RejectedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturns_State",
                schema: "sales",
                table: "CustomerReturns",
                sql: "[State] IN (1, 2, 3, 4, 5, 6)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CustomerReturnAttempts_Command",
                schema: "sales",
                table: "CustomerReturnAttempts",
                sql: "[CommandName] IN (N'sales.customer-return.create.v1', N'sales.customer-return.submit.v1', N'sales.customer-return.approve.v1', N'sales.customer-return.finalize.v1', N'sales.customer-return.reject.v1', N'sales.customer-return.cancel.v1')");
        }
    }
}
