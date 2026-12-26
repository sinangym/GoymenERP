using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchasingDbContext
{
    internal const string SupplierReturnInvoiceIdentityCheck = "[CompanyId] <> " + EmptyGuid + " AND [ReturnInvoiceId] <> " + EmptyGuid
        + " AND [SupplierPartyId] <> " + EmptyGuid + " AND [CurrencyId] <> " + EmptyGuid
        + " AND [Version] > 0 AND LEN([PreparedBy]) > 0 AND ISJSON([SnapshotJson]) = 1";

    /// <summary>
    /// A draft or a cancelled document may have no amount; an approved, final or accepted one has a positive amount and an approver
    /// other than its preparer. Exactly the final and the accepted ones carry the official number.
    /// </summary>
    internal const string SupplierReturnInvoiceStateCheck = "[Status] IN (1,2,3,4,5) AND ([PayableAmount] IS NULL OR [PayableAmount] > 0) "
        + "AND ([ApprovedBy] IS NULL OR (LEN([ApprovedBy]) > 0 AND [ApprovedBy] COLLATE " + IdentityCollation + " <> [PreparedBy] COLLATE " + IdentityCollation + ")) "
        + "AND ([Status] <> 1 OR [ApprovedBy] IS NULL) "
        + "AND ([Status] NOT IN (2,3,4) OR ([ApprovedBy] IS NOT NULL AND [PayableAmount] IS NOT NULL)) "
        + "AND (([Status] IN (3,4) AND [OfficialDocumentNo] IS NOT NULL AND LEN([OfficialDocumentNo]) > 0) "
        + "OR ([Status] NOT IN (3,4) AND [OfficialDocumentNo] IS NULL AND [Ettn] IS NULL)) AND ([Ettn] IS NULL OR [Ettn] <> " + EmptyGuid + ")";

    internal const string SupplierReturnInvoiceShareCheck = "[SupplierReturnLineId] <> " + EmptyGuid + " AND [OriginalInvoiceLineId] <> " + EmptyGuid
        + " AND [GoodsAcceptanceId] <> " + EmptyGuid + " AND [Quantity] > 0 AND [QuantityKg] > 0";
    internal const string SupplierReturnInvoiceAttemptCheck = "([SnapshotJson] IS NOT NULL AND ISJSON([SnapshotJson]) = 1 AND [RefusalJson] IS NULL) OR "
        + "([SnapshotJson] IS NULL AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    internal DbSet<PurchaseSupplierReturnInvoiceRow> SupplierReturnInvoices => Set<PurchaseSupplierReturnInvoiceRow>();
    internal DbSet<PurchaseSupplierReturnInvoiceShareRow> SupplierReturnInvoiceShares => Set<PurchaseSupplierReturnInvoiceShareRow>();
    internal DbSet<PurchaseSupplierReturnInvoiceAttemptRow> SupplierReturnInvoiceAttempts => Set<PurchaseSupplierReturnInvoiceAttemptRow>();

    private void ConfigureSupplierReturnInvoices(ModelBuilder modelBuilder)
    {
        var invoice = modelBuilder.Entity<PurchaseSupplierReturnInvoiceRow>();
        invoice.ToTable("SupplierReturnInvoices", Schema, table =>
        {
            table.HasCheckConstraint("CK_SupplierReturnInvoices_Identity", SupplierReturnInvoiceIdentityCheck);
            table.HasCheckConstraint("CK_SupplierReturnInvoices_State", SupplierReturnInvoiceStateCheck);
        });
        invoice.HasKey(row => new { row.CompanyId, row.ReturnInvoiceId });
        invoice.Property(row => row.Version).IsConcurrencyToken();
        invoice.Property(row => row.PayableAmount).HasPrecision(24, 6);
        invoice.Property(row => row.OfficialDocumentNo).HasMaxLength(128).UseCollation(IdentityCollation);
        invoice.Property(row => row.PreparedBy).HasMaxLength(128);
        invoice.Property(row => row.ApprovedBy).HasMaxLength(128);
        invoice.Property(row => row.SnapshotJson).HasColumnType("nvarchar(max)");
        invoice.HasIndex(row => new { row.CompanyId, row.OriginalInvoiceId }).HasDatabaseName("IX_SupplierReturnInvoices_OriginalInvoice");
        // The company issues these documents itself: one official number (and one ETTN) is one document.
        invoice.HasIndex(row => new { row.CompanyId, row.OfficialDocumentNo }).IsUnique().HasFilter("[OfficialDocumentNo] IS NOT NULL")
            .HasDatabaseName("UX_SupplierReturnInvoices_OfficialDocumentNo");
        invoice.HasIndex(row => new { row.CompanyId, row.Ettn }).IsUnique().HasFilter("[Ettn] IS NOT NULL").HasDatabaseName("UX_SupplierReturnInvoices_Ettn");
        invoice.HasOne<PurchaseIncomingInvoiceRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.OriginalInvoiceId }).OnDelete(DeleteBehavior.Restrict);
        invoice.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var share = modelBuilder.Entity<PurchaseSupplierReturnInvoiceShareRow>();
        share.ToTable("SupplierReturnInvoiceShares", Schema, table => table.HasCheckConstraint("CK_SupplierReturnInvoiceShares_Share", SupplierReturnInvoiceShareCheck));
        share.HasKey(row => new { row.CompanyId, row.ReturnInvoiceId, row.SupplierReturnLineId, row.OriginalInvoiceLineId });
        share.Property(row => row.Quantity).HasPrecision(24, 6);
        share.Property(row => row.QuantityKg).HasPrecision(18, 3);
        // One physical return share is billed by one living document per original invoice line.
        share.HasIndex(row => new { row.CompanyId, row.SupplierReturnId, row.SupplierReturnLineId, row.OriginalInvoiceLineId }).IsUnique()
            .HasFilter("[Released] = 0").HasDatabaseName("UX_SupplierReturnInvoiceShares_LivingShare");
        share.HasIndex(row => new { row.CompanyId, row.GoodsAcceptanceId }).HasDatabaseName("IX_SupplierReturnInvoiceShares_GoodsAcceptance");
        share.HasOne<PurchaseSupplierReturnInvoiceRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.ReturnInvoiceId }).OnDelete(DeleteBehavior.Restrict);
        share.HasOne<PurchaseSupplierReturnRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.SupplierReturnId })
            .HasPrincipalKey(row => new { row.CompanyId, row.ReturnId }).OnDelete(DeleteBehavior.Restrict);
        share.HasOne<PurchaseIncomingInvoiceRow>().WithMany().HasForeignKey(row => new { row.CompanyId, row.OriginalInvoiceId }).OnDelete(DeleteBehavior.Restrict);
        share.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<PurchaseSupplierReturnInvoiceAttemptRow>();
        attempt.ToTable("SupplierReturnInvoiceAttempts", Schema, table => table.HasCheckConstraint("CK_SupplierReturnInvoiceAttempts_Result", SupplierReturnInvoiceAttemptCheck));
        attempt.HasKey(row => new { row.CompanyId, row.CommandName, row.IdempotencyKeyHash });
        attempt.Property(row => row.CommandName).HasMaxLength(100).UseCollation(IdentityCollation);
        attempt.Property(row => row.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        attempt.Property(row => row.RequestHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        attempt.Property(row => row.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        attempt.Property(row => row.CorrelationId).HasMaxLength(128);
        attempt.Property(row => row.SnapshotJson).HasColumnType("nvarchar(max)");
        attempt.Property(row => row.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(row => row.CompanyId).OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(row => row.CompanyId == companyContext.CompanyId);
    }
}
