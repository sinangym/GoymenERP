using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;
public sealed partial class AccountingDbContext
{
    internal DbSet<AccountingFiscalCorrectionRow> FiscalCorrections => Set<AccountingFiscalCorrectionRow>();
    private void ConfigureFiscalCorrections(ModelBuilder builder)
    {
        var entity = builder.Entity<AccountingFiscalCorrectionRow>();
        entity.ToTable("FiscalCorrections", Schema, table => {
            table.HasCheckConstraint("CK_FiscalCorrections_Identity", "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Version] IN (1,2) AND [Status] IN (1,2,3)");
            table.HasCheckConstraint("CK_FiscalCorrections_Record", "ISJSON([SnapshotJson]) = 1 AND LEN([SnapshotHash]) = 64");
            table.HasCheckConstraint("CK_FiscalCorrections_Decision", "([Status]=1 AND [Version]=1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [CorrectionJournalId] IS NULL) OR ([Status] IN (2,3) AND [Version]=2 AND [DecidedBy] IS NOT NULL AND [DecidedBy] <> [PreparedBy] AND [DecidedAtUtc] IS NOT NULL AND (([Status]=2 AND [CorrectionJournalId] IS NOT NULL) OR ([Status]=3 AND [CorrectionJournalId] IS NULL)))");
        });
        entity.HasKey(x => new { x.CompanyId, x.Id });
        entity.HasIndex(x => new { x.CompanyId, x.SourceJournalId, x.SourceLineId, x.Status });
        entity.Property(x => x.Version).IsConcurrencyToken().ValueGeneratedNever();
        entity.Property(x => x.SnapshotJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.SnapshotHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        entity.Property(x => x.DecisionReason).HasMaxLength(500);
        entity.HasOne<JournalRow>().WithMany().HasForeignKey(x => new { x.CompanyId, Id = x.SourceJournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<JournalRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.CorrectionJournalId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
    private void ValidateFiscalCorrections()
    {
        foreach (var entry in ChangeTracker.Entries<AccountingFiscalCorrectionRow>().Where(x => x.State is EntityState.Added or EntityState.Modified))
        {
            var row = entry.Entity; var frozen = AccountingFiscalCorrectionStoreV1.Restore(row);
            if (entry.State == EntityState.Added && (row.Status != 1 || row.Version != 1)) throw new InvalidOperationException("A correction starts pending.");
            if (entry.State == EntityState.Modified && (entry.OriginalValues.GetValue<int>(nameof(row.Status)) != 1
                || entry.OriginalValues.GetValue<long>(nameof(row.Version)) != 1 || row.Version != 2 || row.Status is not (2 or 3)))
                throw new InvalidOperationException("A correction decision is terminal and versioned.");
            if (frozen.ProposalId != row.Id || frozen.Source.CompanyId != row.CompanyId || frozen.Source.JournalId != row.SourceJournalId
                || frozen.Source.SourceLineId != row.SourceLineId || !Guid.TryParse(frozen.PreparedBy, out var maker) || maker != row.PreparedBy)
                throw new InvalidOperationException("Correction source identity cannot change.");
        }
    }
}
internal sealed class AccountingFiscalCorrectionRow : IAccountingTenantRow
{
    public Guid CompanyId { get; set; } public Guid Id { get; set; } public Guid SourceJournalId { get; set; }
    public Guid SourceLineId { get; set; } public Guid PreparedBy { get; set; }
    public string SnapshotJson { get; set; } = ""; public string SnapshotHash { get; set; } = "";
    public long Version { get; set; } public int Status { get; set; }
    public Guid? DecidedBy { get; set; } public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecisionReason { get; set; } public Guid? CorrectionJournalId { get; set; }
}
