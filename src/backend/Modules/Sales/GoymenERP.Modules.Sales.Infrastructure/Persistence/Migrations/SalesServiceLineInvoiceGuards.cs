using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;

// B2c-3 (SINAN-CEVAP on Issue #1189 7567469098 item 2, 7592231410): migration-only SQL, fixed owner tables, no runtime SQL surface.
// The invoice line guard is SalesPieceLineKilogramGuards' trigger with the service line's unit flag (ServiceUnitIsKilogram) added
// to the immutable column list; Down restores that body verbatim.
internal static class SalesServiceLineInvoiceGuards
{
    internal const string DownGuardSql = """
        IF EXISTS (SELECT 1 FROM [sales].[InvoiceLines] WHERE [ShipmentId] IS NULL)
           OR EXISTS (SELECT 1 FROM [sales].[DraftCancellations] WHERE [InvoicedServiceLinesJson] IS NOT NULL)
        BEGIN
            THROW 52556, 'Service line invoice lines or cancellations keeping invoiced service quantities exist; AllowServiceLineInvoicing is not rolled back (forward fix).', 1;
        END;
        """;

    // The CHECK constraints that name a column whose nullability changes are dropped and added back unchanged around the change
    // (SQL Server refuses ALTER COLUMN on a column a CHECK constraint uses); NULL is unknown there, CK_InvoiceLines_Source decides.
    internal const string LineNoCheck = "[LineNo] >= 1 AND [NoteLineNo] >= 1 AND [PriceBasisRevision] >= 0";

    internal const string IdentityCheck =
        "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [ShipmentId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [DispatchNoteId] <> '00000000-0000-0000-0000-000000000000' AND [SalesOrderId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [SalesOrderLineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [UnitId] <> '00000000-0000-0000-0000-000000000000'";

    internal const string QuantityCheck = "[Quantity] > 0 AND LEN([QuantityText]) > 0 AND LEN([DispatchNoteNumber]) > 0";

    internal static void DropLineChecks(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_InvoiceLines_LineNo", schema: "sales", table: "InvoiceLines");
        migrationBuilder.DropCheckConstraint(name: "CK_InvoiceLines_Identity", schema: "sales", table: "InvoiceLines");
        migrationBuilder.DropCheckConstraint(name: "CK_InvoiceLines_Quantity", schema: "sales", table: "InvoiceLines");
    }

    internal static void AddLineChecks(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddCheckConstraint(name: "CK_InvoiceLines_LineNo", schema: "sales", table: "InvoiceLines", sql: LineNoCheck);
        migrationBuilder.AddCheckConstraint(name: "CK_InvoiceLines_Identity", schema: "sales", table: "InvoiceLines", sql: IdentityCheck);
        migrationBuilder.AddCheckConstraint(name: "CK_InvoiceLines_Quantity", schema: "sales", table: "InvoiceLines", sql: QuantityCheck);
    }

    internal const string InvoiceLineGuardWithServiceLinesSql = """
                ALTER TRIGGER [sales].[TR_InvoiceLines_Guard]
                ON [sales].[InvoiceLines]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted)
                    BEGIN
                        IF EXISTS (SELECT 1 FROM deleted)
                            THROW 51224, 'Sales invoice lines are never deleted; the share is released instead.', 1;
                        RETURN;
                    END;
                    IF EXISTS (SELECT [CompanyId], [InvoiceId], [LineNo], [LineId], [ShipmentId], [DispatchNoteId], [DispatchNoteNumber], [NoteLineNo], [ShipmentDate], [SalesOrderId], [SalesOrderLineId], [PriceBasisRevision], [ProductId], [UnitId], [Quantity], [QuantityText], [UnitPrice], [PriceUnitId], [DiscountPercent], [PricingJson], [TaxJson], [NetUnitPrice], [VatPercent], [WithholdingShare], [NetAmount], [VatAmount], [WithholdingAmount], [FunctionalNetAmount], [FunctionalVatAmount], [FunctionalWithholdingAmount], [FunctionalAdjusted], [FunctionalNeedsReview], [TheoreticalKg], [ActualKg], [ServiceUnitIsKilogram] FROM deleted EXCEPT SELECT [CompanyId], [InvoiceId], [LineNo], [LineId], [ShipmentId], [DispatchNoteId], [DispatchNoteNumber], [NoteLineNo], [ShipmentDate], [SalesOrderId], [SalesOrderLineId], [PriceBasisRevision], [ProductId], [UnitId], [Quantity], [QuantityText], [UnitPrice], [PriceUnitId], [DiscountPercent], [PricingJson], [TaxJson], [NetUnitPrice], [VatPercent], [WithholdingShare], [NetAmount], [VatAmount], [WithholdingAmount], [FunctionalNetAmount], [FunctionalVatAmount], [FunctionalWithholdingAmount], [FunctionalAdjusted], [FunctionalNeedsReview], [TheoreticalKg], [ActualKg], [ServiceUnitIsKilogram] FROM inserted)
                        THROW 51224, 'A sales invoice line is immutable but for its release stamp.', 1;
                    IF EXISTS (SELECT 1 FROM deleted d JOIN inserted i ON i.[CompanyId] = d.[CompanyId] AND i.[InvoiceId] = d.[InvoiceId] AND i.[LineNo] = d.[LineNo]
                               WHERE d.[ReleasedAtUtc] IS NOT NULL AND (i.[ReleasedAtUtc] IS NULL OR i.[ReleasedAtUtc] <> d.[ReleasedAtUtc]))
                        THROW 51224, 'A released sales invoice line stays released.', 1;
                    IF EXISTS (SELECT 1 FROM deleted d JOIN inserted i ON i.[CompanyId] = d.[CompanyId] AND i.[InvoiceId] = d.[InvoiceId] AND i.[LineNo] = d.[LineNo]
                               WHERE d.[ReleasedAtUtc] IS NULL AND i.[ReleasedAtUtc] IS NOT NULL
                                 AND NOT EXISTS (SELECT 1 FROM [sales].[Invoices] v WHERE v.[CompanyId] = i.[CompanyId] AND v.[Id] = i.[InvoiceId] AND v.[State] IN (4, 5, 7)))
                        THROW 51224, 'A share is released only by a rejected or cancelled invoice.', 1;
                END;
                """;
}
