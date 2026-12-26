using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>AG-006 / ROL-D60: reads the owners of purchasing records from their own tables; the lists say the same in <see cref="PurchasingRecordVisibilityQueries"/>.</summary>
internal sealed class PurchasingRecordGateV1(PurchasingDbContext database, IErpAuthorityRevalidationService authority, PurchasingServiceBindings bindings)
    : IPurchasingRecordGateV1
{
    public Task<RecordVisibilityV1> MeasureAsync(Guid companyId, string actorId, CancellationToken cancellationToken = default) =>
        RecordVisibilityV1.MeasureAsync(authority, bindings.RecordsAllReadPermission, companyId, actorId, cancellationToken);

    public async Task<IReadOnlySet<Guid>> VisibleAsync(RecordVisibilityV1 visibility, PurchasingRecordKindV1 kind, Guid companyId, IReadOnlyCollection<Guid> recordIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        ArgumentNullException.ThrowIfNull(recordIds);
        if (visibility.Kind == RecordVisibilityKindV1.All) return recordIds.ToHashSet();
        if (visibility.Kind != RecordVisibilityKindV1.Own) return new HashSet<Guid>();
        var ids = recordIds.Distinct().ToArray();
        return (await Visible(visibility, kind, companyId).Where(id => ids.Contains(id)).ToArrayAsync(cancellationToken)).ToHashSet();
    }

    private IQueryable<Guid> Visible(RecordVisibilityV1 visibility, PurchasingRecordKindV1 kind, Guid companyId) => kind switch
    {
        PurchasingRecordKindV1.Order => database.Orders.AsNoTracking().Where(row => row.CompanyId == companyId).VisibleTo(visibility).Select(row => row.Id),
        PurchasingRecordKindV1.IncomingInvoice => database.IncomingInvoices.AsNoTracking().Where(row => row.CompanyId == companyId)
            .VisibleTo(visibility, database).Select(row => row.InvoiceId),
        PurchasingRecordKindV1.SupplierReturnInvoice => database.SupplierReturnInvoices.AsNoTracking().Where(row => row.CompanyId == companyId)
            .VisibleTo(visibility, database).Select(row => row.ReturnInvoiceId),
        PurchasingRecordKindV1.ServiceOrder => database.ServiceOrders.AsNoTracking().Where(row => row.CompanyId == companyId)
            .VisibleTo(visibility, database).Select(row => row.OrderId),
        PurchasingRecordKindV1.InvoiceImport => database.InvoiceImportReservations.AsNoTracking().Where(row => row.CompanyId == companyId)
            .VisibleTo(visibility).Select(row => row.Id),
        PurchasingRecordKindV1.UnorderedAcceptance => database.UnorderedAcceptanceAttempts.AsNoTracking()
            .Where(row => row.CompanyId == companyId).VisibleTo(visibility).Select(row => row.AcceptanceId).Distinct(),
        PurchasingRecordKindV1.UnorderedServiceControl => database.Set<PurchaseUnorderedServiceControlRow>().AsNoTracking().Where(row => row.CompanyId == companyId)
            .VisibleTo(visibility, database).Select(row => row.ControlId),
        PurchasingRecordKindV1.UnorderedCommercialReview => database.Set<PurchaseUnorderedCommercialReviewRow>().AsNoTracking().Where(row => row.CompanyId == companyId)
            .VisibleTo(visibility, database).Select(row => row.ReviewId),
        PurchasingRecordKindV1.AnyOrder => Visible(visibility, PurchasingRecordKindV1.Order, companyId)
            .Concat(Visible(visibility, PurchasingRecordKindV1.ServiceOrder, companyId)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The recorder as an incoming invoice's or a service order's own snapshot writes it.</summary>
    internal static string Property(string name, string actorId) => $"\"{name}\":{JsonSerializer.Serialize(actorId, SnapshotJson)}";

    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);
}
