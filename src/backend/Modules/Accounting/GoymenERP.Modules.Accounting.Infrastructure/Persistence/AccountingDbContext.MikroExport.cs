using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    internal const string MikroExportOwnerCheck = "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([SourceKind]) > 0 "
        + "AND [Owner] IN (1,2) AND [Version] >= 1 AND [UpdatedBy] <> '00000000-0000-0000-0000-000000000000' AND LEN([Reason]) > 0";

    internal const string MikroExportRowIdentityCheck = "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [JournalId] <> '00000000-0000-0000-0000-000000000000' AND [Version] >= 1 "
        + "AND [UpdatedBy] <> '00000000-0000-0000-0000-000000000000' "
        + "AND (([JournalKind] = 1 AND [LinkedJournalId] IS NULL) OR ([JournalKind] IN (2,3) AND [LinkedJournalId] IS NOT NULL)) "
        + "AND ([SourceKind] IS NOT NULL OR [Status] = 5) AND ([SourceKind] IS NULL OR LEN([SourceKind]) > 0) "
        + "AND ([MikroVoucherNo] IS NULL OR LEN([MikroVoucherNo]) > 0) AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0)";

    /// <summary>
    /// Ready(1), InFile(2), InMikro(3), Rejected(4), Queued(5): each state carries exactly its own facts, so a number
    /// without a batch, a queued row without a reason or a rejection without a reason cannot be stored.
    /// </summary>
    internal const string MikroExportRowStateCheck =
        "([Status] = 1 AND [QueueReason] IS NULL AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] = 5 AND [QueueReason] IN (N'source_kind_unclassified', N'owner_undefined', N'owner_is_mikro', "
        + "N'owner_not_effective', N'account_plan_missing', N'account_unmapped', N'counterparty_code_missing') "
        + "AND [BatchId] IS NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] = 2 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] = 3 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NOT NULL AND [RejectionReason] IS NULL) OR "
        + "([Status] = 4 AND [QueueReason] IS NULL AND [BatchId] IS NOT NULL AND [MikroVoucherNo] IS NULL AND [RejectionReason] IS NOT NULL)";

    internal const string MikroExportBatchCheck = "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Id] <> '00000000-0000-0000-0000-000000000000' AND [CreatedBy] <> '00000000-0000-0000-0000-000000000000' "
        + "AND ISJSON([CanonicalJson]) = 1 AND LEN([CanonicalSha256]) = 64 AND [EntryCount] >= 1 AND LEN([ContractVersion]) > 0 "
        + "AND LEN([CorrelationId]) > 0";

    private static readonly string[] MikroExportOwnerMutableFields =
    [
        nameof(AccountingMikroExportOwnerRow.Owner), nameof(AccountingMikroExportOwnerRow.EffectiveFrom),
        nameof(AccountingMikroExportOwnerRow.UpdatedBy), nameof(AccountingMikroExportOwnerRow.UpdatedAtUtc),
        nameof(AccountingMikroExportOwnerRow.Reason),
    ];

    private static readonly string[] MikroExportRowMutableFields =
    [
        nameof(AccountingMikroExportRow.SourceKind), nameof(AccountingMikroExportRow.Status),
        nameof(AccountingMikroExportRow.QueueReason), nameof(AccountingMikroExportRow.BatchId),
        nameof(AccountingMikroExportRow.MikroVoucherNo), nameof(AccountingMikroExportRow.RejectionReason),
        nameof(AccountingMikroExportRow.UpdatedBy), nameof(AccountingMikroExportRow.UpdatedAtUtc),
    ];

    internal DbSet<AccountingMikroExportOwnerRow> MikroExportOwners => Set<AccountingMikroExportOwnerRow>();
    internal DbSet<AccountingMikroExportRow> MikroExportRows => Set<AccountingMikroExportRow>();
    internal DbSet<AccountingMikroExportBatchRow> MikroExportBatches => Set<AccountingMikroExportBatchRow>();

    private void ConfigureMikroExport(ModelBuilder model)
    {
        var owner = model.Entity<AccountingMikroExportOwnerRow>();
        owner.ToTable("MikroExportOwners", Schema, table => table.HasCheckConstraint("CK_MikroExportOwners_Record", MikroExportOwnerCheck));
        owner.HasKey(x => new { x.CompanyId, x.SourceKind });
        owner.Property(x => x.SourceKind).HasMaxLength(AccountingMikroExportSourceKindsV1.MaximumLength).UseCollation(IdentityCollation);
        owner.Property(x => x.EffectiveFrom).HasColumnType("date");
        owner.Property(x => x.Reason).HasMaxLength(AccountingMikroExportRulesV1.MaximumReasonLength);
        owner.Property(x => x.Version).IsConcurrencyToken().ValueGeneratedNever();
        owner.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        owner.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var batch = model.Entity<AccountingMikroExportBatchRow>();
        batch.ToTable("MikroExportBatches", Schema, table => table.HasCheckConstraint("CK_MikroExportBatches_Record", MikroExportBatchCheck));
        batch.HasKey(x => new { x.CompanyId, x.Id });
        batch.Property(x => x.ContractVersion).HasMaxLength(64).IsUnicode(false);
        batch.Property(x => x.CanonicalJson).HasColumnType("nvarchar(max)");
        batch.Property(x => x.CanonicalSha256).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        batch.Property(x => x.CorrelationId).HasMaxLength(128);
        batch.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        batch.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var row = model.Entity<AccountingMikroExportRow>();
        row.ToTable("MikroExportRows", Schema, table =>
        {
            table.HasCheckConstraint("CK_MikroExportRows_Identity", MikroExportRowIdentityCheck);
            table.HasCheckConstraint("CK_MikroExportRows_State", MikroExportRowStateCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.JournalId });
        row.Property(x => x.SourceKind).HasMaxLength(AccountingMikroExportSourceKindsV1.MaximumLength).UseCollation(IdentityCollation);
        row.Property(x => x.AccountingDate).HasColumnType("date");
        row.Property(x => x.QueueReason).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.MikroVoucherNo).HasMaxLength(AccountingMikroExportRulesV1.MaximumMikroVoucherNoLength).UseCollation(IdentityCollation);
        row.Property(x => x.RejectionReason).HasMaxLength(AccountingMikroExportRulesV1.MaximumReasonLength);
        row.Property(x => x.Version).IsConcurrencyToken().ValueGeneratedNever();
        // FNS-D138: one Mikro voucher number belongs to one journal of the company.
        row.HasIndex(x => new { x.CompanyId, x.MikroVoucherNo }).IsUnique().HasFilter("[MikroVoucherNo] IS NOT NULL")
            .HasDatabaseName("UX_MikroExportRows_MikroVoucherNo");
        row.HasIndex(x => new { x.CompanyId, x.Status, x.AccountingDate });
        row.HasIndex(x => new { x.CompanyId, x.BatchId });
        row.HasOne<JournalRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        row.HasOne<AccountingMikroExportBatchRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.BatchId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        row.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ValidateMikroExport()
    {
        foreach (var entry in ChangeTracker.Entries<AccountingMikroExportRow>().Where(x => x.State == EntityState.Modified))
        {
            var before = (AccountingMikroExportRowStatusV1)entry.OriginalValues.GetValue<int>(nameof(AccountingMikroExportRow.Status));
            var after = (AccountingMikroExportRowStatusV1)entry.Entity.Status;
            var originalKind = entry.OriginalValues.GetValue<string?>(nameof(AccountingMikroExportRow.SourceKind));
            if (!AccountingMikroExportRulesV1.CanMove(before, after)
                || originalKind is not null && !string.Equals(originalKind, entry.Entity.SourceKind, StringComparison.Ordinal)
                || entry.Entity.Version != entry.OriginalValues.GetValue<long>(nameof(AccountingMikroExportRow.Version)) + 1)
            {
                throw new InvalidOperationException("Mikro aktarım satırı yalnız izinli bir durum adımıyla ve bir sürüm ilerleyerek değişir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<AccountingMikroExportOwnerRow>().Where(x => x.State == EntityState.Modified))
        {
            if (entry.Entity.Version != entry.OriginalValues.GetValue<long>(nameof(AccountingMikroExportOwnerRow.Version)) + 1)
                throw new InvalidOperationException("Mikro kayıt sahibi satırı bir sürüm ilerleyerek değişir.");
        }
    }
}

/// <summary>P20-8: the single owner of one source kind in one company (Erp = exported, Mikro = kept in Mikro).</summary>
internal sealed class AccountingMikroExportOwnerRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public string SourceKind { get; set; } = string.Empty;
    public int Owner { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public long Version { get; set; }
    public Guid UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
}

/// <summary>P20-7: the export row of one posted journal. Never deleted; a reversal or correction has its own row.</summary>
internal sealed class AccountingMikroExportRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid JournalId { get; set; }
    public string? SourceKind { get; set; }
    public int JournalKind { get; set; }
    public Guid? LinkedJournalId { get; set; }
    public DateOnly AccountingDate { get; set; }
    public int Status { get; set; }
    public string? QueueReason { get; set; }
    public Guid? BatchId { get; set; }
    public string? MikroVoucherNo { get; set; }
    public string? RejectionReason { get; set; }
    public long Version { get; set; }
    public Guid UpdatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>One export batch: the format-independent canonical document and its SHA-256, frozen at creation.</summary>
internal sealed class AccountingMikroExportBatchRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public string ContractVersion { get; set; } = string.Empty;
    public string CanonicalJson { get; set; } = string.Empty;
    public string CanonicalSha256 { get; set; } = string.Empty;
    public int EntryCount { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}
