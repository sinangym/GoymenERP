using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// P2-f1c (SINAN-CEVAP 7568133617 item 2): one allocation of an endorsed customer instrument's face value to one open
/// receivable item of the instrument's own customer account — the F-03 allocation of a receipt, with the instrument as
/// the source. Its own table (like the payment allocation) keeps the receipt allocation's keys and foreign keys meaning
/// what they mean. Same currency only; the amount is exact text. An allocation is never deleted: it is Released with its
/// kind (the command, the instrument's dishonour — the reverse entry — or the invoice cancellation), date and reason.
/// </summary>
internal sealed class CustomerInstrumentAllocationRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid InstrumentId { get; set; }
    public Guid OpenItemId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public int Status { get; set; }
    public long Version { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateOnly EconomicDate { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public int? ReleaseKind { get; set; }
    public string? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAtUtc { get; set; }
    public string? ReleaseReason { get; set; }
    public DateOnly? ReleaseEconomicDate { get; set; }
    public Guid? ReleaseCancellationId { get; set; }

    /// <summary>P2-f1d (FX-D): the open item's side of a cross-currency allocation; null for a same-currency one.</summary>
    public Guid? ItemCurrencyId { get; set; }
    public string? ItemAmountText { get; set; }

    /// <summary>The TCMB forex selling rate of <see cref="RateDay"/> (the endorsement day) a cross-currency pair used.</summary>
    public string? ExchangeRateText { get; set; }
    public DateOnly? RateDay { get; set; }

    /// <summary>P2-f1d (item 2): the beneficiary account that allocated a transferred credit; null for the instrument's own.</summary>
    public Guid? AllocationPartyId { get; set; }
    public Guid? AllocationAccountId { get; set; }
}

/// <summary>
/// P2-f1c: what of one endorsed instrument's face value is not allocated (the receipt's source allocation state). It is
/// the race fence of the instrument's allocations: every allocation, release and the dishonour of the endorsed instrument
/// changes it (its version is the concurrency token), so a dishonour and a new allocation never both commit.
/// </summary>
internal sealed class CustomerInstrumentAllocationStateRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid InstrumentId { get; set; }
    public Guid CurrencyId { get; set; }
    public string OriginalAmountText { get; set; } = string.Empty;
    public string UnallocatedAmountText { get; set; } = string.Empty;
    public long Version { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// #1292 review B P3-1: one accepted bulk settlement request (ADR-011): its key's hash, actor and the hash of its whole
/// content. Its items are ordinary status changes with their own command records; this row only makes "the same key with
/// another request" a conflict. Append-only.
/// </summary>
internal sealed class CustomerInstrumentBulkSettlementRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public int ItemCount { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed partial class FinanceDbContext
{
    internal DbSet<CustomerInstrumentBulkSettlementRow> CustomerInstrumentBulkSettlements =>
        Set<CustomerInstrumentBulkSettlementRow>();

    internal DbSet<CustomerInstrumentAllocationRow> CustomerInstrumentAllocations => Set<CustomerInstrumentAllocationRow>();

    internal DbSet<CustomerInstrumentAllocationStateRow> CustomerInstrumentAllocationStates =>
        Set<CustomerInstrumentAllocationStateRow>();

    /// <summary>
    /// P2-f1c: an active allocation carries no release fact; a released one carries its kind (1 command, 2 dishonour,
    /// 3 invoice cancellation), its own date (never before the allocation's) and, exactly for a cancellation, the
    /// cancellation that released it.
    /// </summary>
    internal const string CustomerInstrumentAllocationReleaseCheck =
        "([Status] = 1 AND [ReleaseKind] IS NULL AND [ReleaseEconomicDate] IS NULL AND [ReleaseCancellationId] IS NULL) OR "
        + "([Status] = 2 AND [ReleaseEconomicDate] IS NOT NULL AND [ReleaseEconomicDate] >= [EconomicDate] AND ("
        + "([ReleaseKind] = 3 AND [ReleaseCancellationId] IS NOT NULL "
        + "AND [ReleaseCancellationId] <> '00000000-0000-0000-0000-000000000000') OR "
        + "([ReleaseKind] IN (1, 2) AND [ReleaseCancellationId] IS NULL)))";

    private void ConfigureCustomerInstrumentAllocations(ModelBuilder model)
    {
        var entity = model.Entity<CustomerInstrumentAllocationRow>();
        entity.ToTable("CustomerInstrumentAllocations", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OpenItemId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Text",
                "LEN([Reason]) > 0 AND LEN([CreatedBy]) > 0 AND [EconomicDate] > '0001-01-01'");
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Amount", GivenInstrumentAmountCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Status", AllocationStatusCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Release", CustomerInstrumentAllocationReleaseCheck);
            // P2-f1d: the receipt allocation's cross-currency shape and beneficiary pair, unchanged.
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_CrossCurrency", AllocationCrossCurrencyCheck);
            table.HasCheckConstraint("CK_CustomerInstrumentAllocations_Beneficiary", AllocationBeneficiaryCheck);
        });
        ConfigureCrossCurrencyAllocation(entity);
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.AmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.EconomicDate).HasColumnType("date");
        entity.Property(x => x.ReleaseEconomicDate).HasColumnType("date");
        entity.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.ReleasedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        entity.Property(x => x.ReleaseReason).HasMaxLength(1000);
        entity.HasIndex(x => new { x.CompanyId, x.InstrumentId, x.Status });
        entity.HasIndex(x => new { x.CompanyId, x.OpenItemId, x.Status });
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<CustomerInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceOpenItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<FinanceInvoiceCancellationItemRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OpenItemId, x.ReleaseCancellationId })
            .HasPrincipalKey(x => new { x.CompanyId, x.OpenItemId, x.CancellationId })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var state = model.Entity<CustomerInstrumentAllocationStateRow>();
        state.ToTable("CustomerInstrumentAllocationStates", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerInstrumentAllocationStates_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [InstrumentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_CustomerInstrumentAllocationStates_Text",
                "LEN([OriginalAmountText]) > 0 AND LEN([UnallocatedAmountText]) > 0 AND LEN([UpdatedBy]) > 0");
            table.HasCheckConstraint("CK_CustomerInstrumentAllocationStates_Version", "[Version] >= 1");
        });
        state.HasKey(x => new { x.CompanyId, x.InstrumentId });
        state.Property(x => x.OriginalAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        state.Property(x => x.UnallocatedAmountText).HasColumnType("varchar(max)").IsUnicode(false).IsRequired();
        state.Property(x => x.Version).IsConcurrencyToken();
        state.Property(x => x.UpdatedBy).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        state.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        state.HasOne<CustomerInstrumentRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InstrumentId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        state.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var bulk = model.Entity<CustomerInstrumentBulkSettlementRow>();
        bulk.ToTable("CustomerInstrumentBulkSettlements", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerInstrumentBulkSettlements_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([IdempotencyKeyHash]) = 64 "
                + "AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_CustomerInstrumentBulkSettlements_Items",
                "[ItemCount] BETWEEN 1 AND " + CustomerInstrumentRules.BulkSettleMaximumItems);
        });
        bulk.HasKey(x => new { x.CompanyId, x.IdempotencyKeyHash });
        bulk.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false);
        bulk.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        bulk.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        bulk.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        bulk.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        bulk.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>
    /// P2-f1c: an endorsement allocation changes once, Active → Released with one version step, carrying every release
    /// fact; nothing else of it ever changes.
    /// </summary>
    private static bool IsAllowedCustomerInstrumentAllocationRelease(EntityEntry<IFinanceTenantRow> entry,
        CustomerInstrumentAllocationRow current)
    {
        var originalStatus = (int)entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.Status)]!;
        var originalVersion = (long)entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.Version)]!;
        return originalStatus == FinanceAllocationStatuses.Active
            && current.Status == FinanceAllocationStatuses.Released
            && current.Version == checked(originalVersion + 1)
            && entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.ReleaseKind)] is null
            && entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.ReleasedBy)] is null
            && entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.ReleasedAtUtc)] is null
            && entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.ReleaseEconomicDate)] is null
            && entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.ReleaseCancellationId)] is null
            && entry.OriginalValues[nameof(CustomerInstrumentAllocationRow.ReleaseReason)] is null
            && current.ReleaseKind is { } kind && Enum.IsDefined((CustomerInstrumentAllocationReleaseKind)kind)
            && !string.IsNullOrWhiteSpace(current.ReleasedBy)
            && current.ReleasedAtUtc is not null
            && current.ReleaseEconomicDate is { } releasedOn && releasedOn >= current.EconomicDate
            && !string.IsNullOrWhiteSpace(current.ReleaseReason)
            && CrossCurrencySideUnchanged(entry)
            && !entry.Property(nameof(CustomerInstrumentAllocationRow.AllocationPartyId)).IsModified
            && !entry.Property(nameof(CustomerInstrumentAllocationRow.AllocationAccountId)).IsModified;
    }
}
