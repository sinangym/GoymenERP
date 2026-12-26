using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingDbContext
{
    /// <summary>FNS-D267: all six or none, a positive amount and rate, a known rate source and never TL as the foreign currency.</summary>
    internal static readonly string ForeignLineCheck =
        "([ForeignCurrencyId] IS NULL AND [ForeignAmount] IS NULL AND [ExchangeRate] IS NULL AND [RateDate] IS NULL AND [RateType] IS NULL "
        + "AND [RateSource] IS NULL) OR ([ForeignCurrencyId] IS NOT NULL AND [ForeignAmount] IS NOT NULL AND [ExchangeRate] IS NOT NULL "
        + "AND [RateDate] IS NOT NULL AND [RateType] IS NOT NULL AND [RateSource] IS NOT NULL "
        + "AND [ForeignCurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + $"AND [ForeignCurrencyId] <> '{SettingsCurrencyIdentitiesV1.TurkishLira:D}' AND [ForeignAmount] > 0 AND [ExchangeRate] > 0 "
        + "AND LEN([RateType]) > 0 AND [RateSource] IN (N'settings-rate', N'source-document', N'manual'))";

    /// <summary>FNS-D267: a change names its draft, its reason and what really changed; the new rate is the person's own.</summary>
    internal const string RateChangeCheck =
        "[DraftKind] IN (N'normal', N'source-voucher') AND [DraftVersion] >= 1 AND [LineNumber] >= 1 AND [OldRate] > 0 AND [NewRate] > 0 "
        + "AND LEN([OldRateType]) > 0 AND LEN([NewRateType]) > 0 AND LEN([Reason]) > 0 "
        + "AND [OldRateSource] IN (N'settings-rate', N'source-document', N'manual') AND [NewRateSource] IN (N'settings-rate', N'source-document', N'manual') "
        + "AND ([OldRate] <> [NewRate] OR [OldRateDate] <> [NewRateDate] OR [OldRateType] <> [NewRateType] OR [OldRateSource] <> [NewRateSource]) "
        + "AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [Id] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [DraftId] <> '00000000-0000-0000-0000-000000000000' AND [ChangedBy] <> '00000000-0000-0000-0000-000000000000'";

    internal DbSet<JournalDraftLineRateChangeRow> JournalDraftLineRateChanges => Set<JournalDraftLineRateChangeRow>();

    private static void ConfigureForeignLine<TLine>(ModelBuilder modelBuilder, string table) where TLine : class, IAccountingForeignLineRow
    {
        EntityTypeBuilder<TLine> entity = modelBuilder.Entity<TLine>();
        entity.ToTable(table, Schema, lines => lines.HasCheckConstraint($"CK_{table}_Foreign", ForeignLineCheck));
        entity.Property(x => x.ForeignAmount).HasPrecision(19, 4);
        entity.Property(x => x.ExchangeRate).HasPrecision(19, 8);
        entity.Property(x => x.RateDate).HasColumnType("date");
        entity.Property(x => x.RateType).HasMaxLength(32).UseCollation(IdentityCollation);
        entity.Property(x => x.RateSource).HasMaxLength(32).UseCollation(IdentityCollation);
    }

    private void ConfigureForeignLines(ModelBuilder modelBuilder)
    {
        ConfigureForeignLine<JournalLineRow>(modelBuilder, "JournalLines");
        ConfigureForeignLine<NormalJournalDraftLineRow>(modelBuilder, "NormalJournalDraftLines");
        ConfigureForeignLine<AccountingSourceDocumentVoucherDraftLineRow>(modelBuilder, "SourceDocumentVoucherDraftLines");

        var change = modelBuilder.Entity<JournalDraftLineRateChangeRow>();
        change.ToTable("JournalDraftLineRateChanges", Schema, table => table.HasCheckConstraint("CK_JournalDraftLineRateChanges_Content", RateChangeCheck));
        change.HasKey(x => new { x.CompanyId, x.Id });
        change.Property(x => x.Id).ValueGeneratedNever();
        change.Property(x => x.DraftKind).HasMaxLength(32).UseCollation(IdentityCollation);
        change.Property(x => x.OldRate).HasPrecision(19, 8);
        change.Property(x => x.NewRate).HasPrecision(19, 8);
        change.Property(x => x.OldRateDate).HasColumnType("date");
        change.Property(x => x.NewRateDate).HasColumnType("date");
        change.Property(x => x.OldRateType).HasMaxLength(32).UseCollation(IdentityCollation);
        change.Property(x => x.NewRateType).HasMaxLength(32).UseCollation(IdentityCollation);
        change.Property(x => x.OldRateSource).HasMaxLength(32).UseCollation(IdentityCollation);
        change.Property(x => x.NewRateSource).HasMaxLength(32).UseCollation(IdentityCollation);
        change.Property(x => x.Reason).HasMaxLength(500);
        // One line has at most one change in one draft version, so a repeated command cannot add a second one.
        change.HasIndex(x => new { x.CompanyId, x.DraftKind, x.DraftId, x.DraftVersion, x.LineNumber }).IsUnique();
        change.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        change.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
