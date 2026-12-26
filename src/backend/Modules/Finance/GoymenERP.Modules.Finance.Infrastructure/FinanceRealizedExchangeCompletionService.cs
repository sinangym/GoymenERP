using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-C (SINAN-CEVAP 2026-12-09 "Eşleşsin, kur gelince tamamlansın"): completes the pending realized exchange differences
/// of one settlement day at that same day's TCMB forex selling rate, by an explicit command (the trigger is a person or a
/// job calling it after the day's rate is in the Settings record; nothing completes on its own). Each pending fact is
/// completed at most once, by its own immutable completing fact; a fact whose allocation was released is not completed (the
/// filtered unique ReversesId index lets only one of a racing release and completion commit).
/// Behind the allocation write authority, measured before the reads and again before the one save; Idempotency-Key replay
/// from an immutable command receipt; one audit event per completing command. No money moves.
/// </summary>
public sealed class FinanceRealizedExchangeCompletionService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider,
    IFinanceTryRateSourceV1? tryRates = null) : IFinanceRealizedExchangeCompletionServiceV1
{
    internal const string CommandName = "finance.realized-exchange.complete.v1";
    private const int IdentityMaximumLength = 128;
    private const string EntityType = "Finance.RealizedExchangeDifference";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    /// <summary>
    /// The recorded facts of a settlement day that still wait for that day's rate; the completing command and the rate day's open
    /// amount (<see cref="FinanceRateDayOpenAmountSource"/>) read the same rows.
    /// </summary>
    internal static IQueryable<FinanceRealizedExchangeDifferenceRow> PendingOf(FinanceDbContext dbContext, DateOnly day)
    {
        var pendingState = FinanceRealizedExchangeDifferenceStates.RateUnavailable;
        var recorded = FinanceRealizedExchangeDifferenceEvents.Recorded;
        var active = FinanceAllocationStatuses.Active;
        var receiptSource = FinanceRealizedExchangeDifferenceSources.ReceiptAllocation;
        var paymentSource = FinanceRealizedExchangeDifferenceSources.PaymentAllocation;
        var offsetReceivable = FinanceRealizedExchangeDifferenceSources.OffsetReceivable;
        var offsetPayable = FinanceRealizedExchangeDifferenceSources.OffsetPayable;
        var approvedOffset = FinancePartyOffsetStatuses.Approved;
        var endorsementSource = FinanceRealizedExchangeDifferenceSources.EndorsementAllocation;
        var cardSource = FinanceRealizedExchangeDifferenceSources.CompanyCardPayable;
        var cardRecorded = FinanceCompanyCardStates.SpendRecorded;
        // Pending, never superseded, and its allocation still active (a release, by the allocation command or by an invoice
        // cancellation, reverses the fact instead).
        return dbContext.RealizedExchangeDifferences.AsNoTracking()
            .Where(x => x.SettlementDay == day && x.EventKind == recorded && x.State == pendingState
                && !dbContext.RealizedExchangeDifferences.Any(other => other.CompanyId == x.CompanyId
                    && other.SourceKind == x.SourceKind && other.AllocationId == x.AllocationId
                    && other.EventKind != recorded)
                && ((x.SourceKind == receiptSource
                        && dbContext.Allocations.Any(a => a.Id == x.AllocationId && a.Status == active))
                    || (x.SourceKind == paymentSource
                        && dbContext.PaymentAllocations.Any(a => a.Id == x.AllocationId && a.Status == active))
                    // FX-F1b: an approved offset's leg (FX-F3: an approved reversal writes the Reversed fact, excluded above).
                    || ((x.SourceKind == offsetReceivable || x.SourceKind == offsetPayable)
                        && dbContext.PartyOffsets.Any(o => o.Id == x.AllocationId && o.Status == approvedOffset))
                    // P2-f1d (FNS-D170): an endorsement allocation's pending fact, while that allocation is active.
                    || (x.SourceKind == endorsementSource
                        && dbContext.CustomerInstrumentAllocations.Any(a => a.Id == x.AllocationId && a.Status == active))
                    // KK-1c: a card-closed foreign payable's pending fact, while its card spend is recorded (a cancellation
                    // reverses the fact instead).
                    || (x.SourceKind == cardSource
                        && dbContext.CompanyCardSpends.Any(s => s.Id == x.AllocationId && s.Status == cardRecorded))));
    }

    public async Task<RealizedExchangeCompletionResultV1> CompleteAsync(FinanceContext context, CommandMetadata metadata,
        CompleteRealizedExchangeDifferencesRequestV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (await FenceAsync(context, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        if (string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || !string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
            || metadata.IdempotencyKey.Length > IdentityMaximumLength
            || context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, new ValidationIssue("request", "identity_required"));
        }

        var payloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            CommandName + "|" + JsonSerializer.Serialize(request, Json)))).ToLowerInvariant();
        if (await PriorAsync(context, metadata, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        // The completion reads a rate of a day that has begun; a future day has no published rate to wait for.
        if (request.SettlementDay == default
            || !FinanceBusinessDay.TryToday(timeProvider, out var today) || request.SettlementDay > today)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                new ValidationIssue("settlementDay", RealizedExchangeCompletionRules.FutureDayCode));
        }

        if (tryRates is null)
        {
            return Refused(context, CommandOutcome.Unavailable,
                new ValidationIssue("rate", "finance_realized_exchange_rate_source_unavailable"));
        }

        var day = request.SettlementDay;
        var pendingQuery = PendingOf(dbContext, day);
        var pendingCount = await pendingQuery.CountAsync(cancellationToken);
        var batch = await pendingQuery.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(RealizedExchangeCompletionRules.MaximumPerCommand)
            .ToListAsync(cancellationToken);
        var itemIds = batch.Select(x => x.OpenItemId).Distinct().ToList();
        var directions = await dbContext.OpenItems.AsNoTracking().Where(x => itemIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Direction, cancellationToken);
        var rates = new Dictionary<Guid, decimal?>();
        foreach (var currency in batch.Select(x => x.CurrencyId).Distinct())
        {
            rates[currency] = await FinanceRealizedExchangeDifferences.RateAsync(tryRates, day, currency, cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        var completed = 0;
        foreach (var fact in batch)
        {
            if (!directions.TryGetValue(fact.OpenItemId, out var direction))
            {
                dbContext.ChangeTracker.Clear();
                return Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("openItem", "finance_realized_exchange_open_item_unavailable"));
            }

            if (FinanceRealizedExchangeDifferences.Complete(fact, direction, rates[fact.CurrencyId], context.ActorId, now)
                is { } completing)
            {
                dbContext.RealizedExchangeDifferences.Add(completing);
                completed++;
            }
        }

        var result = new RealizedExchangeCompletionResultV1(CommandOutcome.Succeeded, day, completed,
            pendingCount - completed, false, context.CorrelationId, []);
        dbContext.RealizedExchangeCompletionCommands.Add(new FinanceRealizedExchangeCompletionCommandRow
        {
            CompanyId = context.CompanyId,
            KeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            PayloadHash = payloadHash,
            ActorId = context.ActorId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

        if (await FenceAsync(context, cancellationToken) is { } revoked)
        {
            dbContext.ChangeTracker.Clear();
            return revoked;
        }

        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, "finance.realized-exchange.completed.v1", EntityType,
            day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), "Complete",
            null, null, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes,
            "{}", JsonSerializer.Serialize(new { settlementDay = day, completed, stillPending = pendingCount - completed }, Json),
            "Pending realized exchange differences completed at the settlement day's rate; no money event created",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent completion of the same facts (unique completing fact) or the same key: the stored answer, or a
            // conflict; nothing of this command was saved.
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, new ValidationIssue("request", "concurrent_change"));
        }

        return result;
    }

    private async Task<RealizedExchangeCompletionResultV1?> PriorAsync(FinanceContext context, CommandMetadata metadata,
        string payloadHash, CancellationToken cancellationToken)
    {
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.RealizedExchangeCompletionCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.KeyHash == keyHash, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<RealizedExchangeCompletionResultV1>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored realized exchange completion result cannot be read.");
        return stored with { IsReplay = true };
    }

    private async Task<RealizedExchangeCompletionResultV1?> FenceAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        var decision = await permissions.CheckAsync(context, FinanceAction.WriteAllocation, null, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    new ValidationIssue("permission", "finance_permission_mapping_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static RealizedExchangeCompletionResultV1 Refused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new RealizedExchangeCompletionResultV1(outcome, null, 0, 0, false, context.CorrelationId, issues);
}
