using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// Peşin müşteri kuralı: one record of a company account's working
/// terms history. Terms: 1 Credit (Vadeli), 2 Cash (Peşin); NotSelected is the absence of an approved record. Status: 1
/// proposed, 2 approved (the effective record), 3 rejected, 4 superseded. Source: 1 direct (an approver in one step), 2 an
/// approved proposal, 3 the credit limit opening file (<see cref="SourceReference"/> names the batch and line).
/// <see cref="LimitFence"/> is a concurrency token that every credit limit write of the account bumps on the effective
/// record, so a limit write and a change of the working terms cannot both win.
/// </summary>
internal sealed class PartyWorkingTermsRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public int Terms { get; set; }
    public int Status { get; set; }
    public int Source { get; set; }
    public string? SourceReference { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long BaseRevision { get; set; }
    public long? AccountRevision { get; set; }
    public long Version { get; set; }
    public long LimitFence { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>One accepted working terms command attempt (ADR-011); only the key's SHA-256 is kept. Append-only.</summary>
internal sealed class PartyWorkingTermsCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? PartyWorkingTermsId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal const string PartyWorkingTermsLiveIndex = "UX_PartyWorkingTerms_Live";
    internal const string PartyWorkingTermsLiveFilter = "[Status] IN (1, 2)";

    internal const string PartyWorkingTermsPayloadCheck =
        "[Terms] IN (1, 2) AND [Source] IN (1, 2, 3) AND LEN(LTRIM(RTRIM([Reason]))) > 0 "
        + "AND (([Source] = 3 AND [SourceReference] IS NOT NULL AND LEN([SourceReference]) > 0) "
        + "OR ([Source] IN (1, 2) AND [SourceReference] IS NULL))";

    /// <summary>
    /// The working terms decision rule, the limit master's (FNS-D27/D27a): a proposal carries no decision and no revision; an
    /// approved record carries a decider and a revision — a direct or opening-file record is decided by its own author (the
    /// approver), a proposal by someone other than its proposer; a rejection is a proposal's, by another person, with a
    /// reason; a superseded record is a proposal never decided or an approved record. Actors compare in binary collation.
    /// </summary>
    internal const string PartyWorkingTermsDecisionCheck =
        "([Status] = 1 AND [Source] = 2 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL "
        + "AND [RejectionReason] IS NULL AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NULL) OR "
        + "([Status] IN (2, 4) AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [AccountRevision] IS NOT NULL AND [RejectionReason] IS NULL "
        + "AND (([Status] = 2 AND [SupersededAtUtc] IS NULL) OR ([Status] = 4 AND [SupersededAtUtc] IS NOT NULL)) "
        + "AND (([Source] IN (1, 3) AND [DecidedBy] COLLATE Latin1_General_100_BIN2 = [ProposedBy] COLLATE Latin1_General_100_BIN2) "
        + "OR ([Source] = 2 AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2))) OR "
        + "([Status] = 3 AND [Source] = 2 AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [ProposedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 AND [AccountRevision] IS NULL "
        + "AND [SupersededAtUtc] IS NULL) OR "
        + "([Status] = 4 AND [Source] = 2 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL "
        + "AND [RejectionReason] IS NULL AND [AccountRevision] IS NULL AND [SupersededAtUtc] IS NOT NULL)";

    internal DbSet<PartyWorkingTermsRow> PartyWorkingTerms => Set<PartyWorkingTermsRow>();

    internal DbSet<PartyWorkingTermsCommandRow> PartyWorkingTermsCommands => Set<PartyWorkingTermsCommandRow>();

    /// <summary>
    /// The working terms history and its own command records, as the party credit limit master's: per account at most one
    /// pending proposal and one effective record (<c>UX_PartyWorkingTerms_Live</c>); an approved record's account revision
    /// is unique per account, so two concurrent changes from the same revision cannot both win. No foreign key reaches the
    /// party or the company account (Counterparty's).
    /// </summary>
    private void ConfigurePartyWorkingTerms(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<PartyWorkingTermsRow>();
        entity.ToTable("PartyWorkingTerms", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyWorkingTerms_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND LEN([ProposedBy]) > 0");
            table.HasCheckConstraint("CK_PartyWorkingTerms_Payload", PartyWorkingTermsPayloadCheck);
            table.HasCheckConstraint("CK_PartyWorkingTerms_Revision",
                "[Version] >= 1 AND [LimitFence] >= 0 AND [BaseRevision] >= 0 "
                + "AND ([AccountRevision] IS NULL OR [AccountRevision] > [BaseRevision])");
            table.HasCheckConstraint("CK_PartyWorkingTerms_Decision", PartyWorkingTermsDecisionCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.LimitFence).IsConcurrencyToken();
        entity.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        entity.Property(x => x.SourceReference).HasMaxLength(128).IsUnicode(false);
        entity.Property(x => x.ProposedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.DecidedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        // Status is a key column on purpose (as UX_PartyCreditLimits_Live): EF orders the row leaving a live state first.
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.Status }, PartyWorkingTermsLiveIndex)
            .HasFilter(PartyWorkingTermsLiveFilter).IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.AccountRevision }, "UX_PartyWorkingTerms_Revision")
            .HasFilter("[AccountRevision] IS NOT NULL").IsUnique();
        entity.HasIndex(x => new { x.CompanyId, x.CompanyAccountId, x.ProposedAtUtc }, "IX_PartyWorkingTerms_History");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = modelBuilder.Entity<PartyWorkingTermsCommandRow>();
        command.ToTable("PartyWorkingTermsCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_PartyWorkingTermsCommands_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([ActorId]) > 0 AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 "
                + "AND LEN([IdempotencyKeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1");
            table.HasCheckConstraint("CK_PartyWorkingTermsCommands_Target",
                "([PartyWorkingTermsId] IS NOT NULL AND [PartyWorkingTermsId] <> '00000000-0000-0000-0000-000000000000') OR "
                + "([PartyWorkingTermsId] IS NULL AND JSON_VALUE([ResultJson], '$.outcome') IN ('ValidationFailed', 'VersionConflict'))");
        });
        command.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        command.Property(x => x.CommandName).HasMaxLength(64);
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        command.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.PartyWorkingTermsId });
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<PartyWorkingTermsRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.PartyWorkingTermsId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// The working terms record changes only by one of: a proposal's decision (approved or rejected by another person), a
    /// record superseded by a newer one (proposal or approved record), or a credit limit write's fence bump on the effective
    /// record (only <see cref="PartyWorkingTermsRow.LimitFence"/> moves, by one, nothing else). The version grows by one on
    /// every decision or supersession; the terms, source and reason never change.
    /// </summary>
    private static bool IsAllowedPartyWorkingTermsTransition(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<IFinanceTenantRow> entry, PartyWorkingTermsRow current)
    {
        const int proposed = 1, approved = 2, rejected = 3, superseded = 4;
        var originalVersion = (long)entry.OriginalValues[nameof(PartyWorkingTermsRow.Version)]!;
        var originalFence = (long)entry.OriginalValues[nameof(PartyWorkingTermsRow.LimitFence)]!;
        var originalStatus = (int)entry.OriginalValues[nameof(PartyWorkingTermsRow.Status)]!;
        var originalDecidedBy = (string?)entry.OriginalValues[nameof(PartyWorkingTermsRow.DecidedBy)];
        var originalDecidedAt = (DateTimeOffset?)entry.OriginalValues[nameof(PartyWorkingTermsRow.DecidedAtUtc)];
        var originalRevision = (long?)entry.OriginalValues[nameof(PartyWorkingTermsRow.AccountRevision)];
        if (entry.OriginalValues[nameof(PartyWorkingTermsRow.RejectionReason)] is not null
            || entry.OriginalValues[nameof(PartyWorkingTermsRow.SupersededAtUtc)] is not null)
        {
            return false;
        }

        // A limit write's fence bump: the effective record stays as it is apart from the fence (one up).
        if (current.Version == originalVersion)
        {
            return originalStatus == approved && current.Status == approved && current.LimitFence == checked(originalFence + 1)
                && entry.Properties.Where(property => property.IsModified)
                    .All(property => property.Metadata.Name is nameof(PartyWorkingTermsRow.LimitFence));
        }

        if (current.Version != checked(originalVersion + 1) || current.LimitFence != originalFence)
        {
            return false;
        }

        if (originalStatus == approved)
        {
            return current.Status == superseded && current.SupersededAtUtc is not null
                && string.Equals(current.DecidedBy, originalDecidedBy, StringComparison.Ordinal)
                && current.DecidedAtUtc == originalDecidedAt && current.AccountRevision == originalRevision
                && current.RejectionReason is null;
        }

        if (originalStatus != proposed || originalDecidedBy is not null || originalDecidedAt is not null
            || originalRevision is not null)
        {
            return false;
        }

        var otherDecider = !string.IsNullOrWhiteSpace(current.DecidedBy) && current.DecidedAtUtc is not null
            && !string.Equals(current.DecidedBy, current.ProposedBy, StringComparison.Ordinal);
        return current.Status switch
        {
            approved => otherDecider && current.AccountRevision is not null && current.RejectionReason is null
                && current.SupersededAtUtc is null,
            rejected => otherDecider && current.AccountRevision is null && !string.IsNullOrWhiteSpace(current.RejectionReason)
                && current.SupersededAtUtc is null,
            superseded => current.DecidedBy is null && current.DecidedAtUtc is null && current.AccountRevision is null
                && current.RejectionReason is null && current.SupersededAtUtc is not null,
            _ => false,
        };
    }
}
