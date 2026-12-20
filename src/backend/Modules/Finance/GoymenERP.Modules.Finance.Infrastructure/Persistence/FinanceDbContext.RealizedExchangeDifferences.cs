using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// FX-C (FNS-D158): one immutable realized exchange difference fact of one allocation event — written in the same
/// transaction as the receipt or payment allocation (or its release) it belongs to. It moves no money: the allocation
/// is the only money-side change, this row is its TL measurement. A release writes its own reversing row; nothing is
/// updated or deleted (database trigger and EF guard).
/// </summary>
internal sealed class FinanceRealizedExchangeDifferenceRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }

    /// <summary><see cref="FinanceRealizedExchangeDifferenceSources"/>: a receipt or a payment allocation.</summary>
    public int SourceKind { get; set; }
    public Guid AllocationId { get; set; }

    /// <summary><see cref="FinanceRealizedExchangeDifferenceEvents"/>: recorded with the allocation, or its reversal.</summary>
    public int EventKind { get; set; }

    /// <summary>The recorded row a reversal reverses; null on a recorded row.</summary>
    public Guid? ReversesId { get; set; }
    public Guid OpenItemId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }

    /// <summary>The allocated amount in the open item's (and the source's) currency, exact text.</summary>
    public string AmountText { get; set; } = string.Empty;

    /// <summary><see cref="FinanceRealizedExchangeDifferenceStates"/>.</summary>
    public int State { get; set; }

    /// <summary>The open item's own invoice rate (YOL-D105, ALS-D41); null when the item has none.</summary>
    public string? InvoiceRateText { get; set; }

    /// <summary>"Ödeme günü": the receipt's or payment's business date, the rate day of the settlement rate (FNS-D158).</summary>
    public DateOnly SettlementDay { get; set; }

    /// <summary>The TCMB forex selling rate of <see cref="SettlementDay"/> (FNS-D160); null when it was not found.</summary>
    public string? SettlementRateText { get; set; }
    public string? BaseTryText { get; set; }
    public string? SettledTryText { get; set; }

    /// <summary><see cref="FinanceRealizedExchangeDifferenceEffects"/>; null unless calculated.</summary>
    public int? Effect { get; set; }
    public string? DifferenceText { get; set; }
    public DateOnly? EconomicDate { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal static class FinanceRealizedExchangeDifferenceSources
{
    public const int ReceiptAllocation = 1;
    public const int PaymentAllocation = 2;

    /// <summary>FX-F1b (SINAN-CEVAP #1189 7578712468): the receivable leg of an approved party offset; AllocationId is the offset id.</summary>
    public const int OffsetReceivable = 3;

    /// <summary>FX-F1b: the payable leg of the same approved party offset.</summary>
    public const int OffsetPayable = 4;

    /// <summary>
    /// P2-f1d (SINAN-CEVAP 7578572430 item 1): an endorsed customer instrument's allocation (3 and 4 are the party offset legs,
    /// FX-F1b); AllocationId is the endorsement allocation id.
    /// </summary>
    public const int EndorsementAllocation = 5;

    /// <summary>
    /// KK-1c (SINAN-CEVAP Issue #1189 7876968218 item 2): a foreign payable closed by a company card in its currency; the
    /// settlement day is the card spend's day; AllocationId is the card spend id. No money moves: the card debt stays foreign.
    /// </summary>
    public const int CompanyCardPayable = 6;
}

internal static class FinanceRealizedExchangeDifferenceEvents
{
    public const int Recorded = 1;
    public const int Reversed = 2;

    /// <summary>
    /// SINAN-CEVAP 2026-12-09: completes a pending (rate unavailable) recorded fact at the same settlement day's rate once
    /// that rate is in the record; <c>ReversesId</c> names the completed pending fact. At most once per allocation.
    /// </summary>
    public const int Completed = 3;
}

/// <summary>The immutable receipt of one completion command (Idempotency-Key replay; ADR-011).</summary>
internal sealed class FinanceRealizedExchangeCompletionCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string KeyHash { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

internal static class FinanceRealizedExchangeDifferenceStates
{
    public const int Calculated = 1;

    /// <summary>
    /// ASSUMPTION-FIN-FX-RATE-MISSING (NEEDS-SINAN, Issue #1189): the settlement day's rate was not found; the
    /// allocation is not refused and the fact says "hesaplanamadı".
    /// </summary>
    public const int RateUnavailable = 2;

    /// <summary>A foreign-currency item without an invoice rate (admitted before rates were recorded): base unknown.</summary>
    public const int BaseUnknown = 3;

    /// <summary>
    /// SINAN-CEVAP Issue #1189: a foreign receipt or payment closed a TRY item under the closing rule (FX-D); the closed
    /// remainder against the TRY its foreign amount is worth. No invoice rate: a TRY item has none.
    /// </summary>
    public const int Rounding = 4;
}

internal static class FinanceRealizedExchangeDifferenceEffects
{
    public const int Zero = 0;
    public const int Gain = 1;
    public const int Loss = 2;
}

public sealed partial class FinanceDbContext
{
    internal const string RealizedExchangeDifferenceCheck =
        "[SourceKind] IN (1, 2, 3, 4, 5, 6) AND [EventKind] IN (1, 2, 3) AND [State] IN (1, 2, 3, 4)"
        + " AND (([EventKind] = 1 AND [ReversesId] IS NULL) OR ([EventKind] IN (2, 3) AND [ReversesId] IS NOT NULL))"
        + " AND ([EventKind] <> 3 OR [State] = 1)"
        + " AND (([State] = 1 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NOT NULL"
        + " AND [BaseTryText] IS NOT NULL AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL)"
        + " OR ([State] = 2 AND [InvoiceRateText] IS NOT NULL AND [SettlementRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL)"
        + " OR ([State] = 3 AND [InvoiceRateText] IS NULL AND [Effect] IS NULL AND [DifferenceText] IS NULL)"
        + " OR ([State] = 4 AND [InvoiceRateText] IS NULL AND [SettlementRateText] IS NOT NULL AND [BaseTryText] IS NOT NULL"
        + " AND [SettledTryText] IS NOT NULL AND [Effect] IN (0, 1, 2) AND [DifferenceText] IS NOT NULL))"
        + " AND LEN([AmountText]) > 0 AND LEN([CreatedBy]) > 0";

    internal DbSet<FinanceRealizedExchangeDifferenceRow> RealizedExchangeDifferences =>
        Set<FinanceRealizedExchangeDifferenceRow>();

    internal DbSet<FinanceRealizedExchangeCompletionCommandRow> RealizedExchangeCompletionCommands =>
        Set<FinanceRealizedExchangeCompletionCommandRow>();

    private void ConfigureRealizedExchangeDifferences(ModelBuilder model)
    {
        var row = model.Entity<FinanceRealizedExchangeDifferenceRow>();
        row.ToTable("RealizedExchangeDifferences", Schema, table =>
        {
            table.HasTrigger("TR_RealizedExchangeDifferences_Immutable");
            table.HasCheckConstraint("CK_RealizedExchangeDifferences_Shape", RealizedExchangeDifferenceCheck);
        });
        row.HasKey(x => new { x.CompanyId, x.Id });
        row.Property(x => x.Id).ValueGeneratedNever();
        row.Property(x => x.AmountText).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.InvoiceRateText).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.SettlementRateText).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.BaseTryText).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.SettledTryText).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.DifferenceText).HasMaxLength(64).IsUnicode(false);
        row.Property(x => x.CreatedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        // One recorded and at most one reversing fact per allocation.
        row.HasIndex(x => new { x.CompanyId, x.SourceKind, x.AllocationId, x.EventKind }).IsUnique();
        row.HasIndex(x => new { x.CompanyId, x.PartyId, x.CompanyAccountId });
        // One measurement supersedes a fact at most once: a reversal and a completion of the same pending fact (a release
        // racing a completion) cannot both commit; the loser retries against the stored chain.
        row.HasIndex(x => new { x.CompanyId, x.ReversesId }).IsUnique().HasFilter("[ReversesId] IS NOT NULL");
        row.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        row.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);

        var command = model.Entity<FinanceRealizedExchangeCompletionCommandRow>();
        command.ToTable("RealizedExchangeCompletionCommands", Schema, table =>
        {
            table.HasTrigger("TR_RealizedExchangeCompletionCommands_Immutable");
            table.HasCheckConstraint("CK_RealizedExchangeCompletionCommands_Receipt",
                "LEN([KeyHash]) = 64 AND LEN([PayloadHash]) = 64 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0 AND ISJSON([ResultJson]) = 1");
        });
        command.HasKey(x => new { x.CompanyId, x.KeyHash });
        command.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        command.Property(x => x.PayloadHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        command.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation);
        command.Property(x => x.CorrelationId).HasMaxLength(128);
        command.HasQueryFilter(x => companyContext.IsResolved && x.CompanyId == companyContext.CompanyId);
        command.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
    }

    private void GuardRealizedExchangeDifferences()
    {
        if (ChangeTracker.Entries<FinanceRealizedExchangeDifferenceRow>()
            .Any(x => x.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<FinanceRealizedExchangeCompletionCommandRow>()
            .Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Gerçekleşen kur farkı kayıtları değişmezdir; geri alma ters kayıtla yapılır.");
    }
}
