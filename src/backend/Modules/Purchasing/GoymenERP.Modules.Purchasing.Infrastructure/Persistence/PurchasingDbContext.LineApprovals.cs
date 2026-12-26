using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    /// <summary>AG-031: every choice of a line's kind and every line decision (append only).</summary>
    internal DbSet<PurchaseOrderLineApprovalEventRow> LineApprovalEvents => Set<PurchaseOrderLineApprovalEventRow>();

    /// <summary>AG-031 part 5: the same steps on the lines of the service orders bound to a mixed order (append only).</summary>
    internal DbSet<PurchaseOrderServiceLineApprovalEventRow> ServiceLineApprovalEvents => Set<PurchaseOrderServiceLineApprovalEventRow>();

    /// <summary>
    /// ALS-D140/D141/D136: a choice is the preparer's, on a department or investment line, and carries no decision fact. A decision is never
    /// the preparer's (binary comparison, the domain's ordinal rule), names a step its kind has, and a rejection carries its reason. A CHECK
    /// passes on UNKNOWN, so every nullable fact is tested with IS [NOT] NULL.
    /// </summary>
    internal const string LineApprovalEventCheck =
        "([Decision] = 0 AND [Kind] IN (2, 3) AND [Step] IS NULL AND [Approved] IS NULL AND [Outcome] IS NULL AND [Reason] IS NULL "
        + "AND [RecordedBy] COLLATE " + IdentityCollation + " = [PreparedBy] COLLATE " + IdentityCollation + ") "
        + "OR ([Decision] = 1 AND [Step] IS NOT NULL AND (([Kind] = 1 AND [Step] = 1) OR ([Kind] = 2 AND [Step] IN (1, 2)) OR ([Kind] = 3 AND [Step] IN (2, 3))) "
        + "AND [Approved] IS NOT NULL AND [Outcome] IS NOT NULL AND [Outcome] IN (1, 2, 3) AND ([Outcome] <> 3 OR [Approved] = 0) "
        + "AND (([Approved] = 1 AND [Reason] IS NULL) OR ([Approved] = 0 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0)) "
        + "AND [RecordedBy] COLLATE " + IdentityCollation + " <> [PreparedBy] COLLATE " + IdentityCollation + ")";

    /// <summary>Only a department line names a department, and it always does.</summary>
    internal const string LineApprovalDepartmentCheck =
        "([Kind] = 2 AND [DepartmentId] IS NOT NULL AND [DepartmentId] <> " + EmptyGuid + ") OR ([Kind] IN (1, 3) AND [DepartmentId] IS NULL)";

    /// <summary>
    /// A service line is never a stock line; a mixed order is not approved by a line decision (outcome 2), it has its own approval command; and
    /// only a refusal drops a whole document. Who prepared the service order never decides its line.
    /// </summary>
    internal const string ServiceLineApprovalCheck =
        "[ServiceOrderId] <> " + EmptyGuid + " AND [LineId] <> " + EmptyGuid + " AND [ServiceOrderVersion] >= 1 AND [Kind] IN (2, 3) "
        + "AND ([Outcome] IS NULL OR [Outcome] <> 2) AND ([WholeDocument] = 0 OR ([Approved] IS NOT NULL AND [Approved] = 0)) "
        + "AND LEN([ServicePreparedBy]) > 0 AND ([Decision] = 0 OR [RecordedBy] COLLATE " + IdentityCollation + " <> [ServicePreparedBy] COLLATE " + IdentityCollation + ")";

    private void ConfigureLineApprovals(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PurchaseOrderLineApprovalEventRow>();
        entity.ToTable("PurchaseOrderLineApprovalEvents", Schema, table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalEvents_Event", LineApprovalEventCheck);
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalEvents_Department", LineApprovalDepartmentCheck);
            table.HasCheckConstraint("CK_PurchaseOrderLineApprovalEvents_Identity",
                "[OrderVersionAfter] >= 2 AND LEN([RecordedBy]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.OrderId, x.OrderVersionAfter });
        entity.Property(x => x.Reason).HasMaxLength(PurchaseOrder.MaximumReasonLength);
        entity.Property(x => x.PreparedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasOne<PurchaseOrderLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderId, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.OrderId, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var service = modelBuilder.Entity<PurchaseOrderServiceLineApprovalEventRow>();
        service.ToTable("PurchaseOrderServiceLineApprovalEvents", Schema, table =>
        {
            table.HasCheckConstraint("CK_PurchaseOrderServiceLineApprovalEvents_Event", LineApprovalEventCheck);
            table.HasCheckConstraint("CK_PurchaseOrderServiceLineApprovalEvents_Department", LineApprovalDepartmentCheck);
            table.HasCheckConstraint("CK_PurchaseOrderServiceLineApprovalEvents_Service", ServiceLineApprovalCheck);
            table.HasCheckConstraint("CK_PurchaseOrderServiceLineApprovalEvents_Identity",
                "[OrderVersionAfter] >= 2 AND LEN([RecordedBy]) > 0 AND LEN([PreparedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        service.HasKey(x => new { x.CompanyId, x.OrderId, x.OrderVersionAfter });
        service.Property(x => x.Reason).HasMaxLength(PurchaseOrder.MaximumReasonLength);
        service.Property(x => x.PreparedBy).HasMaxLength(128).IsRequired();
        service.Property(x => x.RecordedBy).HasMaxLength(128).IsRequired();
        service.Property(x => x.ServicePreparedBy).HasMaxLength(128).IsRequired();
        service.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        service.HasOne<PurchaseOrderRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.OrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        service.HasOne<PurchaseOrderServiceMembershipRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ServiceOrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.ServiceOrderId }).OnDelete(DeleteBehavior.Restrict);
        service.HasOne<PurchaseServiceOrderRevisionRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ServiceOrderId, x.ServiceOrderVersion })
            .HasPrincipalKey(x => new { x.CompanyId, x.OrderId, x.Version }).OnDelete(DeleteBehavior.Restrict);
        service.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
