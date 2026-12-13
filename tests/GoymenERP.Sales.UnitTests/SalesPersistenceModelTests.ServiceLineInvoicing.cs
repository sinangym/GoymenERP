using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-3 (SINAN-CEVAP #1189 7567469098 item 2, 7592231410): the invoice line's two sources, the active shipment index that skips
/// service lines, the cap index and the cancellation's kept service quantities — and the forward-fix Down (52556).
/// </summary>
public sealed partial class SalesPersistenceModelTests
{
    [Fact]
    public void A_service_invoice_line_has_no_dispatch_facts_and_the_active_shipment_index_skips_it()
    {
        using var context = Context();
        var design = context.GetService<IDesignTimeModel>().Model;
        var line = design.FindEntityType(typeof(InvoiceLineRow))!;
        foreach (var name in new[] { nameof(InvoiceLineRow.ShipmentId), nameof(InvoiceLineRow.DispatchNoteId),
                     nameof(InvoiceLineRow.DispatchNoteNumber), nameof(InvoiceLineRow.NoteLineNo), nameof(InvoiceLineRow.ServiceUnitIsKilogram) })
        {
            Assert.True(line.FindProperty(name)!.IsNullable, name);
        }

        Assert.Equal(SalesDbContext.InvoiceLineSourceConstraint,
            line.GetCheckConstraints().Single(constraint => constraint.Name == "CK_InvoiceLines_Source").Sql);
        var active = line.GetIndexes().Single(index => index.GetDatabaseName() == "UX_InvoiceLines_ActiveShipment");
        Assert.True(active.IsUnique);
        Assert.Equal("[ReleasedAtUtc] IS NULL AND [ShipmentId] IS NOT NULL", active.GetFilter());
        var cap = line.GetIndexes().Single(index => index.GetDatabaseName() == "IX_InvoiceLines_CompanyId_SalesOrderLineId");
        Assert.Equal(["CompanyId", "SalesOrderLineId"], cap.Properties.Select(property => property.Name));
        Assert.False(cap.IsUnique);

        var cancellation = design.FindEntityType(typeof(DraftCancellationRow))!;
        Assert.True(cancellation.FindProperty(nameof(DraftCancellationRow.InvoicedServiceLinesJson))!.IsNullable);
        Assert.Equal("[InvoicedServiceLinesJson] IS NULL OR ISJSON([InvoicedServiceLinesJson]) = 1",
            cancellation.GetCheckConstraints().Single(constraint => constraint.Name == "CK_DraftCancellations_InvoicedServiceLines").Sql);
    }

    [Fact]
    public void The_service_line_invoicing_migration_keeps_the_line_guard_and_its_Down_refuses_first_with_52556()
    {
        var migration = new AllowServiceLineInvoicing();
        var up = Assert.Single(migration.UpOperations.OfType<SqlOperation>()).Sql;
        Assert.Contains("ALTER TRIGGER [sales].[TR_InvoiceLines_Guard]", up, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(up, @"\[ActualKg\], \[ServiceUnitIsKilogram\] FROM").Count);
        // The CHECK constraints over a column whose nullability changes are dropped and added back unchanged around the change.
        var upDrops = migration.UpOperations.OfType<DropCheckConstraintOperation>().Select(item => item.Name).ToArray();
        Assert.Equal(["CK_InvoiceLines_LineNo", "CK_InvoiceLines_Identity", "CK_InvoiceLines_Quantity"], upDrops);
        var readded = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(item => item.Name, item => item.Sql);
        Assert.Equal(SalesServiceLineInvoiceGuards.LineNoCheck, readded["CK_InvoiceLines_LineNo"]);
        Assert.Equal(SalesServiceLineInvoiceGuards.IdentityCheck, readded["CK_InvoiceLines_Identity"]);
        Assert.Equal(SalesServiceLineInvoiceGuards.QuantityCheck, readded["CK_InvoiceLines_Quantity"]);
        Assert.Equal(SalesDbContext.InvoiceLineSourceConstraint, readded["CK_InvoiceLines_Source"]);

        var down = migration.DownOperations.OfType<SqlOperation>().ToArray();
        Assert.Equal(2, down.Length);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52556,", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[ShipmentId] IS NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[InvoicedServiceLinesJson] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Same(down[1], migration.DownOperations[1]);
        Assert.DoesNotContain("ServiceUnitIsKilogram", down[1].Sql, StringComparison.Ordinal);
        Assert.Contains("[TheoreticalKg], [ActualKg] FROM", down[1].Sql, StringComparison.Ordinal);
    }
}
