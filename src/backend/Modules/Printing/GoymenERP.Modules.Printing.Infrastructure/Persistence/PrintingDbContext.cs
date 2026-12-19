using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Printing.Infrastructure.Persistence;

/// <summary>
/// AG-112: the print module's own tables in the <c>printing</c> schema. Every row is a tenant row of its company: a
/// global query filter on the server-resolved company and a write guard that refuses a row of another company and any
/// delete. Only <c>PrintJobs</c> may be updated (its status, under an expected version); the history and the command
/// attempts are append-only. The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// The print module reads no other module's table and the vault (Documents) stays append-only: a print job only NAMES
/// a stored document version.
/// </summary>
public sealed class PrintingDbContext(DbContextOptions<PrintingDbContext> options, ICompanyContext companyContext)
    : DbContext(options)
{
    public const string Schema = "printing";
    public const string IdentityCollation = "Latin1_General_100_BIN2";
    private const string EmptyGuid = "'00000000-0000-0000-0000-000000000000'";

    /// <summary>One automatic job per (company, trigger, document): the filtered unique index (K-05).</summary>
    internal const string AutomaticTriggerIndex = "UX_PrintJobs_AutomaticTrigger";

    internal const string AutomaticTriggerFilter = "[TriggerKey] IS NOT NULL";

    /// <summary>
    /// R8 (5): at most one OPEN job (queued or sent without an outcome) per company and document — no second print of a
    /// document starts while one is pending or uncertain, whatever its origin.
    /// </summary>
    internal const string OpenPerDocumentIndex = "UX_PrintJobs_OpenPerDocument";

    internal const string OpenPerDocumentFilter = "[Status] IN (1, 2)";

    internal const string StatusCheck = "[Status] IN (1, 2, 3, 4, 5)";

    /// <summary>
    /// An automatic job has a trigger key and no reason; a reprint has the job it repeats and a reason; a manual first print
    /// (R8 (5)) has a reason and neither a trigger key nor a repeated job. <c>ReprintReason</c> holds the manual reason.
    /// </summary>
    internal const string OriginCheck =
        "([Origin] = 1 AND [TriggerKey] IS NOT NULL AND LEN([TriggerKey]) = 64 AND [ReprintOfJobId] IS NULL AND [ReprintReason] IS NULL) "
        + "OR ([Origin] = 2 AND [TriggerKey] IS NULL AND [ReprintOfJobId] IS NOT NULL AND LEN([ReprintReason]) >= 3) "
        + "OR ([Origin] = 3 AND [TriggerKey] IS NULL AND [ReprintOfJobId] IS NULL AND LEN([ReprintReason]) >= 3)";

    /// <summary>The only content mode is the original document (no cover, summary or watermark), one copy.</summary>
    internal const string ContentCheck = "[ContentMode] = 1 AND [Copies] = 1";

    /// <summary>Sent/printed/failed carry their own moment; a failed job carries its code.</summary>
    internal const string StatusFactsCheck =
        "([Status] <> 2 OR [SentAtUtc] IS NOT NULL) AND ([Status] <> 3 OR ([SentAtUtc] IS NOT NULL AND [PrintedAtUtc] IS NOT NULL)) "
        + "AND ([Status] <> 4 OR ([FailedAtUtc] IS NOT NULL AND [FailureCode] IS NOT NULL)) "
        + "AND ([Status] <> 5 OR ([CancelledAtUtc] IS NOT NULL AND [FailureCode] IS NOT NULL AND [SentAtUtc] IS NULL))";

    internal const string EventKindCheck = "[Kind] IN (1, 2, 3, 4, 5, 6, 7, 8) AND [StatusAfter] IN (1, 2, 3, 4, 5)";

    internal DbSet<PrintJobRow> Jobs => Set<PrintJobRow>();

    internal DbSet<PrintJobEventRow> JobEvents => Set<PrintJobEventRow>();

    internal DbSet<PrintCommandRow> Commands => Set<PrintCommandRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        ConfigureJobs(modelBuilder);
        ConfigureJobEvents(modelBuilder);
        ConfigureCommands(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyWriteGuards();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ConfigureJobs(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PrintJobRow>();
        entity.ToTable("PrintJobs", Schema, table =>
        {
            table.HasCheckConstraint("CK_PrintJobs_Identity",
                $"[Id] <> {EmptyGuid} AND [CompanyId] <> {EmptyGuid} AND [DocumentId] <> {EmptyGuid} AND [SourceId] <> {EmptyGuid} "
                + "AND LEN([Trigger]) > 0 AND LEN([SourceKind]) > 0 AND LEN([SourceVersion]) > 0 AND LEN([DocumentVersion]) > 0 "
                + "AND LEN([RequestedBy]) > 0 AND LEN([CorrelationId]) > 0 AND [Version] >= 1 AND [AttemptCount] >= 0");
            table.HasCheckConstraint("CK_PrintJobs_Status", StatusCheck);
            table.HasCheckConstraint("CK_PrintJobs_Origin", OriginCheck);
            table.HasCheckConstraint("CK_PrintJobs_Content", ContentCheck);
            table.HasCheckConstraint("CK_PrintJobs_StatusFacts", StatusFactsCheck);
            table.HasCheckConstraint("CK_PrintJobs_RequestedByType", "[RequestedByType] IN ('User', 'System')");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Number).UseIdentityColumn();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.Trigger).HasMaxLength(100).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.TriggerKey).HasMaxLength(64).IsUnicode(false).IsFixedLength().UseCollation(IdentityCollation);
        entity.Property(x => x.SourceKind).HasMaxLength(100).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.SourceVersion).HasMaxLength(40).IsUnicode(false).IsRequired();
        entity.Property(x => x.DocumentVersion).HasMaxLength(40).IsUnicode(false).IsRequired();
        entity.Property(x => x.PrinterKey).HasMaxLength(100);
        entity.Property(x => x.FailureCode).HasMaxLength(64).IsUnicode(false);
        entity.Property(x => x.ReprintReason).HasMaxLength(500);
        entity.Property(x => x.RequestedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RequestedByType).HasMaxLength(16).IsUnicode(false).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CausationId).HasMaxLength(128);
        entity.HasIndex(x => new { x.CompanyId, x.TriggerKey }).IsUnique().HasFilter(AutomaticTriggerFilter)
            .HasDatabaseName(AutomaticTriggerIndex);
        // Two indexes on the same columns: each is NAMED so EF keeps them apart (an unnamed HasIndex on the same
        // properties would return and overwrite one index).
        entity.HasIndex(x => new { x.CompanyId, x.DocumentId }, OpenPerDocumentIndex).IsUnique().HasFilter(OpenPerDocumentFilter);
        entity.HasIndex(x => new { x.CompanyId, x.Number }).HasDatabaseName("IX_PrintJobs_CompanyId_Number");
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.Number }).HasDatabaseName("IX_PrintJobs_CompanyId_Status_Number");
        entity.HasIndex(x => new { x.CompanyId, x.DocumentId }, "IX_PrintJobs_CompanyId_DocumentId");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<PrintJobRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReprintOfJobId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureJobEvents(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PrintJobEventRow>();
        entity.ToTable("PrintJobEvents", Schema, table =>
        {
            table.HasCheckConstraint("CK_PrintJobEvents_Kind", EventKindCheck);
            table.HasCheckConstraint("CK_PrintJobEvents_Text",
                "[Sequence] >= 1 AND LEN([ActorType]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.JobId, x.Sequence });
        entity.Property(x => x.ActorType).HasMaxLength(16).IsUnicode(false).IsRequired();
        entity.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Detail).HasMaxLength(500);
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.HasOne<PrintJobRow>().WithMany().HasForeignKey(x => new { x.CompanyId, x.JobId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureCommands(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PrintCommandRow>();
        entity.ToTable("PrintCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_PrintCommands_Identity",
                $"[CompanyId] <> {EmptyGuid} AND LEN([Command]) > 0 AND LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
                + "AND LEN([ActorId]) > 0 AND LEN([ResultJson]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.Command, x.KeyHash });
        entity.Property(x => x.Command).HasMaxLength(80).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ResultJson).IsRequired();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ApplyWriteGuards()
    {
        foreach (var entry in ChangeTracker.Entries<AuditEvent>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("Audit kayıtları değiştirilemez veya silinemez.");
            }

            if (entry.State == EntityState.Added
                && (entry.Entity.CompanyId == Guid.Empty || !companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId))
            {
                throw new InvalidOperationException("Audit kaydı aktif şirket bağlamıyla eşleşmelidir.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<IPrintingTenantRow>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Baskı kayıtları silinemez.");
            }

            if (entry.State == EntityState.Modified && entry.Entity is not PrintJobRow)
            {
                throw new InvalidOperationException("Baskı geçmişi ve komut kayıtları değiştirilemez; yeni bilgi yeni kayıttır.");
            }

            if (entry.State == EntityState.Modified && entry.Property(nameof(PrintJobRow.CompanyId)).IsModified)
            {
                throw new InvalidOperationException("Baskı işinin şirketi değiştirilemez.");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Baskı kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Baskı kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }
        }
    }
}
