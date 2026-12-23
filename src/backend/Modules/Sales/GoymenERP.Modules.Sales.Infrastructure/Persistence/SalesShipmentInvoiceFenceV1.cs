using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

public enum SalesShipmentInvoiceHoldV1
{
    None = 0,

    /// <summary>An invoice line still holds the shipment.</summary>
    Invoiced = 1,

    /// <summary>The shipment was on a finalized invoice that was later officially cancelled: a posted shipment cost may still
    /// wait for its reversal, which is not read here (fail closed).</summary>
    FinalizedBefore = 2,
}

/// <summary>AG-081: "is this shipment on an invoice?" read in the caller's Serializable transaction, so the range stays locked
/// until the caller commits.</summary>
public static class SalesShipmentInvoiceFenceV1
{
    public static async Task<SalesShipmentInvoiceHoldV1> ReadAsync(DbConnection connection, DbTransaction transaction,
        ICompanyContext company, Guid shipmentId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(company);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || shipmentId == Guid.Empty
            || transaction.IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("The shipment invoice fence needs the company and a Serializable transaction.");
        var companyId = company.CompanyId;
        await using var db = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false).Options, company);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);
        var lines = await (from line in db.InvoiceLines.AsNoTracking()
                           join invoice in db.Invoices.AsNoTracking()
                               on new { line.CompanyId, Id = line.InvoiceId } equals new { invoice.CompanyId, invoice.Id }
                           where line.CompanyId == companyId && line.ShipmentId == shipmentId
                           select new { line.ReleasedAtUtc, invoice.State }).ToListAsync(cancellationToken);
        if (lines.Any(line => line.ReleasedAtUtc is null)) return SalesShipmentInvoiceHoldV1.Invoiced;
        return lines.Any(line => line.State == (int)SalesInvoiceState.OfficiallyCancelled)
            ? SalesShipmentInvoiceHoldV1.FinalizedBefore : SalesShipmentInvoiceHoldV1.None;
    }
}
