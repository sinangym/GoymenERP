using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>kural: the coils that left beyond a subcontract order, read on the request's connection or in another module's transaction.</summary>
public sealed partial class SubcontractCoilExcessReader : ISubcontractCoilExcessReadPortV1, IUnreturnedSubcontractMaterialReadPortV1, IAsyncDisposable
{
    private readonly InventoryDbContext context;
    private readonly ICompanyContext company;
    private readonly bool ownsContext;

    internal SubcontractCoilExcessReader(InventoryDbContext context, ICompanyContext company, bool ownsContext = false)
    {
        this.context = context;
        this.company = company;
        this.ownsContext = ownsContext;
    }

    /// <summary>Reads in the owner's open transaction; it is not committed, rolled back or closed here.</summary>
    public static async Task<SubcontractCoilExcessReader> EnlistAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty || connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection))
            throw new InvalidOperationException("Inventory requires a company and the owner's open transaction.");
        var company = new CompanyContext();
        company.Set(companyId);
        var context = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false).Options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            return new(context, company, ownsContext: true);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public async Task<SubcontractCoilExcessAnswerV1> ReadAsync(Guid companyId, Guid serviceOrderId, CancellationToken cancellationToken = default)
    {
        if (companyId == Guid.Empty || serviceOrderId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId) return Unavailable();
        try
        {
            var rows = await context.TransferCoilExcesses.AsNoTracking().Where(row => row.SubcontractOrderId == serviceOrderId
                    && !context.TransferDispatchCancellations.Any(cancelled => cancelled.TransferId == row.TransferId))
                .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.TransferId).ThenBy(row => row.LabelId).ToListAsync(cancellationToken);
            return new(rows.Count == 0 ? SubcontractCoilExcessOutcomeV1.None : SubcontractCoilExcessOutcomeV1.Found, serviceOrderId,
                [.. rows.Select(row => new SubcontractCoilExcessV1(row.TransferId, row.LabelId, row.ProductId, Kilograms.Of(row.CoilKg).ToString(),
                    Kilograms.Of(row.ExcessKg).ToString(), 1, row.RecordedAtUtc))]);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unavailable();
        }

        SubcontractCoilExcessAnswerV1 Unavailable() => new(SubcontractCoilExcessOutcomeV1.Unavailable, serviceOrderId, []);
    }

    public ValueTask DisposeAsync() => ownsContext ? context.DisposeAsync() : ValueTask.CompletedTask;
}
