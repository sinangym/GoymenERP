using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed class PurchaseAcceptanceParticipant : IPurchaseAcceptanceParticipantV1
{
    private const decimal ColumnBound = 1_000_000_000_000_000m;
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private readonly PurchasingDbContext _dbContext;
    private readonly AuditEventCollector _auditEvents;
    private readonly DbConnection _connection;
    private readonly DbTransaction _transaction;
    private readonly Guid _companyId;
    private readonly CompanyContext _companyContext;
    private int _stageStarted;
    private int _disposed;

    private PurchaseAcceptanceParticipant(
        PurchasingDbContext dbContext,
        AuditEventCollector auditEvents,
        DbConnection connection,
        DbTransaction transaction,
        Guid companyId, CompanyContext companyContext)
    {
        _dbContext = dbContext;
        _auditEvents = auditEvents;
        _connection = connection;
        _transaction = transaction;
        _companyId = companyId;
        _companyContext = companyContext;
    }

    public static async Task<IPurchaseAcceptanceParticipantV1> EnlistAsync(
        DbConnection connection,
        DbTransaction transaction,
        Guid companyId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("Şirket kimliği boş olamaz.", nameof(companyId));
        }

        if (connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new InvalidOperationException("Purchasing participant aynı açık bağlantının aktif transaction'ına katılmalıdır.");
        }

        var companyContext = new CompanyContext();
        companyContext.Set(companyId);
        var auditEvents = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<PurchasingDbContext>()
            .UseSqlServer(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(auditEvents, companyContext))
            .Options;
        var dbContext = new PurchasingDbContext(options, companyContext);
        try
        {
            await dbContext.Database.UseTransactionAsync(transaction, cancellationToken);
            return new PurchaseAcceptanceParticipant(dbContext, auditEvents, connection, transaction, companyId, companyContext);
        }
        catch
        {
            await dbContext.DisposeAsync();
            throw;
        }
    }

    public async Task<PurchaseAcceptanceReceiptTargetV1?> ResolveReceiptTargetAsync(Guid purchaseOrderId,
        Guid purchaseOrderLineId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureActiveTransaction();
        cancellationToken.ThrowIfCancellationRequested();
        if (purchaseOrderId == Guid.Empty || purchaseOrderLineId == Guid.Empty)
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidRequest, 400, "Kabul hedefi sipariş ve satır kimliği ister.");

        var version = await _dbContext.Orders.AsNoTracking().Where(row => row.Id == purchaseOrderId)
            .Select(row => (long?)row.Version).SingleOrDefaultAsync(cancellationToken);
        var general = await GeneralLineOfAsync(purchaseOrderId, purchaseOrderLineId, cancellationToken);
        if (version is null || general is null) return null;
        if (version <= 0 || !await _dbContext.OrderLines.AsNoTracking().AnyAsync(row => row.OrderId == purchaseOrderId
                && row.LineId == general.Value && row.Kind == (int)PurchaseOrderLineKind.General && row.ParentLineId == null,
                cancellationToken))
            throw Refused(PurchaseAcceptanceParticipantCodes.Unavailable, 503, "Kabul hedefi okunamadı.");
        return new PurchaseAcceptanceReceiptTargetV1(_companyId, purchaseOrderId, purchaseOrderLineId, general.Value,
            version.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public async Task<PurchaseAcceptanceStageResultV1> StageAsync(
        PurchaseAcceptanceStageRequestV1 request,
        PurchasingWriteEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (Interlocked.Exchange(ref _stageStarted, 1) != 0)
        {
            throw new InvalidOperationException("Bir Purchasing participant yalnız bir kabul yazmasını stage eder.");
        }

        EnsureActiveTransaction();
        var validated = PurchaseAcceptanceParticipantContractV1.Validate(request);
        ValidateEnvelope(envelope);
        if (request.CompanyId != _companyId)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidReference, 404, "Sipariş satırı bulunamadı.");
        }

        if (validated.AcceptedQuantity >= ColumnBound || Quantity.SignificantDecimals(validated.AcceptedQuantity) > Quantity.KilogramScale)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidQuantity, 400, "Kabul miktarı kalıcı miktar ölçeğine sığmıyor.");
        }

        var keyHash = PurchasingStore.IdempotencyKeyHash(envelope.IdempotencyKey);
        var requestHash = RequestHash(request);
        var actorId = envelope.ActorId.Trim();
        var existing = await _dbContext.Acceptances.AsNoTracking()
            .SingleOrDefaultAsync(row => row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (existing is not null)
        {
            if (!string.Equals(existing.ActorId, actorId, StringComparison.Ordinal)
                || !string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            {
                throw Refused(PurchaseAcceptanceParticipantCodes.IdempotencyConflict, 409,
                    "Aynı Idempotency-Key başka bir aktör veya içerikle kullanıldı.");
            }

            var replay = JsonSerializer.Deserialize<PurchaseAcceptanceStageResultV1>(existing.ResultJson, Json)
                ?? throw Refused(PurchaseAcceptanceParticipantCodes.Unavailable, 503, "Kayıtlı kabul sonucu okunamadı.");
            var replayGeneralLineId = replay.PurchaseOrderGeneralLineId
                ?? (await GeneralLineOfAsync(existing.OrderId, existing.LineId, cancellationToken)
                    ?? throw Refused(PurchaseAcceptanceParticipantCodes.Unavailable, 503, "Kayıtlı kabul sonucu okunamadı."));
            return replay with
            {
                IsReplay = true,
                OriginalCorrelationId = existing.CorrelationId,
                PurchaseOrderGeneralLineId = replayGeneralLineId,
            };
        }

        if (await _dbContext.Acceptances.AsNoTracking().AnyAsync(row => row.AcceptanceId == request.AcceptanceId, cancellationToken))
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.IdempotencyConflict, 409, "Kabul kimliği başka bir yazmada kullanıldı.");
        }

        // F-017 F17-1 (§3.4): the purchase GENERAL line's serialization lock is taken in the host transaction BEFORE the line is read,
        // so the remaining amount this share is checked against cannot move under it (an Inventory future allocation or an order
        // remainder cancel on the same general line waits for, or is refused by, this transaction). A technical slice locks its
        // general line: the slice's share is counted there.
        var generalLineId = await GeneralLineOfAsync(request.PurchaseOrderId, request.PurchaseOrderLineId, cancellationToken)
            ?? throw Refused(PurchaseAcceptanceParticipantCodes.InvalidReference, 404, "Sipariş satırı bulunamadı.");
        try
        {
            await PurchaseLineSerializationLock.Bind(_connection, _transaction, _companyId).AcquireAsync(generalLineId, cancellationToken);
        }
        catch (PurchaseLineBusyException exception)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.LineBusy, 409,
                "Sipariş satırı başka bir işlem tarafından kilitli; kabul payı stage edilmedi.", exception);
        }

        var orderRow = await _dbContext.Orders.SingleOrDefaultAsync(row => row.Id == request.PurchaseOrderId, cancellationToken);
        if (orderRow is null)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidReference, 404, "Sipariş satırı bulunamadı.");
        }

        var lineRows = await _dbContext.OrderLines.Where(row => row.OrderId == request.PurchaseOrderId)
            .OrderBy(row => row.LineNo).ToListAsync(cancellationToken);
        var acceptanceRows = await _dbContext.Acceptances.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId)
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.AcceptanceId).ToListAsync(cancellationToken);
        var lineRow = lineRows.SingleOrDefault(row => row.LineId == request.PurchaseOrderLineId);
        if (lineRow is null || lineRow.ProductId != request.ProductId)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidReference, 404, "Sipariş satırı bulunamadı.");
        }

        if (!string.Equals(lineRow.ProductVersion, request.ExpectedProductVersion, StringComparison.Ordinal))
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.ProductVersionConflict, 409, "Ürün sürümü sipariş satırıyla uyuşmuyor.");
        }

        if (lineRow.UnitId != request.UnitId)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.UnitConflict, 409, "Birim sipariş satırıyla uyuşmuyor.");
        }

        // A3 API-30: the delivery-schedule revisions are part of the order's version history; the rebuild replays them too.
        var sliceRows = await _dbContext.DeliverySlices.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId)
            .ToListAsync(cancellationToken);
        // API-11: line closures and reopenings are part of the version history too; a closed remainder takes no acceptance share.
        var closureRows = await _dbContext.LineClosureEvents.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId)
            .OrderBy(row => row.OrderVersionAfter).ToListAsync(cancellationToken);
        // ALC-SC33 (FNS-D79/D91): the order's rate changes are part of the version history too.
        var rateRows = await _dbContext.ExchangeRateChanges.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId)
            .OrderBy(row => row.OrderVersionAfter).ToListAsync(cancellationToken);
        var adjustmentRows = await _dbContext.ReceiptAdjustments.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId).ToListAsync(cancellationToken);
        var cancellationRows = await _dbContext.CancellationHistory.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId).ToListAsync(cancellationToken);
        var batchRows = await _dbContext.ReceiptAdjustmentBatches.AsNoTracking().Where(row => row.OrderId == request.PurchaseOrderId).ToListAsync(cancellationToken);
        var order = await new PurchasingStore(_dbContext, _companyContext, _auditEvents, TimeProvider.System)
            .RestoreParticipantOrderAsync(orderRow, lineRows, acceptanceRows, sliceRows, closureRows, rateRows,
                adjustmentRows, cancellationRows, batchRows, EnsureActiveTransaction, cancellationToken);
        if (order.Version != validated.ExpectedPurchaseOrderVersion)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.OrderVersionConflict, 409, "Sipariş sürümü değişti.");
        }

        if (order.Status != PurchaseOrderStatus.Approved)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.OrderStateConflict, 409, "Yalnız onaylı sipariş kabul payı alır.");
        }

        var line = order.Lines.Single(candidate => candidate.Id == request.PurchaseOrderLineId);
        if (line.IsService)
        {
            // B2c-2 (SINAN-CEVAP 2026-12-09, #1189 7560369948 item 4 "Mal kabul atlansın"): a service (HZM) line takes no goods
            // receipt and no stock entry; the existing state-conflict code keeps the participant contract unchanged.
            throw Refused(PurchaseAcceptanceParticipantCodes.OrderStateConflict, 409, "Hizmet satırı mal kabulü almaz; faturayla kapanır.");
        }

        // AG-177 (ALS-D114): the share passes the remainder only by what the overdelivery rule or its approval let through.
        var lineExcess = Math.Max(0m, validated.AcceptedQuantity - line.RemainingQuantity.Value);
        if (request.PermittedLineExcess < 0m || (lineExcess > 0m && (request.Overdelivery is not { } judged || judged.LineExcessQuantity < lineExcess
                || lineExcess > request.PermittedLineExcess)))
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.QuantityExceedsRemaining, 409, "Kabul miktarı satırın kalan payını aşıyor.");
        }

        if (request.Overdelivery is { } judgement && judgement.SliceLink != request.SliceLink)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidRequest, 400, "Fazla teslim değerlendirmesi kabulün dilim bağıyla uyuşmuyor.");
        }

        var versionBefore = order.Version;
        var acceptedBefore = line.AcceptedQuantity.Value;
        Quantity quantity;
        try
        {
            quantity = Quantity.Of(validated.AcceptedQuantity, line.Quantity.Unit);
        }
        catch (ArgumentException exception)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidQuantity, 400,
                "Kabul miktarı sipariş satırının birim ölçeğine uygun değil.", exception);
        }

        // AK-3 (ALS-D119/ALS-D121): a piece-line acceptance carries its weighed kilograms; a kilogram line's weight is its quantity.
        if ((line.Quantity.Unit == QuantityUnit.Piece) != (validated.MeasuredQuantityKg is not null)
            || validated.MeasuredQuantityKg >= ColumnBound)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.MeasuredKilogramsMismatch, 400,
                "Adetli satırın kabulü tartılan kg ister; kg satırı ayrıca tartılan kg almaz.");
        }

        // AK-3b: the recorded comparison must describe THIS acceptance (same pieces and weighed kg). KIM-D128: a kilogram line's
        // acceptance holds no pieces, so its comparison only has to be a whole one; the service matches it with the stock request.
        if (request.PieceKilograms is { } comparison && ((validated.MeasuredQuantityKg is { } weighedKg
                    ? comparison.PieceCount != validated.AcceptedQuantity
                        || !string.Equals(comparison.MeasuredQuantityKg, PurchaseAcceptanceParticipantContractV1.FormatQuantity(weighedKg), StringComparison.Ordinal)
                    : line.Quantity.Unit != QuantityUnit.Kilogram || comparison.PieceCount < 1 || string.IsNullOrWhiteSpace(comparison.MeasuredQuantityKg))
                || string.IsNullOrWhiteSpace(comparison.KilogramsPerUnit) || string.IsNullOrWhiteSpace(comparison.TheoreticalQuantityKg)
                || string.IsNullOrWhiteSpace(comparison.DifferenceKg) || string.IsNullOrWhiteSpace(comparison.VarianceOutcome)))
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidRequest, 400,
                "Adetli kabulün teorik/tartılan karşılaştırması kabul payıyla uyuşmuyor.");
        }

        try
        {
            order.RecordAcceptance(order.Version, request.AcceptanceId, request.PurchaseOrderLineId, quantity, request.OccurredAtUtc,
                Quantity.Of(lineExcess, line.Quantity.Unit), request.SliceLink);
        }
        catch (PurchasingRuleException exception) when (exception.Code is GoodsReceiptOverdeliveryRuleCodes.SliceUnknown or GoodsReceiptOverdeliveryRuleCodes.SliceStale)
        {
            throw Refused(exception.Code, 409, exception.Message, exception);
        }
        catch (PurchasingRuleException exception) when (exception.Code == PurchasingRuleCodes.AcceptanceExceedsRemaining)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.QuantityExceedsRemaining, 409, exception.Message, exception);
        }

        var changedLine = order.Lines.Single(candidate => candidate.Id == request.PurchaseOrderLineId);
        orderRow.Version = order.Version;
        orderRow.UpdatedAtUtc = order.UpdatedAtUtc;
        lineRow.Accepted = changedLine.AcceptedQuantity.Value;
        lineRow.AcceptedExcess = changedLine.AcceptedExcessQuantity.Value;

        var result = new PurchaseAcceptanceStageResultV1(
            request.CompanyId,
            request.AcceptanceId,
            request.PurchaseOrderId,
            request.PurchaseOrderLineId,
            order.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            PurchaseAcceptanceParticipantContractV1.FormatQuantity(validated.AcceptedQuantity),
            PurchaseAcceptanceParticipantContractV1.FormatQuantity(changedLine.RemainingQuantity.Value),
            false,
            envelope.CorrelationId.Trim(),
            generalLineId)
        {
            PieceKilograms = request.PieceKilograms,
            Overdelivery = PurchaseReceiptOverdeliveryV1.Of(request.Overdelivery),
        };
        _dbContext.Acceptances.Add(new PurchaseAcceptanceRow
        {
            AcceptanceId = request.AcceptanceId,
            CompanyId = request.CompanyId,
            OrderId = request.PurchaseOrderId,
            LineId = request.PurchaseOrderLineId,
            Quantity = validated.AcceptedQuantity,
            MeasuredQuantityKg = validated.MeasuredQuantityKg,
            DeliverySliceId = request.SliceLink?.SliceId,
            DeliveryScheduleVersion = request.SliceLink?.ScheduleVersion,
            OverdeliveryOutcome = (int?)request.Overdelivery?.Outcome,
            OverdeliveryExpectedQuantity = request.Overdelivery?.ExpectedQuantity,
            OverdeliveryWarningPercent = request.Overdelivery?.Policy?.WarningPercent,
            OverdeliveryApprovalPercent = request.Overdelivery?.Policy?.ApprovalPercent,
            OverdeliveryPolicyVersion = request.Overdelivery?.Policy?.Version,
            LineExcessQuantity = request.Overdelivery is null ? null : lineExcess,
            OrderVersionAfter = order.Version,
            RecordedAtUtc = request.OccurredAtUtc,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            CorrelationId = envelope.CorrelationId.Trim(),
            ResultJson = JsonSerializer.Serialize(result, Json),
        });
        _auditEvents.Enqueue(new AuditEventDraft(
            request.CompanyId,
            "purchasing.purchase-order.acceptance-recorded.v1",
            "Purchasing.PurchaseOrder",
            request.PurchaseOrderId.ToString("D"),
            "RecordAcceptance",
            versionBefore,
            order.Version,
            AuditActorTypes.User,
            actorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(new { version = versionBefore, accepted = acceptedBefore }, Json),
            request.Overdelivery is not null
                ? JsonSerializer.Serialize(new { version = order.Version, accepted = changedLine.AcceptedQuantity.Value, remaining = changedLine.RemainingQuantity.Value,
                    measuredKg = validated.MeasuredQuantityKg, lineExcess, overdelivery = result.Overdelivery }, Json)
                : validated.MeasuredQuantityKg is { } measuredKg
                ? JsonSerializer.Serialize(new { version = order.Version, accepted = changedLine.AcceptedQuantity.Value, remaining = changedLine.RemainingQuantity.Value, measuredKg }, Json)
                : JsonSerializer.Serialize(new { version = order.Version, accepted = changedLine.AcceptedQuantity.Value, remaining = changedLine.RemainingQuantity.Value }, Json),
            "Satınalma siparişi kabul payı kaydedildi",
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));

        try
        {
            EnsureActiveTransaction();
            await _dbContext.SaveChangesAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            _dbContext.ChangeTracker.Clear();
            throw Refused(PurchaseAcceptanceParticipantCodes.ConcurrentChange, 409,
                "Sipariş başka bir yazmayla değişti; kabul payı stage edilmedi.", exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            _dbContext.ChangeTracker.Clear();
            throw Refused(PurchaseAcceptanceParticipantCodes.ConcurrentChange, 409,
                "Kalıcı tekillik başka bir yazmanın lehine sonuçlandı; kabul payı stage edilmedi.", exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            await _dbContext.DisposeAsync();
        }
    }

    /// <summary>
    /// The general line of a purchase order line in the participant's company: the line itself when it is a general line, its parent
    /// when it is a technical slice; null when no such line exists. Untracked; a stored line that cannot be read fails closed.
    /// </summary>
    private async Task<Guid?> GeneralLineOfAsync(Guid orderId, Guid lineId, CancellationToken cancellationToken)
    {
        var line = await _dbContext.OrderLines.AsNoTracking()
            .Where(row => row.OrderId == orderId && row.LineId == lineId)
            .Select(row => new { row.Kind, row.ParentLineId })
            .SingleOrDefaultAsync(cancellationToken);
        if (line is null)
        {
            return null;
        }

        return line.Kind switch
        {
            (int)PurchaseOrderLineKind.General when line.ParentLineId is null => lineId,
            (int)PurchaseOrderLineKind.Technical when line.ParentLineId is { } parent && parent != Guid.Empty => parent,
            _ => throw Refused(PurchaseAcceptanceParticipantCodes.Unavailable, 503, "Kayıtlı sipariş satırı okunamadı."),
        };
    }

    private void EnsureActiveTransaction()
    {
        if (_connection.State != ConnectionState.Open || !ReferenceEquals(_transaction.Connection, _connection)
            || _dbContext.Database.CurrentTransaction is not { } current
            || !ReferenceEquals(current.GetDbTransaction(), _transaction))
        {
            throw new InvalidOperationException("Purchasing participant host transaction'ından ayrıldı.");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    private static void ValidateEnvelope(PurchasingWriteEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(envelope.ActorId) || envelope.ActorId.Trim().Length > 128
            || string.IsNullOrWhiteSpace(envelope.PermissionCode) || envelope.RoleCodes is null
            || string.IsNullOrWhiteSpace(envelope.CorrelationId) || envelope.CorrelationId.Trim().Length > 128
            || string.IsNullOrWhiteSpace(envelope.SourceChannel)
            || string.IsNullOrWhiteSpace(envelope.IdempotencyKey)
            || !string.Equals(envelope.IdempotencyKey, envelope.IdempotencyKey.Trim(), StringComparison.Ordinal)
            || envelope.IdempotencyKey.Length > 200)
        {
            throw Refused(PurchaseAcceptanceParticipantCodes.InvalidRequest, 400,
                "Satınalma kabul yazması aktör, izin, correlation, idempotency ve kanal bilgisi ister.");
        }
    }

    private static string RequestHash(PurchaseAcceptanceStageRequestV1 request)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            request.CompanyId,
            request.AcceptanceId,
            request.PurchaseOrderId,
            request.PurchaseOrderLineId,
            request.ExpectedPurchaseOrderVersion,
            request.ProductId,
            request.ExpectedProductVersion,
            request.UnitId,
            request.AcceptedQuantity,
            occurredAtUtc = request.OccurredAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        }, Json);
        if (request.MeasuredQuantityKg is { } measured)
        {
            // AK-3: only a piece-line acceptance hashes its weighed kilograms; a kilogram line's hash is the earlier one.
            canonical = canonical[..^1] + ",\"measuredQuantityKg\":" + JsonSerializer.Serialize(measured, Json) + "}";
        }

        if (request.SliceLink is { } link)
        {
            // AG-177: the chosen slice is part of what the user asked for; a receipt without one hashes as before.
            canonical = canonical[..^1] + ",\"sliceLink\":" + JsonSerializer.Serialize(link, Json) + "}";
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static PurchaseAcceptanceParticipantException Refused(string code, int status, string message, Exception? inner = null) =>
        new PurchaseAcceptanceParticipantException(code, status, message, inner);
}
