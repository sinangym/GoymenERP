using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>F-03 atomic source-to-open-item allocation and explicit release.</summary>
public sealed class FinanceAllocationService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider,
    IFinanceTryRateSourceV1? tryRates = null) : IFinanceAllocationService
{
    internal const string CreateCommandName = "finance.allocation.create.v1";
    internal const string ReleaseCommandName = "finance.allocation.release.v1";
    private const int IdentityMaximumLength = 128;
    private const string EntityType = "Finance.Allocation";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceAllocationCommandResult> CreateAsync(
        FinanceContext context,
        CommandMetadata metadata,
        CreateFinanceAllocationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        // FNS-D263: on an account with a supplier advance, or for a marked refund, what the receipt may still give is measured
        // under the account's lock, so two allocations never use the money under review between them. Every other receipt
        // keeps its one optimistic save.
        if (dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null && SameContext(context)
            && await dbContext.ReceiptDrafts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.SourceId,
                cancellationToken) is { } receipt
            && await FinanceAdvanceRefundsV1.NeedsMeasureAsync(dbContext, receipt, cancellationToken))
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            if (!await FinancePassivePartyGate.LockAccountAsync(dbContext, context.CompanyId, receipt.CompanyAccountId,
                    receipt.CurrencyId, cancellationToken))
                return Refused(context, CommandOutcome.Unavailable, Issue("sourceId", FinancePassivePartyGate.UnavailableCode));
            var result = await CreateCoreAsync(context, metadata, request, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        return await CreateCoreAsync(context, metadata, request, cancellationToken);
    }

    private async Task<FinanceAllocationCommandResult> CreateCoreAsync(
        FinanceContext context,
        CommandMetadata metadata,
        CreateFinanceAllocationRequest request,
        CancellationToken cancellationToken)
    {
        if (await StartAsync(context, metadata, request.AllocationId, cancellationToken) is { } refused)
        {
            return refused;
        }
        var payloadHash = PayloadHash(CreateCommandName, request);
        if (await PriorAsync(context, metadata, CreateCommandName, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }
        var normalizedRequest = Normalize(request);

        var source = await dbContext.ReceiptDrafts.SingleOrDefaultAsync(row => row.Id == request.SourceId,
            cancellationToken);
        var openItem = await dbContext.OpenItems.SingleOrDefaultAsync(row => row.Id == request.OpenItemId,
            cancellationToken);
        var sourceState = await dbContext.SourceAllocationStates.SingleOrDefaultAsync(
            row => row.SourceId == request.SourceId, cancellationToken);
        if (source is null || openItem is null)
        {
            var refusal = Refused(context, CommandOutcome.ValidationFailed,
                Issue(source is null ? "sourceId" : "openItemId", "finance_allocation_reference_not_found"));
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash,
                source?.Id, null, request.AllocationId, refusal, cancellationToken);
        }
        if (await dbContext.ReversalProposals.AsNoTracking().AnyAsync(
                row => (row.OriginalSourceId == source.Id || row.ReversalSourceId == source.Id) && row.Status == ReversalProposalStatuses.Approved,
                cancellationToken)
            // E-35 / FNS-D211: a rejected cash receipt is reversed by its rejection.
            || await dbContext.ReceiptRejections.AsNoTracking().AnyAsync(
                row => row.OriginalSourceId == source.Id || row.ReversalSourceId == source.Id, cancellationToken))
        {
            var refusal = Refused(context, CommandOutcome.ValidationFailed,
                Issue("sourceId", "finance_source_already_reversed"));
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash,
                source.Id, null, request.AllocationId, refusal, cancellationToken);
        }
        // #1292 review B v2 P3-2: one allocation id per receivable item across the receipt and endorsement allocation
        // tables (the dated open-item read proves an item's allocations together); an id an endorsement allocation already
        // holds is refused, never merged. Payment allocations close payable items only, so they never share an item.
        // A cross-table unique index is not possible; the check-then-insert race is closed where it matters by the open
        // item's version token: two allocations of the same item (receipt or endorsement) both bump it, so the second
        // save is a concurrent_change. Two allocations of different items with one id never meet in a dated item read.
        if (await dbContext.CustomerInstrumentAllocations.AsNoTracking().AnyAsync(
                row => row.Id == request.AllocationId, cancellationToken))
        {
            var refusal = Refused(context, CommandOutcome.ValidationFailed,
                Issue("allocationId", CustomerInstrumentAllocationService.IdInUseCode));
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash,
                source.Id, null, request.AllocationId, refusal, cancellationToken);
        }

        FinanceAllocationMutation mutation;
        FinanceCrossCurrencyPlan? crossCurrency = null;
        try
        {
            var sourcePositions = await FinancePartyBalanceAssignment.ReadAsync(dbContext, FinanceBalanceAssignmentKinds.Receipt,
                source.Id, source.PartyId, source.CompanyAccountId, source.CurrencyId,
                sourceState?.UnallocatedAmountText ?? source.AmountText, true, cancellationToken);
            var itemPositions = await FinancePartyBalanceAssignment.ReadAsync(dbContext, FinanceBalanceAssignmentKinds.OpenItem,
                openItem.Id, openItem.PartyId, openItem.CompanyAccountId, openItem.CurrencyId,
                openItem.OutstandingAmountText, true, cancellationToken);
            var sourceOwner = sourcePositions.Select(request.AllocationPartyId, request.AllocationAccountId);
            var itemOwner = itemPositions.Select(request.AllocationPartyId, request.AllocationAccountId);
            // Refusals that need neither a rate nor an amount come first, with their own codes.
            FinanceAllocationPolicy.Preflight(source, openItem, sourceState, normalizedRequest,
                sourceOwner.CompanyAccountId, itemOwner.CompanyAccountId);
            // FX-D (FNS-D159): a TRY / foreign pair is converted at the source day's rate; the same currency is not. A
            // foreign source closes a TRY item within the rounding rule of what this beneficiary can still reach.
            crossCurrency = await FinanceCrossCurrencyAllocation.PlanAsync(tryRates, source.CurrencyId, openItem.CurrencyId,
                request.AmountCurrencyId, normalizedRequest.Amount, source.OccurredOn, itemOwner.AvailableAmount, cancellationToken);
            // Preserve the source/open-item refusal contract before checking narrower beneficiary capacity.
            // This policy is pure; both owner positions are still checked before any balance is spent.
            mutation = FinanceAllocationPolicy.Create(source, openItem, sourceState, normalizedRequest,
                sourceOwner.CompanyAccountId, itemOwner.CompanyAccountId, crossCurrency);
            var sourceAmount = crossCurrency?.SourceAmount ?? normalizedRequest.Amount;
            var itemAmount = crossCurrency?.ItemAmount ?? normalizedRequest.Amount;
            FinanceAllocationPositions.RequireAvailable(sourceOwner, sourceAmount);
            FinanceAllocationPositions.RequireAvailable(itemOwner, itemAmount);
            // FNS-D263: a marked advance refund closes no customer invoice; money that may be one waits for review.
            if (await FinanceAdvanceRefundsV1.NeedsMeasureAsync(dbContext, source, cancellationToken))
                await FinanceAdvanceRefundsV1.RequireFreeAsync(dbContext, source,
                    sourceState?.UnallocatedAmountText ?? source.AmountText, sourceAmount, cancellationToken);
            sourcePositions.Spend(sourceOwner, sourceAmount);
            itemPositions.Spend(itemOwner, itemAmount);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash,
                source.Id, null, request.AllocationId, PolicyRefusal(context, exception), cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        if (sourceState is null)
        {
            sourceState = new FinanceSourceAllocationStateRow
            {
                CompanyId = context.CompanyId,
                SourceId = source.Id,
                CurrencyId = source.CurrencyId,
                OriginalAmountText = source.AmountText,
                UnallocatedAmountText = mutation.SourceUnallocated,
                Version = 1,
                UpdatedBy = context.ActorId,
                UpdatedAtUtc = now,
            };
            dbContext.SourceAllocationStates.Add(sourceState);
        }
        else
        {
            sourceState.UnallocatedAmountText = mutation.SourceUnallocated;
            sourceState.Version = checked(sourceState.Version + 1);
            sourceState.UpdatedBy = context.ActorId;
            sourceState.UpdatedAtUtc = now;
        }
        openItem.OutstandingAmountText = mutation.OpenItemOutstanding;
        openItem.Status = mutation.OpenItemStatus;
        openItem.Version = checked(openItem.Version + 1);
        openItem.UpdatedBy = context.ActorId;
        openItem.UpdatedAtUtc = now;

        var allocation = new FinanceAllocationRow
        {
            Id = request.AllocationId,
            CompanyId = context.CompanyId,
            SourceId = source.Id,
            OpenItemId = openItem.Id,
            CurrencyId = source.CurrencyId,
            AmountText = crossCurrency?.SourceAmount ?? normalizedRequest.Amount,
            ItemCurrencyId = crossCurrency?.ItemCurrencyId,
            ItemAmountText = crossCurrency?.ItemAmount,
            ExchangeRateText = crossCurrency?.ExchangeRate,
            RateDay = crossCurrency?.RateDay,
            AllocationPartyId = request.AllocationPartyId,
            AllocationAccountId = request.AllocationAccountId,
            Reason = normalizedRequest.Reason,
            Status = FinanceAllocationStatuses.Active,
            Version = 1,
            CreatedBy = context.ActorId,
            CreatedAtUtc = now,
            EconomicDate = request.EconomicDate,
        };
        dbContext.Allocations.Add(allocation);
        // FNS-D150: the receipt's customer advance bound to this invoice item — its part leaves the advance (applied event).
        try
        {
            await FinanceAdvanceAllocationOutboxV1.ReceiptAppliedAsync(dbContext, context, source, allocation, openItem, now,
                cancellationToken);
        }
        catch (FinanceAdvanceAmountUnreadableException)
        {
            dbContext.ChangeTracker.Clear();
            return Refused(context, CommandOutcome.Unavailable, Issue("sourceId", FinanceAdvanceAmountUnreadableException.Code));
        }
        // FX-C (FNS-D158): the TL measurement of a foreign settlement rides the same SaveChanges; no money moves.
        if (await FinanceRealizedExchangeDifferences.RecordAsync(tryRates,
                FinanceRealizedExchangeDifferenceSources.ReceiptAllocation, context.CompanyId, allocation.Id, openItem,
                request.AllocationPartyId ?? openItem.PartyId, request.AllocationAccountId ?? openItem.CompanyAccountId,
                FinanceAllocationSides.ItemAmount(allocation), source.OccurredOn, request.EconomicDate, context.ActorId, now,
                cancellationToken) is { } difference)
        {
            dbContext.RealizedExchangeDifferences.Add(difference);
        }
        // SINAN-CEVAP Issue #1189: a foreign source that closed a TRY item records the closed remainder as its own row.
        if (crossCurrency is { RoundingDifference: not null } rounding)
        {
            dbContext.RealizedExchangeDifferences.Add(FinanceRealizedExchangeDifferences.Rounding(rounding,
                FinanceRealizedExchangeDifferenceSources.ReceiptAllocation, context.CompanyId, allocation.Id, openItem,
                request.AllocationPartyId ?? openItem.PartyId, request.AllocationAccountId ?? openItem.CompanyAccountId,
                source.OccurredOn, request.EconomicDate, context.ActorId, now));
        }

        var result = Succeeded(context, allocation);
        AddCommand(context, metadata, CreateCommandName, payloadHash, null, allocation.Id, result, now);
        return await SaveAsync(context, metadata, CreateCommandName, payloadHash,
            allocation.Id, result, cancellationToken,
            () => Audit(context, metadata, allocation, "finance.allocation.created.v1", "Create", null, 1,
            "{}", AuditJson(allocation), "Existing Finance source allocated; no money event created"));
    }

    public async Task<FinanceAllocationCommandResult> ReleaseAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ReleaseFinanceAllocationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, request.AllocationId, cancellationToken) is { } refused)
        {
            return refused;
        }
        var payloadHash = PayloadHash(ReleaseCommandName, request);
        if (await PriorAsync(context, metadata, ReleaseCommandName, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }
        var normalizedRequest = Normalize(request);

        var allocation = await dbContext.Allocations.SingleOrDefaultAsync(row => row.Id == request.AllocationId,
            cancellationToken);
        if (allocation is null)
        {
            var refusal = Refused(context, CommandOutcome.ValidationFailed,
                Issue("allocationId", "finance_allocation_not_found"));
            return await TerminalAsync(context, metadata, ReleaseCommandName, payloadHash,
                null, null, request.AllocationId, refusal, cancellationToken);
        }
        var openItem = await dbContext.OpenItems.SingleOrDefaultAsync(row => row.Id == allocation.OpenItemId,
            cancellationToken) ?? throw new InvalidOperationException("Stored allocation open item is missing.");
        var sourceState = await dbContext.SourceAllocationStates.SingleOrDefaultAsync(
            row => row.SourceId == allocation.SourceId, cancellationToken)
            ?? throw new InvalidOperationException("Stored allocation source state is missing.");

        FinanceAllocationMutation mutation;
        try
        {
            mutation = FinanceAllocationPolicy.Release(allocation, openItem, sourceState, normalizedRequest);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return await TerminalAsync(context, metadata, ReleaseCommandName, payloadHash,
                null, allocation.Id, allocation.Id, PolicyRefusal(context, exception), cancellationToken);
        }

        var original = await dbContext.ReceiptDrafts.AsNoTracking()
            .Where(x => x.Id == allocation.SourceId).Select(x => new { x.CompanyAccountId, x.Version, x.Purpose })
            .SingleAsync(cancellationToken);
        var originalAccount = original.CompanyAccountId;
        await FinancePartyBalanceAssignment.RestoreAsync(dbContext, FinanceBalanceAssignmentKinds.Receipt,
            allocation.SourceId, originalAccount, allocation.AllocationAccountId, allocation.AmountText, cancellationToken);
        await FinancePartyBalanceAssignment.RestoreAsync(dbContext, FinanceBalanceAssignmentKinds.OpenItem,
            openItem.Id, openItem.CompanyAccountId, allocation.AllocationAccountId, FinanceAllocationSides.ItemAmount(allocation),
            cancellationToken);

        var now = timeProvider.GetUtcNow();
        var before = AuditJson(allocation);
        allocation.Status = FinanceAllocationStatuses.Released;
        allocation.Version = checked(allocation.Version + 1);
        allocation.ReleasedBy = context.ActorId;
        allocation.ReleasedAtUtc = now;
        allocation.ReleaseEconomicDate = request.EconomicDate;
        allocation.ReleaseReason = normalizedRequest.Reason;
        sourceState.UnallocatedAmountText = mutation.SourceUnallocated;
        sourceState.Version = checked(sourceState.Version + 1);
        sourceState.UpdatedBy = context.ActorId;
        sourceState.UpdatedAtUtc = now;
        openItem.OutstandingAmountText = mutation.OpenItemOutstanding;
        openItem.Status = mutation.OpenItemStatus;
        openItem.Version = checked(openItem.Version + 1);
        openItem.UpdatedBy = context.ActorId;
        openItem.UpdatedAtUtc = now;
        // FNS-D150: the advance part this allocation took goes back to the receipt's customer advance (released event).
        FinanceAdvanceAllocationOutboxV1.ReceiptReleased(dbContext, context, allocation.SourceId, original.Version, original.Purpose,
            allocation, openItem, now);

        if (await FinanceRealizedExchangeDifferences.ReverseAsync(dbContext,
                FinanceRealizedExchangeDifferenceSources.ReceiptAllocation, allocation.Id, request.EconomicDate,
                context.ActorId, now, cancellationToken) is { } reversal)
        {
            dbContext.RealizedExchangeDifferences.Add(reversal);
        }

        var result = Succeeded(context, allocation);
        AddCommand(context, metadata, ReleaseCommandName, payloadHash, null, allocation.Id, result, now);
        return await SaveAsync(context, metadata, ReleaseCommandName, payloadHash,
            allocation.Id, result, cancellationToken,
            () => Audit(context, metadata, allocation, "finance.allocation.released.v1", "Release", 1, allocation.Version,
            before, AuditJson(allocation), normalizedRequest.Reason));
    }

    private async Task<FinanceAllocationCommandResult?> StartAsync(
        FinanceContext context, CommandMetadata metadata, Guid targetId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        if (await FenceAsync(context, targetId, cancellationToken) is { } refused)
        {
            return refused;
        }
        if (targetId == Guid.Empty || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || !string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
            || metadata.IdempotencyKey.Length > IdentityMaximumLength
            || context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("request", "identity_required"));
        }
        return null;
    }

    private async Task<FinanceAllocationCommandResult?> PriorAsync(
        FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(
            row => row.CommandName == command
                && row.IdempotencyKeyHash == FinanceCommandKeys.Hash(metadata.IdempotencyKey), cancellationToken);
        if (prior is null)
        {
            return null;
        }
        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.IdempotencyConflict);
        }
        if (await FenceAsync(context, prior.FinanceAllocationId ?? prior.DraftId, cancellationToken) is { } fenced)
        {
            return fenced;
        }
        var stored = JsonSerializer.Deserialize<FinanceAllocationCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored allocation command result cannot be read.");
        return stored with { IsReplay = true };
    }

    private async Task<FinanceAllocationCommandResult?> FenceAsync(
        FinanceContext context, Guid? targetId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }
        var decision = await permissions.CheckAsync(context, FinanceAction.WriteAllocation, targetId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    Issue("permission", "finance_permission_mapping_unavailable"));
        }
        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private async Task<FinanceAllocationCommandResult> SaveAsync(
        FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? permissionTargetId, FinanceAllocationCommandResult result, CancellationToken cancellationToken,
        Action? audit = null)
    {
        if (await FenceAsync(context, permissionTargetId, cancellationToken) is { } fenced)
        {
            dbContext.ChangeTracker.Clear();
            return fenced;
        }
        audit?.Invoke();
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, command, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
        return result;
    }

    private void AddCommand(
        FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? sourceId, Guid? allocationId, FinanceAllocationCommandResult result, DateTimeOffset now) =>
        dbContext.Commands.Add(new FinanceCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            DraftId = sourceId,
            FinanceAllocationId = allocationId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private Task<FinanceAllocationCommandResult> TerminalAsync(
        FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? sourceId, Guid? allocationId, Guid? permissionTargetId,
        FinanceAllocationCommandResult refusal, CancellationToken cancellationToken)
    {
        AddCommand(context, metadata, command, payloadHash, sourceId, allocationId, refusal, timeProvider.GetUtcNow());
        return SaveAsync(context, metadata, command, payloadHash,
            permissionTargetId, refusal, cancellationToken);
    }

    private void Audit(
        FinanceContext context, CommandMetadata metadata, FinanceAllocationRow allocation,
        string eventType, string operation, long? beforeVersion, long? afterVersion,
        string before, string after, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, eventType, EntityType, allocation.Id.ToString("D"), operation,
            beforeVersion, afterVersion, AuditActorTypes.User, context.ActorId,
            envelope.PermissionCode, envelope.RoleCodes, before, after, reason,
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    private static CreateFinanceAllocationRequest Normalize(CreateFinanceAllocationRequest request) => request with
    {
        Amount = FinanceExactDecimalText.TryParsePositive(request.Amount, out var amount)
            ? amount.Text
            : request.Amount,
        Reason = NormalizeReason(request.Reason),
    };

    private static ReleaseFinanceAllocationRequest Normalize(ReleaseFinanceAllocationRequest request) => request with
    {
        Reason = NormalizeReason(request.Reason),
    };

    private static string NormalizeReason(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 1000 ? value.Trim() : value;

    private static FinanceAllocationCommandResult PolicyRefusal(
        FinanceContext context, FinanceAllocationPolicyException exception) =>
        Refused(context,
            exception.Code == "version_conflict" ? CommandOutcome.VersionConflict : CommandOutcome.ValidationFailed,
            Issue(exception.Field, exception.Code));

    private static FinanceAllocationCommandResult Succeeded(FinanceContext context, FinanceAllocationRow row) =>
        new FinanceAllocationCommandResult(CommandOutcome.Succeeded, View(row), false, context.CorrelationId, []);

    private static FinanceAllocationView View(FinanceAllocationRow row) => new FinanceAllocationView(
        row.Id, row.CompanyId, row.SourceId, row.OpenItemId, row.CurrencyId, row.AmountText,
        (FinanceAllocationStatus)row.Status, row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
        row.Reason, row.CreatedBy, row.CreatedAtUtc, row.ReleasedBy, row.ReleasedAtUtc, row.ReleaseReason,
        row.AllocationPartyId, row.AllocationAccountId, row.EconomicDate, row.ReleaseEconomicDate,
        row.ItemCurrencyId, row.ItemAmountText, row.ExchangeRateText, row.RateDay);

    private static string AuditJson(FinanceAllocationRow row) => JsonSerializer.Serialize(View(row), Json);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static FinanceAllocationCommandResult Refused(
        FinanceContext context, CommandOutcome outcome, params ValidationIssue[] issues) =>
        new FinanceAllocationCommandResult(outcome, null, false, context.CorrelationId, issues);
}
