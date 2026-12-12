using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FX-F (FNS-D157, FNS-D144): one offset of a party account's receivable open item against its payable open item. It is
/// not a money movement: approval lowers both items' stored outstanding in the same save. Never deleted; a proposal ends
/// approved or rejected.
/// </summary>
internal sealed class FinancePartyOffsetRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public Guid ReceivableOpenItemId { get; set; }
    public Guid PayableOpenItemId { get; set; }
    public required string AmountText { get; set; }
    public DateOnly OccurredOn { get; set; }
    public required string Reason { get; set; }
    public int Status { get; set; }
    public required string ProposedBy { get; set; }
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
}

internal static class FinancePartyOffsetStatuses
{
    public const int Proposed = 1;
    public const int Approved = 2;
    public const int Rejected = 3;
}

/// <summary>
/// FX-F3: the reversal (ters kayıt) of one approved offset. The offset row stays as decided; an approved reversal restores
/// both items' outstanding. At most one reversal per offset is proposed or approved; a rejected one leaves room for another.
/// Never deleted.
/// </summary>
internal sealed class FinancePartyOffsetReversalRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid OffsetId { get; set; }
    public DateOnly OccurredOn { get; set; }
    public required string Reason { get; set; }
    public int Status { get; set; }
    public required string ProposedBy { get; set; }
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; }
}

/// <summary>The immutable idempotency receipt of one offset command (propose, approve or reject).</summary>
internal sealed class FinancePartyOffsetCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public required string CommandName { get; set; }
    public required string KeyHash { get; set; }
    public required string ActorId { get; set; }
    public required string PayloadHash { get; set; }
    public required string ResultJson { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal DbSet<FinancePartyOffsetRow> PartyOffsets => Set<FinancePartyOffsetRow>();
    internal DbSet<FinancePartyOffsetCommandRow> PartyOffsetCommands => Set<FinancePartyOffsetCommandRow>();
    internal DbSet<FinancePartyOffsetReversalRow> PartyOffsetReversals => Set<FinancePartyOffsetReversalRow>();

    internal const string PartyOffsetReversalIdentityCheck = "[Id] <> " + EmptyGuid + " AND [CompanyId] <> " + EmptyGuid
        + " AND [OffsetId] <> " + EmptyGuid + " AND [Version] >= 1 AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0";

    internal const string PartyOffsetIdentityCheck = "[Id] <> " + EmptyGuid + " AND [CompanyId] <> " + EmptyGuid
        + " AND [PartyId] <> " + EmptyGuid + " AND [CompanyAccountId] <> " + EmptyGuid + " AND [CurrencyId] <> " + EmptyGuid
        + " AND [ReceivableOpenItemId] <> " + EmptyGuid + " AND [PayableOpenItemId] <> " + EmptyGuid
        + " AND [ReceivableOpenItemId] <> [PayableOpenItemId] AND [Version] >= 1";

    // Positive exact decimal text: digits with at most one inner point, not all zeros.
    internal const string PartyOffsetAmountCheck = "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' "
        + "AND [AmountText] NOT LIKE '%.%.%' AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' "
        + "AND [AmountText] LIKE '%[1-9]%' AND LEN([Reason]) > 0 AND LEN([ProposedBy]) > 0";

    // A proposal carries no decision; a decision carries its maker-checker actor and time (explicit IS NOT NULL: a
    // partial NULL must not pass as UNKNOWN), and an approval is never by the proposer.
    internal const string PartyOffsetDecisionCheck = "([Status] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL "
        + "AND [DecisionReason] IS NULL) OR ([Status] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
        + "AND LEN([DecidedBy]) > 0 AND [DecidedBy] <> [ProposedBy]) OR ([Status] = 3 AND [DecidedBy] IS NOT NULL "
        + "AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecisionReason] IS NOT NULL AND LEN([DecisionReason]) > 0)";

    private void ConfigurePartyOffsets(ModelBuilder model)
    {
        var offset = model.Entity<FinancePartyOffsetRow>();
        offset.ToTable("PartyOffsets", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyOffsets_Identity", PartyOffsetIdentityCheck);
            table.HasCheckConstraint("CK_PartyOffsets_Amount", PartyOffsetAmountCheck);
            table.HasCheckConstraint("CK_PartyOffsets_Decision", PartyOffsetDecisionCheck);
        });
        offset.HasKey(x => new { x.CompanyId, x.Id });
        offset.Property(x => x.Id).ValueGeneratedNever();
        offset.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        offset.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false);
        offset.Property(x => x.OccurredOn).HasColumnType("date");
        offset.Property(x => x.Reason).HasMaxLength(1000);
        offset.Property(x => x.DecisionReason).HasMaxLength(1000);
        offset.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        offset.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        offset.Property(x => x.Version).IsConcurrencyToken();
        // At most one open proposal per item: two proposals racing for the same item cannot both be stored.
        offset.HasIndex(x => new { x.CompanyId, x.ReceivableOpenItemId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_PartyOffsets_PendingReceivable");
        offset.HasIndex(x => new { x.CompanyId, x.PayableOpenItemId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_PartyOffsets_PendingPayable");
        offset.HasIndex(x => new { x.CompanyId, x.ReceivableOpenItemId, x.Status });
        offset.HasIndex(x => new { x.CompanyId, x.PayableOpenItemId, x.Status });
        offset.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc });
        offset.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        offset.HasOne<FinanceOpenItemRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReceivableOpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        offset.HasOne<FinanceOpenItemRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.PayableOpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var reversal = model.Entity<FinancePartyOffsetReversalRow>();
        reversal.ToTable("PartyOffsetReversals", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyOffsetReversals_Identity", PartyOffsetReversalIdentityCheck);
            table.HasCheckConstraint("CK_PartyOffsetReversals_Decision", PartyOffsetDecisionCheck);
        });
        reversal.HasKey(x => new { x.CompanyId, x.Id });
        reversal.Property(x => x.Id).ValueGeneratedNever();
        reversal.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        reversal.Property(x => x.OccurredOn).HasColumnType("date");
        reversal.Property(x => x.Reason).HasMaxLength(1000);
        reversal.Property(x => x.DecisionReason).HasMaxLength(1000);
        reversal.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        reversal.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        reversal.Property(x => x.Version).IsConcurrencyToken();
        // One live reversal per offset: two proposals (or a proposal next to an approved one) cannot both be stored.
        reversal.HasIndex(x => new { x.CompanyId, x.OffsetId }).IsUnique().HasFilter("[Status] IN (1, 2)")
            .HasDatabaseName("UX_PartyOffsetReversals_Live");
        reversal.HasIndex(x => new { x.CompanyId, x.Status, x.ProposedAtUtc });
        reversal.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        reversal.HasOne<FinancePartyOffsetRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.OffsetId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var command = model.Entity<FinancePartyOffsetCommandRow>();
        command.ToTable("PartyOffsetCommands", Schema, table =>
            table.HasCheckConstraint("CK_PartyOffsetCommands_Receipt", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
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

    private void GuardPartyOffsets()
    {
        // One decision per offset (review A P3): only Proposed → Approved / Rejected, one version step, never a second decision.
        foreach (var entry in ChangeTracker.Entries<FinancePartyOffsetRow>().Where(x => x.State == EntityState.Modified))
        {
            var from = entry.Property(x => x.Status).OriginalValue;
            var to = entry.Entity.Status;
            if (from != FinancePartyOffsetStatuses.Proposed || to is not (FinancePartyOffsetStatuses.Approved or FinancePartyOffsetStatuses.Rejected)
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Cari mahsup bir kez karara bağlanır; karar değiştirilemez.");
        }
        foreach (var entry in ChangeTracker.Entries<FinancePartyOffsetReversalRow>().Where(x => x.State == EntityState.Modified))
        {
            var from = entry.Property(x => x.Status).OriginalValue;
            var to = entry.Entity.Status;
            if (from != FinancePartyOffsetStatuses.Proposed || to is not (FinancePartyOffsetStatuses.Approved or FinancePartyOffsetStatuses.Rejected)
                || entry.Entity.Version != entry.Property(x => x.Version).OriginalValue + 1)
                throw new InvalidOperationException("Cari mahsup ters kaydı bir kez karara bağlanır; karar değiştirilemez.");
        }
        if (ChangeTracker.Entries<FinancePartyOffsetRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinancePartyOffsetReversalRow>().Any(x => x.State == EntityState.Deleted)
            || ChangeTracker.Entries<FinancePartyOffsetCommandRow>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Cari mahsup kayıtları silinmez; mahsup onaylanır veya reddedilir.");
    }
}
