using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

internal sealed class OfficialCancellationDeclarationRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DeclarationId { get; set; }
    public Guid InvoiceId { get; set; }
    public int Kind { get; set; }
    public string OfficialInvoiceNo { get; set; } = null!;
    public string Ettn { get; set; } = null!;
    public DateOnly CancelledOn { get; set; }
    public string DocumentReference { get; set; } = null!;
    public string EnteredBy { get; set; } = null!;
    public DateTimeOffset EnteredAtUtc { get; set; }
    public string? ConfirmedBy { get; set; }
    public DateTimeOffset? ConfirmedAtUtc { get; set; }
    public string? WithdrawnBy { get; set; }
    public DateTimeOffset? WithdrawnAtUtc { get; set; }
    public string? WithdrawalReason { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public string CorrelationId { get; set; } = null!;
    public string EnterKeyHash { get; set; } = null!;
    public string EnterRequestHash { get; set; } = null!;
    public string? ConfirmKeyHash { get; set; }
    public string? ConfirmRequestHash { get; set; }
    public string? WithdrawKeyHash { get; set; }
    public string? WithdrawRequestHash { get; set; }
}

public sealed partial class SalesDbContext
{
    internal const string CancellationDeclarationStateCheck =
        "[Kind] IN (1, 2) AND [Status] IN (1, 2, 3) AND [Version] > 0 AND LEN([DocumentReference]) > 0 AND LEN([EnteredBy]) > 0 "
        + "AND ([Status] <> 2 OR [ConfirmedBy] IS NOT NULL) AND ([Status] <> 3 OR ([WithdrawnBy] IS NOT NULL AND [WithdrawalReason] IS NOT NULL))";

    internal const string CancellationDeclarationTwoPeopleCheck = "[ConfirmedBy] IS NULL OR [ConfirmedBy] <> [EnteredBy]";

    private static readonly string[] SalesCancellationDeclarationColumns =
    [
        nameof(OfficialCancellationDeclarationRow.Status), nameof(OfficialCancellationDeclarationRow.CorrelationId),
        nameof(OfficialCancellationDeclarationRow.ConfirmedBy), nameof(OfficialCancellationDeclarationRow.ConfirmedAtUtc),
        nameof(OfficialCancellationDeclarationRow.ConfirmKeyHash), nameof(OfficialCancellationDeclarationRow.ConfirmRequestHash),
        nameof(OfficialCancellationDeclarationRow.WithdrawnBy), nameof(OfficialCancellationDeclarationRow.WithdrawnAtUtc),
        nameof(OfficialCancellationDeclarationRow.WithdrawalReason), nameof(OfficialCancellationDeclarationRow.WithdrawKeyHash),
        nameof(OfficialCancellationDeclarationRow.WithdrawRequestHash),
    ];

    internal DbSet<OfficialCancellationDeclarationRow> OfficialCancellationDeclarations => Set<OfficialCancellationDeclarationRow>();

    private void ConfigureOfficialCancellationDeclarations(ModelBuilder modelBuilder)
    {
        var declaration = modelBuilder.Entity<OfficialCancellationDeclarationRow>();
        declaration.ToTable("OfficialCancellationDeclarations", Schema, t =>
        {
            t.HasCheckConstraint("CK_OfficialCancellationDeclarations_State", CancellationDeclarationStateCheck);
            t.HasCheckConstraint("CK_OfficialCancellationDeclarations_TwoPeople", CancellationDeclarationTwoPeopleCheck);
        });
        declaration.HasKey(x => new { x.CompanyId, x.DeclarationId });
        declaration.HasIndex(x => new { x.CompanyId, x.Kind, x.InvoiceId }).IsUnique().HasFilter("[Status] <> 3");
        declaration.HasIndex(x => new { x.CompanyId, x.EnterKeyHash }).IsUnique();
        declaration.Property(x => x.OfficialInvoiceNo).HasMaxLength(64);
        declaration.Property(x => x.Ettn).HasMaxLength(36);
        declaration.Property(x => x.DocumentReference).HasMaxLength(256);
        declaration.Property(x => x.EnteredBy).HasMaxLength(128).UseCollation(IdentityCollation);
        declaration.Property(x => x.ConfirmedBy).HasMaxLength(128).UseCollation(IdentityCollation);
        declaration.Property(x => x.WithdrawnBy).HasMaxLength(128).UseCollation(IdentityCollation);
        declaration.Property(x => x.WithdrawalReason).HasMaxLength(1000);
        declaration.Property(x => x.Version).IsConcurrencyToken();
        declaration.Property(x => x.CorrelationId).HasMaxLength(128);
        foreach (var hash in new[] { nameof(OfficialCancellationDeclarationRow.EnterKeyHash),
                     nameof(OfficialCancellationDeclarationRow.EnterRequestHash), nameof(OfficialCancellationDeclarationRow.ConfirmKeyHash),
                     nameof(OfficialCancellationDeclarationRow.ConfirmRequestHash), nameof(OfficialCancellationDeclarationRow.WithdrawKeyHash),
                     nameof(OfficialCancellationDeclarationRow.WithdrawRequestHash) })
        {
            declaration.Property(hash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation);
        }

        declaration.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        declaration.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
