using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FNS-D253: which purchase orders an admitted Purchasing invoice belongs to, as its
/// admission named them (written in the admission's own save; never deleted, also not by the invoice's cancellation). A
/// linked advance goes by hand only to an invoice ALL of whose orders are the advance's order.
/// </summary>
internal sealed class FinanceInvoicePurchaseOrderRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid PurchaseOrderId { get; set; }
}

/// <summary>
/// AG-043 / FNS-D144: a supplier payment made in advance for a purchase order (or its proforma). The payment itself is
/// the one money movement; this row only says which order it was paid for, so the order's invoice can propose its offset.
/// One link per payment; the party, account and currency are the payment's, copied so the proposal reads alone.
/// </summary>
internal sealed class SupplierAdvanceLinkRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public string PurchaseOrderVersion { get; set; } = string.Empty;
    public Guid? ProformaDocumentId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public long Version { get; set; }
    public string LinkedBy { get; set; } = string.Empty;
    public DateTimeOffset LinkedAtUtc { get; set; }
}

/// <summary>
/// AG-043 / FNS-D144: the system's proposal to offset an advance against one open payable item of the same order's
/// invoice. Pending until accounting decides; an approval writes the ordinary payment allocation (no money movement) for
/// at most the proposed amount (partial allowed); a rejection, or a proposal whose advance or item no longer has the
/// amount at the decision, closes without effect. Only status, decision and version ever change.
/// </summary>
internal sealed class SupplierAdvanceOffsetProposalRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid OpenItemId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string ProposedAmountText { get; set; } = string.Empty;
    public int Status { get; set; }
    public string? ApprovedAmountText { get; set; }
    public Guid? AllocationId { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
}

/// <summary>AG-043: the command receipt of a link or a decision; the same key and payload replays its first answer.</summary>
internal sealed class SupplierAdvanceCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public required string CommandName { get; set; }
    public required string KeyHash { get; set; }
    public required string ActorId { get; set; }
    public required string PayloadHash { get; set; }
    public required string ResultJson { get; set; }
}

internal static class SupplierAdvanceOffsetProposalStatuses
{
    public const int Pending = 1;
    public const int Approved = 2;
    public const int Rejected = 3;
}

public sealed partial class FinanceDbContext
{
    internal DbSet<SupplierAdvanceLinkRow> SupplierAdvanceLinks => Set<SupplierAdvanceLinkRow>();
    internal DbSet<FinanceInvoicePurchaseOrderRow> InvoicePurchaseOrders => Set<FinanceInvoicePurchaseOrderRow>();

    internal DbSet<SupplierAdvanceOffsetProposalRow> SupplierAdvanceOffsetProposals => Set<SupplierAdvanceOffsetProposalRow>();

    internal DbSet<SupplierAdvanceCommandRow> SupplierAdvanceCommands => Set<SupplierAdvanceCommandRow>();

    /// <summary>Exact positive decimal text, as the other Finance amounts (never a database decimal).</summary>
    internal const string SupplierAdvanceProposedAmountCheck =
        "LEN([ProposedAmountText]) > 0 AND [ProposedAmountText] NOT LIKE '%[^0-9.]%' AND [ProposedAmountText] NOT LIKE '%.%.%' "
        + "AND [ProposedAmountText] NOT LIKE '.%' AND [ProposedAmountText] NOT LIKE '%.' AND [ProposedAmountText] LIKE '%[1-9]%'";

    /// <summary>
    /// The decided proposal machine as a database fact: pending has no decision; approved has the decider, the approved
    /// amount and its allocation; rejected has the decider and a reason, no amount and no allocation; the decider is
    /// never the system that proposed (BIN2, as every maker-checker identity in Finance).
    /// </summary>
    internal const string SupplierAdvanceProposalStateCheck =
        "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [ApprovedAmountText] IS NULL "
        + "AND [AllocationId] IS NULL AND [DecisionReason] IS NULL) OR "
        + "([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [ApprovedAmountText] IS NOT NULL "
        + "AND [AllocationId] IS NOT NULL AND [DecidedBy] <> [ProposedBy] COLLATE Latin1_General_100_BIN2) OR "
        + "([Status] = 3 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [ApprovedAmountText] IS NULL "
        + "AND [AllocationId] IS NULL AND LEN([DecisionReason]) > 0)";

    /// <summary>One live (pending) proposal per advance and item.</summary>
    internal const string SupplierAdvancePendingFilter = "[Status] = 1";

    private void ConfigureSupplierAdvances(ModelBuilder model)
    {
        var invoiceOrder = model.Entity<FinanceInvoicePurchaseOrderRow>();
        invoiceOrder.ToTable("InvoicePurchaseOrders", Schema, table => table.HasCheckConstraint("CK_InvoicePurchaseOrders_Identity",
            "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' "
            + "AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000'"));
        invoiceOrder.HasKey(x => new { x.CompanyId, x.InvoiceId, x.PurchaseOrderId });
        invoiceOrder.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        invoiceOrder.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        var link = model.Entity<SupplierAdvanceLinkRow>();
        link.ToTable("SupplierAdvanceLinks", Schema, table =>
        {
            table.HasCheckConstraint("CK_SupplierAdvanceLinks_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_SupplierAdvanceLinks_Text", "LEN([PurchaseOrderVersion]) > 0 AND LEN([LinkedBy]) > 0");
            table.HasCheckConstraint("CK_SupplierAdvanceLinks_Version", "[Version] >= 1");
        });
        link.HasKey(x => new { x.CompanyId, x.PaymentId });
        link.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        link.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        link.Property(x => x.Version).IsConcurrencyToken();
        link.Property(x => x.PurchaseOrderVersion).HasMaxLength(64).IsUnicode(false).IsRequired();
        link.Property(x => x.LinkedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        link.HasIndex(x => new { x.CompanyId, x.PurchaseOrderId }, "IX_SupplierAdvanceLinks_Order");

        var proposal = model.Entity<SupplierAdvanceOffsetProposalRow>();
        proposal.ToTable("SupplierAdvanceOffsetProposals", Schema, table =>
        {
            table.HasCheckConstraint("CK_SupplierAdvanceOffsetProposals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PaymentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PurchaseOrderId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_SupplierAdvanceOffsetProposals_Amount", SupplierAdvanceProposedAmountCheck);
            table.HasCheckConstraint("CK_SupplierAdvanceOffsetProposals_State", SupplierAdvanceProposalStateCheck);
            table.HasCheckConstraint("CK_SupplierAdvanceOffsetProposals_Version", "[Version] >= 1");
        });
        proposal.HasKey(x => x.Id);
        proposal.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        proposal.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        proposal.Property(x => x.Id).ValueGeneratedNever();
        proposal.Property(x => x.Version).IsConcurrencyToken();
        proposal.Property(x => x.ProposedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        proposal.Property(x => x.ApprovedAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        proposal.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        proposal.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        proposal.Property(x => x.DecisionReason).HasMaxLength(500);
        proposal.HasIndex(x => new { x.CompanyId, x.PaymentId, x.OpenItemId }, "UX_SupplierAdvanceOffsetProposals_Pending")
            .IsUnique().HasFilter(SupplierAdvancePendingFilter);
        proposal.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc }, "IX_SupplierAdvanceOffsetProposals_Queue");

        var command = model.Entity<SupplierAdvanceCommandRow>();
        command.ToTable("SupplierAdvanceCommands", Schema, table =>
            table.HasCheckConstraint("CK_SupplierAdvanceCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND ISJSON([ResultJson]) = 1"));
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.KeyHash });
        command.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        command.Property(x => x.CommandName).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>
    /// AG-043: nothing is deleted; a link never changes after it is written; a proposal is decided once (Pending → Approved
    /// or Rejected, one version step); a command receipt is never rewritten.
    /// </summary>
    private void GuardSupplierAdvances()
    {
        if (ChangeTracker.Entries<SupplierAdvanceLinkRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<SupplierAdvanceCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<SupplierAdvanceOffsetProposalRow>().Any(x => x.State == EntityState.Deleted))
            throw new InvalidOperationException("Tedarikçi avansı kayıtları silinmez ve değiştirilmez; öneri yalnız bir kez karara bağlanır.");
        foreach (var entry in ChangeTracker.Entries<SupplierAdvanceOffsetProposalRow>().Where(x => x.State == EntityState.Modified))
        {
            var from = (int)entry.OriginalValues[nameof(SupplierAdvanceOffsetProposalRow.Status)]!;
            var to = entry.Entity.Status;
            var version = (long)entry.OriginalValues[nameof(SupplierAdvanceOffsetProposalRow.Version)]!;
            if (from != SupplierAdvanceOffsetProposalStatuses.Pending || to == SupplierAdvanceOffsetProposalStatuses.Pending
                || entry.Entity.Version != version + 1)
                throw new InvalidOperationException("Avans mahsup önerisi yalnız bir kez karara bağlanır.");
        }
    }
}
