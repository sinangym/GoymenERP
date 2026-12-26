using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Invoices;

namespace GoymenERP.Sales.UnitTests;

/// <summary>B2c-3: the in-memory halves of the service-line invoicing reads and the store's in-save cap re-check.</summary>
public sealed partial class SalesDraftServiceTests
{
    private sealed partial class FakeInvoiceStore
    {
        public List<IReadOnlyList<SalesServiceLineInvoiceGuardV1>> ServiceGuards { get; } = [];

        /// <summary>Runs between the service's read and the store's re-check (a racing writer).</summary>
        public Action? BeforeServiceGuardCheck { get; set; }

        public IReadOnlyDictionary<Guid, decimal> ServiceHeld(IReadOnlyCollection<Guid> lineIds) => Stored.Values
            .Where(invoice => invoice.HoldsShares)
            .SelectMany(invoice => invoice.Lines)
            .Where(line => line.Share.IsServiceLine && lineIds.Contains(line.Share.SalesOrderLineId))
            .GroupBy(line => line.Share.SalesOrderLineId)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Share.Quantity));

        public Task<IReadOnlyDictionary<Guid, decimal>> FindActiveServiceInvoicedQuantitiesAsync(IReadOnlyCollection<Guid> salesOrderLineIds,
            CancellationToken cancellationToken = default) => Task.FromResult(ServiceHeld(salesOrderLineIds));

        public Task<SalesInvoiceStoreResult> StoreInvoiceAsync(SalesDraftWriteEnvelope envelope, string requestHash,
            Func<string, SalesInvoice> build, IReadOnlyList<SalesServiceLineInvoiceGuardV1> serviceLineGuards,
            CancellationToken cancellationToken = default)
        {
            ServiceGuards.Add(serviceLineGuards);
            if (Replay(envelope, requestHash) is { } replay)
            {
                return Task.FromResult(replay);
            }

            BeforeServiceGuardCheck?.Invoke();
            var held = ServiceHeld([.. serviceLineGuards.Select(guard => guard.SalesOrderLineId)]);
            foreach (var guard in serviceLineGuards)
            {
                var current = held.TryGetValue(guard.SalesOrderLineId, out var quantity) ? quantity : 0m;
                if (current != guard.PreviouslyInvoiced)
                {
                    throw new SalesDraftStoreException(SalesDraftStoreCodes.ConcurrentChange, "service quantity changed");
                }

                if (current + guard.Quantity > guard.Cap)
                {
                    throw new SalesRuleException(SalesRuleCodes.InvoiceServiceLineOverInvoiced, "over the cap");
                }
            }

            return StoreInvoiceAsync(envelope, requestHash, build, cancellationToken);
        }
    }

    private sealed partial class FakeStore
    {
        /// <summary>The invoice half's active service quantities (wired to the world's invoice store by the service tests).</summary>
        public Func<IReadOnlyCollection<Guid>, IReadOnlyDictionary<Guid, decimal>>? ServiceInvoiced { get; set; }

        public Task<IReadOnlyDictionary<Guid, decimal>> FindActiveServiceInvoicedQuantitiesAsync(IReadOnlyCollection<Guid> salesOrderLineIds,
            CancellationToken cancellationToken = default) => ServiceInvoiced is { } read
            ? Task.FromResult(read(salesOrderLineIds))
            : throw new SalesDraftStoreException(SalesDraftProblemCodesV1.OwnerReferenceUnavailable, "not wired");

        /// <summary>The cursors the service passed (the in-memory page cursor is the next index as text).</summary>
        public List<string?> ServiceLineCursors { get; } = [];

        public Task<SalesServiceLineOrderPage> ListServiceLineOrdersAsync(Guid companyAccountId, int limit, string? cursor, RecordVisibilityV1 visibility,
            CancellationToken cancellationToken = default)
        {
            ServiceLineCursors.Add(cursor);
            var orders = Drafts.Where(draft => draft.Header.CompanyAccountId == companyAccountId && draft.ServiceLines.Count > 0)
                .Reverse().ToList();
            var skip = cursor is null ? 0 : int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture);
            var page = orders.Skip(skip).Take(limit).ToList();
            var next = orders.Count > skip + limit ? (skip + limit).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            return Task.FromResult(new SalesServiceLineOrderPage(page, next));
        }
    }
}
