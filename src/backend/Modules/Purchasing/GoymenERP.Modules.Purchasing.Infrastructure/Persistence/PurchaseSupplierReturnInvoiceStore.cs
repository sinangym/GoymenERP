using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// AG-080: the supplier return invoice records. Each command owns one serializable transaction. The shares are proven against the
/// recorded physical returns, the original invoice and the other living documents while the order lines are locked. No stock and
/// no order remainder is touched here. Every amount is <see cref="PurchaseSupplierReturnInvoiceCalculator"/>'s, never a caller's.
/// </summary>
public sealed class PurchaseSupplierReturnInvoiceStore(PurchasingDbContext dbContext, ICompanyContext companyContext,
    IAuditEventCollector auditEvents, TimeProvider timeProvider, IAuditTransactionWriterV1? auditWriter = null) : IPurchaseSupplierReturnInvoiceStoreV1
{
    private const string EntityType = "Purchasing.SupplierReturnInvoice";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PurchaseSupplierReturnInvoiceSnapshot?> FindAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        var row = await dbContext.SupplierReturnInvoices.AsNoTracking().SingleOrDefaultAsync(item => item.ReturnInvoiceId == returnInvoiceId, cancellationToken);
        return row is null ? null : Read(row, company).Capture();
    }

    public async Task<IReadOnlyList<PurchaseSupplierReturnInvoiceSnapshot>> ListAsync(Guid? originalInvoiceId,
        PurchaseSupplierReturnInvoiceStatus? status, RecordVisibilityV1 visibility, int skip, int take, CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        var query = dbContext.SupplierReturnInvoices.AsNoTracking().VisibleTo(visibility, dbContext);
        if (originalInvoiceId is { } original) query = query.Where(row => row.OriginalInvoiceId == original);
        if (status is { } wanted) query = query.Where(row => row.Status == (int)wanted);
        var rows = await query.OrderByDescending(row => row.RecordedAtUtc).ThenBy(row => row.ReturnInvoiceId).Skip(skip).Take(take)
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => Read(row, company).Capture()).ToArray();
    }

    public Task<IReadOnlyList<PurchaseSupplierReturnInvoiceCandidateV1>?> CandidatesAsync(Guid originalInvoiceId, CancellationToken cancellationToken = default) =>
        PurchaseSupplierReturnPendingReadPort.ReadCandidatesAsync(dbContext, RequireCompany(), originalInvoiceId, cancellationToken);

    public Task<IReadOnlyList<PurchaseSupplierReturnAwaitingInvoiceV1>> AwaitingAsync(RecordVisibilityV1 visibility, int skip, int take,
        CancellationToken cancellationToken = default) =>
        PurchaseSupplierReturnPendingReadPort.ReadAwaitingAsync(dbContext, RequireCompany(), visibility, skip, take, cancellationToken);

    public async Task<PurchaseSupplierReturnInvoiceWriteResultV1?> FindAttemptAsync(string command, PurchasingWriteEnvelope envelope,
        string requestHash, CancellationToken cancellationToken = default)
    {
        RequireRequest(command, envelope, requestHash);
        var company = RequireCompany();
        var key = PurchasingStore.IdempotencyKeyHash(envelope.IdempotencyKey);
        var row = await dbContext.SupplierReturnInvoiceAttempts.AsNoTracking()
            .SingleOrDefaultAsync(item => item.CommandName == command && item.IdempotencyKeyHash == key, cancellationToken);
        if (row is null) return null;
        if (row.CompanyId != company || row.ActorId != envelope.ActorId.Trim() || row.RequestHash != requestHash)
            throw Refused(PurchasingStoreCodes.SameKeyPayloadMismatch, "Aynı işlem anahtarı farklı içerik veya aktörle kullanılamaz.");
        return new(row.SnapshotJson is { } snapshot ? Snapshot(snapshot, company).Capture() : null,
            row.RefusalJson is { } refusal ? JsonSerializer.Deserialize<PurchasingTerminalRefusal>(refusal, Json)
                ?? throw new InvalidOperationException("İade faturası ret kaydı okunamadı.") : null, true, row.CorrelationId);
    }

    public Task<PurchaseSupplierReturnInvoiceWriteResultV1> CreateAsync(Guid returnInvoiceId, Guid originalInvoiceId,
        IReadOnlyList<PurchaseSupplierReturnInvoiceLineRequestV1> lines, PurchasingWriteEnvelope envelope, string requestHash,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lines);
        const string command = PurchaseSupplierReturnInvoiceCommandsV1.Create;
        return ExecuteAsync(command, envelope, requestHash, requireStillAuthorized, async (company, transaction) =>
        {
            var now = timeProvider.GetUtcNow();
            var selections = await ProveSharesAsync(company, originalInvoiceId, lines, transaction, cancellationToken);
            var original = await ReadOriginalAsync(company, originalInvoiceId, cancellationToken);
            selections = await WithHeldAmountsAsync(original, selections, cancellationToken);
            var invoice = PurchaseSupplierReturnInvoice.Draft(returnInvoiceId, original.Restore(), selections, envelope.ActorId, now);
            await RequireBillableAsync(original, invoice, cancellationToken);
            await PriceAsync(original, invoice, cancellationToken);
            var row = new PurchaseSupplierReturnInvoiceRow
            {
                CompanyId = company, ReturnInvoiceId = invoice.Id, OriginalInvoiceId = originalInvoiceId,
                SupplierPartyId = invoice.Original.SupplierPartyId, CurrencyId = invoice.Original.CurrencyId, PreparedBy = invoice.PreparedBy,
            };
            dbContext.SupplierReturnInvoices.Add(row);
            var after = Write(row, invoice, now);
            dbContext.SupplierReturnInvoiceShares.AddRange(invoice.Lines.SelectMany(line => line.Sources.Select(source =>
                new PurchaseSupplierReturnInvoiceShareRow
                {
                    CompanyId = company, ReturnInvoiceId = invoice.Id, SupplierReturnId = source.SupplierReturnId,
                    SupplierReturnLineId = source.SupplierReturnLineId, OriginalInvoiceId = originalInvoiceId,
                    OriginalInvoiceLineId = line.OriginalInvoiceLineId, GoodsAcceptanceId = source.GoodsAcceptanceId,
                    Quantity = source.Quantity, QuantityKg = source.QuantityKg,
                })));
            return Accept(company, command, envelope, requestHash, null, after, now);
        }, cancellationToken)!;
    }

    public Task<PurchaseSupplierReturnInvoiceWriteResultV1?> MutateAsync(Guid returnInvoiceId, string command, PurchasingWriteEnvelope envelope,
        string requestHash, Action<PurchaseSupplierReturnInvoice, DateTimeOffset> mutate, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        if (command is PurchaseSupplierReturnInvoiceCommandsV1.Create or PurchaseSupplierReturnInvoiceCommandsV1.Price)
            throw new ArgumentException("Hazırlama ve hesaplama komutları ayrı uygulanır.", nameof(command));
        return StepAsync(returnInvoiceId, command, envelope, requestHash, (invoice, now, _) => { mutate(invoice, now); return Task.CompletedTask; },
            requireStillAuthorized, cancellationToken);
    }

    public Task<PurchaseSupplierReturnInvoiceWriteResultV1?> RepriceAsync(Guid returnInvoiceId, long expectedVersion, PurchasingWriteEnvelope envelope,
        string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        StepAsync(returnInvoiceId, PurchaseSupplierReturnInvoiceCommandsV1.Price, envelope, requestHash, async (invoice, _, original) =>
        {
            if (invoice.Version != expectedVersion) throw new PurchasingVersionConflictException(expectedVersion, invoice.Version);
            await PriceAsync(original!, invoice, cancellationToken);
        }, requireStillAuthorized, cancellationToken);

    private Task<PurchaseSupplierReturnInvoiceWriteResultV1?> StepAsync(Guid returnInvoiceId, string command, PurchasingWriteEnvelope envelope,
        string requestHash, Func<PurchaseSupplierReturnInvoice, DateTimeOffset, PurchaseIncomingInvoiceSnapshot?, Task> step,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken) =>
        ExecuteAsync(command, envelope, requestHash, requireStillAuthorized, async (company, transaction) =>
        {
            var row = await dbContext.SupplierReturnInvoices.SingleOrDefaultAsync(item => item.ReturnInvoiceId == returnInvoiceId, cancellationToken);
            if (row is null) return null;
            var invoice = Read(row, company);
            var before = invoice.Capture();
            var now = timeProvider.GetUtcNow();
            PurchaseIncomingInvoiceSnapshot? original = null;
            if (command is PurchaseSupplierReturnInvoiceCommandsV1.Price or PurchaseSupplierReturnInvoiceCommandsV1.Approve
                or PurchaseSupplierReturnInvoiceCommandsV1.Finalize)
            {
                await LockAsync(company, invoice.Lines.SelectMany(line => line.Sources).Select(source => source.OrderLineId), transaction, cancellationToken);
                original = await ReadOriginalAsync(company, invoice.Original.InvoiceId, cancellationToken);
            }

            await step(invoice, now, original);
            // Checked after the step: a wrong version or state is the clearer answer, and nothing is saved before this point.
            if (command != PurchaseSupplierReturnInvoiceCommandsV1.Price && original is not null)
                await RequireFreshAmountsAsync(original, invoice, cancellationToken);
            if (invoice.Version != before.Version + 1 || !ValidTransition(command, before.Status, invoice.Status))
                throw new InvalidOperationException("İade faturası komutu tek bir geçerli sürüm adımı yazmalıdır.");
            var after = Write(row, invoice, now);
            if (command == PurchaseSupplierReturnInvoiceCommandsV1.Cancel)
                foreach (var share in await dbContext.SupplierReturnInvoiceShares.Where(item => item.ReturnInvoiceId == returnInvoiceId).ToArrayAsync(cancellationToken))
                    share.Released = true;
            if (command == PurchaseSupplierReturnInvoiceCommandsV1.Finalize)
            {
                var payload = PurchaseSupplierReturnInvoiceFinalizedEventV1.From(invoice);
                dbContext.OutboxMessages.Add(new()
                {
                    Id = Guid.NewGuid(), CompanyId = company, EventType = PurchaseSupplierReturnInvoiceFinalizedEventV1.EventType,
                    SchemaVersion = PurchaseSupplierReturnInvoiceFinalizedEventV1.SchemaVersion, SourceOperation = command,
                    AggregateType = EntityType, AggregateId = invoice.Id, AggregateVersion = payload.Version, Sequence = 1,
                    PayloadJson = JsonSerializer.Serialize(payload, Json), OccurredAtUtc = payload.FinalizedAtUtc,
                    CorrelationId = envelope.CorrelationId.Trim(), CausationId = envelope.CausationId, RecordedAtUtc = now,
                });
            }

            return Accept(company, command, envelope, requestHash, before, after, now);
        }, cancellationToken);

    public Task<PurchaseSupplierReturnInvoiceWriteResultV1> RecordRefusalAsync(string command, PurchasingWriteEnvelope envelope, string requestHash,
        PurchasingTerminalRefusal refusal, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        if (refusal.Status is not (409 or 422) || string.IsNullOrWhiteSpace(refusal.Code) || refusal.Errors is null)
            throw new ArgumentException("Yalnız kalıcı iş kuralı retleri kaydedilir.", nameof(refusal));
        return ExecuteAsync(command, envelope, requestHash, requireStillAuthorized, (company, _) =>
        {
            AddAttempt(company, command, envelope, requestHash, null, JsonSerializer.Serialize(refusal, Json), timeProvider.GetUtcNow());
            return Task.FromResult<PurchaseSupplierReturnInvoiceWriteResultV1?>(new(null, refusal, false, envelope.CorrelationId.Trim()));
        }, cancellationToken)!;
    }

    /// <summary>Resolves the posted shares to recorded returns and refuses more than what left or what other living documents leave open.</summary>
    private async Task<IReadOnlyList<PurchaseSupplierReturnInvoiceLineSelection>> ProveSharesAsync(Guid company, Guid originalInvoiceId,
        IReadOnlyList<PurchaseSupplierReturnInvoiceLineRequestV1> lines, IDbContextTransaction transaction, CancellationToken token)
    {
        if (originalInvoiceId == Guid.Empty || lines.Count is 0 or > PurchaseSupplierReturnInvoice.MaximumLines
            || lines.Any(line => line?.Shares is not { Count: > 0 } || line.Shares.Any(share => share is null))
            || lines.Sum(line => line.Shares.Count) > PurchaseSupplierReturnInvoice.MaximumSources) throw Mismatch("İade faturası satırları geçersiz.");
        var returnIds = lines.SelectMany(line => line.Shares).Select(share => share.SupplierReturnId).Distinct().ToArray();
        // A recorded return never changes again, so it is read before the lock that needs its order lines.
        var rows = await dbContext.SupplierReturns.AsNoTracking().Where(row => returnIds.Contains(row.ReturnId)).ToArrayAsync(token);
        var portions = await PurchaseSupplierReturnPendingReadPort.PortionsAsync(dbContext, rows, token);
        await LockAsync(company, portions.Select(portion => portion.OrderLineId), transaction, token);
        var living = await dbContext.SupplierReturnInvoiceShares.AsNoTracking()
            .Where(row => returnIds.Contains(row.SupplierReturnId) && !row.Released).ToArrayAsync(token);
        foreach (var group in lines.SelectMany(line => line.Shares).GroupBy(share => (share.SupplierReturnId, share.SupplierReturnLineId)))
        {
            var portion = portions.SingleOrDefault(item => item.SupplierReturnId == group.Key.SupplierReturnId
                && item.SupplierReturnLineId == group.Key.SupplierReturnLineId) ?? throw Mismatch("Kaydedilmiş fiziksel iade satırı bulunamadı.");
            // The recorded quantity is never overwritten; a missing one is entered with a reason that the approver sees.
            if (group.Any(share => (share.QuantityReason is null) != (portion.Quantity is not null)))
                throw Mismatch(portion.Quantity is null ? "Fiziksel iadenin alış birimindeki miktarı kayıtlı değil; miktar gerekçesiyle girilmelidir."
                    : "Fiziksel iadenin kayıtlı miktarı elle değiştirilemez.");
            // SAT-D536: the kilograms set the amount of such a line. An entered quantity that uses the line up would still take its whole
            // remainder, so for a return that recorded none it is not accepted (a quantity return may have none by design: SAT-D441).
            if (portion.Quantity is null && portion.PricedPerKilogram && !portion.IsQuantityReturn)
                throw Mismatch("Kilogramla fiyatlanan satırda girilen miktar tutarı belirleyemez; iade faturası hazırlanamaz.");
            var used = living.Where(row => row.SupplierReturnId == group.Key.SupplierReturnId && row.SupplierReturnLineId == group.Key.SupplierReturnLineId).ToArray();
            var openKg = portion.BilledKg - used.Sum(row => row.QuantityKg) - group.Sum(share => share.QuantityKg);
            // Without a recorded quantity only an upper bound may be known; what the invoice billed bounds it in any case.
            var openQuantity = (portion.Quantity ?? portion.MostQuantity) - used.Sum(row => row.Quantity) - group.Sum(share => share.Quantity);
            if (group.Any(share => share.Quantity <= 0m || share.QuantityKg <= 0m) || openKg < 0m || openQuantity < 0m
                || (openKg > 0m && openQuantity == 0m) || (portion.Quantity is not null && openKg == 0m && openQuantity != 0m))
                throw Mismatch("İade payı, geri giden maldan veya başka belgelerden kalan miktarı aşıyor.");
        }

        return lines.Select(line => new PurchaseSupplierReturnInvoiceLineSelection(line.LineId, line.LineNo, line.OriginalInvoiceLineId,
            line.Shares.Select(share =>
            {
                var portion = portions.Single(item => item.SupplierReturnId == share.SupplierReturnId && item.SupplierReturnLineId == share.SupplierReturnLineId);
                return new PurchaseSupplierReturnInvoiceSource(portion.SupplierReturnId, portion.SupplierReturnLineId, portion.GoodsAcceptanceId,
                    portion.OrderId, portion.OrderLineId, portion.InventoryMovementId, share.Quantity, share.QuantityKg, share.QuantityReason);
            }).ToArray())).ToArray();
    }

    /// <summary>What each share with an entered quantity was held at while the quantity was unknown; null, never zero, when no amount could be known.</summary>
    private async Task<IReadOnlyList<PurchaseSupplierReturnInvoiceLineSelection>> WithHeldAmountsAsync(PurchaseIncomingInvoiceSnapshot original,
        IReadOnlyList<PurchaseSupplierReturnInvoiceLineSelection> selections, CancellationToken token)
    {
        if (selections.All(line => line.Sources.All(source => source.QuantityReason is null))) return selections;
        var priors = Priors(await dbContext.SupplierReturnInvoices.AsNoTracking().Where(row => row.OriginalInvoiceId == original.Id).ToArrayAsync(token), original.CompanyId);
        var living = await dbContext.SupplierReturnInvoiceShares.AsNoTracking().Where(row => row.OriginalInvoiceId == original.Id && !row.Released).ToArrayAsync(token);
        var returnIds = selections.SelectMany(line => line.Sources).Select(source => source.SupplierReturnId).Distinct().ToArray();
        var portions = await PurchaseSupplierReturnPendingReadPort.PortionsAsync(dbContext, await dbContext.SupplierReturns.AsNoTracking()
            .Where(row => returnIds.Contains(row.ReturnId)).ToArrayAsync(token), token);
        var facts = PurchaseSupplierReturnPendingReadPort.Original(original);
        var related = await PurchaseSupplierReturnPendingReadPort.ReadInvoicesOfAsync(dbContext, original.CompanyId,
            portions.Select(portion => portion.GoodsAcceptanceId).Distinct().ToArray(), token);
        return selections.Select(line => line with { Sources = line.Sources.Select(source =>
        {
            if (source.QuantityReason is null) return source;
            var portion = portions.Single(item => item.SupplierReturnId == source.SupplierReturnId && item.SupplierReturnLineId == source.SupplierReturnLineId);
            if (portion.BilledBy(original) is not { } match || match.InvoiceLineId != line.OriginalInvoiceLineId) throw Mismatch("Geri giden mal bu faturada faturalanmamış.");
            var left = match.Quantity - living.Where(row => row.GoodsAcceptanceId == source.GoodsAcceptanceId).Sum(row => row.Quantity);
            if (left <= 0m) throw Mismatch("İade payı, faturalanan kabul payını aşıyor.");
            var held = PurchaseSupplierReturnInvoiceCalculator.Price(original.Lines.Single(item => item.Id == line.OriginalInvoiceLineId), facts,
                priors[line.OriginalInvoiceLineId].ToArray(),
                [portion.Share(original, related, Math.Min(portion.MostQuantity is > 0m and var most ? most : left, left), source.QuantityKg)]);
            return source with { PayableBeforeEntry = held.HoldPayable };
        }).ToArray() }).ToArray();
    }

    /// <summary>A recorded quantity always wins over an entered one: when they differ the document stops and says so.</summary>
    private static void RequireEnteredQuantities(PurchaseSupplierReturnInvoice invoice, IReadOnlyList<PurchaseSupplierReturnPortion> portions)
    {
        foreach (var source in invoice.Lines.SelectMany(line => line.Sources).Where(source => source.QuantityReason is not null))
        {
            var portion = portions.Single(item => item.SupplierReturnId == source.SupplierReturnId && item.SupplierReturnLineId == source.SupplierReturnLineId);
            if (portion.Quantity is { } recorded && (recorded != source.Quantity || portion.BilledKg != source.QuantityKg))
                throw new PurchasingRuleException(PurchaseSupplierReturnInvoice.EnteredQuantityDiffers,
                    "İadenin sonradan kaydedilen miktarı elle girilenden farklı; belge iptal edilip kayıtlı miktarla yeniden hazırlanmalıdır.");
        }
    }

    private async Task LockAsync(Guid company, IEnumerable<Guid> orderLines, IDbContextTransaction transaction, CancellationToken token)
    {
        try
        {
            await PurchaseLineSerializationLock.Bind(dbContext.Database.GetDbConnection(), transaction.GetDbTransaction(), company)
                .AcquireAllAsync(orderLines.Distinct(), token);
        }
        catch (PurchaseLineBusyException exception)
        { throw Refused(PurchasingStoreCodes.LineBusy, "Sipariş satırı başka bir işlem tarafından kilitli; hiçbir şey kaydedilmedi.", exception); }
    }

    private async Task<PurchaseIncomingInvoiceSnapshot> ReadOriginalAsync(Guid company, Guid invoiceId, CancellationToken token) =>
        (await PurchaseSupplierReturnPendingReadPort.ReadInvoicesAsync(dbContext, company, [invoiceId], token)).GetValueOrDefault(invoiceId)
            ?? throw Mismatch("Orijinal alış faturası bulunamadı.");

    private async Task PriceAsync(PurchaseIncomingInvoiceSnapshot original, PurchaseSupplierReturnInvoice invoice, CancellationToken token)
    {
        var lines = await CalculateAsync(original, invoice, token);
        // The calculator names the original line; the document holds its own line for review.
        var review = lines.SelectMany(line => line.Priced.Calculated.Review.Select(item => item with { LineId = line.Line.Id })).ToList();
        if (review.Count != 0) invoice.HoldForReview(invoice.Version, review);
        else invoice.SetAmounts(invoice.Version, lines.Select(line => new PurchaseSupplierReturnInvoiceLineAmounts(line.Line.Id,
            line.Priced.Basis, line.Priced.Calculated.Amounts, line.Priced.Calculated.FunctionalAmounts)));
    }

    /// <summary>Another document may have been approved or cancelled since the pricing: stale kuruş never becomes final.</summary>
    private async Task RequireFreshAmountsAsync(PurchaseIncomingInvoiceSnapshot original, PurchaseSupplierReturnInvoice invoice, CancellationToken token)
    {
        var lines = await CalculateAsync(original, invoice, token);
        if (lines.Any(line => line.Priced.Calculated.Review.Count != 0 || invoice.LineAmounts!.Single(item => item.LineId == line.Line.Id) is var stored
            && (stored.PriceBasis != line.Priced.Basis || stored.Amounts != line.Priced.Calculated.Amounts
                || stored.FunctionalAmounts != line.Priced.Calculated.FunctionalAmounts)))
            throw new PurchasingRuleException(PurchaseSupplierReturnInvoice.AmountsStale, "Aynı satırın başka bir iadesi değişti; tutarlar yeniden hesaplanmalıdır.");
    }

    private async Task<(PurchaseSupplierReturnInvoiceLine Line, PurchaseSupplierReturnPricedLine Priced)[]> CalculateAsync(
        PurchaseIncomingInvoiceSnapshot original, PurchaseSupplierReturnInvoice invoice, CancellationToken token)
    {
        var rows = await dbContext.SupplierReturnInvoices.AsNoTracking().Where(row => row.OriginalInvoiceId == original.Id
            && row.ReturnInvoiceId != invoice.Id).ToArrayAsync(token);
        var priors = Priors(rows, original.CompanyId);
        var returnIds = invoice.Lines.SelectMany(line => line.Sources).Select(source => source.SupplierReturnId).Distinct().ToArray();
        var portions = await PurchaseSupplierReturnPendingReadPort.PortionsAsync(dbContext, await dbContext.SupplierReturns.AsNoTracking()
            .Where(row => returnIds.Contains(row.ReturnId)).ToArrayAsync(token), token);
        RequireEnteredQuantities(invoice, portions);
        var related = await PurchaseSupplierReturnPendingReadPort.ReadInvoicesOfAsync(dbContext, original.CompanyId,
            portions.Select(portion => portion.GoodsAcceptanceId).Distinct().ToArray(), token);
        return invoice.Lines.Select(line => (line, PurchaseSupplierReturnInvoiceCalculator.Price(
            original.Lines.Single(item => item.Id == line.OriginalInvoiceLineId), invoice.Original, priors[line.OriginalInvoiceLineId].ToArray(),
            line.Sources.Select(source =>
            {
                var portion = portions.Single(item => item.SupplierReturnId == source.SupplierReturnId && item.SupplierReturnLineId == source.SupplierReturnLineId);
                return portion.Share(original, related, source.Quantity, source.QuantityKg);
            }).ToArray()))).ToArray();
    }

    /// <summary>The approved and final documents of one original invoice, by original line. Drafts and cancelled ones do not count.</summary>
    internal static ILookup<Guid, PurchaseSupplierReturnInvoicePrior> Priors(IEnumerable<PurchaseSupplierReturnInvoiceRow> rows, Guid company) =>
        rows.Where(row => row.Status is (int)PurchaseSupplierReturnInvoiceStatus.Approved or (int)PurchaseSupplierReturnInvoiceStatus.FinancePending
                or (int)PurchaseSupplierReturnInvoiceStatus.FinanceAccepted)
            .Select(row => Read(row, company))
            .SelectMany(document => document.Lines.Zip(document.LineAmounts!))
            .ToLookup(pair => pair.First.OriginalInvoiceLineId,
                pair => new PurchaseSupplierReturnInvoicePrior(pair.First.Quantity, pair.Second.Amounts, pair.Second.FunctionalAmounts));

    /// <summary>The original invoice really billed the returned goods, and no more of its share is returned than it billed.</summary>
    private async Task RequireBillableAsync(PurchaseIncomingInvoiceSnapshot original, PurchaseSupplierReturnInvoice invoice, CancellationToken token)
    {
        var sources = invoice.Lines.SelectMany(line => line.Sources).ToArray();
        var returnIds = sources.Select(source => source.SupplierReturnId).Distinct().ToArray();
        var rows = await dbContext.SupplierReturns.AsNoTracking().Where(row => returnIds.Contains(row.ReturnId)).ToArrayAsync(token);
        var portions = await PurchaseSupplierReturnPendingReadPort.PortionsAsync(dbContext, rows, token);
        var living = await dbContext.SupplierReturnInvoiceShares.AsNoTracking()
            .Where(row => row.OriginalInvoiceId == original.Id && !row.Released).ToArrayAsync(token);
        foreach (var group in sources.GroupBy(source => source.GoodsAcceptanceId))
        {
            var matches = group.Select(source => portions.Single(portion => portion.SupplierReturnId == source.SupplierReturnId
                && portion.SupplierReturnLineId == source.SupplierReturnLineId).BilledBy(original)).ToArray();
            if (matches.Any(match => match is null)) throw Mismatch("Geri giden mal bu faturada faturalanmamış.");
            if (group.Sum(source => source.Quantity) + living.Where(row => row.GoodsAcceptanceId == group.Key).Sum(row => row.Quantity) > matches[0]!.Quantity)
                throw Mismatch("İade payı, faturalanan kabul payını aşıyor.");
        }
    }

    private async Task<PurchaseSupplierReturnInvoiceWriteResultV1?> ExecuteAsync(string command, PurchasingWriteEnvelope envelope, string requestHash,
        Func<CancellationToken, Task> requireStillAuthorized, Func<Guid, IDbContextTransaction, Task<PurchaseSupplierReturnInvoiceWriteResultV1?>> write,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(requireStillAuthorized);
        RequireRequest(command, envelope, requestHash);
        if (!dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || dbContext.ChangeTracker.HasChanges()
            || auditWriter?.HasPendingDrafts == true)
            throw new InvalidOperationException("İade faturası komutu kendi temiz işlemini gerektirir.");
        try
        {
            await requireStillAuthorized(token);
            if (await FindAttemptAsync(command, envelope, requestHash, token) is { } replay)
            {
                await requireStillAuthorized(token);
                return replay;
            }

            var company = RequireCompany();
            await using var owned = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            var result = await write(company, owned);
            if (result is null) return null;
            await requireStillAuthorized(token);
            await dbContext.SaveChangesAsync(token);
            // A permission revoked while SQL saved is still a refusal: the owned transaction rolls everything back.
            await requireStillAuthorized(token);
            if (RequireCompany() != company) throw Refused(PurchasingStoreCodes.CompanyContextMismatch, "Aktif şirket işlem sırasında değişti.");
            await owned.CommitAsync(token);
            return result;
        }
        catch (Exception failure) when (failure is DbUpdateConcurrencyException || PurchasingStore.MixedDeadlock(failure)
            || failure is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } })
        {
            dbContext.ChangeTracker.Clear();
            throw Refused(PurchasingStoreCodes.ConcurrentChange, "İade faturası veya iade payı başka bir işlemle yarıştı; hiçbir şey kaydedilmedi.", failure);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        finally { auditWriter?.DiscardPending(); } // A failed command must not leave its audit draft to the next save.
    }

    private static PurchaseSupplierReturnInvoiceSnapshot Write(PurchaseSupplierReturnInvoiceRow row, PurchaseSupplierReturnInvoice invoice, DateTimeOffset now)
    {
        var snapshot = invoice.Capture();
        row.Status = (int)invoice.Status;
        row.Version = invoice.Version;
        row.PayableAmount = invoice.Amounts?.Payable;
        row.ApprovedBy = invoice.ApprovedBy;
        row.OfficialDocumentNo = invoice.Official?.DocumentNo;
        row.Ettn = invoice.Official?.Ettn;
        row.SnapshotJson = JsonSerializer.Serialize(snapshot, Json);
        row.RecordedAtUtc = now;
        return snapshot;
    }

    private PurchaseSupplierReturnInvoiceWriteResultV1 Accept(Guid company, string command, PurchasingWriteEnvelope envelope, string requestHash,
        PurchaseSupplierReturnInvoiceSnapshot? before, PurchaseSupplierReturnInvoiceSnapshot after, DateTimeOffset now)
    {
        var json = JsonSerializer.Serialize(after, Json);
        AddAttempt(company, command, envelope, requestHash, json, null, now);
        auditEvents.Enqueue(new AuditEventDraft(company, command.Replace(".v1", ".recorded.v1", StringComparison.Ordinal), EntityType,
            after.Id.ToString("D"), command, before?.Version, after.Version, AuditActorTypes.User, envelope.ActorId, envelope.PermissionCode,
            envelope.RoleCodes, before is null ? "{}" : JsonSerializer.Serialize(before, Json), json,
            after.CancellationReason ?? (command == PurchaseSupplierReturnInvoiceCommandsV1.RecordDifference ? after.Differences![^1].Reason : null) ?? "Tedarikçi iade faturası işlem geçmişi", ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey));
        return new(after, null, false, envelope.CorrelationId.Trim());
    }

    private void AddAttempt(Guid company, string command, PurchasingWriteEnvelope envelope, string requestHash, string? snapshotJson,
        string? refusalJson, DateTimeOffset now) => dbContext.SupplierReturnInvoiceAttempts.Add(new()
        {
            CompanyId = company, CommandName = command, IdempotencyKeyHash = PurchasingStore.IdempotencyKeyHash(envelope.IdempotencyKey),
            RequestHash = requestHash, ActorId = envelope.ActorId.Trim(), CorrelationId = envelope.CorrelationId.Trim(),
            SnapshotJson = snapshotJson, RefusalJson = refusalJson, RecordedAtUtc = now,
        });

    internal static PurchaseSupplierReturnInvoice Read(PurchaseSupplierReturnInvoiceRow row, Guid company)
    {
        var invoice = Snapshot(row.SnapshotJson, company);
        if (row.CompanyId != company || invoice.Id != row.ReturnInvoiceId || invoice.Version != row.Version || (int)invoice.Status != row.Status
            || invoice.Original.InvoiceId != row.OriginalInvoiceId || invoice.PreparedBy != row.PreparedBy || invoice.ApprovedBy != row.ApprovedBy
            || invoice.Amounts?.Payable != row.PayableAmount || invoice.Official?.DocumentNo != row.OfficialDocumentNo)
            throw new InvalidOperationException("İade faturası kaydı ve geçmişi uyuşmuyor.");
        return invoice;
    }

    private static PurchaseSupplierReturnInvoice Snapshot(string json, Guid company)
    {
        var invoice = PurchaseSupplierReturnInvoice.Restore(JsonSerializer.Deserialize<PurchaseSupplierReturnInvoiceSnapshot>(json, Json)
            ?? throw new InvalidOperationException("İade faturası okunamadı."));
        return invoice.CompanyId == company ? invoice : throw new InvalidOperationException("İade faturası başka bir şirkete ait.");
    }

    private static bool ValidTransition(string command, PurchaseSupplierReturnInvoiceStatus before, PurchaseSupplierReturnInvoiceStatus after) => command switch
    {
        PurchaseSupplierReturnInvoiceCommandsV1.Price => before == PurchaseSupplierReturnInvoiceStatus.Draft && after == before,
        PurchaseSupplierReturnInvoiceCommandsV1.RefuseInstallments or PurchaseSupplierReturnInvoiceCommandsV1.ChooseInstallments =>
            before == PurchaseSupplierReturnInvoiceStatus.FinancePending && after == before,
        PurchaseSupplierReturnInvoiceCommandsV1.RecordDifference => before == PurchaseSupplierReturnInvoiceStatus.Approved && after == before,
        PurchaseSupplierReturnInvoiceCommandsV1.Approve => after == PurchaseSupplierReturnInvoiceStatus.Approved,
        PurchaseSupplierReturnInvoiceCommandsV1.Finalize => after == PurchaseSupplierReturnInvoiceStatus.FinancePending,
        PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance => after == PurchaseSupplierReturnInvoiceStatus.FinanceAccepted,
        PurchaseSupplierReturnInvoiceCommandsV1.Cancel => after == PurchaseSupplierReturnInvoiceStatus.Cancelled,
        _ => false,
    };

    private Guid RequireCompany() => companyContext.IsResolved && companyContext.CompanyId != Guid.Empty ? companyContext.CompanyId
        : throw Refused(PurchasingStoreCodes.CompanyContextMismatch, "Aktif şirket bağlamı olmadan iade faturası işlenmez.");

    private static void RequireRequest(string command, PurchasingWriteEnvelope envelope, string requestHash)
    {
        if (!PurchaseSupplierReturnInvoiceCommandsV1.IsKnown(command)) throw new ArgumentException("Bilinmeyen iade faturası komutu.", nameof(command));
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(envelope.ActorId) || envelope.ActorId.Trim().Length > 128 || string.IsNullOrWhiteSpace(envelope.PermissionCode)
            || string.IsNullOrWhiteSpace(envelope.CorrelationId) || envelope.CorrelationId.Trim().Length > 128 || envelope.RoleCodes is null
            || string.IsNullOrWhiteSpace(envelope.SourceChannel) || string.IsNullOrWhiteSpace(envelope.IdempotencyKey)
            || envelope.IdempotencyKey != envelope.IdempotencyKey.Trim() || envelope.IdempotencyKey.Length > 200)
            throw new ArgumentException("İade faturası yazması aktör, izin, correlation, idempotency ve kanal bilgisi ister.", nameof(envelope));
        if (requestHash is not { Length: 64 } || !requestHash.All(Uri.IsHexDigit))
            throw new ArgumentException("İstek özeti 64 onaltılık karakter olmalıdır.", nameof(requestHash));
    }

    private static PurchasingRuleException Mismatch(string message) => new(PurchaseSupplierReturnInvoice.SourceMismatch, message);
    private static PurchasingStoreException Refused(string code, string message, Exception? inner = null) => new(code, message, inner);
}
