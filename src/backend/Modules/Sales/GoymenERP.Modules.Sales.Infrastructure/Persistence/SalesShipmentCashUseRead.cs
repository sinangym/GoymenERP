using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// S10: <see cref="ISalesShipmentCashUseReadV1"/> over Sales' own append-only cash-use ledger — the
/// persisted fact of what cash shipments used, never recomputed from orders or the UI. Untracked; writes nothing; carries no
/// authority. The rows are the account's in the currency (the gate's own scope: one account, the order currency), read with the
/// company filter and an explicit company predicate; the invoice attribution is the gate's (<see cref="SalesShipmentCashUseLedger"/>).
/// <c>Version</c> is the row count and the last row id, enough for a caller to log what it measured.
/// </summary>
public sealed class SalesShipmentCashUseRead(SalesDbContext context, ICompanyContext companyContext) : ISalesShipmentCashUseReadV1
{
    public async Task<SalesShipmentCashUseV1?> ReadAsync(Guid companyId, Guid partyId, Guid companyAccountId, Guid currencyId,
        CancellationToken cancellationToken = default)
    {
        if (companyId == Guid.Empty || partyId == Guid.Empty || companyAccountId == Guid.Empty || currencyId == Guid.Empty)
        {
            throw new ArgumentException("Şirket, cari, hesap ve döviz kimlikleri boş olamaz.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            // Another company's (or an unresolved) request never reads: null, the caller refuses as unavailable.
            return null;
        }

        var rows = await context.ShipmentCashUses.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.CompanyAccountId == companyAccountId && row.CurrencyId == currencyId)
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        var invoices = await SalesShipmentCashUseLedger.InvoicesAsync(context, rows, cancellationToken);
        var version = rows.Count == 0
            ? "0"
            : string.Create(CultureInfo.InvariantCulture, $"{rows.Count}:{rows[^1].Id:N}");
        return new SalesShipmentCashUseV1(companyId, partyId, companyAccountId, currencyId, SalesShipmentCashUseLedger.Held(rows),
            invoices, version);
    }
}
