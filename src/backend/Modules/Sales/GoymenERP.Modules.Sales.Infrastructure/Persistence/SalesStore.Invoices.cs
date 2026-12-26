using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// S5 API-32 (Fatura çekirdeği 1): the invoice half of the Sales store. The attempt rules are the request's (ADR-011 §2–§8) in
/// the invoice's own attempt table: (company, command, key hash) is the identity, the raw key is never stored, the same key,
/// content and actor answers the stored invoice, another content or actor is one 409, a lost race stores nothing. One save
/// writes the invoice, its lines, the attempt, the number counter and the audit event; the filtered unique index
/// UX_InvoiceLines_ActiveShipment makes a second active line of one shipment the save's concurrent change (AT-055, SAT-D94).
/// </summary>
public sealed partial class SalesStore : ISalesInvoiceStore
{
    private const string InvoiceEntityType = "Sales.Invoice";

    /// <summary>The display-number series of an invoice draft (<c>SF-&lt;UTC year&gt;-&lt;n&gt;</c>): technical text, never the official number (Ö8, SAT-D7).</summary>
    internal const string InvoiceSeries = "SF";

    // B2c-3: the guard-less member delegates to the one operative create below (an explicit interface implementation, so the
    // reviewed operative method stays a single declaration).
    Task<SalesInvoiceStoreResult> ISalesInvoiceStore.StoreInvoiceAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        Func<string, SalesInvoice> build, CancellationToken cancellationToken) =>
        StoreInvoiceAsync(envelope, requestHash, build, [], cancellationToken);

    public async Task<SalesInvoiceStoreResult> StoreInvoiceAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        Func<string, SalesInvoice> build, IReadOnlyList<SalesServiceLineInvoiceGuardV1>? serviceLineGuards = null,
        CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(build);
        serviceLineGuards ??= [];
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.InvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == SalesInvoiceCommands.CreateV1 && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (attempt is not null)
        {
            return await ReplayInvoiceAttemptAsync(attempt, actorId, requestHash, cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        var number = await NextDocumentNumberAsync(companyId, InvoiceSeries, now, cancellationToken);
        // B2c-3: the service-line cap is checked AFTER the counter read (the counter serialises the company's invoice creates and
        // the close/cancel of orders with service lines; see SalesStore.ServiceLineInvoicing).
        await RequireServiceLineGuardsAsync(serviceLineGuards, cancellationToken);
        var invoice = build(SeriesDocumentNo(InvoiceSeries, now, number)) ?? throw new ArgumentException("Fatura kurulmadı.", nameof(build));
        RequireCompany(invoice.CompanyId);
        var serviceShares = invoice.Lines.Where(line => line.Share.IsServiceLine).ToList();
        if (serviceShares.Count != serviceLineGuards.Count
            || serviceShares.Any(line => serviceLineGuards.SingleOrDefault(guard => guard.SalesOrderLineId == line.Share.SalesOrderLineId
                && guard.SalesOrderId == line.Share.SalesOrderId) is not { } guard || guard.Quantity != line.Share.Quantity))
        {
            throw new ArgumentException("Faturanın her hizmet satırı tam olarak bir sınır denetimiyle gelir.", nameof(serviceLineGuards));
        }

        if (!string.Equals(invoice.CreatedBy, actorId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Faturayı hazırlayan, yazma zarfının aktörüdür.", nameof(build));
        }

        SalesInvoiceRows.Add(dbContext, invoice, envelope.CorrelationId);
        dbContext.InvoiceAttempts.Add(new InvoiceAttemptRow
        {
            CompanyId = companyId,
            CommandName = SalesInvoiceCommands.CreateV1,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            InvoiceId = invoice.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            "sales.invoice.created.v1",
            InvoiceEntityType,
            invoice.Id.ToString("D"),
            "Create",
            EntityVersionBefore: null,
            EntityVersionAfter: invoice.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            "{}",
            InvoiceAuditState(invoice),
            "Satış fatura taslağı hazırlandı",
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveInvoiceWithLiveShipmentsAsync(companyId,
            [.. invoice.Lines.Where(line => !line.Share.IsServiceLine).Select(line => line.Share.ShipmentId!.Value)], cancellationToken);
        return new SalesInvoiceStoreResult(invoice, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    /// <summary>
    /// AG-081: the shipments were read before this write, so a cancellation may have committed since. The invoice lines are
    /// written first and Logistics is asked again in the same Serializable transaction: either the cancellation sees the lines
    /// and refuses, or this sees the cancelled share and writes nothing.
    /// </summary>
    private async Task SaveInvoiceWithLiveShipmentsAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken)
    {
        if (invoiceShipmentCommitRead is not { } owner || shipmentIds.Count == 0)
        {
            await SaveAsync(cancellationToken);
            return;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            await SaveAsync(cancellationToken);
            if (await owner.AnyCancelledAsync(dbContext.Database.GetDbConnection(), transaction.GetDbTransaction(), companyId,
                    shipmentIds, cancellationToken))
            {
                // The rolled-back save must not stay tracked: a later save on this context would write the refused invoice.
                dbContext.ChangeTracker.Clear();
                throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Sevk bu arada iptal edildi; fatura kaydedilmedi.");
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (IsDeadlockVictim(exception))
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Sevk üzerinde eşzamanlı bir işlem var; fatura kaydedilmedi.", exception);
        }
    }

    private static bool IsDeadlockVictim(Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 1205 }) return true;
        }

        return false;
    }

    public async Task<SalesInvoiceStoreResult?> FindInvoiceReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var attempt = await dbContext.InvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == SalesInvoiceCommands.CreateV1 && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        return attempt is null ? null : await ReplayInvoiceAttemptAsync(attempt, envelope.ActorId.Trim(), requestHash, cancellationToken);
    }

    public async Task<SalesInvoice?> FindInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var row = await dbContext.Invoices.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == invoiceId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var lines = await dbContext.InvoiceLines.AsNoTracking().Where(line => line.InvoiceId == invoiceId).ToListAsync(cancellationToken);
        var invoice = SalesInvoiceRows.Restore(row, lines);
        var match = await dbContext.InvoiceMatches.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.InvoiceId == invoiceId, cancellationToken);
        if (match is not null)
        {
            invoice.RestoreMatch(SalesInvoiceRows.ToMatchFacts(match));
        }

        var finalization = await dbContext.InvoiceFinalizations.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.InvoiceId == invoiceId, cancellationToken);
        if (finalization is not null)
        {
            invoice.RestoreFinalization(SalesInvoiceRows.ToFinalizationFacts(finalization));
        }

        return invoice;
    }

    public async Task<SalesInvoicePage> ListInvoicesAsync(int pageSize, string? cursor, RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        var companyId = RequireResolvedCompany();
        if (pageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        var query = dbContext.Invoices.AsNoTracking().VisibleTo(dbContext, visibility);
        if (cursor is not null)
        {
            var (createdAtUtc, id) = ListCursor.Decode(cursor, companyId, ListCursor.InvoiceOrdering);
            query = query.Where(row => row.CreatedAtUtc < createdAtUtc || (row.CreatedAtUtc == createdAtUtc && row.Id.CompareTo(id) < 0));
        }

        var rows = await query.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id).Take(pageSize + 1)
            .ToListAsync(cancellationToken);
        var page = rows.Take(pageSize).ToList();
        var ids = page.Select(row => row.Id).ToArray();
        var lines = (await dbContext.InvoiceLines.AsNoTracking().Where(line => ids.Contains(line.InvoiceId)).ToListAsync(cancellationToken))
            .ToLookup(line => line.InvoiceId);
        var matches = (await dbContext.InvoiceMatches.AsNoTracking().Where(match => ids.Contains(match.InvoiceId)).ToListAsync(cancellationToken))
            .ToDictionary(match => match.InvoiceId);
        var finalizations = (await dbContext.InvoiceFinalizations.AsNoTracking().Where(item => ids.Contains(item.InvoiceId)).ToListAsync(cancellationToken))
            .ToDictionary(item => item.InvoiceId);
        var items = page.Select(row =>
        {
            var restored = SalesInvoiceRows.Restore(row, [.. lines[row.Id]]);
            if (matches.TryGetValue(row.Id, out var matchRow))
            {
                restored.RestoreMatch(SalesInvoiceRows.ToMatchFacts(matchRow));
            }

            if (finalizations.TryGetValue(row.Id, out var finalizationRow))
            {
                restored.RestoreFinalization(SalesInvoiceRows.ToFinalizationFacts(finalizationRow));
            }

            return restored;
        }).ToList();
        var next = rows.Count > pageSize
            ? ListCursor.Encode(companyId, page[^1].CreatedAtUtc, page[^1].Id, ListCursor.InvoiceOrdering)
            : null;
        return new SalesInvoicePage(items, next);
    }

    public async Task<SalesOrderInvoicePage> ListInvoicesOfOrderAsync(Guid salesOrderId, int limit, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (limit < 1 || limit > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        // Both sets are tenant-filtered; a released line still ties its invoice to the order (history).
        var invoiceIds = dbContext.InvoiceLines.AsNoTracking().Where(line => line.SalesOrderId == salesOrderId).Select(line => line.InvoiceId);
        var rows = await dbContext.Invoices.AsNoTracking().Where(row => invoiceIds.Contains(row.Id))
            .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id).Take(limit + 1).ToListAsync(cancellationToken);
        var page = rows.Take(limit).ToList();
        var ids = page.Select(row => row.Id).ToArray();
        var lines = (await dbContext.InvoiceLines.AsNoTracking().Where(line => ids.Contains(line.InvoiceId)).ToListAsync(cancellationToken))
            .ToLookup(line => line.InvoiceId);
        return new SalesOrderInvoicePage([.. page.Select(row => SalesInvoiceRows.Restore(row, [.. lines[row.Id]]))], rows.Count > limit);
    }

    public async Task<IReadOnlySet<Guid>> FindInvoicedShipmentsAsync(IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shipmentIds);
        RequireResolvedCompany();
        var ids = shipmentIds.Distinct().ToArray();
        var found = await dbContext.InvoiceLines.AsNoTracking()
            .Where(line => line.ReleasedAtUtc == null && line.ShipmentId != null && ids.Contains(line.ShipmentId.Value))
            .Select(line => line.ShipmentId!.Value)
            .ToListAsync(cancellationToken);
        return found.ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> FindFinalizedInvoiceShipmentsAsync(IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shipmentIds);
        RequireResolvedCompany();
        var ids = shipmentIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new HashSet<Guid>();
        }

        // Plan S0 (a): only a FINALIZED invoice takes a share out of "shipped, not invoiced"; one statement keeps the line and its
        // invoice's state on the same snapshot, both under the tenant filter.
        const int finalized = (int)SalesInvoiceState.Finalized;
        var found = await (from line in dbContext.InvoiceLines.AsNoTracking()
                           join invoice in dbContext.Invoices.AsNoTracking()
                               on new { line.CompanyId, Id = line.InvoiceId } equals new { invoice.CompanyId, invoice.Id }
                           where line.ReleasedAtUtc == null && line.ShipmentId != null && ids.Contains(line.ShipmentId.Value)
                               && invoice.State == finalized
                           select line.ShipmentId!.Value)
            .ToListAsync(cancellationToken);
        return found.ToHashSet();
    }

    public async Task<IReadOnlyList<SalesShipmentInvoiceV1>> ReadShipmentInvoicesAsync(
        IReadOnlyCollection<(Guid ShipmentId, Guid ProductId)> shipped, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shipped);
        RequireResolvedCompany();
        var wanted = shipped.ToHashSet();
        var ids = wanted.Select(pair => pair.ShipmentId).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var finalized = (int)SalesInvoiceState.Finalized;
        var found = await (from line in dbContext.InvoiceLines.AsNoTracking()
                           join invoice in dbContext.Invoices.AsNoTracking()
                               on new { line.CompanyId, Id = line.InvoiceId } equals new { invoice.CompanyId, invoice.Id }
                           where line.ReleasedAtUtc == null && line.ShipmentId != null && ids.Contains(line.ShipmentId.Value)
                           orderby invoice.BusinessDate, invoice.DocumentNo
                           select new { ShipmentId = line.ShipmentId!.Value, line.ProductId, invoice.Id, invoice.DocumentNo,
                               invoice.BusinessDate, invoice.State })
            .ToListAsync(cancellationToken);
        return [.. found.Where(row => wanted.Contains((row.ShipmentId, row.ProductId)))
            .Select(row => new SalesShipmentInvoiceV1(row.ShipmentId, row.ProductId, row.Id, row.DocumentNo, row.BusinessDate,
                row.State == finalized))
            .Distinct()];
    }

    public async Task<SalesInvoiceExportBatch> ListFinalizedInvoicesAsync(DateTimeOffset fromUtc, DateTimeOffset toUtcExclusive, int limit,
        RecordVisibilityV1 visibility,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (limit < 1 || limit > SalesInvoiceApiV1.MaximumExportInvoices)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        if (toUtcExclusive <= fromUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(toUtcExclusive));
        }

        // API-34 (SAT-D244): finalised invoices only, by the finalisation instant; both sets are tenant-filtered.
        var finalized = (int)SalesInvoiceState.Finalized;
        var visible = dbContext.Invoices.VisibleTo(dbContext, visibility);
        var finalizations = await dbContext.InvoiceFinalizations.AsNoTracking()
            .Where(item => item.FinalizedAtUtc >= fromUtc && item.FinalizedAtUtc < toUtcExclusive
                && visible.Any(row => row.Id == item.InvoiceId && row.State == finalized))
            .OrderBy(item => item.FinalizedAtUtc).ThenBy(item => item.InvoiceId).Take(limit + 1)
            .ToListAsync(cancellationToken);
        var page = finalizations.Take(limit).ToList();
        var ids = page.Select(item => item.InvoiceId).ToArray();
        var rows = (await dbContext.Invoices.AsNoTracking().Where(row => ids.Contains(row.Id)).ToListAsync(cancellationToken))
            .ToDictionary(row => row.Id);
        var lines = (await dbContext.InvoiceLines.AsNoTracking().Where(line => ids.Contains(line.InvoiceId)).ToListAsync(cancellationToken))
            .ToLookup(line => line.InvoiceId);
        var matches = (await dbContext.InvoiceMatches.AsNoTracking().Where(match => ids.Contains(match.InvoiceId)).ToListAsync(cancellationToken))
            .ToDictionary(match => match.InvoiceId);
        var items = page.Select(finalizationRow =>
        {
            var restored = SalesInvoiceRows.Restore(rows[finalizationRow.InvoiceId], [.. lines[finalizationRow.InvoiceId]]);
            if (matches.TryGetValue(finalizationRow.InvoiceId, out var matchRow))
            {
                restored.RestoreMatch(SalesInvoiceRows.ToMatchFacts(matchRow));
            }

            restored.RestoreFinalization(SalesInvoiceRows.ToFinalizationFacts(finalizationRow));
            return restored;
        }).ToList();
        return new SalesInvoiceExportBatch(items, finalizations.Count > limit);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> FindOrderDocumentNumbersAsync(IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderIds);
        RequireResolvedCompany();
        var ids = orderIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        // Tenant-filtered: another company's order is simply absent.
        return await dbContext.Drafts.AsNoTracking().Where(row => ids.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.DocumentNo, cancellationToken);
    }

    public async Task<SalesInvoiceReplay?> FindInvoiceStateReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireInvoiceStateCommand(commandName);
        RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var attempt = await dbContext.InvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is null)
        {
            return null;
        }

        if (!string.Equals(attempt.ActorId, envelope.ActorId.Trim(), StringComparison.Ordinal)
            || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        }

        return await ReadInvoiceReplayAsync(attempt, cancellationToken);
    }

    public async Task RecordInvoiceRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName, Guid invoiceId,
        SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(refusal);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireInvoiceStateCommand(commandName);
        var companyId = RequireResolvedCompany();
        if (refusal.Status is < 400 or > 599 || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null
            || refusal.Errors.Any(error => error is null || string.IsNullOrWhiteSpace(error.Field) || string.IsNullOrWhiteSpace(error.Code)))
        {
            throw new ArgumentException("Terminal ret bir durum, bir kod ve tam alan hataları taşır.", nameof(refusal));
        }

        if (invoiceId == Guid.Empty)
        {
            throw new ArgumentException("Fatura kimliği boş olamaz.", nameof(invoiceId));
        }

        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        if (await dbContext.InvoiceAttempts.AsNoTracking()
                .AnyAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken))
        {
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar zaten bir deneme taşıyor; tekrar onu alır.");
        }

        dbContext.InvoiceAttempts.Add(new InvoiceAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = envelope.ActorId.Trim(),
            Outcome = AttemptOutcomeRefused,
            InvoiceId = invoiceId,
            RefusalJson = JsonSerializer.Serialize(refusal, Json),
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });
        await SaveAsync(cancellationToken);
    }

    public Task<SalesInvoiceStoreResult?> DecideInvoiceAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid invoiceId, Action<SalesInvoice, DateTimeOffset> mutate, SalesDraftStateAudit audit, CancellationToken cancellationToken = default)
        => DecideInvoiceCoreAsync(envelope, requestHash, commandName, invoiceId, mutate, audit, null, cancellationToken);

    private async Task<SalesInvoiceStoreResult?> DecideInvoiceCoreAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName,
        Guid invoiceId, Action<SalesInvoice, DateTimeOffset> mutate, SalesDraftStateAudit audit,
        Func<CancellationToken, Task>? freshFence, CancellationToken cancellationToken)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(mutate);
        ArgumentNullException.ThrowIfNull(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        RequireInvoiceStateCommand(commandName);
        if (commandName is SalesInvoiceCommands.MatchV1 or SalesInvoiceCommands.FinalizeV1 or SalesInvoiceCommands.ResendFinanceV1)
        {
            throw new ArgumentException("Resmî eşleştirme, kesinleştirme ve Finans yeniden gönderimi kendi mağaza yöntemini kullanır.", nameof(commandName));
        }

        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Fatura kararının audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.InvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (attempt is not null)
        {
            var replay = await ReplayInvoiceAttemptAsync(attempt, actorId, requestHash, cancellationToken);
            if (freshFence is not null) await freshFence(cancellationToken);
            return replay;
        }

        if (invoiceId == Guid.Empty)
        {
            return null;
        }

        // The lines are read to rebuild the domain invoice only; a release of the shares is TR_Invoices_Guard's stamp in the header's UPDATE.
        var row = await dbContext.Invoices.SingleOrDefaultAsync(candidate => candidate.Id == invoiceId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var lineRows = await dbContext.InvoiceLines.Where(line => line.InvoiceId == invoiceId).ToListAsync(cancellationToken);
        var invoice = SalesInvoiceRows.Restore(row, lineRows);
        var before = InvoiceAuditState(invoice);
        var versionBefore = invoice.Version;
        var now = timeProvider.GetUtcNow();
        mutate(invoice, now);
        if (invoice.Version != versionBefore + 1 || invoice.Id != row.Id || invoice.CompanyId != companyId)
        {
            throw new InvalidOperationException("Fatura kararı tam olarak bir sürüm ilerletir ve faturayı değiştirmez.");
        }

        if (freshFence is not null) await freshFence(cancellationToken);
        SalesInvoiceRows.ApplyDecision(row, invoice);
        dbContext.InvoiceAttempts.Add(new InvoiceAttemptRow
        {
            CompanyId = companyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            InvoiceId = invoice.Id,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            InvoiceEntityType,
            invoice.Id.ToString("D"),
            audit.Operation,
            EntityVersionBefore: versionBefore,
            EntityVersionAfter: invoice.Version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            InvoiceAuditState(invoice),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        return new SalesInvoiceStoreResult(invoice, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    public async Task<Guid?> FindMatchedInvoiceIdAsync(string officialNo, string ettn, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(officialNo);
        ArgumentException.ThrowIfNullOrWhiteSpace(ettn);
        RequireResolvedCompany();
        var found = await dbContext.OfficialInvoiceClaims.AsNoTracking()
            .Where(match => match.OfficialInvoiceNo == officialNo || match.Ettn == ettn)
            .Select(match => (Guid?)match.InvoiceId)
            .FirstOrDefaultAsync(cancellationToken);
        return found;
    }

    public async Task<SalesInvoiceStoreResult?> MatchInvoiceAsync(SalesDraftWriteEnvelope envelope, string requestHash, Guid invoiceId,
        Func<SalesInvoice, DateTimeOffset, SalesInvoiceMatchFacts> record, SalesDraftStateAudit audit,
        CancellationToken cancellationToken = default)
    {
        RequireNoForeignReturnOrSelectedReadMutation();
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(audit);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        if (string.IsNullOrWhiteSpace(audit.EventType) || string.IsNullOrWhiteSpace(audit.Operation) || string.IsNullOrWhiteSpace(audit.Reason))
        {
            throw new ArgumentException("Resmî eşleştirmenin audit olayı tür, işlem ve gerekçe ister.", nameof(audit));
        }

        var companyId = RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var actorId = envelope.ActorId.Trim();
        var attempt = await dbContext.InvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == SalesInvoiceCommands.MatchV1 && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (attempt is not null)
        {
            return await ReplayInvoiceAttemptAsync(attempt, actorId, requestHash, cancellationToken);
        }

        if (invoiceId == Guid.Empty)
        {
            return null;
        }

        var invoice = await FindInvoiceAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return null;
        }

        var before = InvoiceAuditState(invoice);
        var version = invoice.Version;
        var now = timeProvider.GetUtcNow();
        var facts = record(invoice, now);
        if (invoice.Version != version || invoice.Id != invoiceId || invoice.CompanyId != companyId
            || !string.Equals(facts.MatchedBy, actorId, StringComparison.Ordinal) || facts.MatchedAtUtc != now)
        {
            throw new InvalidOperationException("Resmî eşleştirme faturayı değiştirmez ve aktörün adına tam bir kayıt üretir.");
        }

        dbContext.InvoiceMatches.Add(SalesInvoiceRows.ToMatchRow(companyId, invoiceId, facts, envelope.CorrelationId));
        dbContext.OfficialInvoiceClaims.Add(new OfficialInvoiceClaimRow
        {
            CompanyId = companyId, InvoiceId = invoiceId, SourceKind = "dispatch",
            OfficialInvoiceNo = facts.OfficialNo, Ettn = facts.Ettn,
        });
        dbContext.InvoiceAttempts.Add(new InvoiceAttemptRow
        {
            CompanyId = companyId,
            CommandName = SalesInvoiceCommands.MatchV1,
            IdempotencyKeyHash = keyHash,
            RequestHash = requestHash,
            ActorId = actorId,
            Outcome = AttemptOutcomeRecorded,
            InvoiceId = invoiceId,
            CorrelationId = envelope.CorrelationId.Trim(),
            RecordedAtUtc = now,
        });
        auditEvents.Enqueue(new AuditEventDraft(
            companyId,
            audit.EventType,
            InvoiceEntityType,
            invoiceId.ToString("D"),
            audit.Operation,
            EntityVersionBefore: version,
            EntityVersionAfter: version,
            AuditActorTypes.User,
            envelope.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            MatchAuditState(invoice, facts),
            audit.Reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.IdempotencyKey));
        await SaveAsync(cancellationToken);
        return new SalesInvoiceStoreResult(invoice, SalesDraftWriteOutcome.Recorded, envelope.CorrelationId.Trim());
    }

    private static string MatchAuditState(SalesInvoice invoice, SalesInvoiceMatchFacts facts) => JsonSerializer.Serialize(new
    {
        invoice.Id,
        invoice.DocumentNo,
        state = invoice.State.ToString(),
        version = invoice.Version,
        match = new
        {
            facts.OfficialNo,
            facts.Ettn,
            facts.InvoiceDate,
            facts.SourceProof,
            invoiceAmount = facts.InvoiceFunctionalAmount,
            officialAmount = facts.OfficialFunctionalAmount,
            facts.Difference,
            facts.Tolerance,
            facts.MatchedBy,
            facts.DifferenceApprovedBy,
            facts.DifferenceReason,
            // SAT-D241: the separate VAT and withholding comparison.
            invoiceVatAmount = facts.Taxes?.InvoiceVatAmount,
            officialVatAmount = facts.Taxes?.OfficialVatAmount,
            vatDifference = facts.Taxes?.VatDifference,
            invoiceWithholdingAmount = facts.Taxes?.InvoiceWithholdingAmount,
            officialWithholdingAmount = facts.Taxes?.OfficialWithholdingAmount,
            withholdingDifference = facts.Taxes?.WithholdingDifference,
        },
    }, Json);

    private static void RequireInvoiceStateCommand(string commandName)
    {
        if (commandName is not (SalesInvoiceCommands.SubmitV1 or SalesInvoiceCommands.ApproveV1 or SalesInvoiceCommands.RejectV1
            or SalesInvoiceCommands.CancelV1 or SalesInvoiceCommands.MatchV1 or SalesInvoiceCommands.FinalizeV1
            or SalesInvoiceCommands.ResendFinanceV1))
        {
            throw new ArgumentException("Yalnız onaya gönderme, onay, ret, iptal, resmî eşleştirme, kesinleştirme ve Finans yeniden gönderimi faturanın deneme kaydını taşır.", nameof(commandName));
        }
    }

    private async Task<SalesInvoiceReplay> ReadInvoiceReplayAsync(InvoiceAttemptRow attempt, CancellationToken cancellationToken)
    {
        if (attempt.Outcome == AttemptOutcomeRecorded && attempt.InvoiceId is { } invoiceId)
        {
            var stored = await FindInvoiceAsync(invoiceId, cancellationToken)
                ?? throw new InvalidOperationException("Kayıtlı deneme kaydının faturası bulunamadı.");
            return new SalesInvoiceReplay(stored, null, attempt.CorrelationId);
        }

        var refusal = attempt.RefusalJson is null ? null : JsonSerializer.Deserialize<SalesDraftTerminalRefusal>(attempt.RefusalJson, Json);
        if (attempt.Outcome != AttemptOutcomeRefused || refusal is null || refusal.Status is < 400 or > 599
            || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null)
        {
            throw new InvalidOperationException("Fatura deneme kaydı okunamadı.");
        }

        return new SalesInvoiceReplay(null, refusal, attempt.CorrelationId);
    }

    private async Task<SalesInvoiceStoreResult> ReplayInvoiceAttemptAsync(InvoiceAttemptRow attempt, string actorId, string requestHash,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(attempt.ActorId, actorId, StringComparison.Ordinal)
            || !string.Equals(attempt.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw Refused(SalesDraftStoreCodes.SameKeyPayloadMismatch,
                "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        }

        var replay = await ReadInvoiceReplayAsync(attempt, cancellationToken);
        if (replay.Invoice is null)
        {
            // ADR-011 §7: the key holds a recorded terminal refusal; the caller replays it through FindInvoiceStateReplayAsync.
            throw Refused(SalesDraftStoreCodes.ConcurrentChange, "Bu anahtar kayıtlı bir terminal reddi taşıyor; tekrar aynı reddi alır.");
        }

        return new SalesInvoiceStoreResult(replay.Invoice, SalesDraftWriteOutcome.Replayed, attempt.CorrelationId);
    }

    private static string InvoiceAuditState(SalesInvoice invoice) => JsonSerializer.Serialize(new
    {
        invoice.Id,
        invoice.DocumentNo,
        state = invoice.State.ToString(),
        version = invoice.Version,
        decision = invoice.Decision,
        invoice.Header.PartyId,
        invoice.Header.CompanyAccountId,
        invoice.Header.CurrencyId,
        invoice.Header.BusinessDate,
        rate = invoice.Header.Rate,
        payable = invoice.Totals.Payable.Amount,
        functionalPayable = invoice.FunctionalTotals?.Payable.Amount,
        lines = invoice.Lines.Select(line => new
        {
            line.LineNo,
            line.Id,
            line.Share.ShipmentId,
            line.Share.DispatchNoteId,
            line.Share.SalesOrderId,
            line.Share.SalesOrderLineId,
            line.Share.PriceBasisRevision,
            quantity = line.Share.QuantityText,
            net = line.Amounts.Net.Amount,
            vat = line.Amounts.Vat.Amount,
            withholding = line.Amounts.Withholding.Amount,
            functionalNet = line.Functional?.Amounts.Net.Amount,
            needsReview = line.Functional?.NeedsReview,
        }).ToArray(),
        instalments = invoice.Instalments.Select(item => new { item.SequenceNo, item.DueDate, amount = item.Amount.Amount }).ToArray(),
        finalization = invoice.Finalization is { } finalization
            ? new
            {
                finalization.AdmissionId,
                finalization.FinalizedVersion,
                finalization.FinalizedBy,
                financeStatus = finalization.FinanceStatus.ToString(),
                finalization.AttemptCount,
                finalization.LastOutcome,
                plan = finalization.Plan.Select(item => new { item.SequenceNo, item.DueDate, item.Amount, item.FunctionalAmount }).ToArray(),
            }
            : null,
    }, Json);
}
