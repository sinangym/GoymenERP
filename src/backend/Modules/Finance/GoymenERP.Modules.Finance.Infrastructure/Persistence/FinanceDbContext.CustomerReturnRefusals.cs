using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>
/// KT-16: one refusal Finance gave to an offered customer return, by the version it judged. Append-only; the newest
/// <see cref="Sequence"/> of a return is its last answer. The same version refused again for the same reason adds no row.
/// </summary>
internal sealed class FinanceCustomerReturnRefusalRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public int Sequence { get; set; }
    public string DocumentVersion { get; set; } = string.Empty;
    public Guid OriginalInvoiceId { get; set; }
    public string Code { get; set; } = string.Empty;

    /// <summary><see cref="FinanceCustomerReturnRefusalPermanenceV1"/>.</summary>
    public int Permanence { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RefusedAtUtc { get; set; }

    /// <summary>Only a cancelled original invoice is permanent; a reason not listed here is temporary.</summary>
    internal static FinanceCustomerReturnRefusalPermanenceV1 PermanenceOf(string code) =>
        code == FinanceInvoiceAcceptanceService.InvoiceCancelledCode
            ? FinanceCustomerReturnRefusalPermanenceV1.Permanent
            : FinanceCustomerReturnRefusalPermanenceV1.Temporary;
}

public sealed partial class FinanceDbContext
{
    internal const string CustomerReturnRefusalPermanenceCheck =
        "([Permanence] = 1 AND [Code] = '" + FinanceInvoiceAcceptanceService.InvoiceCancelledCode + "') OR "
        + "([Permanence] = 2 AND [Code] <> '" + FinanceInvoiceAcceptanceService.InvoiceCancelledCode + "')";

    internal const string CustomerReturnRefusalTextCheck =
        "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [OriginalInvoiceId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Sequence] >= 1 AND LEN([DocumentVersion]) > 0 AND LEN([Code]) > 0 AND LEN([ActorId]) > 0 AND LEN([CorrelationId]) > 0";

    internal DbSet<FinanceCustomerReturnRefusalRow> CustomerReturnRefusals => Set<FinanceCustomerReturnRefusalRow>();

    private void ConfigureCustomerReturnRefusals(ModelBuilder model)
    {
        var refusal = model.Entity<FinanceCustomerReturnRefusalRow>();
        refusal.ToTable("CustomerReturnRefusals", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturnRefusals_Permanence", CustomerReturnRefusalPermanenceCheck);
            table.HasCheckConstraint("CK_CustomerReturnRefusals_Text", CustomerReturnRefusalTextCheck);
        });
        refusal.HasKey(x => new { x.CompanyId, x.Id });
        refusal.Property(x => x.Id).ValueGeneratedNever();
        refusal.Property(x => x.DocumentVersion).HasMaxLength(128).IsUnicode(false).IsRequired();
        refusal.Property(x => x.Code).HasMaxLength(128).IsUnicode(false).IsRequired();
        refusal.Property(x => x.ActorId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        refusal.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        refusal.HasIndex(x => new { x.CompanyId, x.DocumentId, x.Sequence }).IsUnique();
        refusal.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        refusal.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }
}
