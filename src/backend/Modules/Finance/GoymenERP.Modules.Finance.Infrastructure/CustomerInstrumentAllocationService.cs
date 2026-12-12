using System.Globalization;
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

/// <summary>
/// P2-f1c (SINAN-CEVAP 7568133617 item 2): the endorsement as an allocatable source, like a collection (a receipt). The
/// F-03 skeleton of <see cref="FinanceAllocationService"/> with the endorsed instrument as the source:
/// <list type="bullet">
/// <item><b>Create</b> allocates part of an Endorsed (or EndorsementSettled) instrument's face value to one open receivable
/// item of the instrument's own customer account, same currency only; in ONE save the allocation, the instrument's
/// allocation state (what is still unallocated) and the item's outstanding amount move together, with the command record
/// and the audit. No money event and no party ledger row: the endorsement itself is the customer's one credit
/// (P2-f1a), the allocation only says which invoice it closed.</item>
/// <item><b>Release</b> returns one active allocation explicitly. The reverse entry of a dishonour is made by the
/// dishonour itself (<see cref="CustomerInstrumentService"/>), an invoice cancellation by the cancellation.</item>
/// <item>P2-f1d (SINAN-CEVAP 7578572430 item 1): a TRY / foreign pair is allocated like a cross-currency receipt (FX-D) at
/// the ENDORSEMENT day's TCMB forex selling rate (<see cref="FinanceCrossCurrencyAllocation"/>); a foreign item's realized
/// exchange difference (FX-C, source kind <see cref="FinanceRealizedExchangeDifferenceSources.EndorsementAllocation"/>, the
/// endorsement day as the settlement day) and a foreign instrument's rounding remainder on a TRY item (FNS-D172) ride the
/// same save; a fact whose settlement rate is missing stays pending until the completion command (FNS-D170). Every release
/// reverses those facts in its own save.</item>
/// <item>P2-f1d (item 2): a party balance transfer may have moved the endorsement's unallocated credit (assignment kind
/// <see cref="FinanceBalanceAssignmentKinds.Endorsement"/>); the beneficiary that holds it allocates it like a transferred
/// receipt, and a release returns it to that beneficiary.</item>
/// </list>
/// Authority is the allocation permission (as for a receipt), measured before anything is read, after the reads and
/// right before the save, replay included. The same key, payload and actor replays its first answer; another payload or
/// actor under the key is a conflict; a missing source and every policy refusal are terminal (recorded, ADR-011 §7); a
/// lost race reads the key, else answers <c>concurrent_change</c>.
/// </summary>
public sealed class CustomerInstrumentAllocationService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider,
    IFinanceTryRateSourceV1? tryRates = null) : ICustomerInstrumentAllocationService
{
    public const string CreateCommandName = "finance.customer-instrument.allocation.create.v1";
    public const string ReleaseCommand = "finance.customer-instrument.allocation.release.v1";
    internal const string EntityType = "Finance.CustomerInstrumentAllocation";
    internal const string IdInUseCode = "finance_allocation_id_in_use";
    private const int IdentityMaximumLength = 128;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<CustomerInstrumentAllocationCommandResult> CreateAsync(FinanceContext context, CommandMetadata metadata,
        CreateCustomerInstrumentAllocationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await CreateCoreAsync(context, metadata, request, cancellationToken);
        return await DiscloseAsync(context, result, request.InstrumentId, cancellationToken);
    }

    public async Task<CustomerInstrumentAllocationCommandResult> ReleaseAsync(FinanceContext context,
        CommandMetadata metadata, ReleaseCustomerInstrumentAllocationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await ReleaseCoreAsync(context, metadata, request, cancellationToken);
        return await DiscloseAsync(context, result, result.Resource?.InstrumentId, cancellationToken);
    }

    private async Task<CustomerInstrumentAllocationCommandResult> CreateCoreAsync(FinanceContext context,
        CommandMetadata metadata, CreateCustomerInstrumentAllocationRequest request, CancellationToken cancellationToken)
    {
        if (await StartAsync(context, metadata, request.AllocationId, request.InstrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(CreateCommandName, request);
        if (await PriorAsync(context, metadata, CreateCommandName, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var normalized = request with
        {
            Amount = FinanceExactDecimalText.TryParsePositive(request.Amount, out var amount) ? amount.Text : request.Amount,
            Reason = NormalizeReason(request.Reason),
        };
        // #1292 review A P1-1: the state row (the race fence) is read and tracked FIRST, before the instrument whose status
        // decides. A dishonour committed before this read is seen in the instrument read below (Bounced: refused); one
        // committed after it changes the state's version (or inserts its key), so this save loses with concurrent_change.
        var state = await dbContext.CustomerInstrumentAllocationStates
            .SingleOrDefaultAsync(row => row.InstrumentId == request.InstrumentId, cancellationToken);
        var instrument = await dbContext.CustomerInstruments.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == request.InstrumentId, cancellationToken);
        var openItem = await dbContext.OpenItems.SingleOrDefaultAsync(row => row.Id == request.OpenItemId, cancellationToken);
        if (instrument is null || openItem is null)
        {
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash, instrument?.Id, request.InstrumentId,
                Refused(context, CommandOutcome.ValidationFailed, Issue(instrument is null ? "instrumentId" : "openItemId",
                    "finance_allocation_reference_not_found")), cancellationToken);
        }

        // #1292 review A P3-3: one allocation id per open item across the three allocation tables (the dated open-item read
        // proves an item's allocations together). Client ids are random UUIDs; a reuse is refused, never merged. The receipt
        // writer checks this table in turn; the check-then-insert race on one item is closed by the open item's version
        // token, which both writers bump (a cross-table unique index is not possible).
        if (await dbContext.Allocations.AsNoTracking().AnyAsync(row => row.Id == request.AllocationId, cancellationToken)
            || await dbContext.PaymentAllocations.AsNoTracking().AnyAsync(row => row.Id == request.AllocationId, cancellationToken))
        {
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash, instrument.Id, instrument.Id,
                Refused(context, CommandOutcome.ValidationFailed, Issue("allocationId", IdInUseCode)), cancellationToken);
        }

        // The endorsement's own business date: an allocation is never dated before the credit it distributes, and it is
        // the rate day of a cross-currency pair and the settlement day of its realized exchange difference (P2-f1d).
        var endorsedOn = await dbContext.CustomerInstrumentMovements.AsNoTracking()
            .Where(row => row.InstrumentId == instrument.Id && row.ToStatus == (int)CustomerInstrumentStatus.Endorsed)
            .Select(row => (DateOnly?)row.OccurredOn)
            .SingleOrDefaultAsync(cancellationToken);
        FinanceAllocationMutation mutation;
        FinanceCrossCurrencyPlan? crossCurrency;
        try
        {
            // P2-f1d (item 2): what the allocating account holds of the endorsement's unallocated credit and of the item —
            // the instrument's own account, or the beneficiary a balance transfer moved them to. Tracked: a spent
            // beneficiary position steps its version, so a concurrent transfer or allocation of the same position loses.
            var sourcePositions = await FinancePartyBalanceAssignment.ReadAsync(dbContext,
                FinanceBalanceAssignmentKinds.Endorsement, instrument.Id, instrument.PartyId, instrument.CompanyAccountId,
                instrument.CurrencyId, state?.UnallocatedAmountText ?? instrument.AmountText, true, cancellationToken);
            var itemPositions = await FinancePartyBalanceAssignment.ReadAsync(dbContext,
                FinanceBalanceAssignmentKinds.OpenItem, openItem.Id, openItem.PartyId, openItem.CompanyAccountId,
                openItem.CurrencyId, openItem.OutstandingAmountText, true, cancellationToken);
            var sourceOwner = sourcePositions.Select(request.AllocationPartyId, request.AllocationAccountId);
            var itemOwner = itemPositions.Select(request.AllocationPartyId, request.AllocationAccountId);
            var beneficiary = request.AllocationAccountId is not null;
            // Refusals that need neither a rate nor an amount come first, with their own codes.
            FinanceAllocationPolicy.PreflightEndorsement(instrument, openItem, state, normalized,
                endorsedOn ?? DateOnly.MaxValue, beneficiary ? sourceOwner.CompanyAccountId : null,
                beneficiary ? itemOwner.CompanyAccountId : null);
            // An endorsed instrument without its endorsement movement has no date to measure from: refused, never guessed.
            if (endorsedOn is null)
            {
                throw new FinanceAllocationPolicyException("economicDate", "finance_allocation_economic_date_invalid");
            }

            // P2-f1d (item 1, FX-D FNS-D159): a TRY / foreign pair at the endorsement day's rate, the same currency as is.
            crossCurrency = await FinanceCrossCurrencyAllocation.PlanAsync(tryRates, instrument.CurrencyId,
                openItem.CurrencyId, request.AmountCurrencyId, normalized.Amount, endorsedOn.Value,
                itemOwner.AvailableAmount, cancellationToken);
            mutation = FinanceAllocationPolicy.CreateEndorsement(instrument, openItem, state, normalized,
                endorsedOn.Value, beneficiary ? sourceOwner.CompanyAccountId : null,
                beneficiary ? itemOwner.CompanyAccountId : null, crossCurrency);
            var sourceAmount = crossCurrency?.SourceAmount ?? normalized.Amount;
            var itemAmount = crossCurrency?.ItemAmount ?? normalized.Amount;
            FinanceAllocationPositions.RequireAvailable(sourceOwner, sourceAmount);
            FinanceAllocationPositions.RequireAvailable(itemOwner, itemAmount);
            sourcePositions.Spend(sourceOwner, sourceAmount);
            itemPositions.Spend(itemOwner, itemAmount);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            dbContext.ChangeTracker.Clear();
            return await TerminalAsync(context, metadata, CreateCommandName, payloadHash, instrument.Id, instrument.Id,
                PolicyRefusal(context, exception), cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        if (state is null)
        {
            state = new CustomerInstrumentAllocationStateRow
            {
                CompanyId = context.CompanyId,
                InstrumentId = instrument.Id,
                CurrencyId = instrument.CurrencyId,
                OriginalAmountText = instrument.AmountText,
                UnallocatedAmountText = mutation.SourceUnallocated,
                Version = 1,
                UpdatedBy = context.ActorId,
                UpdatedAtUtc = now,
            };
            dbContext.CustomerInstrumentAllocationStates.Add(state);
        }
        else
        {
            state.UnallocatedAmountText = mutation.SourceUnallocated;
            state.Version = checked(state.Version + 1);
            state.UpdatedBy = context.ActorId;
            state.UpdatedAtUtc = now;
        }

        openItem.OutstandingAmountText = mutation.OpenItemOutstanding;
        openItem.Status = mutation.OpenItemStatus;
        openItem.Version = checked(openItem.Version + 1);
        openItem.UpdatedBy = context.ActorId;
        openItem.UpdatedAtUtc = now;
        var allocation = new CustomerInstrumentAllocationRow
        {
            Id = request.AllocationId,
            CompanyId = context.CompanyId,
            InstrumentId = instrument.Id,
            OpenItemId = openItem.Id,
            CurrencyId = instrument.CurrencyId,
            AmountText = crossCurrency?.SourceAmount ?? normalized.Amount,
            ItemCurrencyId = crossCurrency?.ItemCurrencyId,
            ItemAmountText = crossCurrency?.ItemAmount,
            ExchangeRateText = crossCurrency?.ExchangeRate,
            RateDay = crossCurrency?.RateDay,
            AllocationPartyId = request.AllocationPartyId,
            AllocationAccountId = request.AllocationAccountId,
            Status = FinanceAllocationStatuses.Active,
            Version = 1,
            Reason = normalized.Reason,
            EconomicDate = request.EconomicDate,
            CreatedBy = context.ActorId,
            CreatedAtUtc = now,
        };
        dbContext.CustomerInstrumentAllocations.Add(allocation);
        // P2-f1d (item 1, FX-C FNS-D158): the TL measurement of a foreign item closed by the endorsement rides the same save;
        // no money moves. A missing settlement rate is a pending fact the completion command completes (FNS-D170).
        if (await FinanceRealizedExchangeDifferences.RecordAsync(tryRates,
                FinanceRealizedExchangeDifferenceSources.EndorsementAllocation, context.CompanyId, allocation.Id, openItem,
                request.AllocationPartyId ?? openItem.PartyId, request.AllocationAccountId ?? openItem.CompanyAccountId,
                FinanceAllocationSides.ItemAmount(allocation), endorsedOn.Value, request.EconomicDate, context.ActorId, now,
                cancellationToken) is { } difference)
        {
            dbContext.RealizedExchangeDifferences.Add(difference);
        }

        // FNS-D172 (SINAN-CEVAP Issue #1189): a foreign instrument that closed a TRY item records the closed remainder.
        if (crossCurrency is { RoundingDifference: not null } rounding)
        {
            dbContext.RealizedExchangeDifferences.Add(FinanceRealizedExchangeDifferences.Rounding(rounding,
                FinanceRealizedExchangeDifferenceSources.EndorsementAllocation, context.CompanyId, allocation.Id, openItem,
                request.AllocationPartyId ?? openItem.PartyId, request.AllocationAccountId ?? openItem.CompanyAccountId,
                endorsedOn.Value, request.EconomicDate, context.ActorId, now));
        }

        var result = Succeeded(context, allocation);
        AddCommand(context, metadata, CreateCommandName, payloadHash, instrument.Id, result, now);
        return await SaveAsync(context, metadata, CreateCommandName, payloadHash, instrument.Id, result, cancellationToken,
            () => Audit(context, metadata, allocation, "finance.customer-instrument.allocation.created.v1", "Create", null, 1,
                "{}", AuditView(allocation),
                "Ciro edilen müşteri çeki/senedi faturaya dağıtıldı (para olayı yok; ciro müşteri alacağını bir kez kapatır)"));
    }

    private async Task<CustomerInstrumentAllocationCommandResult> ReleaseCoreAsync(FinanceContext context,
        CommandMetadata metadata, ReleaseCustomerInstrumentAllocationRequest request, CancellationToken cancellationToken)
    {
        if (await StartAsync(context, metadata, request.AllocationId, null, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(ReleaseCommand, request);
        if (await PriorAsync(context, metadata, ReleaseCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var allocation = await dbContext.CustomerInstrumentAllocations
            .SingleOrDefaultAsync(row => row.Id == request.AllocationId, cancellationToken);
        if (allocation is null)
        {
            return await TerminalAsync(context, metadata, ReleaseCommand, payloadHash, null, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("allocationId", "finance_allocation_not_found")),
                cancellationToken);
        }

        var openItem = await dbContext.OpenItems.SingleOrDefaultAsync(row => row.Id == allocation.OpenItemId,
            cancellationToken) ?? throw new InvalidOperationException("Ciro dağıtımının fatura satırı okunamadı.");
        var state = await dbContext.CustomerInstrumentAllocationStates
            .SingleOrDefaultAsync(row => row.InstrumentId == allocation.InstrumentId, cancellationToken)
            ?? throw new InvalidOperationException("Ciro dağıtımının kaynak durumu okunamadı.");
        var instrumentAccount = await dbContext.CustomerInstruments.AsNoTracking()
            .Where(row => row.Id == allocation.InstrumentId).Select(row => row.CompanyAccountId)
            .SingleAsync(cancellationToken);
        FinanceAllocationMutation mutation;
        try
        {
            mutation = FinanceAllocationPolicy.ReleaseEndorsement(allocation, openItem, state,
                request with { Reason = NormalizeReason(request.Reason) }, request.EconomicDate);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            dbContext.ChangeTracker.Clear();
            return await TerminalAsync(context, metadata, ReleaseCommand, payloadHash, allocation.InstrumentId,
                allocation.InstrumentId, PolicyRefusal(context, exception), cancellationToken);
        }

        var now = timeProvider.GetUtcNow();
        var before = AuditView(allocation);
        await RestoreBeneficiaryAsync(dbContext, allocation, instrumentAccount, openItem, true, cancellationToken);
        Release(allocation, openItem, state, mutation, CustomerInstrumentAllocationReleaseKind.Command, context.ActorId, now,
            NormalizeReason(request.Reason), request.EconomicDate, null);
        state.Version = checked(state.Version + 1);
        await ReverseExchangeAsync(dbContext, allocation, request.EconomicDate, context.ActorId, now, cancellationToken);
        var result = Succeeded(context, allocation);
        AddCommand(context, metadata, ReleaseCommand, payloadHash, allocation.InstrumentId, result, now);
        return await SaveAsync(context, metadata, ReleaseCommand, payloadHash, allocation.InstrumentId, result,
            cancellationToken,
            () => Audit(context, metadata, allocation, "finance.customer-instrument.allocation.released.v1", "Release", 1,
                allocation.Version, before, AuditView(allocation), NormalizeReason(request.Reason)));
    }

    public async Task<ReadResult<CustomerInstrumentAllocationPage>> ListAuthorizedAsync(FinanceContext context,
        Guid instrumentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentAllocationPage>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadAllocation, instrumentId, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentAllocationPage>(ReadRefusal(read), null);
        }

        var instrument = instrumentId == Guid.Empty
            ? null
            : await dbContext.CustomerInstruments.AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == instrumentId, cancellationToken);
        var rows = instrument is null
            ? []
            : await dbContext.CustomerInstrumentAllocations.AsNoTracking()
                .Where(row => row.InstrumentId == instrument.Id)
                .OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
                .ToListAsync(cancellationToken);
        var state = instrument is null
            ? null
            : await dbContext.CustomerInstrumentAllocationStates.AsNoTracking()
                .SingleOrDefaultAsync(row => row.InstrumentId == instrument.Id, cancellationToken);
        // #1292 review A P2-1: every amount (face value, unallocated, each allocation) only with a fresh amount grant, as
        // the portfolio, the detail and the overdue list show the instrument's face value.
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, instrumentId,
            cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadAllocation, instrumentId, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentAllocationPage>(ReadRefusal(again), null);
        }

        if (instrument is null)
        {
            return new ReadResult<CustomerInstrumentAllocationPage>(ReadOutcome.NotFound, null);
        }

        var allocatable = instrument.Status is (int)CustomerInstrumentStatus.Endorsed
            or (int)CustomerInstrumentStatus.EndorsementSettled;
        if (state is not null && (state.CurrencyId != instrument.CurrencyId
                || !FinanceExactDecimalText.Equal(state.OriginalAmountText, instrument.AmountText)))
        {
            // A state Finance cannot reconcile with its instrument is never shown as a figure.
            return new ReadResult<CustomerInstrumentAllocationPage>(ReadOutcome.Unavailable, null);
        }

        var disclosure = Disclosure(amount);
        return new ReadResult<CustomerInstrumentAllocationPage>(ReadOutcome.Found, new CustomerInstrumentAllocationPage(
            context.CompanyId, instrument.Id, CustomerInstrumentService.VersionText(instrument.Version),
            (CustomerInstrumentStatus)instrument.Status, instrument.CurrencyId,
            Amount(instrument.AmountText, instrument.CurrencyId, disclosure),
            Amount(allocatable ? state?.UnallocatedAmountText ?? instrument.AmountText : "0", instrument.CurrencyId, disclosure),
            [.. rows.Select(row => View(row, disclosure))]));
    }

    /// <summary>
    /// The one release step (the command, the dishonour's reverse entry, the invoice cancellation): the allocation turns
    /// Released with its kind, date and reason, its amount returns to the instrument's state and the item's outstanding.
    /// The state's version (the race fence) is moved by the caller, once per save however many it releases.
    /// </summary>
    internal static void Release(CustomerInstrumentAllocationRow allocation, FinanceOpenItemRow openItem,
        CustomerInstrumentAllocationStateRow state, FinanceAllocationMutation mutation,
        CustomerInstrumentAllocationReleaseKind kind, string actorId, DateTimeOffset now, string reason, DateOnly releasedOn,
        Guid? cancellationId, bool bumpOpenItem = true)
    {
        allocation.Status = FinanceAllocationStatuses.Released;
        allocation.Version = checked(allocation.Version + 1);
        allocation.ReleaseKind = (int)kind;
        allocation.ReleasedBy = actorId;
        allocation.ReleasedAtUtc = now;
        allocation.ReleaseReason = reason;
        allocation.ReleaseEconomicDate = releasedOn;
        allocation.ReleaseCancellationId = cancellationId;
        state.UnallocatedAmountText = mutation.SourceUnallocated;
        state.UpdatedBy = actorId;
        state.UpdatedAtUtc = now;
        openItem.OutstandingAmountText = mutation.OpenItemOutstanding;
        openItem.Status = mutation.OpenItemStatus;
        openItem.UpdatedBy = actorId;
        openItem.UpdatedAtUtc = now;
        if (bumpOpenItem)
        {
            openItem.Version = checked(openItem.Version + 1);
        }
    }

    /// <summary>
    /// P2-f1d (item 2): a release returns the allocated amounts to the beneficiary that spent them — the endorsement credit
    /// position (kind <see cref="FinanceBalanceAssignmentKinds.Endorsement"/>) and, when <paramref name="restoreItem"/>, the
    /// item's position — never to a newer successor. Nothing happens for the instrument's own account.
    /// </summary>
    internal static async Task RestoreBeneficiaryAsync(FinanceDbContext dbContext, CustomerInstrumentAllocationRow allocation,
        Guid instrumentAccountId, FinanceOpenItemRow openItem, bool restoreItem, CancellationToken cancellationToken)
    {
        await FinancePartyBalanceAssignment.RestoreAsync(dbContext, FinanceBalanceAssignmentKinds.Endorsement,
            allocation.InstrumentId, instrumentAccountId, allocation.AllocationAccountId, allocation.AmountText,
            cancellationToken);
        if (restoreItem)
        {
            await FinancePartyBalanceAssignment.RestoreAsync(dbContext, FinanceBalanceAssignmentKinds.OpenItem, openItem.Id,
                openItem.CompanyAccountId, allocation.AllocationAccountId, FinanceAllocationSides.ItemAmount(allocation),
                cancellationToken);
        }
    }

    /// <summary>
    /// P2-f1d (item 1): the released allocation's realized exchange difference is reversed in the same save (append-only,
    /// FX-C) — its completing fact when the pending one was completed, else its recorded fact; the rounding remainder of a
    /// foreign instrument on a TRY item is its recorded fact.
    /// </summary>
    internal static async Task ReverseExchangeAsync(FinanceDbContext dbContext, CustomerInstrumentAllocationRow allocation,
        DateOnly releasedOn, string actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await FinanceRealizedExchangeDifferences.ReverseAsync(dbContext,
                FinanceRealizedExchangeDifferenceSources.EndorsementAllocation, allocation.Id, releasedOn, actorId, now,
                cancellationToken) is { } reversal)
        {
            dbContext.RealizedExchangeDifferences.Add(reversal);
        }
    }

    internal static CustomerInstrumentAllocationView View(CustomerInstrumentAllocationRow row,
        AmountDisclosure disclosure = AmountDisclosure.Visible) =>
        new CustomerInstrumentAllocationView(row.Id, row.CompanyId, row.InstrumentId, row.OpenItemId, row.CurrencyId,
            Amount(row.AmountText, row.CurrencyId, disclosure), (FinanceAllocationStatus)row.Status, row.Version.ToString(CultureInfo.InvariantCulture),
            row.Reason, row.EconomicDate, row.CreatedBy, row.CreatedAtUtc,
            row.ReleaseKind is { } kind ? (CustomerInstrumentAllocationReleaseKind)kind : null,
            row.ReleasedBy, row.ReleasedAtUtc, row.ReleaseReason, row.ReleaseEconomicDate,
            row.ItemCurrencyId,
            row.ItemCurrencyId is { } itemCurrency && row.ItemAmountText is { } itemAmount
                ? Amount(itemAmount, itemCurrency, disclosure) : null,
            row.ExchangeRateText, row.RateDay, row.AllocationPartyId, row.AllocationAccountId);

    internal static string AuditView(CustomerInstrumentAllocationRow row) => JsonSerializer.Serialize(View(row), Json);

    private static AmountView Amount(string amount, Guid currencyId, AmountDisclosure disclosure) =>
        disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible, new MoneyText(amount, currencyId))
            : new AmountView(disclosure, null);

    private static AmountDisclosure Disclosure(PermissionDecision decision) => decision switch
    {
        PermissionDecision.Allowed => AmountDisclosure.Visible,
        PermissionDecision.Denied => AmountDisclosure.Redacted,
        _ => AmountDisclosure.Unavailable,
    };

    /// <summary>
    /// #1292 review A P2-1: a command answer (first or replayed) shows the allocation's amount only with a FRESH
    /// <c>ReadCustomerInstrumentAmount</c> decision; the stored result keeps the fact, the disclosure is decided now.
    /// </summary>
    private async Task<CustomerInstrumentAllocationCommandResult> DiscloseAsync(FinanceContext context,
        CustomerInstrumentAllocationCommandResult result, Guid? instrumentId, CancellationToken cancellationToken)
    {
        if (result.Resource is not { } resource)
        {
            return result;
        }

        var decision = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount,
            instrumentId ?? resource.InstrumentId, cancellationToken);
        var disclosure = Disclosure(decision);
        return disclosure == AmountDisclosure.Visible
            ? result
            : result with
            {
                Resource = resource with
                {
                    Amount = new AmountView(disclosure, null),
                    ItemAmount = resource.ItemAmount is null ? null : new AmountView(disclosure, null),
                },
            };
    }

    private async Task<CustomerInstrumentAllocationCommandResult?> StartAsync(FinanceContext context,
        CommandMetadata metadata, Guid targetId, Guid? instrumentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        if (await FenceAsync(context, instrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (targetId == Guid.Empty || instrumentId == Guid.Empty || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || !string.Equals(metadata.IdempotencyKey, metadata.IdempotencyKey.Trim(), StringComparison.Ordinal)
            || metadata.IdempotencyKey.Length > IdentityMaximumLength
            || context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("request", "identity_required"));
        }

        return null;
    }

    private async Task<CustomerInstrumentAllocationCommandResult?> PriorAsync(FinanceContext context,
        CommandMetadata metadata, string command, string payloadHash, CancellationToken cancellationToken)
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

        if (await FenceAsync(context, prior.CustomerInstrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        var stored = JsonSerializer.Deserialize<CustomerInstrumentAllocationCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı ciro dağıtımı komut sonucu okunamadı.");
        return stored with { IsReplay = true };
    }

    private async Task<CustomerInstrumentAllocationCommandResult?> FenceAsync(FinanceContext context, Guid? targetId,
        CancellationToken cancellationToken)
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
                : Refused(context, CommandOutcome.Unavailable, Issue("permission", "finance_permission_mapping_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private async Task<CustomerInstrumentAllocationCommandResult> SaveAsync(FinanceContext context,
        CommandMetadata metadata, string command, string payloadHash, Guid? permissionTargetId,
        CustomerInstrumentAllocationCommandResult result, CancellationToken cancellationToken, Action? audit = null)
    {
        if (await FenceAsync(context, permissionTargetId, cancellationToken) is { } fenced)
        {
            dbContext.ChangeTracker.Clear();
            return fenced;
        }

        // The audit draft is queued only after the last fence, so a refusal leaves none behind.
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

    private Task<CustomerInstrumentAllocationCommandResult> TerminalAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payloadHash, Guid? instrumentId, Guid? permissionTargetId,
        CustomerInstrumentAllocationCommandResult refusal, CancellationToken cancellationToken)
    {
        AddCommand(context, metadata, command, payloadHash, instrumentId, refusal, timeProvider.GetUtcNow());
        return SaveAsync(context, metadata, command, payloadHash, permissionTargetId, refusal, cancellationToken);
    }

    private void AddCommand(FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? instrumentId, CustomerInstrumentAllocationCommandResult result, DateTimeOffset now) =>
        dbContext.Commands.Add(new FinanceCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            CustomerInstrumentId = instrumentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private void Audit(FinanceContext context, CommandMetadata metadata, CustomerInstrumentAllocationRow allocation,
        string eventType, string operation, long? beforeVersion, long? afterVersion, string before, string after,
        string reason) =>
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

    private static string NormalizeReason(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 1000 ? value.Trim() : value;

    private static CustomerInstrumentAllocationCommandResult PolicyRefusal(FinanceContext context,
        FinanceAllocationPolicyException exception) =>
        Refused(context,
            exception.Code == "version_conflict" ? CommandOutcome.VersionConflict : CommandOutcome.ValidationFailed,
            Issue(exception.Field, exception.Code));

    private static ReadOutcome ReadRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied;

    private static CustomerInstrumentAllocationCommandResult Succeeded(FinanceContext context,
        CustomerInstrumentAllocationRow row) =>
        new CustomerInstrumentAllocationCommandResult(CommandOutcome.Succeeded, View(row), false, context.CorrelationId, []);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static CustomerInstrumentAllocationCommandResult Refused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new CustomerInstrumentAllocationCommandResult(outcome, null, false, context.CorrelationId, issues);
}
