using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D208: a draft saved from now on is recorded first (<c>RecordApproval = 0</c>). The expense payment SQL facts written
/// for the approve-then-record order keep exercising it on drafts saved as before the order (<c>RecordApproval</c> NULL),
/// exactly as a draft pending on the migration day. Test-only; the product never writes NULL for a new draft.
/// </summary>
internal sealed class LegacyExpensePaymentDraftsInterceptor : SaveChangesInterceptor
{
    internal static LegacyExpensePaymentDraftsInterceptor Instance { get; } = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Legacy(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Legacy(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Legacy(DbContext? context)
    {
        if (context is null) return;
        foreach (var entry in context.ChangeTracker.Entries<ExpensePaymentRow>().Where(entry => entry.State == EntityState.Added))
            entry.Entity.RecordApproval = null;
    }
}
