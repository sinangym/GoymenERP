using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Reads the one goods-in movement of a customer return, its command result, its event and its own cost stamp.</summary>
public sealed class InventoryCustomerReturnCostReadPort(InventoryDbContext db, ICompanyContext company)
    : IInventoryCustomerReturnCostReadPortV1
{
    private const string Version = "inventory.customer-return-cost.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<InventoryCustomerReturnCostReadV1> GetAsync(Guid companyId, Guid customerReturnId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameCompany(companyId) || customerReturnId == Guid.Empty) return Failure(InventoryShipmentCostReadOutcomeV1.Unreadable);
        try
        {
            var commands = await db.Commands.AsNoTracking().Where(row => row.CompanyId == companyId && row.TargetId == customerReturnId
                && row.CommandName == InventoryCustomerReturnContractV1.CommandName).OrderBy(row => row.IdempotencyKeyHash).Take(2)
                .ToArrayAsync(cancellationToken);
            var movements = await db.Movements.AsNoTracking().Where(row => row.CompanyId == companyId
                && row.SourceKind == InventoryCustomerReturnContractV1.SourceKind && row.SourceLineId == customerReturnId)
                .OrderBy(row => row.Id).Take(2).ToArrayAsync(cancellationToken);
            if (commands.Length == 0 && movements.Length == 0 && SameCompany(companyId))
                return Failure(InventoryShipmentCostReadOutcomeV1.NotFound);
            if (commands is not [var command] || movements is not [var movement])
                return Failure(InventoryShipmentCostReadOutcomeV1.Unreadable);
            var lines = await db.MovementLines.AsNoTracking().Where(row => row.CompanyId == companyId && row.MovementId == movement.Id)
                .ToArrayAsync(cancellationToken);
            var result = JsonSerializer.Deserialize<InventoryCustomerReturnResultV1>(command.ResultJson, Json);
            if (lines is not [var line] || result is null || movement.Kind != (int)StockMovementKind.Return
                || line.LineNumber != 1 || line.Direction != (int)StockDirection.In || line.QuantityKg <= 0m
                || result.CompanyId != companyId || result.CustomerReturnId != customerReturnId || result.InventoryMovementId != movement.Id
                || result.OriginalShipmentMovementId != movement.SourceId || result.OriginalLabelId != line.LabelId
                || result.QuantityKg != line.QuantityKg.ToString("0.###", CultureInfo.InvariantCulture)
                || command.CorrelationId != movement.CorrelationId)
                return Failure(InventoryShipmentCostReadOutcomeV1.Unreadable);
            var envelope = await db.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == companyId && row.Id == result.OutboxMessageId
                && row.EventType == InventoryCustomerReturnOutboxV1.EventType, cancellationToken);
            var recorded = envelope is null ? null : JsonSerializer.Deserialize<InventoryCustomerReturnRecordedV1>(envelope.PayloadJson, Json);
            if (envelope is null || recorded is null || recorded.CompanyId != companyId || recorded.CustomerReturnId != customerReturnId
                || recorded.SourceShipmentId != result.SourceShipmentId || recorded.InventoryMovementId != movement.Id
                || recorded.OriginalShipmentMovementId != movement.SourceId || recorded.LabelId != line.LabelId
                || recorded.ProductId != line.ProductId || recorded.LocationId != line.LocationId
                || recorded.QuantityKg != result.QuantityKg || recorded.OccurredAtUtc != movement.OccurredAtUtc)
                return Failure(InventoryShipmentCostReadOutcomeV1.Unreadable);
            var stamp = await db.MovementCostStamps.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == companyId && row.MovementId == movement.Id
                && row.LineNumber == 1 && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira, cancellationToken);
            var tl = InventoryMovementCostStampProjection.Read(stamp, line.QuantityKg, SettingsCurrencyIdentitiesV1.TurkishLira);
            var answer = new InventoryCustomerReturnCostV1(recorded.SourceShipmentId, recorded.LoadingInstructionLineId, movement.SourceId,
                movement.Id, line.LabelId, line.ProductId, line.LocationId, line.QuantityKg, movement.OccurredAtUtc, movement.RecordedAtUtc, tl);
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                companyId, customerReturnId, movement.PayloadHash, CommandPayloadHash = command.PayloadHash, command.ResultJson,
                envelope.PayloadJson, StampEvidence = stamp?.EvidenceJson, answer,
            }, Json))));
            return SameCompany(companyId)
                ? new(InventoryShipmentCostReadOutcomeV1.Available, companyId, customerReturnId, answer, Version + "/" + fingerprint)
                : Failure(InventoryShipmentCostReadOutcomeV1.Unreadable);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return Failure(InventoryShipmentCostReadOutcomeV1.Unreadable); }

        InventoryCustomerReturnCostReadV1 Failure(InventoryShipmentCostReadOutcomeV1 outcome) =>
            outcome == InventoryShipmentCostReadOutcomeV1.NotFound
                ? new(outcome, companyId, customerReturnId, null, Version + "/not-found", "customer_return_movement_not_found")
                : new(outcome, companyId, customerReturnId, null, Version + "/unreadable", "customer_return_cost_provenance_unreadable");
    }

    private bool SameCompany(Guid id) => id != Guid.Empty && company.IsResolved && company.CompanyId == id;
}
