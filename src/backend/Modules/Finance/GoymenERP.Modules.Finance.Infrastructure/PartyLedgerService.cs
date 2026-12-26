using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The first-release party ledger (cari hesap ekstresi): one party account's RECORDED Finance facts in an inclusive
/// business-date range, read from the tenant-filtered <see cref="FinanceDbContext"/> only (the context company's rows;
/// no raw SQL, no filter bypass, no write):
/// <list type="bullet">
/// <item>every money event of the account — a recorded receipt (kind 1), a FIN-T06 reversal counter-event (kind 2, its
/// own row, linked to the original through its approved proposal) and a cheque / note collection (kind 3, linked to its
/// instrument) — by its <c>OccurredOn</c>;</item>
/// <item>every outgoing money event of a recorded payment to the account, by its <c>OccurredOn</c>, and API-23: every
/// approved payment reversal counter-event (its own row, linked to the payment), by its <c>OccurredOn</c>;</item>
/// <item>P2-f1b: every given (own) cheque / note issue of the account (debit: the supplier's debt closes) and its return
/// or cancellation (credit, its own row), by the movement's <c>OccurredOn</c>; the payment at maturity is a bank
/// outflow only and is not a party row;</item>
/// <item>P2-f1a: every customer cheque / note endorsement step of the account — on the instrument's customer account the
/// endorsement (credit: the receivable closes) and its dishonour (debit: it re-opens), on the endorsee supplier account
/// the endorsement (debit: the debt closes) and its dishonour (credit) — by the movement's <c>OccurredOn</c>; each
/// is the one movement that names the endorsee, read once per account;</item>
/// <item>every admitted open item of the account, by the business day (Europe/Istanbul) Finance admitted it (the source contract carries no
/// document date yet), with its official document and due date;</item>
/// <item>F2b: every invoice-cancellation reversal of one of those open items, by the business day of the cancellation.</item>
/// <item>FIN-S9: the movement of every approved opening of the account and the movement of its approved reversal, by the
/// opening's AsOfDate.</item>
/// </list>
/// Drafts are never read: a draft has no money event and no open item. Each fact is one stored row, read once, so a
/// replayed command (which stored nothing new) and a reversal (which stored its own counter-event) appear exactly as
/// recorded. F-03 allocations are not rows (DEC-FIN-006: a distribution is not a second movement). FNS-D42: a verified
/// active closure voucher supplies the starting balance, never another movement. Without one the legacy zero start
/// remains. A money event kind this read does not know fails the read rather than being
/// silently left out, because a missing row would be a wrong balance.
/// <para>
/// Authority follows the portfolio's risk view: <c>ReadPartyLedger</c> is measured afresh before anything is read and
/// again after the reads; every amount, total and balance is disclosed only with a fresh <c>ReadPartyLedgerAmount</c>.
/// </para>
/// </summary>
public sealed partial class PartyLedgerService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceTryRateSourceV1? tryRates = null,
    TimeProvider? clock = null) : IPartyLedgerService
{
    public async Task<PartyLedgerResult> ReadAuthorizedAsync(FinanceContext context, PartyLedgerRequest request,
        CancellationToken cancellationToken)
    {
        var result = await ReadCoreAsync(context, request, PartyLedgerRules.MaximumEntries, includePeriodCarry: true,
            cancellationToken);
        // AG-029: the informational TL equivalents of the statement read (never of a closing voucher's boundary read).
        return result is { Outcome: PartyLedgerOutcome.Found, Ledger: { } ledger }
            ? result with { Ledger = await WithTryEquivalentsAsync(ledger, request.RateDay, cancellationToken) }
            : result;
    }

    /// <summary>Actual owner boundary read for a closing voucher, independent of the UI's 1000-row page limit.
    /// The established complete-summary cap still refuses excess rather than truncating; no prior carry is added.</summary>
    internal Task<PartyLedgerResult> ReadBoundaryAuthorizedAsync(FinanceContext context, Guid partyId,
        Guid accountId, DateOnly through, CancellationToken cancellationToken) => ReadCoreAsync(context,
            new PartyLedgerRequest(partyId, accountId, DateOnly.MinValue, through), PartyBalanceRules.MaximumFacts,
            includePeriodCarry: false, cancellationToken);

    private async Task<PartyLedgerResult> ReadCoreAsync(FinanceContext context, PartyLedgerRequest request,
        int maximumEntries, bool includePeriodCarry, CancellationToken cancellationToken, bool projectInternalAmounts = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Refused(PartyLedgerOutcome.Denied);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return Refused(ReadRefusal(read));
        }

        if (request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty || request.To < request.From
            || request.To == DateOnly.MaxValue)
        {
            return Refused(PartyLedgerOutcome.Invalid);
        }

        var partyId = request.PartyId;
        var accountId = request.CompanyAccountId;
        var from = request.From;
        var to = request.To;
        // An open item's day is the business day (Europe/Istanbul) of its admission: [start of from, start of to+1).
        if (!FinanceBusinessDay.TryStartOf(from, out var admittedFrom)
            || !FinanceBusinessDay.TryStartOf(to.AddDays(1), out var admittedBefore))
        {
            return Refused(PartyLedgerOutcome.Unavailable);
        }

        var take = maximumEntries + 1;

        var moneyEvents = await dbContext.MoneyEvents.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId
                && row.OccurredOn >= from && row.OccurredOn <= to)
            .OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            .Take(take)
            .Select(row => new MoneyEventFact(row.Id, row.SourceId, row.Kind, row.CurrencyId, row.AmountText,
                row.OccurredOn, row.RecordedAtUtc))
            .ToListAsync(cancellationToken);
        var payments = await dbContext.OutgoingMoneyEvents.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId
                && row.OccurredOn >= from && row.OccurredOn <= to)
            .OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            .Take(take)
            .Select(row => new PaymentFact(row.Id, row.PaymentId, row.CurrencyId, row.AmountText, row.OccurredOn,
                row.RecordedAtUtc))
            .ToListAsync(cancellationToken);
        var paymentReversals = await dbContext.OutgoingMoneyEventReversals.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId
                && row.OccurredOn >= from && row.OccurredOn <= to)
            .OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            .Take(take)
            .Select(row => new PaymentReversalFact(row.Id, row.ProposalId, row.PaymentId, row.CurrencyId,
                row.AmountText, row.OccurredOn, row.RecordedAtUtc))
            .ToListAsync(cancellationToken);
        var expenseReceivables = await ExpenseReceivableFactsAsync(partyId, accountId, from, to, take, cancellationToken);
        var givenInstruments = await GivenInstrumentFactsQuery(partyId, accountId)
            .Where(row => row.OccurredOn >= from && row.OccurredOn <= to)
            .OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        var endorsements = await EndorsementFactsQuery(partyId, accountId)
            .Where(row => row.OccurredOn >= from && row.OccurredOn <= to)
            .OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        var openItems = await dbContext.OpenItems.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId
                && row.SourceKind != ReopenedOpeningReceivableKind
                && ((row.LedgerOn == null && row.CreatedAtUtc >= admittedFrom && row.CreatedAtUtc < admittedBefore)
                    || (row.LedgerOn != null && row.LedgerOn >= from && row.LedgerOn <= to)))
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id)
            .Take(take)
            .Select(row => new OpenItemFact(row.Id, row.SourceId, row.CurrencyId, row.OriginalAmountText, row.DueOn,
                row.CreatedAtUtc, row.Direction, row.LedgerOn))
            .ToListAsync(cancellationToken);
        var cancellations = await CancellationsQuery(partyId, accountId)
            .Where(row => row.CancelledAtUtc >= admittedFrom && row.CancelledAtUtc < admittedBefore)
            .OrderBy(row => row.CancelledAtUtc).ThenBy(row => row.OpenItemId)
            .Take(take)
            .ToListAsync(cancellationToken);
        var openings = await OpeningMovementsQuery(partyId, accountId)
            .Where(row => row.OccurredOn >= from && row.OccurredOn <= to)
            .OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        var instrumentOpenings = await InstrumentOpeningFactsAsync(partyId, accountId, from, to, take, cancellationToken);
        if (moneyEvents.Count + payments.Count + paymentReversals.Count + expenseReceivables.Count + givenInstruments.Count
            + endorsements.Count + openItems.Count + cancellations.Count + openings.Count + instrumentOpenings.Count > maximumEntries)
        {
            return await AfterReadAsync(context, PartyLedgerOutcome.TooManyEntries, cancellationToken);
        }

        var reversalSourceIds = moneyEvents.Where(row => row.Kind == MoneyEventKinds.ManualBankReceiptReversed)
            .Select(row => row.SourceId).ToList();
        var originals = reversalSourceIds.Count == 0
            ? new Dictionary<Guid, Guid>()
            : (await dbContext.ReversalProposals.AsNoTracking()
                .Where(row => row.ReversalSourceId.HasValue && reversalSourceIds.Contains(row.ReversalSourceId.Value))
                .Select(row => new { Reversal = row.ReversalSourceId!.Value, row.OriginalSourceId })
                // E-35 / FNS-D211: a cash receipt's rejection reversal points at its receipt the same way.
                .Concat(dbContext.ReceiptRejections.Where(row => reversalSourceIds.Contains(row.ReversalSourceId))
                    .Select(row => new { Reversal = row.ReversalSourceId, row.OriginalSourceId }))
                .ToListAsync(cancellationToken)).ToDictionary(row => row.Reversal, row => row.OriginalSourceId);
        var collectionSourceIds = moneyEvents.Where(row => row.Kind == MoneyEventKinds.CustomerInstrumentCollected)
            .Select(row => row.SourceId).ToList();
        var instruments = collectionSourceIds.Count == 0
            ? new Dictionary<Guid, Guid>()
            : await dbContext.CustomerInstruments.AsNoTracking()
                .Where(row => row.CollectionSourceId.HasValue && collectionSourceIds.Contains(row.CollectionSourceId.Value))
                .ToDictionaryAsync(row => row.CollectionSourceId!.Value, row => row.Id, cancellationToken);

        var transfers = await FinancePartyBalanceTransferLedger.ReadAsync(dbContext, partyId, accountId, from, to, cancellationToken);
        if (transfers is null) return Refused(PartyLedgerOutcome.Unavailable);
        var conversions = await FinancePartyLedgerConversions.ReadAsync(dbContext, partyId, accountId, from, to, cancellationToken);
        if (conversions is null) return Refused(PartyLedgerOutcome.Unavailable);
        var cardPayments = await CompanyCardPaymentFactsAsync(partyId, accountId, from, to, take, cancellationToken);
        if (cardPayments is null) return Refused(PartyLedgerOutcome.Unavailable);

        PeriodCarryOpening? carry = null;
        if (includePeriodCarry)
        {
            try { carry = await ReadPeriodCarryOpeningAsync(context, request, cancellationToken); }
            catch (InvalidOperationException) { return Refused(PartyLedgerOutcome.Unavailable); }
        }
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedgerAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return Refused(ReadRefusal(again));
        }

        // A broken stored invariant (an unknown money-event kind or direction, a reversal without its original, an
        // amount that does not parse) withholds the whole ledger as unavailable — never a partial or wrong statement.
        var facts = new List<PartyLedgerFact>(moneyEvents.Count + payments.Count + openItems.Count);
        foreach (var row in moneyEvents)
        {
            switch (row.Kind)
            {
                case MoneyEventKinds.ManualBankReceiptRecorded:
                    facts.Add(Fact(PartyLedgerEntryKind.ManualReceipt, row, null, null));
                    break;
                case MoneyEventKinds.ManualBankReceiptReversed when originals.TryGetValue(row.SourceId, out var original):
                    facts.Add(Fact(PartyLedgerEntryKind.ManualReceiptReversal, row, original, null));
                    break;
                case MoneyEventKinds.CustomerInstrumentCollected:
                    facts.Add(Fact(PartyLedgerEntryKind.CustomerInstrumentCollection, row, null,
                        instruments.TryGetValue(row.SourceId, out var instrument) ? instrument : null));
                    break;
                default:
                    return Refused(PartyLedgerOutcome.Unavailable);
            }
        }

        facts.AddRange(payments.Select(row => new PartyLedgerFact(PartyLedgerEntryKind.ManualBankPayment, row.Id,
            row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.PaymentId, null, null, null, null)));
        facts.AddRange(paymentReversals.Select(PaymentReversalFactOf));
        facts.AddRange(expenseReceivables.Select(ExpenseReceivableFactOf));
        foreach (var row in givenInstruments)
        {
            if (GivenInstrumentFactOf(row) is not { } fact)
            {
                return Refused(PartyLedgerOutcome.Unavailable);
            }

            facts.AddRange(fact);
        }

        foreach (var row in endorsements)
        {
            if (EndorsementFactsOf(row, partyId, accountId) is not { } endorsementFacts)
            {
                return Refused(PartyLedgerOutcome.Unavailable);
            }

            facts.AddRange(endorsementFacts);
        }

        foreach (var row in openItems)
        {
            if (OpenItemKind(row.Direction) is not { } kind)
            {
                return Refused(PartyLedgerOutcome.Unavailable);
            }

            facts.Add(new PartyLedgerFact(kind, row.Id, OpenItemDay(row.LedgerOn, row.CreatedAtUtc),
                row.CreatedAtUtc, row.CurrencyId, row.AmountText, row.Id, null, null, row.DocumentId, row.DueOn));
        }

        foreach (var row in cancellations)
        {
            if (CancellationFactOf(row) is not { } fact)
            {
                return Refused(PartyLedgerOutcome.Unavailable);
            }

            facts.Add(fact);
        }

        foreach (var row in openings)
        {
            if (OpeningFactOf(row) is not { } fact)
            {
                return Refused(PartyLedgerOutcome.Unavailable);
            }

            facts.Add(fact);
        }

        facts.AddRange(instrumentOpenings);
        facts.AddRange(transfers);
        facts.AddRange(conversions);
        facts.AddRange(cardPayments);
        if (facts.Count > maximumEntries)
            return await AfterReadAsync(context, PartyLedgerOutcome.TooManyEntries, cancellationToken);

        if (carry is not null)
        {
            if (!await PeriodCarryStillActiveAsync(carry.Proof, cancellationToken))
                return Refused(PartyLedgerOutcome.Unavailable);
            // The proof re-read is another await; do not disclose amounts using authority measured before it.
            amount = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedgerAmount, null, cancellationToken);
            again = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
            if (again != PermissionDecision.Allowed || !SameContext(context))
                return Refused(again == PermissionDecision.Unavailable ? PartyLedgerOutcome.Unavailable : PartyLedgerOutcome.Denied);
        }

        IReadOnlyList<PartyLedgerCurrency> currencies;
        try
        {
            // The private bridge result remains inside this owner calculation. Its caller always applies
            // the fresh outer disclosure to opening, running and closing balances before returning anything.
            currencies = PartyLedgerPolicy.Build(facts, projectInternalAmounts ? AmountDisclosure.Visible : Disclosure(amount), carry?.Balances);
        }
        catch (InvalidOperationException)
        {
            return Refused(PartyLedgerOutcome.Unavailable);
        }

        if (!SameContext(context)) return Refused(PartyLedgerOutcome.Denied);
        return new PartyLedgerResult(PartyLedgerOutcome.Found, new PartyLedgerView(context.CompanyId, partyId, accountId,
            from, to, carry is null ? PartyLedgerCarryForward.NoneOpen018 : PartyLedgerCarryForward.PeriodClosureVoucher,
            currencies, carry?.Proof));
    }

    /// <summary>
    /// F1b / API-04 (FNS-D6): the ledger's own rule over ALL of the account's recorded facts — no range, so no carry-forward
    /// question (OPEN-018) and no row cap — reduced to each currency's debit / credit totals and balance, plus what is still
    /// outstanding on OPEN receivable and payable items (MOD-15). The same two fresh authorities as the ledger; a money
    /// event kind the ledger does not know, or an amount that does not parse, makes the summary unavailable rather than wrong.
    /// </summary>
    public async Task<PartyBalanceResult> SummarizeAuthorizedAsync(FinanceContext context, PartyBalanceRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new PartyBalanceResult(PartyBalanceOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new PartyBalanceResult(BalanceRefusal(read), null);
        }

        if (request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty)
        {
            return new PartyBalanceResult(PartyBalanceOutcome.Invalid, null);
        }

        // The ledger authority is measured again after the reads and the amount authority decides the disclosure, at
        // the same point of the read as before the YOL-D143 report core was split out.
        return await SummarizeCoreAsync(context.CompanyId, request.PartyId, request.CompanyAccountId, async token =>
        {
            var amount = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedgerAmount, null, token);
            var again = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, token);
            return again != PermissionDecision.Allowed || !SameContext(context)
                ? new BalanceGate(new PartyBalanceResult(BalanceRefusal(again), null), AmountDisclosure.Unavailable)
                : new BalanceGate(null, Disclosure(amount));
        }, cancellationToken);
    }

    /// <summary>
    /// YOL-D143: the same all-time summary (<see cref="SummarizeAuthorizedAsync"/>'s own rule, facts and
    /// refusals) for the report centre's party balance list, WITHOUT authority: the consumer (the report centre) measures the
    /// party ledger read and amount permissions company-wide before and after asking. The amounts are therefore disclosed.
    /// It reads only the context company's rows (the tenant-filtered context) and writes nothing.
    /// </summary>
    internal Task<PartyBalanceResult> SummarizeForReportAsync(Guid companyId, Guid partyId, Guid accountId,
        CancellationToken cancellationToken) =>
        SummarizeCoreAsync(companyId, partyId, accountId,
            _ => Task.FromResult(new BalanceGate(null, AmountDisclosure.Visible)), cancellationToken);

    /// <summary>
    /// Pasif cari çekirdeği: the same all-time summary for <see cref="FinancePassivePartyGate"/>, read on the command's own
    /// <paramref name="database"/> (and so inside its transaction, after its account lock). The command has already passed
    /// its own authority; the amounts never leave the gate. The summary core reads only the database: the user, company
    /// context and permission dependencies belong to the authorized reads and are not used here.
    /// </summary>
    internal static Task<PartyBalanceResult> SummarizeForGateAsync(FinanceDbContext database, Guid companyId, Guid partyId,
        Guid accountId, CancellationToken cancellationToken) =>
        new PartyLedgerService(database, null!, null!, null!).SummarizeForReportAsync(companyId, partyId, accountId,
            cancellationToken);

    /// <summary>What the caller decides after the reads: a refusal to answer instead, or the disclosure of the amounts.</summary>
    private readonly record struct BalanceGate(PartyBalanceResult? Refusal, AmountDisclosure Disclosure);

    /// <summary>
    /// The one fact gathering and <see cref="PartyLedgerPolicy.Build"/> of the all-time summary. <paramref name="afterReads"/> runs
    /// once, after every read and before anything is built, exactly where the authorized summary measures its authorities.
    /// </summary>
    private async Task<PartyBalanceResult> SummarizeCoreAsync(Guid companyId, Guid partyId, Guid accountId,
        Func<CancellationToken, Task<BalanceGate>> afterReads, CancellationToken cancellationToken)
    {
        var take = PartyBalanceRules.MaximumFacts + 1;
        var moneyEvents = await dbContext.MoneyEvents.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId)
            .OrderBy(row => row.Id)
            .Take(take)
            .Select(row => new
            {
                row.Id, row.SourceId, row.Kind, row.CurrencyId, row.AmountText, row.OccurredOn, row.RecordedAtUtc,
            })
            .ToListAsync(cancellationToken);
        var payments = await dbContext.OutgoingMoneyEvents.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId)
            .OrderBy(row => row.Id)
            .Take(take)
            .Select(row => new { row.Id, row.CurrencyId, row.AmountText, row.OccurredOn, row.RecordedAtUtc })
            .ToListAsync(cancellationToken);
        var paymentReversals = await dbContext.OutgoingMoneyEventReversals.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId)
            .OrderBy(row => row.Id)
            .Take(take)
            .Select(row => new PaymentReversalFact(row.Id, row.ProposalId, row.PaymentId, row.CurrencyId,
                row.AmountText, row.OccurredOn, row.RecordedAtUtc))
            .ToListAsync(cancellationToken);
        var expenseReceivables = await ExpenseReceivableFactsAsync(partyId, accountId, null, null, take, cancellationToken);
        var givenInstruments = await GivenInstrumentFactsQuery(partyId, accountId)
            .OrderBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        var endorsements = await EndorsementFactsQuery(partyId, accountId)
            .OrderBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        var openItems = await dbContext.OpenItems.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId
                && row.SourceKind != ReopenedOpeningReceivableKind)
            .OrderBy(row => row.Id)
            .Take(take)
            .Select(row => new
            {
                row.Id, row.CurrencyId, row.OriginalAmountText, row.OutstandingAmountText, row.Status, row.Direction,
                row.CreatedAtUtc, row.LedgerOn,
            })
            .ToListAsync(cancellationToken);
        var cancellations = await CancellationsQuery(partyId, accountId)
            .OrderBy(row => row.OpenItemId)
            .Take(take)
            .ToListAsync(cancellationToken);
        var openings = await OpeningMovementsQuery(partyId, accountId)
            .OrderBy(row => row.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        var instrumentOpenings = await InstrumentOpeningFactsAsync(partyId, accountId, null, null, take, cancellationToken);
        var tooMany = moneyEvents.Count + payments.Count + paymentReversals.Count + expenseReceivables.Count + givenInstruments.Count
            + endorsements.Count + openItems.Count + cancellations.Count + openings.Count + instrumentOpenings.Count
            > PartyBalanceRules.MaximumFacts;
        var reversalSourceIds = tooMany
            ? []
            : moneyEvents.Where(row => row.Kind == MoneyEventKinds.ManualBankReceiptReversed)
                .Select(row => row.SourceId).ToList();
        var reversalOriginals = reversalSourceIds.Count == 0
            ? new HashSet<Guid>()
            : (await dbContext.ReversalProposals.AsNoTracking()
                .Where(row => row.ReversalSourceId.HasValue && reversalSourceIds.Contains(row.ReversalSourceId.Value))
                .Select(row => row.ReversalSourceId!.Value)
                .Concat(dbContext.ReceiptRejections.Where(row => reversalSourceIds.Contains(row.ReversalSourceId))
                    .Select(row => row.ReversalSourceId))
                .ToListAsync(cancellationToken)).ToHashSet();

        var transfers = await FinancePartyBalanceTransferLedger.ReadAsync(dbContext, partyId, accountId, null, null, cancellationToken);
        if (transfers is null) return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
        var conversions = await FinancePartyLedgerConversions.ReadAsync(dbContext, partyId, accountId, null, null, cancellationToken);
        if (conversions is null) return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
        var cardPayments = await CompanyCardPaymentFactsAsync(partyId, accountId, null, null, take, cancellationToken);
        if (cardPayments is null) return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
        tooMany |= cardPayments.Count > PartyBalanceRules.MaximumFacts;
        var currentOpenItems = await FinancePartyBalanceAssignment.OpenItemsOf(dbContext, partyId, accountId).AsNoTracking()
            .Where(row => row.Status == FinanceOpenItemStatuses.Open).OrderBy(row => row.Id).Take(take)
            .ToListAsync(cancellationToken);
        IReadOnlyList<FinanceOpenItemPosition> currentPositions;
        try { currentPositions = await FinancePartyBalanceAssignment.OpenPositionsAsync(dbContext, currentOpenItems, cancellationToken); }
        catch (InvalidOperationException) { return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null); }
        tooMany |= currentOpenItems.Count > PartyBalanceRules.MaximumFacts || transfers.Count > PartyBalanceRules.MaximumFacts;

        var gate = await afterReads(cancellationToken);
        if (gate.Refusal is { } refusal)
        {
            return refusal;
        }

        if (tooMany)
        {
            return new PartyBalanceResult(PartyBalanceOutcome.TooManyFacts, null);
        }

        var facts = new List<PartyLedgerFact>(moneyEvents.Count + payments.Count + openItems.Count);
        foreach (var row in moneyEvents)
        {
            PartyLedgerEntryKind kind;
            switch (row.Kind)
            {
                case MoneyEventKinds.ManualBankReceiptRecorded: kind = PartyLedgerEntryKind.ManualReceipt; break;
                // Like the ledger: a reversal whose original cannot be found is a broken invariant.
                case MoneyEventKinds.ManualBankReceiptReversed when reversalOriginals.Contains(row.SourceId):
                    kind = PartyLedgerEntryKind.ManualReceiptReversal;
                    break;
                case MoneyEventKinds.CustomerInstrumentCollected: kind = PartyLedgerEntryKind.CustomerInstrumentCollection; break;
                default: return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            }

            facts.Add(new PartyLedgerFact(kind, row.Id, row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText,
                row.Id, null, null, null, null));
        }

        facts.AddRange(payments.Select(row => new PartyLedgerFact(PartyLedgerEntryKind.ManualBankPayment, row.Id,
            row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.Id, null, null, null, null)));
        facts.AddRange(paymentReversals.Select(PaymentReversalFactOf));
        facts.AddRange(expenseReceivables.Select(ExpenseReceivableFactOf));
        foreach (var row in givenInstruments)
        {
            if (GivenInstrumentFactOf(row) is not { } fact)
            {
                return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            }

            facts.AddRange(fact);
        }

        foreach (var row in endorsements)
        {
            if (EndorsementFactsOf(row, partyId, accountId) is not { } endorsementFacts)
            {
                return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            }

            facts.AddRange(endorsementFacts);
        }

        var receivable = new Dictionary<Guid, FinanceExactDecimalText>();
        var payable = new Dictionary<Guid, FinanceExactDecimalText>();
        foreach (var row in openItems)
        {
            if (row.Direction is not (FinanceOpenItemDirectionCodes.Receivable or FinanceOpenItemDirectionCodes.Payable)
                || !FinanceExactDecimalText.TryParseNonNegative(row.OutstandingAmountText, out var outstanding))
            {
                return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            }

            facts.Add(new PartyLedgerFact(OpenItemKind(row.Direction)!.Value, row.Id,
                OpenItemDay(row.LedgerOn, row.CreatedAtUtc), row.CreatedAtUtc, row.CurrencyId, row.OriginalAmountText,
                row.Id, null, null, null, null));
        }

        foreach (var row in cancellations)
        {
            if (CancellationFactOf(row) is not { } fact)
            {
                return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            }

            facts.Add(fact);
        }

        foreach (var row in openings)
        {
            if (OpeningFactOf(row) is not { } fact)
            {
                return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            }

            facts.Add(fact);
        }

        facts.AddRange(instrumentOpenings);
        facts.AddRange(transfers);
        facts.AddRange(conversions);
        facts.AddRange(cardPayments);
        foreach (var position in currentPositions.Where(x => x.Balance.PartyId == partyId && x.Balance.CompanyAccountId == accountId))
        {
            var row = position.Source;
            if (row.Direction is not (FinanceOpenItemDirectionCodes.Receivable or FinanceOpenItemDirectionCodes.Payable)
                || !FinanceExactDecimalText.TryParseNonNegative(position.Balance.AvailableAmount, out var outstanding))
                return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
            var sums = row.Direction == FinanceOpenItemDirectionCodes.Receivable ? receivable : payable;
            sums[row.CurrencyId] = sums.TryGetValue(row.CurrencyId, out var sum) ? sum.Add(outstanding) : outstanding;
        }
        if (facts.Count > PartyBalanceRules.MaximumFacts) return new PartyBalanceResult(PartyBalanceOutcome.TooManyFacts, null);

        IReadOnlyList<PartyLedgerCurrency> ledger;
        try
        {
            ledger = PartyLedgerPolicy.Build(facts, gate.Disclosure);
        }
        catch (InvalidOperationException)
        {
            // A stored amount that does not parse is a broken invariant: the summary is withheld, never a partial sum.
            return new PartyBalanceResult(PartyBalanceOutcome.Unavailable, null);
        }

        var disclosure = gate.Disclosure;
        var byCurrency = ledger.ToDictionary(currency => currency.CurrencyId);
        var currencies = byCurrency.Keys.Union(receivable.Keys).Union(payable.Keys).OrderBy(id => id).Select(id =>
        {
            var zero = OpenAmount(new Dictionary<Guid, FinanceExactDecimalText>(), id, disclosure);
            var currency = byCurrency.GetValueOrDefault(id);
            return new PartyBalanceCurrency(id, currency?.DebitTotal ?? zero, currency?.CreditTotal ?? zero,
                currency?.ClosingBalance ?? new PartyLedgerBalanceView(disclosure == AmountDisclosure.Visible ? PartyLedgerBalanceSide.Zero : null, zero),
                OpenAmount(receivable, id, disclosure), OpenAmount(payable, id, disclosure));
        }).ToList();
        return new PartyBalanceResult(PartyBalanceOutcome.Found,
            new PartyBalanceView(companyId, partyId, accountId, currencies));
    }

    private static AmountView OpenAmount(Dictionary<Guid, FinanceExactDecimalText> sums, Guid currencyId,
        AmountDisclosure disclosure) =>
        disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible, new MoneyText(
                sums.TryGetValue(currencyId, out var sum) ? sum.Text : "0", currencyId))
            : new AmountView(disclosure, null);

    private static PartyBalanceOutcome BalanceRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? PartyBalanceOutcome.Unavailable : PartyBalanceOutcome.Denied;

    private static PartyLedgerFact Fact(PartyLedgerEntryKind kind, MoneyEventFact row, Guid? reversesSourceId,
        Guid? instrumentId) =>
        new PartyLedgerFact(kind, row.Id, row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.SourceId,
            reversesSourceId, instrumentId, null, null);

    /// <summary>A refusal found by the read is answered only while the actor may still read the ledger.</summary>
    private async Task<PartyLedgerResult> AfterReadAsync(FinanceContext context, PartyLedgerOutcome outcome,
        CancellationToken cancellationToken)
    {
        var again = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
        return again != PermissionDecision.Allowed || !SameContext(context)
            ? Refused(ReadRefusal(again))
            : Refused(outcome);
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static PartyLedgerResult Refused(PartyLedgerOutcome outcome) => new PartyLedgerResult(outcome, null);

    private static AmountDisclosure Disclosure(PermissionDecision decision) => decision switch
    {
        PermissionDecision.Allowed => AmountDisclosure.Visible,
        PermissionDecision.Denied => AmountDisclosure.Redacted,
        _ => AmountDisclosure.Unavailable,
    };

    private static PartyLedgerOutcome ReadRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? PartyLedgerOutcome.Unavailable : PartyLedgerOutcome.Denied;

    private sealed record MoneyEventFact(Guid Id, Guid SourceId, int Kind, Guid CurrencyId, string AmountText,
        DateOnly OccurredOn, DateTimeOffset RecordedAtUtc);

    private sealed record PaymentFact(Guid Id, Guid PaymentId, Guid CurrencyId, string AmountText, DateOnly OccurredOn,
        DateTimeOffset RecordedAtUtc);

    /// <summary>API-23: an approved payment reversal counter-event; its source is the proposal, it reverses the payment.</summary>
    private sealed record PaymentReversalFact(Guid Id, Guid ProposalId, Guid PaymentId, Guid CurrencyId,
        string AmountText, DateOnly OccurredOn, DateTimeOffset RecordedAtUtc);

    /// <summary>
    /// FNS-D249 (2a): the receivables of this party account from rejected direct expense payments made to it — the rejection
    /// row (its day, amount and currency), its source the payment. inceleme: the range, the order and the page are applied
    /// to the stored rows in SQL, and only then projected (a filter on a constructed record is not translatable).
    /// </summary>
    private async Task<List<PaymentFact>> ExpenseReceivableFactsAsync(Guid partyId, Guid accountId, DateOnly? from, DateOnly? to,
        int take, CancellationToken cancellationToken)
    {
        var rows = from rejection in dbContext.ExpensePaymentRejections.AsNoTracking()
                   join payment in dbContext.ExpensePayments.AsNoTracking() on rejection.PaymentId equals payment.Id
                   where rejection.Disposition == ExpensePaymentRejectionDispositions.Receivable
                       && payment.PayeeKind == ExpensePaymentPayeeKinds.Party && payment.PayeePartyId == partyId
                       && payment.PayeePartyAccountId == accountId
                   select rejection;
        if (from is { } first) rows = rows.Where(row => row.OccurredOn >= first);
        if (to is { } last) rows = rows.Where(row => row.OccurredOn <= last);
        var ordered = from.HasValue || to.HasValue
            ? rows.OrderBy(row => row.OccurredOn).ThenBy(row => row.Id)
            : rows.OrderBy(row => row.Id);
        return await ordered.Take(take)
            .Select(row => new PaymentFact(row.Id, row.PaymentId, row.CurrencyId, row.AmountText, row.OccurredOn, row.RejectedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private static PartyLedgerFact ExpenseReceivableFactOf(PaymentFact row) =>
        new PartyLedgerFact(PartyLedgerEntryKind.ExpensePaymentReceivable, row.Id, row.OccurredOn, row.RecordedAtUtc,
            row.CurrencyId, row.AmountText, row.PaymentId, null, null, null, null);

    private static PartyLedgerFact PaymentReversalFactOf(PaymentReversalFact row) =>
        new PartyLedgerFact(PartyLedgerEntryKind.ManualBankPaymentReversal, row.Id, row.OccurredOn, row.RecordedAtUtc,
            row.CurrencyId, row.AmountText, row.ProposalId, row.PaymentId, null, null, null);

    /// <summary>
    /// P2-f1b (SINAN-CEVAP 7555933914 item 3): the account's given-instrument PARTY facts — the issue (the supplier's debt
    /// closes) and a return / cancellation (it reopens). The payment movement is a bank outflow only and is not read here.
    /// </summary>
    private IQueryable<GivenInstrumentFact> GivenInstrumentFactsQuery(Guid partyId, Guid accountId) =>
        dbContext.GivenInstrumentMovements.AsNoTracking()
            .Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId
                && row.ToStatus != (int)GivenInstrumentStatus.Paid)
            .Select(row => new GivenInstrumentFact
            {
                Id = row.Id,
                InstrumentId = row.InstrumentId,
                FromStatus = row.FromStatus,
                ToStatus = row.ToStatus,
                CurrencyId = row.CurrencyId,
                AmountText = row.AmountText,
                OccurredOn = row.OccurredOn,
                RecordedAtUtc = row.RecordedAtUtc,
            });

    private sealed class GivenInstrumentFact
    {
        public Guid Id { get; init; }
        public Guid InstrumentId { get; init; }
        public int? FromStatus { get; init; }
        public int ToStatus { get; init; }
        public Guid CurrencyId { get; init; }
        public string AmountText { get; init; } = string.Empty;
        public DateOnly OccurredOn { get; init; }
        public DateTimeOffset RecordedAtUtc { get; init; }
    }

    /// <summary>
    /// The issue is a debit, a return / cancellation of an issued instrument its reverse; P2-f2: an opening reversal writes
    /// no row (the issue and the opening debt cancel out); anything else is broken (null).
    /// </summary>
    private static IReadOnlyList<PartyLedgerFact>? GivenInstrumentFactOf(GivenInstrumentFact row) => (row.FromStatus, row.ToStatus) switch
    {
        (null, (int)GivenInstrumentStatus.Issued) => [new PartyLedgerFact(PartyLedgerEntryKind.GivenInstrumentIssue, row.Id,
            row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.InstrumentId, null, row.InstrumentId,
            null, null)],
        ((int)GivenInstrumentStatus.Issued, (int)GivenInstrumentStatus.Returned or (int)GivenInstrumentStatus.Cancelled) =>
            [new PartyLedgerFact(PartyLedgerEntryKind.GivenInstrumentReversal, row.Id, row.OccurredOn, row.RecordedAtUtc,
                row.CurrencyId, row.AmountText, row.InstrumentId, row.InstrumentId, row.InstrumentId, null, null)],
        ((int)GivenInstrumentStatus.Issued, (int)GivenInstrumentStatus.OpeningReversed) => [],
        _ => null,
    };

    /// <summary>
    /// P2-f1a (SINAN-CEVAP 7555933914 item 1): the endorsement PARTY steps that touch the account — the movements that
    /// name an endorsee (the database admits that only on the endorsement and on the dishonour after it), where the
    /// account is the instrument's customer account or the endorsee supplier account. Amount and currency are the
    /// instrument's face value (they never change).
    /// </summary>
    private IQueryable<EndorsementFact> EndorsementFactsQuery(Guid partyId, Guid accountId) =>
        from movement in dbContext.CustomerInstrumentMovements.AsNoTracking()
        join instrument in dbContext.CustomerInstruments.AsNoTracking() on movement.InstrumentId equals instrument.Id
        where movement.EndorseePartyId != null
            && ((instrument.PartyId == partyId && instrument.CompanyAccountId == accountId)
                || (movement.EndorseePartyId == partyId && movement.EndorseeCompanyAccountId == accountId))
        select new EndorsementFact
        {
            Id = movement.Id,
            InstrumentId = movement.InstrumentId,
            FromStatus = movement.FromStatus,
            ToStatus = movement.ToStatus,
            CustomerPartyId = instrument.PartyId,
            CustomerAccountId = instrument.CompanyAccountId,
            EndorseePartyId = movement.EndorseePartyId,
            EndorseeAccountId = movement.EndorseeCompanyAccountId,
            CurrencyId = instrument.CurrencyId,
            AmountText = instrument.AmountText,
            OccurredOn = movement.OccurredOn,
            RecordedAtUtc = movement.RecordedAtUtc,
            OpeningStatus = instrument.OpeningStatus,
        };

    private sealed class EndorsementFact
    {
        public Guid Id { get; init; }
        public Guid InstrumentId { get; init; }
        public int? FromStatus { get; init; }
        public int ToStatus { get; init; }
        public Guid CustomerPartyId { get; init; }
        public Guid CustomerAccountId { get; init; }
        public Guid? EndorseePartyId { get; init; }
        public Guid? EndorseeAccountId { get; init; }
        public Guid CurrencyId { get; init; }
        public string AmountText { get; init; } = string.Empty;
        public DateOnly OccurredOn { get; init; }
        public DateTimeOffset RecordedAtUtc { get; init; }
        public int? OpeningStatus { get; init; }
    }

    /// <summary>
    /// The account's rows of one endorsement step: the customer side and/or the supplier side (the endorsement refuses
    /// the instrument's own account, so normally exactly one). Any other step, or a step touching neither side, is a
    /// broken invariant (null: the read is unavailable, never a silent omission).
    /// </summary>
    private static IReadOnlyList<PartyLedgerFact>? EndorsementFactsOf(EndorsementFact row, Guid partyId, Guid accountId)
    {
        var endorsement = row.FromStatus == (int)CustomerInstrumentStatus.InPortfolio
            && row.ToStatus == (int)CustomerInstrumentStatus.Endorsed;
        // FNS-D276: the revoked settlement (EndorsementSettled → Bounced / Protested) is the endorsed dishonour too.
        var dishonour = CustomerInstrumentRules.IsEndorsedDishonour((CustomerInstrumentStatus?)row.FromStatus,
            (CustomerInstrumentStatus)row.ToStatus);
        if (!endorsement && !dishonour)
        {
            return null;
        }

        var facts = new List<PartyLedgerFact>(2);
        // P2-f2: an opening instrument whose receivable the opening already closed (Mikro's way) is not credited to the
        // customer again by a later endorsement; only the supplier's row is written. Its dishonour re-opens both.
        var customerAlreadyCredited = endorsement && CustomerInstrumentOpening.ClosedReceivable(row.OpeningStatus);
        var touchesCustomer = row.CustomerPartyId == partyId && row.CustomerAccountId == accountId;
        if (touchesCustomer && !customerAlreadyCredited)
        {
            facts.Add(new PartyLedgerFact(endorsement ? PartyLedgerEntryKind.CustomerInstrumentEndorsement
                    : PartyLedgerEntryKind.CustomerInstrumentEndorsementReversal, row.Id, row.OccurredOn,
                row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.InstrumentId, endorsement ? null : row.InstrumentId,
                row.InstrumentId, null, null));
        }

        if (row.EndorseePartyId == partyId && row.EndorseeAccountId == accountId)
        {
            facts.Add(new PartyLedgerFact(endorsement ? PartyLedgerEntryKind.EndorsedInstrumentToSupplier
                    : PartyLedgerEntryKind.EndorsedInstrumentToSupplierReversal, row.Id, row.OccurredOn,
                row.RecordedAtUtc, row.CurrencyId, row.AmountText, row.InstrumentId, endorsement ? null : row.InstrumentId,
                row.InstrumentId, null, null));
        }

        return facts.Count == 0 && !(touchesCustomer && customerAlreadyCredited) ? null : facts;
    }

    /// <summary>
    /// F2b: the account's invoice-cancellation reversals — one per cancelled open item, with the item's direction and the
    /// cancellation instant. Tenant-filtered like every other read here.
    /// </summary>
    private IQueryable<CancellationFact> CancellationsQuery(Guid partyId, Guid accountId) =>
        from item in dbContext.InvoiceCancellationItems.AsNoTracking()
        join cancellation in dbContext.InvoiceCancellations.AsNoTracking()
            on new { item.CompanyId, Id = item.CancellationId } equals new { cancellation.CompanyId, cancellation.Id }
        join openItem in dbContext.OpenItems.AsNoTracking()
            on new { item.CompanyId, Id = item.OpenItemId } equals new { openItem.CompanyId, openItem.Id }
        where openItem.PartyId == partyId && openItem.CompanyAccountId == accountId
        select new CancellationFact
        {
            OpenItemId = openItem.Id,
            DocumentId = openItem.SourceId,
            CurrencyId = openItem.CurrencyId,
            AmountText = item.ReversedAmountText,
            CancelledAtUtc = cancellation.CancelledAtUtc,
            Direction = openItem.Direction,
        };

    /// <summary>A reversal's row, the reverse side of its open item; an unknown direction is a broken invariant.</summary>
    private static PartyLedgerFact? CancellationFactOf(CancellationFact row) =>
        CancellationKind(row.Direction) is { } kind
            ? new PartyLedgerFact(kind, row.OpenItemId, FinanceBusinessDay.DateOf(row.CancelledAtUtc),
                row.CancelledAtUtc, row.CurrencyId, row.AmountText, row.OpenItemId, row.OpenItemId, null, row.DocumentId,
                null)
            : null;

    /// <summary>A member-initialised projection, so the date filter and order still translate to SQL.</summary>
    private sealed class CancellationFact
    {
        public Guid OpenItemId { get; init; }
        public Guid DocumentId { get; init; }
        public Guid CurrencyId { get; init; }
        public string AmountText { get; init; } = string.Empty;
        public DateTimeOffset CancelledAtUtc { get; init; }
        public int Direction { get; init; }
    }

    private static PartyLedgerEntryKind? CancellationKind(int direction) => direction switch
    {
        FinanceOpenItemDirectionCodes.Receivable => PartyLedgerEntryKind.OpenItemCancellation,
        FinanceOpenItemDirectionCodes.Payable => PartyLedgerEntryKind.PayableOpenItemCancellation,
        _ => null,
    };

    /// <summary>
    /// FIN-S9 (FNS-D84/D85): the approved party opening's one movement and, when it was reversed, the reversal movement —
    /// on the opening's AsOfDate, in its currency and exact amount. The source is the opening; the reversal names it. No
    /// open item is created for an opening (not decided).
    /// </summary>
    private IQueryable<OpeningFact> OpeningMovementsQuery(Guid partyId, Guid accountId) =>
        dbContext.OpeningBalanceMovements.AsNoTracking()
            .Where(row => row.TargetKind == FinanceOpeningBalanceService.PartyAccountKind
                && row.PartyId == partyId && row.TargetId == accountId)
            .Select(row => new OpeningFact
            {
                Id = row.Id,
                OpeningBalanceId = row.OpeningBalanceId,
                Kind = row.Kind,
                Direction = row.Direction,
                CurrencyId = row.CurrencyId,
                AmountText = row.AmountText,
                OccurredOn = row.OccurredOn,
                RecordedAtUtc = row.RecordedAtUtc,
            });

    // Member bindings keep the later date predicate, ordering and cap translatable to SQL.
    private sealed class OpeningFact
    {
        public Guid Id { get; init; }
        public Guid OpeningBalanceId { get; init; }
        public int Kind { get; init; }
        public int? Direction { get; init; }
        public Guid CurrencyId { get; init; }
        public string AmountText { get; init; } = string.Empty;
        public DateOnly OccurredOn { get; init; }
        public DateTimeOffset RecordedAtUtc { get; init; }
    }

    private static PartyLedgerFact? OpeningFactOf(OpeningFact row)
    {
        PartyLedgerEntryKind? kind = (row.Kind, row.Direction) switch
        {
            (FinanceOpeningBalanceService.OpeningMovement, FinanceOpeningBalanceService.DebitDirection) =>
                PartyLedgerEntryKind.OpeningBalanceDebit,
            (FinanceOpeningBalanceService.OpeningMovement, FinanceOpeningBalanceService.CreditDirection) =>
                PartyLedgerEntryKind.OpeningBalanceCredit,
            (FinanceOpeningBalanceService.ReversalMovement, FinanceOpeningBalanceService.DebitDirection) =>
                PartyLedgerEntryKind.OpeningBalanceDebitReversal,
            (FinanceOpeningBalanceService.ReversalMovement, FinanceOpeningBalanceService.CreditDirection) =>
                PartyLedgerEntryKind.OpeningBalanceCreditReversal,
            _ => null,
        };
        return kind is not { } known
            ? null
            : new PartyLedgerFact(known, row.Id, row.OccurredOn, row.RecordedAtUtc, row.CurrencyId, row.AmountText,
                row.OpeningBalanceId,
                row.Kind == FinanceOpeningBalanceService.ReversalMovement ? row.OpeningBalanceId : null,
                null, null, null);
    }

    private sealed record OpenItemFact(Guid Id, Guid DocumentId, Guid CurrencyId, string AmountText, DateOnly? DueOn,
        DateTimeOffset CreatedAtUtc, int Direction, DateOnly? LedgerOn);

    /// <summary>FNS-D310: an opening item stands on its stored ledger day; any other item on the day Finance admitted it.</summary>
    private static DateOnly OpenItemDay(DateOnly? ledgerOn, DateTimeOffset createdAtUtc) =>
        ledgerOn ?? FinanceBusinessDay.DateOf(createdAtUtc);

    /// <summary>MOD-15: a receivable is the party's debt (debit), a payable the company's debt to it (credit).</summary>
    private static PartyLedgerEntryKind? OpenItemKind(int direction) => direction switch
    {
        FinanceOpenItemDirectionCodes.Receivable => PartyLedgerEntryKind.OpenItem,
        FinanceOpenItemDirectionCodes.Payable => PartyLedgerEntryKind.PayableOpenItem,
        _ => null,
    };
}
