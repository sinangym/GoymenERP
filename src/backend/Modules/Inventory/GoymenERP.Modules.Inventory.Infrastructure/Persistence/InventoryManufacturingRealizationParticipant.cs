using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Inventory's single-use participant in a Manufacturing transaction. It stages and flushes only
/// Inventory facts. The host remains the sole owner of commit, rollback and borrowed handles.
/// </summary>
public sealed partial class InventoryManufacturingRealizationParticipant
    : IInventoryManufacturingRealizationParticipantV1, IInventoryManufacturingRealizationParticipantV2,
        IInventoryManufacturingPlanAllocationParticipantV1
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private readonly InventoryDbContext context;
    private readonly InventoryStore store;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly Guid companyId;
    private readonly TimeProvider clock;
    private readonly Func<CancellationToken, Task>? onStaged;
    private int started;
    private bool disposed;

    private InventoryManufacturingRealizationParticipant(InventoryDbContext context, InventoryStore store,
        DbConnection connection, DbTransaction transaction, Guid companyId, TimeProvider clock,
        Func<CancellationToken, Task>? onStaged)
    {
        this.context = context;
        this.store = store;
        this.connection = connection;
        this.transaction = transaction;
        this.companyId = companyId;
        this.clock = clock;
        this.onStaged = onStaged;
    }

    public static async Task<InventoryManufacturingRealizationParticipant> EnlistAsync(
        DbConnection connection,
        DbTransaction transaction,
        Guid companyId,
        ISettingsPrerequisiteProvider settings,
        CancellationToken cancellationToken = default,
        TimeProvider? clock = null,
        Func<CancellationToken, Task>? onStaged = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(settings);
        return await EnlistAsync(connection, transaction, companyId, new InventoryKilogramScale(settings), cancellationToken, clock, onStaged);
    }

    /// <summary>
    /// The goods were processed by a subcontractor and are born in our own place: the inputs are used up where the subcontractor keeps
    /// them. Every other output stays where its input was.
    /// </summary>
    internal bool ProcessedBySubcontractor { get; init; }

    internal static async Task<InventoryManufacturingRealizationParticipant> EnlistAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, InventoryKilogramScale scale, CancellationToken cancellationToken, TimeProvider? clock,
        Func<CancellationToken, Task>? onStaged, bool processedBySubcontractor = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty || connection.State != ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new InvalidOperationException("Inventory requires a company and the owner's open transaction.");
        }

        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company))
            .Options;
        var context = new InventoryDbContext(options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            var effectiveClock = clock ?? TimeProvider.System;
            var store = new InventoryStore(context, company, audit,
                scale, effectiveClock);
            return new InventoryManufacturingRealizationParticipant(
                context, store, connection, transaction, companyId, effectiveClock, onStaged)
            {
                ProcessedBySubcontractor = processedBySubcontractor,
            };
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public async Task<InventoryManufacturingInputIssueResultV1> StageInputIssueAsync(
        InventoryManufacturingInputIssueRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        Begin();
        var quantity = InventoryManufacturingRealizationContractV1.Validate(request, metadata, companyId);
        var keyHash = Hash(metadata.IdempotencyKey);
        var payloadHash = RequestHash(request);
        if (await FindCommandAsync(InventoryManufacturingRealizationContractV1.InputIssueCommandName,
                keyHash, cancellationToken) is { } existing)
        {
            EnsureReplay(existing, metadata, payloadHash);
            var replay = JsonSerializer.Deserialize<InventoryManufacturingInputIssueResultV1>(existing.ResultJson, Json)
                ?? throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
            var replayPosition = replay.ParentPosition
                ?? await RecoverInputIssuePositionAsync(request, replay, quantity, cancellationToken);
            EnsurePositionSnapshot(replayPosition);
            return replay with
            {
                ParentPosition = replayPosition,
                IsReplay = true,
                OriginalCorrelationId = existing.CorrelationId,
            };
        }

        await AcquirePhysicalValidationAsync(store.LockPhysicalValidationAsync, cancellationToken);
        var parent = await LoadParentAsync(request.ParentLabelId, request.ExpectedParentLabelVersion,
            requireReleasable: true, cancellationToken);
        // One source for the movement and for any refusal that names it (SAT-D318).
        var source = new StockSourceReference(InventoryManufacturingRealizationContractV1.InputIssueSourceKind,
            request.ManufacturingOrderId, request.IssueId);
        PieceCount? issuedPieces = request.PieceCount is { } pieces ? PieceCount.Of(pieces) : null;
        var position = request.AllocationId is { } allocationId
            ? await ConsumePlanAllocationAsync(allocationId, request.PlanId!.Value, parent, quantity, issuedPieces, source,
                metadata, cancellationToken)
            : await CurrentFreePositionAsync(parent.Label, quantity, issuedPieces, source, cancellationToken);
        await RequireOrderOwnerAsync(request.ManufacturingOrderId, position, cancellationToken);
        var movement = new StockMovement(request.MovementId, companyId, StockMovementKind.Issue,
            request.OccurredAtUtc, source,
            [new StockMovementLine(position, StockDirection.Out, quantity, issuedPieces)], CostResult.NotCalculated);
        await RecordMovementAsync(movement, metadata, InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient,
            cancellationToken);
        await InventoryProductionCostEvents.AddMaterialAsync(context, movement, metadata, clock.GetUtcNow(), cancellationToken);

        var result = new InventoryManufacturingInputIssueResultV1(companyId, request.ManufacturingOrderId,
            request.IssueId, request.ManufacturingOrderVersionAfter, parent.Label.Id,
            parent.Row.Version.ToString(CultureInfo.InvariantCulture), movement.Id, quantity.ToString(),
            PositionSnapshot(position), IsReplay: false, OriginalCorrelationId: metadata.CorrelationId);
        await SaveCommandAsync(InventoryManufacturingRealizationContractV1.InputIssueCommandName,
            keyHash, payloadHash, request.IssueId, result, metadata, cancellationToken);
        return result;
    }

    /// <summary>
    /// URT-D122 (owner key of URT-D38): an order that holds a roll of one owner takes in no roll of another. A roll that went back
    /// whole no longer counts. The order's own version serializes two issues of one order.
    /// </summary>
    private async Task RequireOrderOwnerAsync(Guid orderId, StockPosition position, CancellationToken cancellationToken)
    {
        var taken = await (from movement in context.Movements.AsNoTracking()
            join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
            where movement.SourceId == orderId
                && (movement.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind
                    || movement.SourceKind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind)
            group line by new { line.LabelId, line.OwnerKind, line.OwnerId } into roll
            select new
            {
                roll.Key.OwnerKind,
                roll.Key.OwnerId,
                Kg = roll.Sum(line => line.Direction == (int)StockDirection.Out ? line.QuantityKg : -line.QuantityKg),
            }).ToListAsync(cancellationToken);
        if (taken.Any(roll => roll.Kg > 0m && (roll.OwnerKind != (int)position.Owner.Kind || roll.OwnerId != position.Owner.Id)))
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.AllocationOwnerMismatch);
        }
    }

    public async Task<InventoryManufacturingInputReturnResultV1> StageInputReturnAsync(
        InventoryManufacturingInputReturnRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        Begin();
        var quantity = InventoryManufacturingRealizationContractV1.Validate(request, metadata, companyId);
        var keyHash = Hash(metadata.IdempotencyKey);
        var payloadHash = RequestHash(request);
        if (await FindCommandAsync(InventoryManufacturingRealizationContractV1.InputReturnCommandName,
                keyHash, cancellationToken) is { } existing)
        {
            EnsureReplay(existing, metadata, payloadHash);
            var replay = JsonSerializer.Deserialize<InventoryManufacturingInputReturnResultV1>(existing.ResultJson, Json)
                ?? throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
            return replay with { IsReplay = true, OriginalCorrelationId = existing.CorrelationId };
        }

        await AcquirePhysicalValidationAsync(store.LockPhysicalValidationAsync, cancellationToken);
        var parent = await LoadParentAsync(request.ParentLabelId, request.ExpectedParentLabelVersion,
            requireReleasable: false, cancellationToken);
        var trace = await InputTraceAsync(request.ManufacturingOrderId, parent.Label,
            InventoryManufacturingRealizationCodesV1.ReturnExceedsIssued, cancellationToken);
        if (trace.IssuedKg <= 0m || trace.ReturnedKg + quantity.Value > trace.IssuedKg)
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ReturnExceedsIssued);
        }

        PieceCount? returnedPieces;
        try
        {
            // KLN-D119 (AK-2b): an input issued with pieces comes back with pieces, never more than were issued, and the
            // last kilograms bring back the last pieces.
            returnedPieces = PieceCountReturnRule.Returned(Kilograms.Of(trace.IssuedKg), trace.IssuedPieces,
                Kilograms.Of(trace.ReturnedKg), trace.ReturnedPieces, quantity, request.PieceCount);
        }
        catch (InventoryRuleException exception) when (exception.Code == InventoryRuleCodes.NegativePieceCount)
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ReturnExceedsIssued);
        }
        catch (InventoryRuleException)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidQuantity);
        }

        var movement = new StockMovement(request.MovementId, companyId, StockMovementKind.Return,
            request.OccurredAtUtc,
            new StockSourceReference(InventoryManufacturingRealizationContractV1.InputReturnSourceKind,
                request.ManufacturingOrderId, request.ReturnId),
            [new StockMovementLine(trace.Position, StockDirection.In, quantity, returnedPieces)], CostResult.NotCalculated);
        store.UseReturnIssueCost(movement.Id, await ReturnIssueCostSourceAsync(request, quantity.Value, cancellationToken));
        await RecordMovementAsync(movement, metadata, InventoryManufacturingRealizationCodesV1.Unavailable,
            cancellationToken);
        await InventoryProductionCostEvents.AddMaterialAsync(context, movement, metadata, clock.GetUtcNow(), cancellationToken);

        var result = new InventoryManufacturingInputReturnResultV1(companyId, request.ManufacturingOrderId,
            request.ReturnId, request.ManufacturingOrderVersionAfter, parent.Label.Id,
            parent.Row.Version.ToString(CultureInfo.InvariantCulture), movement.Id, quantity.ToString(),
            IsReplay: false, OriginalCorrelationId: metadata.CorrelationId);
        await SaveCommandAsync(InventoryManufacturingRealizationContractV1.InputReturnCommandName,
            keyHash, payloadHash, request.ReturnId, result, metadata, cancellationToken);
        return result;
    }

    private async Task<Guid?> ReturnIssueCostSourceAsync(InventoryManufacturingInputReturnRequestV1 request,
        decimal quantity, CancellationToken token)
    {
        var issues = await (from movement in context.Movements.AsNoTracking()
            join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
            where movement.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind
                && movement.SourceId == request.ManufacturingOrderId && movement.Kind == (int)StockMovementKind.Issue
                && line.LabelId == request.ParentLabelId && line.Direction == (int)StockDirection.Out
            select new { movement.Id, line.LineNumber, line.QuantityKg }).ToListAsync(token);
        var selected = request.SourceIssueMovementId is { } explicitId
            ? issues.SingleOrDefault(row => row.Id == explicitId && row.LineNumber == 1)
            : issues.Count == 1 && issues[0].LineNumber == 1 ? issues[0] : null;
        if (request.SourceIssueMovementId is not null && selected is null)
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ReturnExceedsIssued);
        if (selected is null) return null; // Legacy multiple issues have no inferred FIFO/average binding.
        var prior = await (from movement in context.Movements.AsNoTracking()
            join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
            where movement.SourceKind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind
                && movement.SourceId == request.ManufacturingOrderId && line.LabelId == request.ParentLabelId
            select new { movement.Id, line.LineNumber, line.QuantityKg }).ToListAsync(token);
        var ids = prior.Select(row => row.Id).ToArray();
        var stamps = await context.MovementCostStamps.AsNoTracking().Where(row => ids.Contains(row.MovementId)
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).ToListAsync(token);
        var boundReturned = prior.Where(row => stamps.Any(stamp => stamp.MovementId == row.Id
                && stamp.LineNumber == row.LineNumber && stamp.SourceIssueMovementId == selected.Id)).Sum(row => row.QuantityKg);
        if (quantity + boundReturned > selected.QuantityKg)
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ReturnExceedsIssued);
        if (issues.Count != 1 && prior.Any(row => !stamps.Any(stamp => stamp.MovementId == row.Id
                && stamp.LineNumber == row.LineNumber && stamp.SourceIssueMovementId is not null)))
            return null; // Prior unbound returns make per-issue remaining cost unprovable.
        return selected.Id;
    }

    public async Task<InventoryManufacturingOutputResultV1> StageOutputAsync(
        InventoryManufacturingOutputRequestV1 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        Begin();
        var quantity = InventoryManufacturingRealizationContractV1.Validate(request, metadata, companyId);
        var keyHash = Hash(metadata.IdempotencyKey);
        var payloadHash = RequestHash(request);
        if (await FindCommandAsync(InventoryManufacturingRealizationContractV1.OutputCommandName,
                keyHash, cancellationToken) is { } existing)
        {
            EnsureReplay(existing, metadata, payloadHash);
            var replay = JsonSerializer.Deserialize<InventoryManufacturingOutputResultV1>(existing.ResultJson, Json)
                ?? throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
            return replay with { IsReplay = true, OriginalCorrelationId = existing.CorrelationId };
        }

        var staged = await StageOutputCoreAsync(request, quantity, classification: null, productionStatus: null,
            metadata, cancellationToken);
        var result = new InventoryManufacturingOutputResultV1(companyId, request.ManufacturingOrderId,
            request.OutputId, request.ManufacturingOrderVersionAfter, staged.ParentLabelId,
            staged.ParentLabelVersion, request.OutputClass, request.ProductId,
            request.ExpectedProductVersion, staged.LotId, staged.LabelId, staged.LabelVersion,
            staged.MovementId, quantity.ToString(), IsReplay: false, OriginalCorrelationId: metadata.CorrelationId);
        await SaveCommandAsync(InventoryManufacturingRealizationContractV1.OutputCommandName,
            keyHash, payloadHash, request.OutputId, result, metadata, cancellationToken);
        return result;
    }

    /// <summary>
    /// B-03 (API-22/27): the V2 output declaration. The output class is mapped to a label classification before any
    /// read or write (an unstockable class is refused with no label, movement or genealogy written); the output label
    /// is born with that classification, and the result echoes both together with the recorded genealogy.
    /// STK-S9 (BS-5/BS-14): a <c>UsableRemnant</c> output is born with the classification the operator chose
    /// (Standard or SecondQuality, SecondQuality by default) and the separate <c>UsableRemnant</c> production status.
    /// </summary>
    public async Task<InventoryManufacturingOutputResultV2> StageOutputAsync(
        InventoryManufacturingOutputRequestV2 request,
        InventoryCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        Begin();
        var (quantity, classification, productionStatus) = InventoryManufacturingRealizationContractV2.Validate(
            request, metadata, companyId);
        var core = request.ToV1();
        var keyHash = Hash(metadata.IdempotencyKey);
        var payloadHash = OutputRequestHash(core, classification, productionStatus);
        // The card may say something else by the time a request is sent again, so only a class somebody chose is part of the request.
        if (request.AccountClass is { FromProductCard: false } chosen)
            payloadHash = Hash(JsonSerializer.Serialize(new { Core = payloadHash, chosen.AccountClass }, Json));
        if (await FindCommandAsync(InventoryManufacturingRealizationContractV2.OutputCommandName,
                keyHash, cancellationToken) is { } existing)
        {
            EnsureReplay(existing, metadata, payloadHash);
            var replay = JsonSerializer.Deserialize<InventoryManufacturingOutputResultV2>(existing.ResultJson, Json)
                ?? throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
            return replay with { IsReplay = true, OriginalCorrelationId = existing.CorrelationId };
        }

        // Goods of a customer have no cost pool; scrap has no class.
        if (request.AccountClass is { } born && request.OwnerKind == StockPartyKind.Company) store.UseCostClass(request.LabelId, InventoryCostClasses.Of(born.AccountClass));
        var staged = await StageOutputCoreAsync(core, quantity, classification, productionStatus, metadata,
            cancellationToken);
        if (request.AccountClass is { } accountClass)
        {
            context.OutputAccountClasses.Add(new OutputAccountClassRow
            {
                CompanyId = companyId,
                LabelId = staged.LabelId,
                AccountClass = accountClass.AccountClass,
                Basis = accountClass.FromProductCard ? OutputAccountClassRow.ProductCard : OutputAccountClassRow.Recorder,
                RecordedBy = metadata.ActorId,
                RecordedAtUtc = clock.GetUtcNow(),
                CorrelationId = metadata.CorrelationId,
            });
        }

        var result = new InventoryManufacturingOutputResultV2(companyId, request.ManufacturingOrderId,
            request.OutputId, request.ManufacturingOrderVersionAfter, staged.ParentLabelId,
            staged.ParentLabelVersion, request.OutputClass, classification, productionStatus, request.ProductId,
            request.ExpectedProductVersion, staged.LotId, staged.LabelId, staged.LabelVersion,
            staged.MovementId, quantity.ToString(), staged.GenealogyTransformationId, staged.GenealogyInputs,
            IsReplay: false, OriginalCorrelationId: metadata.CorrelationId);
        await SaveCommandAsync(InventoryManufacturingRealizationContractV2.OutputCommandName,
            keyHash, payloadHash, request.OutputId, result, metadata, cancellationToken);
        return result;
    }

    private async Task<StagedOutput> StageOutputCoreAsync(InventoryManufacturingOutputRequestV1 request,
        Kilograms quantity, InventoryLabelClassificationV1? classification,
        InventoryLabelProductionStatusV1? productionStatus, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        await AcquirePhysicalValidationAsync(store.LockPhysicalValidationAsync, cancellationToken);
        var parent = await LoadParentAsync(request.ParentLabelId, request.ExpectedParentLabelVersion,
            requireReleasable: false, cancellationToken);
        // Manufacturing itself permits an output only for an issued planned roll. Inventory keeps
        // the same invariant independently from its own physical trace; a declaration cannot mint
        // stock merely because it names a registered label.
        var trace = await InputTraceAsync(request.ManufacturingOrderId, parent.Label,
            InventoryManufacturingRealizationCodesV1.ParentInputNotIssued, cancellationToken);
        if (request.OwnerKind != trace.Position.Owner.Kind || request.OwnerId != trace.Position.Owner.Id
            || (ProcessedBySubcontractor
                ? trace.Position.Custodian.Kind != StockPartyKind.Counterparty || request.CustodianKind != StockPartyKind.Company
                    || request.CustodianId != companyId
                : request.CustodianKind != trace.Position.Custodian.Kind || request.CustodianId != trace.Position.Custodian.Id))
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict);
        }

        if (await context.Labels.AsNoTracking().AnyAsync(row => row.Id == request.LabelId, cancellationToken))
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.OutputLabelAlreadyRegistered);
        }

        // B-03 (DEC-PRDCT-003): the output descends from every input label still net-issued to this order now.
        // Read before any write; an output with no net-issued input would have an empty genealogy and is refused.
        var genealogyInputs = await NetIssuedInputsAsync(request.ManufacturingOrderId, cancellationToken);
        if (genealogyInputs.Count == 0)
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ParentInputNotIssued);
        }

        MaterialLot lot;
        MaterialLabel label;
        StockMovement movement;
        try
        {
            lot = new MaterialLot(request.LotId, companyId, request.ProductId,
                request.HeatNumber, request.CoilNumber);
            label = new MaterialLabel(request.LabelId, companyId, request.LabelCode, request.ProductId,
                request.LotId, request.ExpectedProductVersion, request.RequiredDocuments,
                request.HeatNumber, request.CoilNumber);
            if (classification is { } stockable)
            {
                label.Classify(LabelClassificationOf(stockable));
            }

            if (productionStatus is { } status)
            {
                label.MarkProductionStatus(LabelProductionStatusOf(status));
            }

            var position = new StockPosition(companyId,
                new StockOwner(request.OwnerKind, request.OwnerId),
                new StockCustodian(request.CustodianKind, request.CustodianId),
                request.LocationId, label, request.InitialBlock);
            movement = new StockMovement(request.MovementId, companyId, StockMovementKind.Receipt,
                request.OccurredAtUtc,
                new StockSourceReference(InventoryManufacturingRealizationContractV1.OutputSourceKind,
                    request.ManufacturingOrderId, request.OutputId),
                [new StockMovementLine(position, StockDirection.In, quantity,
                    request.PieceCount is { } pieces ? PieceCount.Positive(pieces) : null)], CostResult.NotCalculated);
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest);
        }

        var transformationId = GenealogyTransformationId(request.OutputId);
        long labelVersion;
        try
        {
            if (await store.SaveLotAsync(lot, [label], metadata, cancellationToken) != InventoryWriteOutcome.Recorded)
            {
                throw Refused(409, InventoryManufacturingRealizationCodesV1.OutputLabelAlreadyRegistered);
            }

            if (await store.RecordMovementAsync(movement, metadata, cancellationToken) != InventoryWriteOutcome.Recorded)
            {
                throw Refused(409, InventoryManufacturingRealizationCodesV1.IdempotencyConflict);
            }

            labelVersion = await context.Labels.AsNoTracking().Where(row => row.Id == label.Id)
                .Select(row => row.Version).SingleAsync(cancellationToken);
            store.StageManufacturingGenealogy(transformationId, request.OccurredAtUtc, genealogyInputs, label.Id,
                labelVersion, quantity, metadata);
        }
        catch (InventoryManufacturingRealizationException)
        {
            throw;
        }
        catch (InventoryStoreException exception)
        {
            throw StoreRefusal(exception.Code, InventoryManufacturingRealizationCodesV1.Unavailable);
        }
        catch (InventoryRuleException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        return new StagedOutput(parent.Label.Id, parent.Row.Version.ToString(CultureInfo.InvariantCulture), lot.Id,
            label.Id, labelVersion.ToString(CultureInfo.InvariantCulture), movement.Id, transformationId,
            genealogyInputs.Select(input => new InventoryManufacturingGenealogyInputV2(input.LabelId,
                input.LabelVersion.ToString(CultureInfo.InvariantCulture), input.Quantity.ToString())).ToArray());
    }

    /// <summary>
    /// The input labels issued to <paramref name="orderId"/> whose issued minus returned kilograms is still positive,
    /// with their current version, ordered by label id. Raw kilograms only: no share or percentage is derived.
    /// </summary>
    private async Task<IReadOnlyList<InventoryStore.ManufacturingGenealogyInput>> NetIssuedInputsAsync(Guid orderId,
        CancellationToken cancellationToken)
    {
        var issued = await (from movement in context.Movements
                join line in context.MovementLines on movement.Id equals line.MovementId
                where movement.Kind == (int)StockMovementKind.Issue
                    && movement.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind
                    && movement.SourceId == orderId && movement.SourceLineId != null
                    && movement.SourceGrain == (int)StockSourceGrain.Line
                    && line.Direction == (int)StockDirection.Out
                group line.QuantityKg by line.LabelId into labelLines
                select new { LabelId = labelLines.Key, QuantityKg = labelLines.Sum() })
            .ToListAsync(cancellationToken);
        var returned = await (from movement in context.Movements
                join line in context.MovementLines on movement.Id equals line.MovementId
                where movement.Kind == (int)StockMovementKind.Return
                    && movement.SourceKind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind
                    && movement.SourceId == orderId && movement.SourceLineId != null
                    && movement.SourceGrain == (int)StockSourceGrain.Line
                    && line.Direction == (int)StockDirection.In
                group line.QuantityKg by line.LabelId into labelLines
                select new { LabelId = labelLines.Key, QuantityKg = labelLines.Sum() })
            .ToDictionaryAsync(row => row.LabelId, row => row.QuantityKg, cancellationToken);
        var net = issued
            .Select(row => (row.LabelId, QuantityKg: row.QuantityKg - returned.GetValueOrDefault(row.LabelId)))
            .Where(row => row.QuantityKg > 0m)
            .OrderBy(row => row.LabelId)
            .ToArray();
        if (net.Length == 0)
        {
            return [];
        }

        var labelIds = net.Select(row => row.LabelId).ToArray();
        var versions = await context.Labels.AsNoTracking().Where(row => labelIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.Version, cancellationToken);
        if (versions.Count != labelIds.Length)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        try
        {
            return net.Select(row => new InventoryStore.ManufacturingGenealogyInput(row.LabelId,
                versions[row.LabelId], Kilograms.Positive(row.QuantityKg))).ToArray();
        }
        catch (InventoryRuleException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }
    }

    /// <summary>
    /// A deterministic, company-scoped genealogy id for one output (a name-based version 8 UUID), so a replay or a
    /// recovery can name the same transformation and a client-chosen split/merge id cannot be the bare output id.
    /// </summary>
    private Guid GenealogyTransformationId(Guid outputId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"inventory.manufacturing-output.genealogy.v1:{companyId:D}:{outputId:D}")));
        var value = bytes.AsSpan(0, 16).ToArray();
        value[6] = (byte)((value[6] & 0x0F) | 0x80);
        value[8] = (byte)((value[8] & 0x3F) | 0x80);
        return new Guid(value, bigEndian: true);
    }

    private static LabelClassification LabelClassificationOf(InventoryLabelClassificationV1 classification) =>
        classification switch
        {
            InventoryLabelClassificationV1.Standard => LabelClassification.Standard,
            InventoryLabelClassificationV1.SecondQuality => LabelClassification.SecondQuality,
            InventoryLabelClassificationV1.Scrap => LabelClassification.Scrap,
            _ => throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest),
        };

    private async Task<ParentLabel> LoadParentAsync(Guid labelId, string expectedVersion,
        bool requireReleasable, CancellationToken cancellationToken)
    {
        var row = await context.Labels.SingleOrDefaultAsync(candidate => candidate.Id == labelId, cancellationToken)
            ?? throw Refused(404, InventoryManufacturingRealizationCodesV1.InvalidReference);
        if (row.Version != long.Parse(expectedVersion, CultureInfo.InvariantCulture))
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.LabelVersionConflict);
        }

        MaterialLabel label;
        try
        {
            label = await RestoreLabelAsync(row, cancellationToken);
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException or JsonException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        if (requireReleasable && !label.IsReleasableForProductionOrShipment)
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ParentLabelNotReleasable);
        }

        return new ParentLabel(row, label);
    }

    private async Task<StockPosition> CurrentFreePositionAsync(MaterialLabel label, Kilograms quantity,
        PieceCount? pieces, StockSourceReference source, CancellationToken cancellationToken)
    {
        var rows = await context.Balances.Where(row => row.LabelId == label.Id).ToListAsync(cancellationToken);
        ValidateStoredPositions(label, rows);
        var free = rows.Where(row => row.Block == (int)BlockState.Free && row.QuantityKg > 0m).ToArray();
        if (free.Length != 1)
        {
            // No Free kg at all: the label's stock, if any, is blocked in its one physical place (the validated
            // stored positions keep a label's non-zero buckets in one place), so that place is where it was refused.
            var places = rows.Where(row => row.QuantityKg > 0m).ToArray();
            if (places.Length == 0) places = rows.ToArray();
            if (free.Length == 0 && places.Select(row => (row.OwnerKind, row.OwnerId, row.CustodianKind,
                    row.CustodianId, row.LocationId)).Distinct().Count() == 1)
            {
                var stored = places[0];
                return new StockPosition(companyId, new StockOwner((StockPartyKind)stored.OwnerKind, stored.OwnerId),
                    new StockCustodian((StockPartyKind)stored.CustodianKind, stored.CustodianId), stored.LocationId,
                    label, BlockState.Free);
            }
            throw free.Length == 0
                ? InputIssueShortfall(source, label,
                    rows.Where(row => row.QuantityKg > 0m).Select(row => (Guid?)row.LocationId).FirstOrDefault(),
                    quantity, freePhysicalKg: 0m, reservedKg: null)
                : Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var row = free[0];
        // An active allocation (a Sales order line's physical reservation) holds its remaining kg and pieces of this exact
        // Free position against every other consumer: the issue may take only the unreserved rest, the same
        // position predicate allocation creation deducts. The label version fence (LoadParentAsync, and the
        // version bump both writers save) serializes this read with a concurrent allocation.
        var (reservedKg, reservedPieces) = await OtherActiveAllocationsAsync(label.Id, row, ownAllocationId: null,
            cancellationToken);
        Kilograms unreserved;
        try
        {
            unreserved = StockAllocation.Unreserved(Kilograms.Of(row.QuantityKg), Kilograms.Of(reservedKg));
        }
        catch (InventoryRuleException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        if (row.QuantityKg >= quantity.Value && unreserved < quantity)
        {
            throw InputIssueShortfall(source, label, row.LocationId, quantity, row.QuantityKg, reservedKg);
        }

        if (row.QuantityKg >= quantity.Value)
        {
            RequireIssueLeavesReservedPieces(row, quantity, pieces, reservedKg, reservedPieces);
        }

        return Position(row, label);
    }

    /// <summary>
    /// SAT-D318: the input issue's physical-stock refusal names the refused issue line, the label with its product, the
    /// place and the kg its check saw. A detail that cannot be built from the stored figures leaves the refusal
    /// without it; the refusal itself never changes.
    /// </summary>
    private static InventoryManufacturingRealizationException InputIssueShortfall(StockSourceReference source,
        MaterialLabel label, Guid? locationId, Kilograms requested, decimal freePhysicalKg, decimal? reservedKg)
    {
        try
        {
            return InventoryManufacturingRealizationException.Refused(409,
                InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient,
                new InventoryManufacturingStockShortfallV1(StockMovementKind.Issue, source.Kind, source.Id,
                    source.LineId, label.Id, label.ProductId, locationId, requested, Kilograms.Of(freePhysicalKg),
                    reservedKg is { } reserved ? Kilograms.Of(reserved) : null));
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            return Refused(409, InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient);
        }
    }

    /// <summary>
    /// The stock ledger's own negative-stock refusal, the store's last check behind the participant's pre-check. Only
    /// the input issue's physical-stock refusal carries the ledger's shortfall; the ledger counts no reservation. Every
    /// other movement keeps its plain refusal.
    /// </summary>
    internal static InventoryManufacturingRealizationException NegativeStockRefusal(StockShortfall? shortfall,
        string negativeStockCode, Exception? original = null)
    {
        if (shortfall is null
            || negativeStockCode != InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient)
        {
            return InventoryManufacturingRealizationException.Refused(409, negativeStockCode, original);
        }

        try
        {
            return InventoryManufacturingRealizationException.Refused(409, negativeStockCode,
                new InventoryManufacturingStockShortfallV1(shortfall.MovementKind, shortfall.Source.Kind,
                    shortfall.Source.Id, shortfall.Source.LineId, shortfall.Position.LabelId,
                    shortfall.Position.ProductId, shortfall.Position.LocationId, shortfall.Requested,
                    shortfall.Available, reservedKg: null), original);
        }
        catch (ArgumentException)
        {
            return InventoryManufacturingRealizationException.Refused(409, negativeStockCode, original);
        }
    }

    private async Task<InputTrace> InputTraceAsync(Guid orderId, MaterialLabel label, string missingIssueCode,
        CancellationToken cancellationToken)
    {
        var issueRows = await (from movement in context.Movements
                join line in context.MovementLines on movement.Id equals line.MovementId
                where movement.Kind == (int)StockMovementKind.Issue
                    && movement.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind
                    && movement.SourceId == orderId && movement.SourceLineId != null
                    && movement.SourceGrain == (int)StockSourceGrain.Line && line.LabelId == label.Id
                    && line.Direction == (int)StockDirection.Out
                select line)
            .ToListAsync(cancellationToken);
        if (issueRows.Count == 0)
        {
            throw Refused(409, missingIssueCode);
        }

        var positions = issueRows.Select(row => Position(row, label)).Distinct().ToArray();
        if (positions.Length != 1)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var returned = await (from movement in context.Movements
                join line in context.MovementLines on movement.Id equals line.MovementId
                where movement.Kind == (int)StockMovementKind.Return
                    && movement.SourceKind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind
                    && movement.SourceId == orderId && movement.SourceLineId != null
                    && movement.SourceGrain == (int)StockSourceGrain.Line && line.LabelId == label.Id
                    && line.Direction == (int)StockDirection.In
                select line.QuantityKg)
            .SumAsync(cancellationToken);
        // KLN-D119: the issued pieces count only when every issue line of the label carried them; a mix is not trustworthy.
        var issuedWithPieces = issueRows.Count(row => row.PieceCount is not null);
        if (issuedWithPieces != 0 && issuedWithPieces != issueRows.Count)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var returnedPieces = await (from movement in context.Movements
                join line in context.MovementLines on movement.Id equals line.MovementId
                where movement.Kind == (int)StockMovementKind.Return
                    && movement.SourceKind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind
                    && movement.SourceId == orderId && movement.SourceLineId != null
                    && movement.SourceGrain == (int)StockSourceGrain.Line && line.LabelId == label.Id
                    && line.Direction == (int)StockDirection.In
                select line.PieceCount)
            .SumAsync(cancellationToken) ?? 0;
        return new InputTrace(positions[0], issueRows.Sum(row => row.QuantityKg), returned,
            issuedWithPieces == 0 ? null : PieceCount.Of(issueRows.Sum(row => row.PieceCount!.Value)),
            PieceCount.Of(returnedPieces));
    }

    private async Task<InventoryManufacturingPositionSnapshotV1> RecoverInputIssuePositionAsync(
        InventoryManufacturingInputIssueRequestV1 request,
        InventoryManufacturingInputIssueResultV1 replay,
        Kilograms quantity,
        CancellationToken cancellationToken)
    {
        // manufacturing.input.issue.v1 results written before ParentPosition was added still point
        // to the immutable Inventory movement that owns the exact physical context. Recover only
        // from that fact; never infer a Company-owned position or rewrite the accepted result.
        if (replay.CompanyId != companyId
            || replay.CompanyId != request.CompanyId
            || replay.ManufacturingOrderId != request.ManufacturingOrderId
            || replay.IssueId != request.IssueId
            || replay.ManufacturingOrderVersion != request.ManufacturingOrderVersionAfter
            || replay.ParentLabelId != request.ParentLabelId
            || replay.MovementId != request.MovementId
            || !string.Equals(replay.QuantityKg, quantity.ToString(), StringComparison.Ordinal))
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var movement = await context.Movements.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CompanyId == companyId
            && row.Id == request.MovementId
            && row.Kind == (int)StockMovementKind.Issue
            && row.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind
            && row.SourceId == request.ManufacturingOrderId
            && row.SourceLineId == request.IssueId
            && row.SourceGrain == (int)StockSourceGrain.Line,
            cancellationToken);
        if (movement is null)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var lines = await context.MovementLines.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.MovementId == movement.Id)
            .ToListAsync(cancellationToken);
        if (lines.Count != 1)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var line = lines[0];
        if (line.Direction != (int)StockDirection.Out
            || line.LabelId != request.ParentLabelId
            || line.ProductId == Guid.Empty
            || line.Block != (int)BlockState.Free
            || line.QuantityKg != quantity.Value)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }

        var snapshot = new InventoryManufacturingPositionSnapshotV1(
            (StockPartyKind)line.OwnerKind,
            line.OwnerId,
            (StockPartyKind)line.CustodianKind,
            line.CustodianId,
            line.LocationId);
        EnsurePositionSnapshot(snapshot);
        return snapshot;
    }

    private void ValidateStoredPositions(MaterialLabel label, IReadOnlyList<BalanceRow> rows)
    {
        try
        {
            _ = StockLedger.FromStoredBalances(rows.Select(row =>
                new StockBalance(Position(row, label), Kilograms.Of(row.QuantityKg))));
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }
    }

    private static InventoryManufacturingPositionSnapshotV1 PositionSnapshot(StockPosition position) =>
        new InventoryManufacturingPositionSnapshotV1(
        position.Owner.Kind, position.Owner.Id, position.Custodian.Kind, position.Custodian.Id,
        position.LocationId);

    private static void EnsurePositionSnapshot(InventoryManufacturingPositionSnapshotV1? snapshot)
    {
        try
        {
            if (snapshot is null || snapshot.LocationId == Guid.Empty)
            {
                throw new ArgumentException("Stored parent position is incomplete.");
            }

            _ = new StockOwner(snapshot.OwnerKind, snapshot.OwnerId);
            _ = new StockCustodian(snapshot.CustodianKind, snapshot.CustodianId);
        }
        catch (Exception exception) when (exception is InventoryRuleException or ArgumentException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }
    }

    private StockPosition Position(BalanceRow row, MaterialLabel label) => new StockPosition(companyId,
        new StockOwner((StockPartyKind)row.OwnerKind, row.OwnerId),
        new StockCustodian((StockPartyKind)row.CustodianKind, row.CustodianId),
        row.LocationId, label, (BlockState)row.Block);

    private StockPosition Position(MovementLineRow row, MaterialLabel label) => new StockPosition(companyId,
        new StockOwner((StockPartyKind)row.OwnerKind, row.OwnerId),
        new StockCustodian((StockPartyKind)row.CustodianKind, row.CustodianId),
        row.LocationId, label, (BlockState)row.Block);

    private async Task<MaterialLabel> RestoreLabelAsync(LabelRow row, CancellationToken cancellationToken)
    {
        var required = JsonSerializer.Deserialize<string[]>(row.RequiredDocumentsJson, Json)
            ?? throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        var documents = await context.LabelDocuments.AsNoTracking().Where(item => item.LabelId == row.Id)
            .OrderBy(item => item.Sequence)
            .Select(item => new LabelDocumentAttachment(item.Kind, item.AttachedAtUtc, item.AttachedBy))
            .ToListAsync(cancellationToken);
        return MaterialLabel.Restore(row.Id, row.CompanyId, row.Code, row.ProductId, row.LotId,
            row.ProductVersion,
            required, row.HeatNumber, row.CoilNumber, [], documents);
    }

    private async Task RecordMovementAsync(StockMovement movement, InventoryCommandMetadata metadata,
        string negativeStockCode, CancellationToken cancellationToken)
    {
        try
        {
            if (await store.RecordMovementAsync(movement, metadata, cancellationToken) != InventoryWriteOutcome.Recorded)
            {
                throw Refused(409, InventoryManufacturingRealizationCodesV1.IdempotencyConflict);
            }
        }
        catch (InventoryManufacturingRealizationException)
        {
            throw;
        }
        catch (InventoryRuleException exception) when (exception.Code == InventoryRuleCodes.NegativePhysicalStock)
        {
            throw NegativeStockRefusal(exception.Shortfall, negativeStockCode, exception);
        }
        catch (InventoryStoreException exception)
        {
            throw StoreRefusal(exception.Code, negativeStockCode);
        }
        catch (InventoryRuleException exception) when (exception.Code is InventoryRuleCodes.PieceCountRequired
            or InventoryRuleCodes.PieceCountNotTracked or InventoryRuleCodes.NegativePieceCount
            or InventoryRuleCodes.InvalidPieceCount)
        {
            // KLN-D119: an unknown, extra or impossible piece count for this label is the request's quantity fault.
            throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidQuantity);
        }
        catch (InventoryRuleException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }
    }

    private async Task<InventoryCommandRow?> FindCommandAsync(string commandName, string keyHash,
        CancellationToken cancellationToken) => await context.Commands.AsNoTracking().SingleOrDefaultAsync(row =>
        row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);

    private static void EnsureReplay(InventoryCommandRow existing, InventoryCommandMetadata metadata,
        string payloadHash)
    {
        if (!string.Equals(existing.ActorId, metadata.ActorId, StringComparison.Ordinal)
            || !string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.IdempotencyConflict);
        }
    }

    private async Task SaveCommandAsync<T>(string commandName, string keyHash, string payloadHash,
        Guid targetId, T result, InventoryCommandMetadata metadata, CancellationToken cancellationToken)
    {
        context.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = targetId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = clock.GetUtcNow(),
        });
        if (onStaged is not null)
        {
            await onStaged(cancellationToken);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ConcurrentChange);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw Refused(409, InventoryManufacturingRealizationCodesV1.ConcurrentChange);
        }
        catch (DbUpdateException)
        {
            throw Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable);
        }
    }

    private static InventoryManufacturingRealizationException StoreRefusal(string code,
        string negativeStockCode) => code switch
    {
        InventoryStoreCodes.LabelNotRegistered => Refused(404, InventoryManufacturingRealizationCodesV1.InvalidReference),
        InventoryStoreCodes.LabelConflict or InventoryStoreCodes.LabelCodeTaken
            or InventoryStoreCodes.LotConflict or InventoryStoreCodes.LotProductMismatch
            or InventoryStoreCodes.LotNotFound =>
            Refused(409, InventoryManufacturingRealizationCodesV1.OutputLotOrLabelConflict),
        InventoryStoreCodes.MovementIdConflict or InventoryStoreCodes.DuplicateSource
            or InventoryStoreCodes.SourceGrainMismatch =>
            Refused(409, InventoryManufacturingRealizationCodesV1.IdempotencyConflict),
        InventoryStoreCodes.ConcurrentChange =>
            Refused(409, InventoryManufacturingRealizationCodesV1.ConcurrentChange),
        // ALS-D174: goods of a waiting lot are here but not to be used, as other blocked goods.
        InventoryLotTraceCodesV1.Hold => Refused(409, negativeStockCode),
        InventoryScaleCodes.ScaleExceeded =>
            Refused(400, InventoryManufacturingRealizationCodesV1.InvalidQuantity),
        InventoryScaleCodes.ProfileUnusable =>
            Refused(503, InventoryManufacturingRealizationCodesV1.QuantityProfileUnavailable),
        _ when code.StartsWith("settings_", StringComparison.Ordinal) =>
            Refused(503, InventoryManufacturingRealizationCodesV1.QuantityProfileUnavailable),
        _ => Refused(503, InventoryManufacturingRealizationCodesV1.Unavailable),
    };

    private void Begin()
    {
        EnsureActive();
        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            throw new InvalidOperationException("An Inventory participant can execute only one command attempt.");
        }
    }

    private void EnsureActive()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || context.Database.CurrentTransaction is not { } enlisted
            || !ReferenceEquals(enlisted.GetDbTransaction(), transaction))
        {
            throw new InvalidOperationException("The owner's Inventory transaction is no longer active.");
        }
    }

    private static string RequestHash<T>(T request) => Hash(JsonSerializer.Serialize(request, Json));

    /// <summary>
    /// An issue without an allocation hashes exactly as it did before B-01 added <c>AllocationId</c>, so a replay of an
    /// issue recorded earlier still matches its stored payload hash.
    /// </summary>
    private static string RequestHash(InventoryManufacturingInputIssueRequestV1 request) => WithPieces(
        KilogramRequestHash(request with { PieceCount = null }), request.PieceCount);

    /// <summary>
    /// KLN-D119 (AK-2b): the piece count joins a stored hash only when given, so every piece-less request keeps exactly the
    /// hash it had before.
    /// </summary>
    private static string WithPieces(string kilogramHash, int? pieces) => pieces is { } count
        ? Hash(JsonSerializer.Serialize(new { Core = kilogramHash, PieceCount = count }, Json))
        : kilogramHash;

    private static string KilogramRequestHash(InventoryManufacturingInputIssueRequestV1 request) => request.AllocationId is null
        ? Hash(JsonSerializer.Serialize(new
        {
            request.CompanyId,
            request.ManufacturingOrderId,
            request.IssueId,
            request.ManufacturingOrderVersionAfter,
            request.ParentLabelId,
            request.ExpectedParentLabelVersion,
            request.MovementId,
            request.QuantityKg,
            request.OccurredAtUtc,
        }, Json))
        : Hash(JsonSerializer.Serialize(request, Json));

    private static string RequestHash(InventoryManufacturingOutputRequestV1 request) => WithPieces(Hash(
        JsonSerializer.Serialize(new
        {
            request.CompanyId,
            request.ManufacturingOrderId,
            request.OutputId,
            request.ManufacturingOrderVersionAfter,
            request.ParentLabelId,
            request.ExpectedParentLabelVersion,
            request.OutputClass,
            request.ProductId,
            request.ExpectedProductVersion,
            request.LotId,
            request.LabelId,
            request.LabelCode,
            request.HeatNumber,
            request.CoilNumber,
            RequiredDocuments = request.RequiredDocuments.Order(StringComparer.Ordinal),
            request.OwnerKind,
            request.OwnerId,
            request.CustodianKind,
            request.CustodianId,
            request.LocationId,
            request.InitialBlock,
            request.MovementId,
            request.QuantityKg,
            request.OccurredAtUtc,
        }, Json)), request.PieceCount);

    /// <summary>
    /// STK-S9: an output without a production status hashes exactly as before (the V1 core alone), so a replay of an
    /// output recorded earlier still matches its stored payload hash. A usable-remnant output (always refused before
    /// STK-S9, so no stored key exists) also binds the effective classification and the production status: an omitted
    /// choice and an explicit SecondQuality are the same request, an explicit Standard is a different one.
    /// </summary>
    private static string OutputRequestHash(InventoryManufacturingOutputRequestV1 core,
        InventoryLabelClassificationV1 classification, InventoryLabelProductionStatusV1? productionStatus) =>
        productionStatus is null
            ? RequestHash(core)
            : Hash(JsonSerializer.Serialize(new
            {
                Core = RequestHash(core),
                Classification = classification.ToString(),
                ProductionStatus = productionStatus.Value.ToString(),
            }, Json));

    private static LabelProductionStatus LabelProductionStatusOf(InventoryLabelProductionStatusV1 status) =>
        status switch
        {
            InventoryLabelProductionStatusV1.UsableRemnant => LabelProductionStatus.UsableRemnant,
            _ => throw Refused(400, InventoryManufacturingRealizationCodesV1.InvalidRequest),
        };

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToUpperInvariant();

    internal static async Task AcquirePhysicalValidationAsync(Func<CancellationToken, Task> acquire, CancellationToken token)
    {
        try { await acquire(token); }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            throw InventoryManufacturingRealizationException.Refused(409,
                InventoryManufacturingRealizationCodesV1.ConcurrentChange, exception);
        }
    }

    private static InventoryManufacturingRealizationException Refused(int status, string code) =>
        InventoryManufacturingRealizationException.Refused(status, code);

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        await context.DisposeAsync();
    }

    private sealed record ParentLabel(LabelRow Row, MaterialLabel Label);
    private sealed record StagedOutput(Guid ParentLabelId, string ParentLabelVersion, Guid LotId, Guid LabelId,
        string LabelVersion, Guid MovementId, Guid GenealogyTransformationId,
        IReadOnlyList<InventoryManufacturingGenealogyInputV2> GenealogyInputs);
    private sealed record InputTrace(StockPosition Position, decimal IssuedKg, decimal ReturnedKg,
        PieceCount? IssuedPieces = null, PieceCount ReturnedPieces = default);
}
