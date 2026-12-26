using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 item 3): one of the company's OWN cheques or promissory notes given to a
/// supplier. Its facts (kind, supplier account, own bank account, serial, dates, face value and currency) never change
/// after the issue; only its status moves, one decided step (<see cref="GivenInstrumentRules"/>), each step kept in
/// <see cref="GivenInstrumentMovementRow"/>. The face value is the exact text that passed the Settings profile's scale.
/// </summary>
internal sealed class GivenInstrumentRow : IFinanceTenantRow
{
    /// <summary>FNS-D166: <see cref="GoymenERP.Modules.Finance.Contracts.FinanceOutgoingPurposeV1"/> as an int; null before it.</summary>
    public int? Purpose { get; set; }
    /// <summary>
    /// FNS-D150/D166: the part of this money in the advance account (customer 340 / supplier 159) at the end of its recording
    /// save, frozen once; "0" none; null unknown (not recorded yet, an unspecified purpose, or recorded before this field).
    /// </summary>
    public string? AdvanceAmountText { get; set; }

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public int Kind { get; set; }
    public int Status { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }

    /// <summary>The company's own Finance bank account the instrument is drawn on / paid from (YOL-D53 "banka").</summary>
    public Guid BankAccountId { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public DateOnly DueOn { get; set; }
    public DateOnly IssuedOn { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>The business date of the latest status step (the issue date until the first change).</summary>
    public DateOnly StatusChangedOn { get; set; }

    /// <summary>
    /// P2-f2: the opening date of an instrument recorded by the opening batch (its issue movement's date): the supplier's
    /// opening debt is written on it and closed by the issue (SINAN-CEVAP 7555933914 item 4). Null for every instrument
    /// issued in the ERP. <see cref="IssuedOn"/> keeps the original issue date from the file.
    /// </summary>
    public DateOnly? OpeningOn { get; set; }
    public string IssuedBy { get; set; } = string.Empty;
    public DateTimeOffset IssuedAtUtc { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// One append-only step of a given instrument and the ONE Finance fact it is: the issue (version 1, no previous status)
/// is the supplier account's debit, the payment (version 2, to Paid) the own bank account's outflow, and a return or a
/// cancellation (version 2, to Returned / Cancelled) the reverse of the issue. The party, account, bank, currency and
/// amount are the instrument's, copied so each fact reads alone (like an outgoing money event). A unique
/// (company, instrument, version) keeps it to one issue and at most one final step, whoever races.
/// </summary>
internal sealed class GivenInstrumentMovementRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid InstrumentId { get; set; }
    public long Version { get; set; }
    public int? FromStatus { get; set; }
    public int ToStatus { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid BankAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public DateOnly? ValueOn { get; set; }
    public string? Note { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// One accepted given-instrument command attempt (ADR-011), kept beside the register rather than in
/// <see cref="FinanceCommandRow"/>, so the shared command table and its target check stay untouched. (company, command,
/// key hash) is unique; only the key's SHA-256 is kept. A durable refusal for a missing instrument has no target.
/// Append-only.
/// </summary>
internal sealed class GivenInstrumentCommandRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? InstrumentId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal DbSet<GivenInstrumentRow> GivenInstruments => Set<GivenInstrumentRow>();

    internal DbSet<GivenInstrumentMovementRow> GivenInstrumentMovements => Set<GivenInstrumentMovementRow>();

    internal DbSet<GivenInstrumentCommandRow> GivenInstrumentCommands => Set<GivenInstrumentCommandRow>();

    /// <summary>Exact positive decimal text (no sign, one optional point, a non-zero digit), never a database decimal.</summary>
    internal const string GivenInstrumentAmountCheck =
        "LEN([AmountText]) > 0 AND [AmountText] NOT LIKE '%[^0-9.]%' AND [AmountText] NOT LIKE '%.%.%' "
        + "AND [AmountText] NOT LIKE '.%' AND [AmountText] NOT LIKE '%.' AND [AmountText] LIKE '%[1-9]%'";

    /// <summary>The decided statuses (1 Issued, 2 Paid, 3 Returned, 4 Cancelled) and kinds (1 cheque, 2 note), before P2-f2.</summary>
    internal const string GivenInstrumentLegacyStateCheck =
        "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3, 4) AND [StatusChangedOn] >= [IssuedOn]";

    /// <summary>
    /// P2-f2 (AddInstrumentOpeningBatches): the decided statuses plus 5 OpeningReversed, which only an opening instrument
    /// reaches; an opening instrument's issue date is on or before its opening date.
    /// </summary>
    internal const string GivenInstrumentStateCheck =
        "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3, 4, 5) AND [StatusChangedOn] >= [IssuedOn] "
        + "AND ([OpeningOn] IS NULL OR [IssuedOn] <= [OpeningOn]) AND ([Status] <> 5 OR [OpeningOn] IS NOT NULL)";

    /// <summary>
    /// The movement state machine as a database fact: version 1 is the issue (no previous status, to Issued); version 2
    /// is the one final step out of Issued (to Paid, Returned or Cancelled). Nothing else is ever stored.
    /// </summary>
    internal const string GivenInstrumentLegacyMovementStepCheck =
        "([Version] = 1 AND [FromStatus] IS NULL AND [ToStatus] = 1) OR "
        + "([Version] = 2 AND [FromStatus] = 1 AND [ToStatus] IN (2, 3, 4))";

    /// <summary>P2-f2: the same machine, the final step may also be the opening reversal (to 5).</summary>
    internal const string GivenInstrumentMovementStepCheck =
        "([Version] = 1 AND [FromStatus] IS NULL AND [ToStatus] = 1) OR "
        + "([Version] = 2 AND [FromStatus] = 1 AND [ToStatus] IN (2, 3, 4, 5))";

    /// <summary>A live (issued or paid) instrument holds its bank account, kind and serial; returned / cancelled free it.</summary>
    internal const string GivenInstrumentLiveSerialFilter = "[Status] IN (1, 2)";

    /// <summary>
    /// inceleme (FNS-D166): the chosen outgoing purpose is one of <see cref="FinanceOutgoingPurposeV1"/> (1 supplier
    /// payment, 2 supplier advance, 3 customer advance refund) or not chosen; on given instruments and instrument steps.
    /// </summary>
    internal const string OutgoingPurposeCheck = "[Purpose] IS NULL OR [Purpose] IN (1,2,3)";

    private void ConfigureGivenInstruments(ModelBuilder model)
    {
        var entity = model.Entity<GivenInstrumentRow>();
        entity.ToTable("GivenInstruments", Schema, table =>
        {
            table.HasCheckConstraint("CK_GivenInstruments_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_GivenInstruments_Text",
                "LEN([SerialNumber]) > 0 AND LEN([ProfileId]) > 0 AND LEN([ProfileVersion]) > 0 "
                + "AND LEN([IssuedBy]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_GivenInstruments_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_GivenInstruments_State", GivenInstrumentStateCheck);
            table.HasCheckConstraint("CK_GivenInstruments_Amount", GivenInstrumentAmountCheck);
            table.HasCheckConstraint("CK_GivenInstruments_Purpose", OutgoingPurposeCheck);
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.SerialNumber).HasMaxLength(GivenInstrumentRules.SerialNumberMaximumLength).IsRequired();
        entity.Property(x => x.DueOn).HasColumnType("date");
        entity.Property(x => x.IssuedOn).HasColumnType("date");
        entity.Property(x => x.StatusChangedOn).HasColumnType("date");
        entity.Property(x => x.OpeningOn).HasColumnType("date");
        // No local digit limit: the shared ExactPositiveDecimalV1 contract sets none.
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.AdvanceAmountText).HasColumnType("varchar(max)").IsUnicode(false);
        entity.Property(x => x.ProfileId).HasMaxLength(36).IsUnicode(false).IsRequired();
        entity.Property(x => x.ProfileVersion).HasMaxLength(20).IsUnicode(false).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(GivenInstrumentRules.DescriptionMaximumLength);
        entity.Property(x => x.IssuedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        // Item 8: one LIVE instrument per own bank account, kind and serial in a company.
        entity.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.Kind, x.SerialNumber }, "UX_GivenInstruments_LiveSerial")
            .IsUnique().HasFilter(GivenInstrumentLiveSerialFilter);
        // The register's stable order: newest issued first.
        entity.HasIndex(x => new { x.CompanyId, x.IssuedAtUtc, x.Id });
        entity.HasIndex(x => new { x.CompanyId, x.Status, x.DueOn });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<BankAccountRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.BankAccountId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var movement = model.Entity<GivenInstrumentMovementRow>();
        movement.ToTable("GivenInstrumentMovements", Schema, table =>
        {
            table.HasCheckConstraint("CK_GivenInstrumentMovements_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [BankAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_GivenInstrumentMovements_Step", GivenInstrumentMovementStepCheck);
            table.HasCheckConstraint("CK_GivenInstrumentMovements_Amount", GivenInstrumentAmountCheck);
            table.HasCheckConstraint("CK_GivenInstrumentMovements_Text",
                "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        movement.HasKey(x => x.Id);
        movement.Property(x => x.Id).ValueGeneratedNever();
        movement.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        movement.Property(x => x.OccurredOn).HasColumnType("date");
        movement.Property(x => x.ValueOn).HasColumnType("date");
        movement.Property(x => x.Note).HasMaxLength(GivenInstrumentRules.NoteMaximumLength);
        movement.Property(x => x.RecordedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        movement.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        // One step per instrument version, whoever races: one issue fact and at most one final fact.
        movement.HasIndex(x => new { x.CompanyId, x.InstrumentId, x.Version }).IsUnique();
        movement.HasIndex(x => new { x.CompanyId, x.PartyId, x.CompanyAccountId, x.OccurredOn });
        movement.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.ToStatus, x.OccurredOn });
        movement.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        movement.HasOne<GivenInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        movement.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var command = model.Entity<GivenInstrumentCommandRow>();
        command.ToTable("GivenInstrumentCommands", Schema, table =>
        {
            table.HasCheckConstraint("CK_GivenInstrumentCommands_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND "
                + "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND "
                + "([InstrumentId] IS NULL OR [InstrumentId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_GivenInstrumentCommands_Content",
                "LEN([CommandName]) > 0 AND LEN([IdempotencyKeyHash]) = 64 AND LEN([ActorId]) > 0 "
                + "AND LEN([PayloadHash]) = 64 AND ISJSON([ResultJson]) = 1 AND LEN([CorrelationId]) > 0");
        });
        command.HasKey(x => x.Id);
        command.Property(x => x.Id).ValueGeneratedNever();
        command.Property(x => x.CommandName).HasMaxLength(128).IsUnicode(false).IsRequired();
        command.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength().IsRequired();
        command.Property(x => x.ResultJson).IsRequired();
        command.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        command.HasIndex(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash }).IsUnique();
        command.HasOne<GivenInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        command.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>Movements and command receipts are append-only: a recorded fact never changes or disappears.</summary>
    private void GuardGivenInstrumentFacts()
    {
        if (ChangeTracker.Entries<GivenInstrumentMovementRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<GivenInstrumentCommandRow>()
                .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Verilen çek/senet hareketleri ve komut kayıtları append-only'dir.");
        }
    }

    /// <summary>One decided status step (<see cref="GivenInstrumentRules"/>) per save, the version moving by exactly one.</summary>
    private static bool IsAllowedGivenInstrumentChange(EntityEntry<IFinanceTenantRow> entry, GivenInstrumentRow current)
    {
        var from = (GivenInstrumentStatus)(int)entry.OriginalValues[nameof(GivenInstrumentRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(GivenInstrumentRow.Version)]!;
        var to = (GivenInstrumentStatus)current.Status;
        // P2-f2: an opening instrument untouched since its opening (version 1, issued) may be reversed once.
        var openingReversal = to == GivenInstrumentStatus.OpeningReversed && from == GivenInstrumentStatus.Issued
            && originalVersion == 1 && current.OpeningOn is not null
            && Equals(entry.OriginalValues[nameof(GivenInstrumentRow.OpeningOn)], current.OpeningOn);
        return current.Version == checked(originalVersion + 1)
            && Enum.IsDefined(from) && Enum.IsDefined(to)
            && (openingReversal || GivenInstrumentRules.IsAllowedStatusChange(from, to));
    }
}
