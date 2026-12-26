using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.CustomerReturns;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryCustomerReturnSendBackCodesV1;
using Contract = GoymenERP.Modules.Inventory.Application.InventoryCustomerReturnSendBackContractV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// SAT-D546: Inventory's single-use part in the owner's open dispatch transaction. Rejected goods leave the blocked stock, or come back
/// into it when the dispatch is cancelled; they never touch the free stock. Nothing is committed, rolled back or closed here.
/// </summary>
public sealed class InventoryCustomerReturnSendBackParticipant : IInventoryCustomerReturnSendBackParticipantV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly InventoryDbContext context;
    private readonly InventoryStore store;
    private readonly AuditEventCollector audit;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly Guid companyId;
    private readonly TimeProvider clock;
    private int started;
    private bool disposed;

    private InventoryCustomerReturnSendBackParticipant(InventoryDbContext context, InventoryStore store, AuditEventCollector audit,
        DbConnection connection, DbTransaction transaction, Guid companyId, TimeProvider clock)
    {
        this.context = context;
        this.store = store;
        this.audit = audit;
        this.connection = connection;
        this.transaction = transaction;
        this.companyId = companyId;
        this.clock = clock;
    }

    public static async Task<InventoryCustomerReturnSendBackParticipant> EnlistAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, ISettingsPrerequisiteProvider settings, CancellationToken cancellationToken = default, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(settings);
        if (companyId == Guid.Empty || connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new InvalidOperationException("Inventory requires a company and the owner's open transaction.");
        }

        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        var context = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company)).Options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            var effectiveClock = clock ?? TimeProvider.System;
            return new(context, new InventoryStore(context, company, audit, new InventoryKilogramScale(settings), effectiveClock), audit,
                connection, transaction, companyId, effectiveClock);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public Task<InventoryCustomerReturnSendBackResultV1> StageAsync(InventoryCustomerReturnSendBackRequestV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Begin(request.CompanyId, metadata, request.OccurredAtUtc, request.SendBackId, request.CustomerReturnId, request.InventoryMovementId);
        if (!decimal.TryParse(request.QuantityKg, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var kilograms))
        {
            throw Refused(400, Codes.QuantityInvalid);
        }

        return GuardedAsync(() => ExecuteAsync(Contract.StageCommand, request, metadata, async () =>
        {
            var row = await context.CustomerReturnStocks.SingleOrDefaultAsync(item => item.CustomerReturnId == request.CustomerReturnId, cancellationToken)
                ?? throw Refused(404, Codes.InvalidReference);
            if (await context.CustomerReturnSendBacks.AsNoTracking().AnyAsync(item => item.SendBackId == request.SendBackId, cancellationToken))
            {
                throw Refused(409, Codes.IdempotencyConflict);
            }

            var goods = new ReturnedGoods(kilograms, request.PieceCount);
            var (stock, refusal) = row.Stock.SendBack(goods);
            if (stock is null)
            {
                throw refusal == CustomerReturnStockRefusal.Invalid ? Refused(400, Codes.QuantityInvalid)
                    : Refused(409, row.Stock.ToSendBack.IsNothing ? Codes.NotRejected : Codes.ExceedsRejected);
            }

            return await RecordAsync(row, stock, goods, request.SendBackId, CustomerReturnSendBackRow.Sent, request.InventoryMovementId, null,
                request.OccurredAtUtc, metadata, cancellationToken);
        }, cancellationToken));
    }

    public Task<InventoryCustomerReturnSendBackResultV1> CancelAsync(InventoryCustomerReturnSendBackCancellationRequestV1 request,
        InventoryCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Begin(request.CompanyId, metadata, request.OccurredAtUtc, request.SendBackId, request.InventoryMovementId);
        return GuardedAsync(() => ExecuteAsync(Contract.CancelCommand, request, metadata, async () =>
        {
            var steps = await context.CustomerReturnSendBacks.AsNoTracking().Where(item => item.SendBackId == request.SendBackId)
                .OrderBy(item => item.Step).ToListAsync(cancellationToken);
            if (steps.Count == 0)
            {
                throw Refused(404, Codes.InvalidReference);
            }

            if (steps.Count > 1)
            {
                throw Refused(409, Codes.AlreadyCancelled);
            }

            var sent = steps[0];
            var row = await context.CustomerReturnStocks.SingleAsync(item => item.CustomerReturnId == sent.CustomerReturnId, cancellationToken);
            var goods = new ReturnedGoods(sent.QuantityKg, sent.PieceCount);
            var shipmentMovement = await context.Movements.AsNoTracking().Where(item => item.Id == row.ReturnMovementId)
                .Select(item => item.SourceId).SingleAsync(cancellationToken);
            var shipped = await context.MovementLines.AsNoTracking().Where(item => item.MovementId == shipmentMovement)
                .SumAsync(item => item.QuantityKg, cancellationToken);
            if (await InventoryCustomerReturnParticipant.ReturnedAndHereKgAsync(context, shipmentMovement, cancellationToken) + goods.Kilograms > shipped)
            {
                throw Refused(409, Codes.ReturnedAgain);
            }

            return await RecordAsync(row, row.Stock with { SentBack = row.Stock.SentBack.Minus(goods) }, goods, request.SendBackId,
                CustomerReturnSendBackRow.Cancelled, request.InventoryMovementId, sent.MovementId, request.OccurredAtUtc, metadata, cancellationToken);
        }, cancellationToken));
    }

    private async Task<InventoryCustomerReturnSendBackResultV1> RecordAsync(CustomerReturnStockRow row, CustomerReturnStock stock, ReturnedGoods goods,
        Guid sendBackId, int step, Guid movementId, Guid? cancelledMovementId, DateTimeOffset occurredAt, InventoryCommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        var before = Figures(row);
        var position = await store.BlockedReturnPositionAsync(row, cancellationToken);
        var line = new StockMovementLine(position, step == CustomerReturnSendBackRow.Sent ? StockDirection.Out : StockDirection.In,
            Kilograms.Positive(goods.Kilograms), goods.Pieces is { } pieces ? PieceCount.Of(pieces) : null);
        var movement = cancelledMovementId is { } cancelled
            ? new StockMovement(movementId, companyId, StockMovementKind.CustomerReturnSendBackCancellation, occurredAt,
                new StockSourceReference(Contract.CancellationSourceKind, cancelled, sendBackId), [line], CostResult.NotCalculated)
            : new StockMovement(movementId, companyId, StockMovementKind.CustomerReturnSendBack, occurredAt,
                new StockSourceReference(Contract.SourceKind, row.ReturnMovementId, sendBackId), [line], CostResult.NotCalculated);
        if (await store.StageMovementAsync(movement, metadata, recordAudit: false, cancellationToken) != InventoryWriteOutcome.Recorded)
        {
            throw Refused(409, Codes.IdempotencyConflict);
        }

        row.Stock = stock;
        row.Version++;
        var now = clock.GetUtcNow();
        context.CustomerReturnSendBacks.Add(new CustomerReturnSendBackRow
        {
            CompanyId = companyId,
            SendBackId = sendBackId,
            Step = step,
            CustomerReturnId = row.CustomerReturnId,
            MovementId = movementId,
            QuantityKg = goods.Kilograms,
            PieceCount = goods.Pieces,
            RecordedBy = metadata.ActorId,
            RecordedAtUtc = now,
            CorrelationId = metadata.CorrelationId,
        });
        var label = await context.Labels.SingleAsync(item => item.Id == row.LabelId, cancellationToken);
        var stamp = context.MovementCostStamps.Local.SingleOrDefault(item => item.MovementId == movementId
            && item.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        var (command, eventType, operation, reason) = step == CustomerReturnSendBackRow.Sent
            ? (Contract.StageCommand, Contract.RecordedEventType, "SendBack", "Reddedilen iade malı müşteriye geri gönderildi")
            : (Contract.CancelCommand, Contract.CancelledEventType, "CancelSendBack", "Geri gönderme iptal edildi; mal bloke ve reddedilmiş olarak döndü");
        var outboxMessageId = Guid.NewGuid();
        var remaining = stock.ToSendBack;
        var result = new InventoryCustomerReturnSendBackResultV1(companyId, sendBackId, row.CustomerReturnId, movementId, row.ReturnMovementId,
            row.LabelId, label.Version.ToString(CultureInfo.InvariantCulture), label.ProductId, position.LocationId, line.Quantity.ToString(),
            goods.Pieces, Kilograms.Of(remaining.Kilograms).ToString(), remaining.Pieces, outboxMessageId, false, metadata.CorrelationId);
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = outboxMessageId,
            CompanyId = companyId,
            EventType = eventType,
            SchemaVersion = Contract.SchemaVersion,
            SourceOperation = command,
            AggregateType = Contract.AggregateType,
            AggregateId = row.CustomerReturnId,
            AggregateVersion = row.Version,
            Sequence = row.Version,
            PayloadJson = JsonSerializer.Serialize(new InventoryCustomerReturnSendBackRecordedV1(companyId, sendBackId, row.CustomerReturnId,
                row.SourceShipmentId, movementId, row.ReturnMovementId, cancelledMovementId, row.LabelId, label.ProductId, position.LocationId,
                result.QuantityKg, goods.Pieces, stamp?.UnitCostPerKg, stamp?.Amount, occurredAt, metadata.CorrelationId, metadata.CausationId,
                await InventoryLabelAccountClasses.OfAsync(context, row.LabelId, cancellationToken), await InventoryProductionCostEvents.OriginAsync(context, row.LabelId, cancellationToken),
                metadata.ActorId), Json),
            OccurredAtUtc = occurredAt,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = now,
        });
        audit.Enqueue(new AuditEventDraft(companyId, eventType, Contract.AggregateType, row.CustomerReturnId.ToString("D"), operation,
            row.Version - 1, row.Version, AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes, before, Figures(row),
            reason, ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null, metadata.SourceChannel, metadata.ClientIpAddress,
            metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        return result;

        static string Figures(CustomerReturnStockRow item) => JsonSerializer.Serialize(new
        {
            item.CustomerReturnId, item.Version, item.ReturnedKg, item.AcceptedKg, item.RejectedKg, item.RejectedPieces, item.SentBackKg, item.SentBackPieces,
        }, Json);
    }

    /// <summary>One command: its stored answer for the same key, else the effect with its command row in one save.</summary>
    private async Task<InventoryCustomerReturnSendBackResultV1> ExecuteAsync<TRequest>(string command, TRequest request,
        InventoryCommandMetadata metadata, Func<Task<InventoryCustomerReturnSendBackResultV1>> effect, CancellationToken cancellationToken)
    {
        var (keyHash, payloadHash) = (Hash(metadata.IdempotencyKey), Hash(JsonSerializer.Serialize(request, Json)));
        await store.LockPhysicalValidationAsync(cancellationToken);
        var prior = await context.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == command
            && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            if (prior.ActorId != metadata.ActorId || prior.PayloadHash != payloadHash)
            {
                throw Refused(409, Codes.IdempotencyConflict);
            }

            return (JsonSerializer.Deserialize<InventoryCustomerReturnSendBackResultV1>(prior.ResultJson, Json)
                ?? throw Refused(503, Codes.Unavailable)) with { IsReplay = true, OriginalCorrelationId = prior.CorrelationId };
        }

        var result = await effect();
        context.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            ActorId = metadata.ActorId,
            PayloadHash = payloadHash,
            TargetId = result.SendBackId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = metadata.CorrelationId,
            RecordedAtUtc = clock.GetUtcNow(),
        });
        await context.SaveChangesAsync(cancellationToken);
        return result;
    }

    private static async Task<T> GuardedAsync<T>(Func<Task<T>> command)
    {
        try
        {
            return await command();
        }
        catch (InventoryStoreException exception)
        {
            throw exception.Code switch
            {
                InventoryStoreCodes.ConcurrentChange => new InventoryCustomerReturnSendBackException(409, Codes.ConcurrentChange, exception),
                InventoryStoreCodes.MovementIdConflict or InventoryStoreCodes.DuplicateSource or InventoryStoreCodes.SourceGrainMismatch =>
                    new InventoryCustomerReturnSendBackException(409, Codes.IdempotencyConflict, exception),
                InventoryScaleCodes.ScaleExceeded => new InventoryCustomerReturnSendBackException(400, Codes.QuantityInvalid, exception),
                _ => new InventoryCustomerReturnSendBackException(503, Codes.Unavailable, exception),
            };
        }
        catch (InventoryRuleException exception)
        {
            throw new InventoryCustomerReturnSendBackException(409, Codes.StockMissing, exception);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new InventoryCustomerReturnSendBackException(409, Codes.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new InventoryCustomerReturnSendBackException(409, Codes.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception)
        {
            throw new InventoryCustomerReturnSendBackException(503, Codes.Unavailable, exception);
        }
    }

    private void Begin(Guid requestCompany, InventoryCommandMetadata metadata, DateTimeOffset occurredAt, params Guid[] identities)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection)
            || context.Database.CurrentTransaction is not { } enlisted || !ReferenceEquals(enlisted.GetDbTransaction(), transaction))
        {
            throw new InvalidOperationException("The owner's Inventory transaction is no longer active.");
        }

        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            throw new InvalidOperationException("An Inventory participant can execute only one command attempt.");
        }

        if (metadata is null || requestCompany != companyId || identities.Contains(Guid.Empty) || occurredAt == default
            || occurredAt.Offset != TimeSpan.Zero || !Identity(metadata.ActorId) || !Identity(metadata.CorrelationId)
            || !Identity(metadata.IdempotencyKey))
        {
            throw Refused(400, Codes.InvalidRequest);
        }

        static bool Identity(string? value) => value is { Length: > 0 and <= 128 } && value == value.Trim();
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static InventoryCustomerReturnSendBackException Refused(int status, string code) => new(status, code);

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        await context.DisposeAsync();
    }
}
