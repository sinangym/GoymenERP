using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.CustomerReceipts;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerGoodsReceiptCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// URT-D38 (AG-042): the customer goods receipt and the undo of one of its lines, each one owned transaction under the
/// company's physical-stock lock: lots, labels, receipt movements, balances, the document, the command row and the audit
/// events commit together or not at all. Stock is written only by <see cref="StageMovementAsync"/>; goods another party
/// owns stay outside the company's average cost there.
/// </summary>
public sealed partial class InventoryStore
{
    private const string CustomerReceiptEntityType = "Inventory.CustomerGoodsReceipt";

    /// <summary>The stored answer of a key, or null. Another actor or payload under the key is a conflict that discloses nothing.</summary>
    internal async Task<CustomerReceiptReplay?> FindCustomerReceiptReplayAsync(string command, string keyHash, string payloadHash,
        string actorId, CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        return string.Equals(prior.PayloadHash, payloadHash, StringComparison.Ordinal)
            && string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
                ? new CustomerReceiptReplay(prior.TargetId ?? throw CustomerReceiptError(503, Codes.Unavailable), prior.CorrelationId)
                : throw CustomerReceiptError(409, Codes.IdempotencyConflict);
    }

    internal Task<CustomerReceiptReplay?> RecordCustomerGoodsReceiptAsync(CustomerGoodsReceipt receipt,
        Guid ownerCompanyAccountId, InventoryOpeningOwnerProofV1 ownerProof,
        IReadOnlyDictionary<Guid, (string Code, string Name)> products, string keyHash, string payloadHash,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken cancellationToken) =>
        RunCustomerReceiptAsync(async (current, replayOnly) =>
        {
            // Under the company lock the loser of a same-key race already sees the winner's record.
            var replay = await FindCustomerReceiptReplayAsync(InventoryCustomerGoodsReceiptApiV1.RecordCommand, keyHash,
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

            if (await dbContext.CustomerGoodsReceipts.AsNoTracking().AnyAsync(row => row.Id == receipt.Id, cancellationToken))
            {
                throw CustomerReceiptError(409, Codes.ReceiptConflict);
            }

            // Under the company lock one receipt completes a waiting record, for the customer it was recorded for.
            if (receipt.ArrivalId is { } arrivalId)
            {
                if (await dbContext.CustomerGoodsReceipts.AsNoTracking().AnyAsync(row => row.ArrivalId == arrivalId, cancellationToken))
                {
                    throw CustomerReceiptError(409, Codes.ArrivalAccepted);
                }

                if (!await dbContext.CustomerGoodsArrivals.AsNoTracking().AnyAsync(row => row.Id == arrivalId
                        && row.OwnerPartyId == receipt.OwnerPartyId, cancellationToken))
                {
                    throw CustomerReceiptError(409, Codes.ArrivalMismatch);
                }
            }

            // A code the company already uses is named before anything is written; the unique index stays the last word.
            var labelCodes = receipt.Lines.Select(line => line.Label.Code).ToArray();
            if (await dbContext.Labels.AsNoTracking().AnyAsync(row => labelCodes.Contains(row.Code), cancellationToken))
            {
                throw CustomerReceiptError(409, Codes.LabelCodeTaken);
            }

            var now = timeProvider.GetUtcNow();
            foreach (var line in receipt.Lines)
            {
                await SaveLotAsync(line.Lot, [line.Label], metadata, cancellationToken);
                if (await StageMovementAsync(receipt.ReceiptOf(line, now), metadata, recordAudit: true, cancellationToken)
                    != InventoryWriteOutcome.Recorded)
                {
                    throw CustomerReceiptError(503, Codes.Unavailable);
                }

                await SaveAsync(cancellationToken);
                await current(cancellationToken);
            }

            dbContext.CustomerGoodsReceipts.Add(new CustomerGoodsReceiptRow
            {
                Id = receipt.Id,
                CompanyId = receipt.CompanyId,
                OwnerPartyId = receipt.OwnerPartyId,
                OwnerCompanyAccountId = ownerCompanyAccountId,
                OwnerPartyVersion = ownerProof.PartyVersion,
                OwnerAccountVersion = ownerProof.AccountVersion,
                LocationId = receipt.LocationId,
                ReceivedOn = receipt.ReceivedOn,
                DocumentNumber = receipt.Evidence.DocumentNumber,
                DocumentDate = receipt.Evidence.DocumentDate,
                WeighingTicketNumber = receipt.Evidence.WeighingTicketNumber,
                Note = receipt.Note,
                ArrivalId = receipt.ArrivalId,
                PayloadHash = payloadHash,
                RecordedAtUtc = now,
                RecordedBy = metadata.ActorId.Trim(),
                CorrelationId = metadata.CorrelationId.Trim(),
            });
            var number = 0;
            foreach (var line in receipt.Lines)
            {
                var product = products[line.Lot.ProductId];
                dbContext.CustomerGoodsReceiptLines.Add(new CustomerGoodsReceiptLineRow
                {
                    CompanyId = receipt.CompanyId,
                    LineId = line.Id,
                    ReceiptId = receipt.Id,
                    LineNumber = ++number,
                    LabelId = line.Label.Id,
                    ProductCode = product.Code,
                    ProductName = product.Name,
                    QuantityKg = line.Quantity.Value,
                    PieceCount = line.Pieces?.Value,
                });
            }

            AddCustomerReceiptCommand(InventoryCustomerGoodsReceiptApiV1.RecordCommand, receipt.CompanyId, receipt.Id, keyHash,
                payloadHash, metadata, now);
            Audit(metadata, receipt.CompanyId, CustomerReceiptEntityType, receipt.Id,
                "inventory.customer-goods-receipt.recorded.v1", "Record", versionBefore: null, versionAfter: 1, before: "{}",
                after: JsonSerializer.Serialize(new
                {
                    receipt.OwnerPartyId,
                    receipt.ArrivalId,
                    receipt.LocationId,
                    receipt.ReceivedOn,
                    receipt.Evidence.DocumentNumber,
                    receipt.Evidence.DocumentDate,
                    receipt.Evidence.WeighingTicketNumber,
                    lines = receipt.Lines.Select(line => new
                    {
                        lineId = line.Id,
                        labelId = line.Label.Id,
                        labelCode = line.Label.Code,
                        quantityKg = line.Quantity.ToString(),
                        pieces = line.Pieces?.Value,
                    }),
                }, Json), "Müşteri malı kabulü");
            await SaveStockScrapAsync(current, cancellationToken);
            return null;
        }, fence, cancellationToken);

    internal Task<CustomerReceiptReplay?> ReverseCustomerGoodsReceiptLineAsync(Guid receiptId, Guid lineId,
        long expectedLabelVersion, string reason, string keyHash, string payloadHash, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken cancellationToken) =>
        RunCustomerReceiptAsync(async (current, replayOnly) =>
        {
            var replay = await FindCustomerReceiptReplayAsync(InventoryCustomerGoodsReceiptApiV1.ReverseCommand, keyHash,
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

            var receipt = await dbContext.CustomerGoodsReceipts.AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == receiptId, cancellationToken);
            var line = receipt is null ? null : await dbContext.CustomerGoodsReceiptLines.AsNoTracking()
                .SingleOrDefaultAsync(row => row.ReceiptId == receiptId && row.LineId == lineId, cancellationToken);
            await current(cancellationToken);
            if (receipt is null || line is null)
            {
                throw CustomerReceiptError(404, Codes.NotFound);
            }

            if (await dbContext.CustomerGoodsReceiptReversals.AsNoTracking().AnyAsync(row => row.LineId == lineId, cancellationToken))
            {
                throw CustomerReceiptError(409, Codes.AlreadyReversed);
            }

            var label = await dbContext.Labels.AsNoTracking().SingleAsync(row => row.Id == line.LabelId, cancellationToken);
            if (label.Version != expectedLabelVersion)
            {
                throw CustomerReceiptError(409, Codes.LabelVersionConflict);
            }

            // Only the whole received piece, still free where it was received, is undone: used, moved, blocked, split,
            // scrapped or recounted goods are not guessed back.
            var stocked = await dbContext.Balances.AsNoTracking()
                .Where(row => row.LabelId == label.Id && row.QuantityKg != 0m).ToListAsync(cancellationToken);
            if (stocked.Count != 1 || stocked[0] is not { } balance || balance.QuantityKg != line.QuantityKg
                || balance.PieceCount != line.PieceCount || balance.Block != (int)BlockState.Free
                || balance.OwnerKind != (int)StockPartyKind.Counterparty || balance.OwnerId != receipt.OwnerPartyId
                || balance.CustodianKind != (int)StockPartyKind.Company || balance.CustodianId != receipt.CompanyId
                || balance.LocationId != receipt.LocationId)
            {
                throw CustomerReceiptError(409, Codes.StockChanged);
            }

            if (await dbContext.Allocations.AsNoTracking().AnyAsync(row => row.LabelId == label.Id
                    && row.Status == (int)StockAllocationStatus.Active, cancellationToken))
            {
                throw CustomerReceiptError(409, Codes.AllocationConflict);
            }

            var now = timeProvider.GetUtcNow();
            var movement = CustomerGoodsReceipt.ReversalOf(Guid.NewGuid(), receiptId, lineId,
                CustomerGoodsReceipt.PositionOf(receipt.CompanyId, receipt.OwnerPartyId, receipt.LocationId, IdentityOnly(label)),
                Kilograms.Positive(line.QuantityKg), line.PieceCount is { } pieces ? PieceCount.Positive(pieces) : null, now);
            if (await StageMovementAsync(movement, metadata, recordAudit: true, cancellationToken) != InventoryWriteOutcome.Recorded)
            {
                throw CustomerReceiptError(503, Codes.Unavailable);
            }

            dbContext.CustomerGoodsReceiptReversals.Add(new CustomerGoodsReceiptReversalRow
            {
                CompanyId = receipt.CompanyId,
                LineId = lineId,
                MovementId = movement.Id,
                Reason = reason,
                PayloadHash = payloadHash,
                ReversedAtUtc = now,
                ReversedBy = metadata.ActorId.Trim(),
                CorrelationId = metadata.CorrelationId.Trim(),
            });
            AddCustomerReceiptCommand(InventoryCustomerGoodsReceiptApiV1.ReverseCommand, receipt.CompanyId, receiptId, keyHash,
                payloadHash, metadata, now);
            Audit(metadata, receipt.CompanyId, CustomerReceiptEntityType, receiptId,
                "inventory.customer-goods-receipt.line-reversed.v1", "ReverseLine", versionBefore: null, versionAfter: null,
                before: JsonSerializer.Serialize(new { lineId, labelId = label.Id, quantityKg = line.QuantityKg }, Json),
                after: JsonSerializer.Serialize(new { lineId, movementId = movement.Id }, Json), reason);
            await SaveStockScrapAsync(current, cancellationToken);
            return null;
        }, fence, cancellationToken);

    internal async Task<InventoryCustomerGoodsReceiptViewV1?> ReadCustomerGoodsReceiptAsync(Guid receiptId,
        CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var receipt = await dbContext.CustomerGoodsReceipts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == receiptId, cancellationToken);
        if (receipt is null)
        {
            return null;
        }

        var lines = await (from line in dbContext.CustomerGoodsReceiptLines.AsNoTracking()
                           join label in dbContext.Labels.AsNoTracking() on line.LabelId equals label.Id
                           join reversal in dbContext.CustomerGoodsReceiptReversals.AsNoTracking()
                               on line.LineId equals reversal.LineId into reversals
                           from undone in reversals.DefaultIfEmpty()
                           where line.ReceiptId == receiptId
                           orderby line.LineNumber
                           select new { line, label.Code, label.Version, label.ProductId, label.HeatNumber, label.CoilNumber, undone })
            .ToListAsync(cancellationToken);
        return new InventoryCustomerGoodsReceiptViewV1(receipt.Id, receipt.CompanyId, receipt.OwnerPartyId,
            receipt.OwnerCompanyAccountId, null, null, receipt.LocationId, null, null, receipt.ReceivedOn,
            receipt.DocumentNumber, receipt.DocumentDate, receipt.WeighingTicketNumber, receipt.Note, receipt.RecordedAtUtc,
            Kilograms.Of(lines.Sum(item => item.line.QuantityKg)).ToString(),
            [.. lines.Select(item => new InventoryCustomerGoodsReceiptLineViewV1(item.line.LineId, item.line.LabelId, item.Code,
                item.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), item.ProductId, item.line.ProductCode,
                item.line.ProductName, item.HeatNumber, item.CoilNumber, Kilograms.Of(item.line.QuantityKg).ToString(),
                item.line.PieceCount, item.undone is null ? null
                    : new InventoryCustomerGoodsReceiptReversalViewV1(item.undone.MovementId, item.undone.Reason,
                        item.undone.ReversedAtUtc)))]);
    }

    internal async Task<InventoryCustomerGoodsReceiptListV1> ListCustomerGoodsReceiptsAsync(CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var receipts = await dbContext.CustomerGoodsReceipts.AsNoTracking()
            .OrderByDescending(row => row.RecordedAtUtc).ThenByDescending(row => row.Id)
            .Take(InventoryCustomerGoodsReceiptApiV1.ListLimit + 1).ToListAsync(cancellationToken);
        var windowFull = receipts.Count > InventoryCustomerGoodsReceiptApiV1.ListLimit;
        if (windowFull)
        {
            receipts.RemoveAt(receipts.Count - 1);
        }

        var ids = receipts.Select(row => row.Id).ToArray();
        var lines = await (from line in dbContext.CustomerGoodsReceiptLines.AsNoTracking()
                           where ids.Contains(line.ReceiptId)
                           select new
                           {
                               line.ReceiptId,
                               line.QuantityKg,
                               Reversed = dbContext.CustomerGoodsReceiptReversals.Any(row => row.LineId == line.LineId),
                           }).ToListAsync(cancellationToken);
        var byReceipt = lines.ToLookup(line => line.ReceiptId);
        return new InventoryCustomerGoodsReceiptListV1(companyContext.CompanyId,
            [.. receipts.Select(row => new InventoryCustomerGoodsReceiptSummaryV1(row.Id, row.OwnerPartyId, null, null,
                row.ReceivedOn, row.DocumentNumber, byReceipt[row.Id].Count(), byReceipt[row.Id].Count(line => line.Reversed),
                Kilograms.Of(byReceipt[row.Id].Sum(line => line.QuantityKg)).ToString(), row.RecordedAtUtc))], windowFull);
    }

    private void AddCustomerReceiptCommand(string command, Guid companyId, Guid receiptId, string keyHash, string payloadHash,
        InventoryCommandMetadata metadata, DateTimeOffset now) =>
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = receiptId,
            ResultJson = JsonSerializer.Serialize(new { receiptId }, Json),
            CorrelationId = metadata.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });

    /// <summary>
    /// Runs in the store's one owned physical-command transaction (entry refusal, rollback, audit flush and one read-only
    /// winner replay) and answers its and the store's refusals with this command's own codes.
    /// </summary>
    /// <summary>How often a command that lost the race for the company lock starts again before it answers "changed meanwhile".</summary>
    private const int CustomerReceiptLockAttempts = 4;

    /// <summary>
    /// Runs one owned command. Two commands that reach the company lock together make SQL Server drop one of them (deadlock, or
    /// the lock row changed meanwhile). That one has written nothing and its transaction is rolled back, so it starts again and
    /// then sees the winner's record: the same key replays, another key gets the real reason. After the lock nothing is repeated.
    /// </summary>
    private async Task<CustomerReceiptReplay?> RunCustomerReceiptAsync(
        Func<Func<CancellationToken, Task>, bool, Task<CustomerReceiptReplay?>> command,
        Func<CancellationToken, Task> fence, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var locked = false;
            try
            {
                return await RunCustomerReceiptOnceAsync(async (current, replayOnly) =>
                {
                    await LockPhysicalValidationAsync(cancellationToken);
                    locked = true;
                    return await command(current, replayOnly);
                }, fence, cancellationToken);
            }
            catch (InventoryCustomerGoodsReceiptException exception) when (!locked && attempt < CustomerReceiptLockAttempts
                && exception.Code == Codes.ConcurrentChange)
            {
                // Start again under a new transaction; the authority fence is measured again with it.
            }
        }
    }

    private async Task<CustomerReceiptReplay?> RunCustomerReceiptOnceAsync(
        Func<Func<CancellationToken, Task>, bool, Task<CustomerReceiptReplay?>> command,
        Func<CancellationToken, Task> fence, CancellationToken cancellationToken)
    {
        try
        {
            return await RunStockScrapCommandAsync(command, fence, decision: true, cancellationToken);
        }
        catch (Exception exception) when (InventorySubcontractAllocationReleaseStoreV1.IsSubcontractReleaseDeadlock(exception))
        {
            throw CustomerReceiptError(409, Codes.ConcurrentChange, exception);
        }
        catch (InventoryStockScrapException exception)
        {
            throw exception.Code switch
            {
                InventoryStockScrapCodesV1.Forbidden => CustomerReceiptError(403, Codes.Forbidden, exception),
                InventoryStockScrapCodesV1.ConcurrentChange => CustomerReceiptError(409, Codes.ConcurrentChange, exception),
                _ => CustomerReceiptError(503, Codes.Unavailable, exception),
            };
        }
        catch (InventoryStoreException exception)
        {
            throw exception.Code switch
            {
                InventoryStoreCodes.LabelCodeTaken => CustomerReceiptError(409, Codes.LabelCodeTaken, exception),
                InventoryStoreCodes.ConcurrentChange or InventoryStoreCodes.DuplicateSource =>
                    CustomerReceiptError(409, Codes.ConcurrentChange, exception),
                InventoryStoreCodes.CompanyContextMismatch => CustomerReceiptError(403, Codes.Forbidden, exception),
                InventoryStoreCodes.ValueDoesNotFit => CustomerReceiptError(400, Codes.ValidationFailed, exception),
                InventoryScaleCodes.ScaleExceeded => CustomerReceiptError(400, exception.Code, exception),
                _ when InventoryCustomerGoodsReceiptHttpCodesV1.Status503Codes.Contains(exception.Code) =>
                    CustomerReceiptError(503, exception.Code, exception),
                _ => CustomerReceiptError(503, Codes.Unavailable, exception),
            };
        }
        catch (InventoryRuleException exception)
        {
            // The guards above agree with the stored state; a ledger refusal means that state cannot be trusted.
            throw CustomerReceiptError(503, Codes.Unavailable, exception);
        }
    }

    private static InventoryCustomerGoodsReceiptException CustomerReceiptError(int status, string code, Exception? inner = null) =>
        new(status, code, innerException: inner);

    internal sealed record CustomerReceiptReplay(Guid ReceiptId, string OriginalCorrelationId);
}
