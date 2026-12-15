using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    /// <summary>
    /// KLN-D130: the rejection mark is all three facts or none. A mark is only on a Draft (1), comes with the replay history, has a
    /// non-blank reason, and its rejecter is never the order's current preparer (binary comparison, the domain's ordinal rule, as
    /// <see cref="OrderApprovalCheck"/>). A CHECK passes on UNKNOWN, so every fact is tested with IS [NOT] NULL.
    /// </summary>
    internal const string OrderRejectionCheck =
        "([RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL) "
        + "OR ([RejectedBy] IS NOT NULL AND LEN([RejectedBy]) > 0 AND [RejectedAtUtc] IS NOT NULL "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 AND [Status] = 1 AND [ApprovalReturnHistoryJson] IS NOT NULL "
        + "AND [RejectedBy] COLLATE " + IdentityCollation + " <> COALESCE([CurrentPreparedBy], [CreatedBy]) COLLATE " + IdentityCollation + ")";

    /// <summary>KLN-D130: the rejection/resubmission replay history is absent or a JSON array.</summary>
    internal const string OrderApprovalReturnHistoryCheck =
        "[ApprovalReturnHistoryJson] IS NULL OR (ISJSON([ApprovalReturnHistoryJson]) = 1 AND LEFT([ApprovalReturnHistoryJson], 1) = N'[')";

    private static void ConfigureOrderRejections(ModelBuilder modelBuilder)
    {
        var order = modelBuilder.Entity<PurchaseOrderRow>();
        order.Property(x => x.RejectedBy).HasMaxLength(128);
        order.Property(x => x.RejectionReason).HasMaxLength(4000);
        order.Property(x => x.ApprovalReturnHistoryJson).HasColumnType("nvarchar(max)");
        order.ToTable("PurchaseOrders", Schema, table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrders_Rejection", OrderRejectionCheck);
            table.HasCheckConstraint("CK_PurchaseOrders_ApprovalReturnHistory", OrderApprovalReturnHistoryCheck);
        });
    }

    /// <summary>KLN-D130: a command appends at most one rejection or resubmission; recorded steps never change or disappear.</summary>
    private void GuardApprovalReturnHistory()
    {
        foreach (var entry in ChangeTracker.Entries<PurchaseOrderRow>().Where(item => item.State == EntityState.Modified))
        {
            var property = entry.Property(nameof(PurchaseOrderRow.ApprovalReturnHistoryJson));
            if (!property.IsModified) continue;
            var before = PurchaseOrderApprovalReturnHistory.Parse((string?)property.OriginalValue);
            var after = PurchaseOrderApprovalReturnHistory.Parse((string?)property.CurrentValue);
            if (after.Length != before.Length + 1 || before.Where((item, index) => item != after[index]).Any()
                || after[^1].OrderVersionAfter != entry.Entity.Version)
                throw new InvalidOperationException("Sipariş ret geçmişi değiştirilemez; komut tek kayıt ekler.");
        }
    }
}
