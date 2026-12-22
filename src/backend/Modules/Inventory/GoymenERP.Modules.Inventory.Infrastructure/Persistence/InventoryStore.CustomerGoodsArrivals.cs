using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.CustomerReceipts;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerGoodsReceiptCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Q-20261222-11 = A (AG-042): customer goods waiting for their document or weighing. One owned transaction writes the waiting
/// record, the command row and the audit event; no lot, label, movement, balance or cost row is touched.
/// </summary>
public sealed partial class InventoryStore
{
    private const string CustomerArrivalEntityType = "Inventory.CustomerGoodsArrival";

    internal Task<CustomerReceiptReplay?> RecordCustomerGoodsArrivalAsync(CustomerGoodsArrival arrival, Guid ownerCompanyAccountId,
        InventoryOpeningOwnerProofV1 ownerProof, string keyHash, string payloadHash, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken cancellationToken) =>
        RunCustomerReceiptAsync(async (current, replayOnly) =>
        {
            await LockPhysicalValidationAsync(cancellationToken);
            var replay = await FindCustomerReceiptReplayAsync(InventoryCustomerGoodsReceiptApiV1.RecordArrivalCommand, keyHash,
                payloadHash, metadata.ActorId, cancellationToken);
            await current(cancellationToken);
            if (replay is not null)
            {
                return replay;
            }

            if (replayOnly)
            {
                throw CustomerReceiptError(409, Codes.ConcurrentChange);
            }

            var taken = await dbContext.CustomerGoodsArrivals.AsNoTracking()
                .Where(row => row.Id == arrival.Id || row.TemporaryReference == arrival.TemporaryReference)
                .Select(row => row.Id).ToListAsync(cancellationToken);
            if (taken.Count > 0)
            {
                throw CustomerReceiptError(409, taken.Contains(arrival.Id) ? Codes.ArrivalConflict : Codes.ArrivalReferenceTaken);
            }

            var now = timeProvider.GetUtcNow();
            dbContext.CustomerGoodsArrivals.Add(new CustomerGoodsArrivalRow
            {
                Id = arrival.Id,
                CompanyId = arrival.CompanyId,
                OwnerPartyId = arrival.OwnerPartyId,
                OwnerCompanyAccountId = ownerCompanyAccountId,
                OwnerPartyVersion = ownerProof.PartyVersion,
                OwnerAccountVersion = ownerProof.AccountVersion,
                LocationId = arrival.LocationId,
                ArrivedAtUtc = arrival.ArrivedAtUtc,
                TemporaryReference = arrival.TemporaryReference,
                DocumentMissing = arrival.DocumentMissing,
                WeighingMissing = arrival.WeighingMissing,
                ResponsiblePerson = arrival.ResponsiblePerson,
                DeclaredKg = arrival.DeclaredQuantity?.Value,
                Note = arrival.Note,
                PayloadHash = payloadHash,
                RecordedAtUtc = now,
                RecordedBy = metadata.ActorId.Trim(),
                CorrelationId = metadata.CorrelationId.Trim(),
            });
            AddCustomerReceiptCommand(InventoryCustomerGoodsReceiptApiV1.RecordArrivalCommand, arrival.CompanyId, arrival.Id, keyHash,
                payloadHash, metadata, now);
            Audit(metadata, arrival.CompanyId, CustomerArrivalEntityType, arrival.Id,
                "inventory.customer-goods-arrival.recorded.v1", "Record", versionBefore: null, versionAfter: 1, before: "{}",
                after: JsonSerializer.Serialize(new
                {
                    arrival.OwnerPartyId,
                    arrival.LocationId,
                    arrival.ArrivedAtUtc,
                    arrival.TemporaryReference,
                    arrival.DocumentMissing,
                    arrival.WeighingMissing,
                    arrival.ResponsiblePerson,
                    declaredKg = arrival.DeclaredQuantity?.ToString(),
                }, Json), "Müşteri malı bekleme kaydı");
            await SaveStockScrapAsync(current, cancellationToken);
            return null;
        }, fence, cancellationToken);

    internal async Task<InventoryCustomerGoodsArrivalViewV1?> ReadCustomerGoodsArrivalAsync(Guid arrivalId,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var row = await dbContext.CustomerGoodsArrivals.AsNoTracking()
            .SingleOrDefaultAsync(arrival => arrival.Id == arrivalId, cancellationToken);
        return row is null ? null : ArrivalView(row, await dbContext.CustomerGoodsReceipts.AsNoTracking()
            .Where(receipt => receipt.ArrivalId == arrivalId).Select(receipt => (Guid?)receipt.Id)
            .SingleOrDefaultAsync(cancellationToken));
    }

    internal async Task<InventoryCustomerGoodsArrivalListV1> ListCustomerGoodsArrivalsAsync(CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var waiting = await dbContext.CustomerGoodsArrivals.AsNoTracking()
            .Where(row => !dbContext.CustomerGoodsReceipts.Any(receipt => receipt.ArrivalId == row.Id))
            .OrderBy(row => row.ArrivedAtUtc).ThenBy(row => row.Id)
            .Take(InventoryCustomerGoodsReceiptApiV1.ListLimit + 1).ToListAsync(cancellationToken);
        return new InventoryCustomerGoodsArrivalListV1(companyContext.CompanyId,
            [.. waiting.Take(InventoryCustomerGoodsReceiptApiV1.ListLimit).Select(row => ArrivalView(row, receiptId: null))],
            waiting.Count > InventoryCustomerGoodsReceiptApiV1.ListLimit);
    }

    private static InventoryCustomerGoodsArrivalViewV1 ArrivalView(CustomerGoodsArrivalRow row, Guid? receiptId) => new(row.Id,
        row.CompanyId, row.OwnerPartyId, row.OwnerCompanyAccountId, null, null, row.LocationId, null, null, row.ArrivedAtUtc,
        row.TemporaryReference, row.DocumentMissing, row.WeighingMissing, row.ResponsiblePerson,
        row.DeclaredKg is { } declared ? Kilograms.Of(declared).ToString() : null, row.Note, row.RecordedAtUtc, receiptId);
}
