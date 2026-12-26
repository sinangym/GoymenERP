using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

public sealed partial class CounterpartyDbContext
{
    internal DbSet<CounterpartyPartyIbanRow> PartyIbans => Set<CounterpartyPartyIbanRow>();
    internal DbSet<CounterpartyPartyIbanCommandRow> PartyIbanCommands => Set<CounterpartyPartyIbanCommandRow>();
    internal DbSet<CounterpartyPartyIbanChangeRequestRow> PartyIbanChangeRequests => Set<CounterpartyPartyIbanChangeRequestRow>();

    private const string NoGuid = "'00000000-0000-0000-0000-000000000000'";

    /// <summary>
    /// FNS-D121 / FNS-D122: an IBAN shape (15..34 upper-case letters/digits, two-letter country, two check digits; a TR IBAN is
    /// TR + 24 digits), identity and text present. The country length table and mod-97 are the service's (IbanRegistryV1).
    /// </summary>
    internal const string PartyIbanContentCheck = "[Id] <> " + NoGuid + " AND [CompanyId] <> " + NoGuid + " AND [PartyId] <> " + NoGuid
        + " AND LEN([Iban]) BETWEEN 15 AND 34 AND LEFT([Iban], 2) NOT LIKE '%[^A-Z]%' AND SUBSTRING([Iban], 3, 2) NOT LIKE '%[^0-9]%'"
        + " AND [Iban] NOT LIKE '%[^A-Z0-9]%'"
        + " AND (LEFT([Iban], 2) <> 'TR' OR (LEN([Iban]) = 26 AND SUBSTRING([Iban], 3, 24) NOT LIKE '%[^0-9]%'))"
        + " AND LEN([BankName]) > 0 AND LEN([AddedBy]) > 0";

    /// <summary>FNS-D121: active at version 1 without a deactivation; passive at version 2 with who/when/why.</summary>
    internal const string PartyIbanStateCheck = "([IsActive] = 1 AND [Version] = 1 AND [DeactivatedBy] IS NULL "
        + "AND [DeactivatedAtUtc] IS NULL AND [DeactivationReason] IS NULL) OR ([IsActive] = 0 AND [Version] = 2 "
        + "AND [DeactivatedBy] IS NOT NULL AND LEN([DeactivatedBy]) > 0 AND [DeactivatedAtUtc] IS NOT NULL "
        + "AND [DeactivationReason] IS NOT NULL AND LEN([DeactivationReason]) > 0)";

    /// <summary>KIM-D64: identity, IBAN shape (as the list row), bank and requester present, a known action.</summary>
    internal const string PartyIbanChangeContentCheck = "[Id] <> " + NoGuid + " AND [CompanyId] <> " + NoGuid + " AND [PartyId] <> " + NoGuid
        + " AND [IbanId] <> " + NoGuid
        + " AND LEN([Iban]) BETWEEN 15 AND 34 AND LEFT([Iban], 2) NOT LIKE '%[^A-Z]%' AND SUBSTRING([Iban], 3, 2) NOT LIKE '%[^0-9]%'"
        + " AND [Iban] NOT LIKE '%[^A-Z0-9]%'"
        + " AND (LEFT([Iban], 2) <> 'TR' OR (LEN([Iban]) = 26 AND SUBSTRING([Iban], 3, 24) NOT LIKE '%[^0-9]%'))"
        + " AND LEN([BankName]) > 0 AND LEN([RequestedBy]) > 0";

    /// <summary>KIM-D64: an add has no target version; a deactivation names the IBAN version it saw and carries a reason.</summary>
    internal const string PartyIbanChangeActionCheck = "([Action] = 1 AND [TargetVersion] IS NULL) OR ([Action] = 2 "
        + "AND [TargetVersion] IS NOT NULL AND [TargetVersion] >= 1 AND [Reason] IS NOT NULL AND LEN([Reason]) > 0)";

    /// <summary>
    /// KIM-D64 / CARI-DEC-004: pending at version 1 without a decision; decided at version 2 by ANOTHER person (binary actor
    /// comparison), a rejection with its note.
    /// </summary>
    internal const string PartyIbanChangeDecisionCheck = "([Status] = 1 AND [Version] = 1 AND [DecidedBy] IS NULL "
        + "AND [DecidedAtUtc] IS NULL AND [DecisionNote] IS NULL) OR ([Status] IN (2, 3) AND [Version] = 2 "
        + "AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND ([Status] = 2 OR ([DecisionNote] IS NOT NULL AND LEN([DecisionNote]) > 0)))";

    private void ConfigurePartyIbans(ModelBuilder modelBuilder)
    {
        var iban = modelBuilder.Entity<CounterpartyPartyIbanRow>();
        iban.ToTable("PartyIbans", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartyIbans_Content", PartyIbanContentCheck);
            table.HasCheckConstraint("CK_PartyIbans_State", PartyIbanStateCheck);
        });
        iban.HasKey(x => new { x.CompanyId, x.Id });
        iban.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        iban.Property(x => x.Version).IsConcurrencyToken();
        iban.Property(x => x.Iban).HasMaxLength(34).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        iban.Property(x => x.BankName).HasMaxLength(200);
        iban.Property(x => x.Description).HasMaxLength(500);
        iban.Property(x => x.AddedBy).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        iban.Property(x => x.DeactivatedBy).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        iban.Property(x => x.DeactivationReason).HasMaxLength(1000);
        iban.HasIndex(x => new { x.CompanyId, x.PartyId, x.Iban }).IsUnique().HasFilter("[IsActive] = 1")
            .HasDatabaseName("UX_PartyIbans_ActivePartyIban");
        iban.HasIndex(x => new { x.CompanyId, x.Iban }).HasFilter("[IsActive] = 1").HasDatabaseName("IX_PartyIbans_ActiveIban");

        var change = modelBuilder.Entity<CounterpartyPartyIbanChangeRequestRow>();
        change.ToTable("PartyIbanChangeRequests", "counterparty", table =>
        {
            table.HasCheckConstraint("CK_PartyIbanChangeRequests_Content", PartyIbanChangeContentCheck);
            table.HasCheckConstraint("CK_PartyIbanChangeRequests_Action", PartyIbanChangeActionCheck);
            table.HasCheckConstraint("CK_PartyIbanChangeRequests_Decision", PartyIbanChangeDecisionCheck);
        });
        change.HasKey(x => new { x.CompanyId, x.Id });
        change.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        change.Property(x => x.Version).IsConcurrencyToken();
        change.Property(x => x.Iban).HasMaxLength(34).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        change.Property(x => x.BankName).HasMaxLength(200);
        change.Property(x => x.Description).HasMaxLength(500);
        change.Property(x => x.Reason).HasMaxLength(1000);
        change.Property(x => x.RequestedBy).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        change.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        change.Property(x => x.DecisionNote).HasMaxLength(1000);
        // KIM-D64: one pending request per IBAN of a party and per list row (two concurrent proposals cannot both wait).
        change.HasIndex(x => new { x.CompanyId, x.PartyId, x.Iban }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_PartyIbanChangeRequests_PendingPartyIban");
        change.HasIndex(x => new { x.CompanyId, x.IbanId }).IsUnique().HasFilter("[Status] = 1")
            .HasDatabaseName("UX_PartyIbanChangeRequests_PendingIbanId");
        change.HasIndex(x => new { x.CompanyId, x.PartyId, x.RequestedAtUtc })
            .HasDatabaseName("IX_PartyIbanChangeRequests_Party");

        var command = modelBuilder.Entity<CounterpartyPartyIbanCommandRow>();
        command.ToTable("PartyIbanCommands", "counterparty", table =>
            table.HasCheckConstraint("CK_PartyIbanCommands_Evidence", "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 "
                + "AND LEN([CommandName]) > 0 AND LEN([ActorId]) > 0 AND ISJSON([ResultJson]) = 1"));
        command.HasKey(x => new { x.CompanyId, x.KeyHash });
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
        command.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false);
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
    }

    /// <summary>
    /// FNS-D121: no deletion; an IBAN row changes once (deactivation); command records are append-only. KIM-D64: a change
    /// request is decided once, by another person.
    /// </summary>
    private void GuardPartyIbans()
    {
        foreach (var entry in ChangeTracker.Entries<CounterpartyPartyIbanRow>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (entry.State == EntityState.Added)
            {
                if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId || !entry.Entity.IsActive
                    || entry.Entity.Version != 1)
                    throw new InvalidOperationException("Cari IBAN kaydı yalnız etkin şirkette, etkin ve ilk sürümle eklenir.");
                continue;
            }

            var allowed = new[]
            {
                nameof(CounterpartyPartyIbanRow.IsActive), nameof(CounterpartyPartyIbanRow.Version),
                nameof(CounterpartyPartyIbanRow.DeactivatedBy), nameof(CounterpartyPartyIbanRow.DeactivatedAtUtc),
                nameof(CounterpartyPartyIbanRow.DeactivationReason),
            };
            if (entry.State != EntityState.Modified
                || entry.Property(x => x.IsActive).OriginalValue is not true || entry.Entity.IsActive
                || entry.Property(x => x.Version).OriginalValue != 1 || entry.Entity.Version != 2
                || entry.Properties.Any(property => property.IsModified && !allowed.Contains(property.Metadata.Name)))
                throw new InvalidOperationException("Cari IBAN kaydı silinmez; yalnız bir kez pasifleştirilir.");
        }

        foreach (var entry in ChangeTracker.Entries<CounterpartyPartyIbanChangeRequestRow>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (entry.State == EntityState.Added)
            {
                if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId
                    || entry.Entity.Status != CounterpartyPartyIbanChangeRequestRow.PendingStatus || entry.Entity.Version != 1)
                    throw new InvalidOperationException("Cari IBAN talebi yalnız etkin şirkette, bekleyen ve ilk sürümle eklenir.");
                continue;
            }

            var decided = new[]
            {
                nameof(CounterpartyPartyIbanChangeRequestRow.Status), nameof(CounterpartyPartyIbanChangeRequestRow.Version),
                nameof(CounterpartyPartyIbanChangeRequestRow.DecidedBy), nameof(CounterpartyPartyIbanChangeRequestRow.DecidedAtUtc),
                nameof(CounterpartyPartyIbanChangeRequestRow.DecisionNote),
            };
            if (entry.State != EntityState.Modified
                || entry.Property(x => x.Status).OriginalValue != CounterpartyPartyIbanChangeRequestRow.PendingStatus
                || entry.Entity.Status is not (CounterpartyPartyIbanChangeRequestRow.ApprovedStatus
                    or CounterpartyPartyIbanChangeRequestRow.RejectedStatus)
                || entry.Property(x => x.Version).OriginalValue != 1 || entry.Entity.Version != 2
                || string.Equals(entry.Entity.DecidedBy, entry.Entity.RequestedBy, StringComparison.Ordinal)
                || entry.Properties.Any(property => property.IsModified && !decided.Contains(property.Metadata.Name)))
                throw new InvalidOperationException("Cari IBAN talebi silinmez; yalnız bir kez ve başka bir kişi tarafından karara bağlanır.");
        }

        foreach (var entry in ChangeTracker.Entries<CounterpartyPartyIbanCommandRow>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Cari IBAN komut kaydı değişmez.");
        }
    }
}
