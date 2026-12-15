using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// H-3 (FNS-D204: "günlük kasa raporu"): the daily cash and bank report, read from the SAME internal treasury ledger as the
/// H-2 balance (<see cref="FinanceTreasuryLedger.ReadEntriesAsync"/>), fact by fact — no second ledger and no second rule of
/// what money is. For each approved bank account and each approved or passive cash account of the context company the ledger
/// is read through the reported day once: the facts before the day are the opening balance, all of them the closing balance
/// (the H-2 balance through the day), and the day's facts are the day's movements and its two sides, so opening + incoming −
/// outgoing = closing by construction. Totals per kind and currency and per currency are sums of the same facts; different
/// currencies are never summed (FNS-D6). <c>finance.treasury-balance.read</c> is measured before and after the read; a ledger
/// any account cannot tell makes the whole report Unavailable, never a zero. No-tracking reads; nothing is saved.
/// </summary>
public sealed class FinanceDailyTreasuryReportService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    TimeProvider timeProvider) : IFinanceDailyTreasuryReportReadV1
{
    public async Task<FinanceDailyTreasuryReportResultV1> ReadAuthorizedAsync(
        FinanceContext context,
        DateOnly? businessDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Answer(FinanceDailyTreasuryReportOutcomeV1.Denied);
        }

        var before = await permissions.CheckAsync(context, FinanceAction.ReadTreasuryBalances, null, cancellationToken);
        if (before != PermissionDecision.Allowed || !SameContext(context))
        {
            return Answer(Refusal(before));
        }

        DateOnly day;
        if (businessDate is { } requested)
        {
            day = requested;
        }
        else if (!FinanceBusinessDay.TryToday(timeProvider, out day))
        {
            return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
        }

        // The opening balance is the previous day's closing; the first calendar day has none to report.
        if (day == DateOnly.MinValue)
        {
            return Answer(FinanceDailyTreasuryReportOutcomeV1.Invalid);
        }

        var banks = await dbContext.BankAccounts.AsNoTracking()
            .Where(row => row.CompanyId == context.CompanyId && row.Status == FinanceBankAccountService.Approved)
            .Select(row => new { row.Id, row.DisplayName, row.CurrencyId })
            .ToListAsync(cancellationToken);
        var cash = await dbContext.CashAccounts.AsNoTracking()
            .Where(row => row.CompanyId == context.CompanyId
                && (row.Status == FinanceCashAccountService.Approved || row.Status == FinanceCashAccountService.Passive))
            .Select(row => new { row.Id, row.DisplayName, row.CurrencyId })
            .ToListAsync(cancellationToken);
        var accounts = banks.Select(row => (Kind: FinanceTreasuryAccountKindV1.Bank, row.Id, row.DisplayName, row.CurrencyId))
            .OrderBy(row => row.DisplayName, StringComparer.Ordinal).ThenBy(row => row.Id)
            .Concat(cash.Select(row => (Kind: FinanceTreasuryAccountKindV1.Cash, row.Id, row.DisplayName, row.CurrencyId))
                .OrderBy(row => row.DisplayName, StringComparer.Ordinal).ThenBy(row => row.Id))
            .ToList();

        var ledger = new FinanceTreasuryLedger(dbContext, companyContext);
        var read = new List<AccountFacts>(accounts.Count);
        var movementCount = 0;
        foreach (var account in accounts)
        {
            if (account.CurrencyId == Guid.Empty)
            {
                return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
            }

            var ledgerKind = account.Kind == FinanceTreasuryAccountKindV1.Bank
                ? ExpensePaymentSourceKind.Bank : ExpensePaymentSourceKind.Cash;
            var entries = await ledger.ReadEntriesAsync(context.CompanyId, ledgerKind, account.Id, account.CurrencyId,
                cancellationToken, day);
            // A dated read dates every fact; an undated one here would be a ledger this report cannot place.
            if (entries is null || entries.Any(entry => entry.OccurredOn is null || entry.OccurredOn > day))
            {
                return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
            }

            movementCount += entries.Count(entry => entry.OccurredOn == day);
            if (movementCount > FinanceDailyTreasuryReportRules.MaximumMovements)
            {
                return Answer(FinanceDailyTreasuryReportOutcomeV1.TooManyMovements);
            }

            read.Add(new AccountFacts(account.Kind, account.Id, account.DisplayName, account.CurrencyId, day, entries));
        }

        var details = await ReadDetailsAsync(context.CompanyId,
            read.SelectMany(account => account.Day).ToList(), cancellationToken);
        if (details is null)
        {
            return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
        }

        var reportAccounts = new List<FinanceDailyTreasuryAccountV1>(read.Count);
        foreach (var account in read)
        {
            var figures = Figures.Of(account.Entries, day);
            if (figures is null)
            {
                return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
            }

            reportAccounts.Add(new FinanceDailyTreasuryAccountV1(account.Kind, account.AccountId, account.DisplayName,
                account.CurrencyId, figures.Opening, figures.Incoming, figures.Outgoing, figures.Closing,
                [.. account.Day.OrderBy(entry => (int)Source(entry.Source))
                    .ThenBy(entry => details.Number(entry) ?? string.Empty, StringComparer.Ordinal)
                    .ThenBy(entry => entry.SourceId)
                    .ThenBy(entry => entry.AmountText, StringComparer.Ordinal)
                    .Select(entry => new FinanceDailyTreasuryMovementV1(Source(entry.Source), entry.SourceId,
                        entry.Incoming ? FinanceDailyTreasuryMovementDirectionV1.Incoming : FinanceDailyTreasuryMovementDirectionV1.Outgoing,
                        entry.AmountText, details.Number(entry), entry.PartyId, null, details.Description(entry)))]));
        }

        var kindTotals = new List<FinanceDailyTreasuryTotalV1>();
        foreach (var group in read.GroupBy(account => (account.Kind, account.CurrencyId))
                     .OrderBy(group => group.Key.Kind).ThenBy(group => group.Key.CurrencyId))
        {
            var figures = Figures.Of(group.SelectMany(account => account.Entries).ToList(), day);
            if (figures is null) return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
            kindTotals.Add(new FinanceDailyTreasuryTotalV1(group.Key.Kind, group.Key.CurrencyId, group.Count(),
                figures.Opening, figures.Incoming, figures.Outgoing, figures.Closing));
        }

        var companyTotals = new List<FinanceDailyTreasuryTotalV1>();
        foreach (var group in read.GroupBy(account => account.CurrencyId).OrderBy(group => group.Key))
        {
            var figures = Figures.Of(group.SelectMany(account => account.Entries).ToList(), day);
            if (figures is null) return Answer(FinanceDailyTreasuryReportOutcomeV1.Unavailable);
            companyTotals.Add(new FinanceDailyTreasuryTotalV1(null, group.Key, group.Count(),
                figures.Opening, figures.Incoming, figures.Outgoing, figures.Closing));
        }

        var after = await permissions.CheckAsync(context, FinanceAction.ReadTreasuryBalances, null, cancellationToken);
        if (after != PermissionDecision.Allowed || !SameContext(context))
        {
            return Answer(Refusal(after));
        }

        return new FinanceDailyTreasuryReportResultV1(FinanceDailyTreasuryReportOutcomeV1.Found,
            new FinanceDailyTreasuryReportV1(context.CompanyId, day, reportAccounts, kindTotals, companyTotals));
    }

    /// <summary>
    /// The document number and description of the day's facts whose ledger row does not carry them: a receipt's source, a
    /// payment, a given instrument and a credit account. Only the context company's rows are read; a missing row leaves the
    /// fields null (the movement and its amount stay).
    /// </summary>
    private async Task<Details?> ReadDetailsAsync(Guid companyId, IReadOnlyList<FinanceTreasuryLedgerEntry> day,
        CancellationToken cancellationToken)
    {
        Guid[] receiptIds = [.. day.Where(entry => entry.Source is FinanceTreasuryLedgerSource.Receipt
                or FinanceTreasuryLedgerSource.ReceiptReversal or FinanceTreasuryLedgerSource.CustomerInstrumentCollection
                && entry.DocumentNumber is null)
            .Select(entry => entry.SourceId).Distinct()];
        Guid[] paymentIds = [.. day.Where(entry => entry.Source is FinanceTreasuryLedgerSource.Payment
                or FinanceTreasuryLedgerSource.PaymentReversal)
            .Select(entry => entry.SourceId).Distinct()];
        Guid[] instrumentIds = [.. day.Where(entry => entry.Source == FinanceTreasuryLedgerSource.GivenInstrumentPayment)
            .Select(entry => entry.LookupId ?? Guid.Empty).Distinct()];
        Guid[] creditIds = [.. day.Where(entry => entry.Source is FinanceTreasuryLedgerSource.CreditDrawdown
                or FinanceTreasuryLedgerSource.CreditRepayment)
            .Select(entry => entry.LookupId ?? Guid.Empty).Distinct()];

        List<Detail> receipts = receiptIds.Length == 0 ? [] : await dbContext.ReceiptDrafts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && receiptIds.Contains(row.Id))
            .Select(row => new Detail(row.Id, row.DocumentNumber, row.Description))
            .ToListAsync(cancellationToken);
        List<Detail> payments = paymentIds.Length == 0 ? [] : await dbContext.ManualBankPayments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && paymentIds.Contains(row.Id))
            .Select(row => new Detail(row.Id, row.DocumentNumber, row.Description))
            .ToListAsync(cancellationToken);
        List<Detail> instruments = instrumentIds.Length == 0 ? [] : await dbContext.GivenInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && instrumentIds.Contains(row.Id))
            .Select(row => new Detail(row.Id, row.SerialNumber, row.Description))
            .ToListAsync(cancellationToken);
        List<Detail> credits = creditIds.Length == 0 ? [] : await dbContext.CreditAccounts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && creditIds.Contains(row.Id))
            .Select(row => new Detail(row.Id, row.ContractReference, row.LenderName))
            .ToListAsync(cancellationToken);

        static Dictionary<Guid, Detail>? Index(List<Detail> rows) =>
            rows.Count == rows.Select(row => row.Id).Distinct().Count() ? rows.ToDictionary(row => row.Id) : null;
        var receiptIndex = Index(receipts);
        var paymentIndex = Index(payments);
        var instrumentIndex = Index(instruments);
        var creditIndex = Index(credits);
        return receiptIndex is null || paymentIndex is null || instrumentIndex is null || creditIndex is null
            ? null
            : new Details(receiptIndex, paymentIndex, instrumentIndex, creditIndex);
    }

    internal static FinanceDailyTreasuryMovementSourceV1 Source(FinanceTreasuryLedgerSource source) => source switch
    {
        FinanceTreasuryLedgerSource.OpeningBalance => FinanceDailyTreasuryMovementSourceV1.OpeningBalance,
        FinanceTreasuryLedgerSource.OpeningBalanceReversal => FinanceDailyTreasuryMovementSourceV1.OpeningBalanceReversal,
        FinanceTreasuryLedgerSource.CreditDrawdown => FinanceDailyTreasuryMovementSourceV1.CreditDrawdown,
        FinanceTreasuryLedgerSource.CreditRepayment => FinanceDailyTreasuryMovementSourceV1.CreditRepayment,
        FinanceTreasuryLedgerSource.Receipt => FinanceDailyTreasuryMovementSourceV1.Receipt,
        FinanceTreasuryLedgerSource.ReceiptReversal => FinanceDailyTreasuryMovementSourceV1.ReceiptReversal,
        FinanceTreasuryLedgerSource.CustomerInstrumentCollection => FinanceDailyTreasuryMovementSourceV1.CustomerInstrumentCollection,
        FinanceTreasuryLedgerSource.Payment => FinanceDailyTreasuryMovementSourceV1.Payment,
        FinanceTreasuryLedgerSource.PaymentReversal => FinanceDailyTreasuryMovementSourceV1.PaymentReversal,
        FinanceTreasuryLedgerSource.GivenInstrumentPayment => FinanceDailyTreasuryMovementSourceV1.GivenInstrumentPayment,
        FinanceTreasuryLedgerSource.ExpensePayment => FinanceDailyTreasuryMovementSourceV1.ExpensePayment,
        FinanceTreasuryLedgerSource.TransferOut => FinanceDailyTreasuryMovementSourceV1.TransferOut,
        FinanceTreasuryLedgerSource.TransferIn => FinanceDailyTreasuryMovementSourceV1.TransferIn,
        _ => throw new InvalidOperationException("Unknown treasury ledger source."),
    };

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated
        && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);

    private static FinanceDailyTreasuryReportOutcomeV1 Refusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable
            ? FinanceDailyTreasuryReportOutcomeV1.Unavailable
            : FinanceDailyTreasuryReportOutcomeV1.Denied;

    private static FinanceDailyTreasuryReportResultV1 Answer(FinanceDailyTreasuryReportOutcomeV1 outcome) => new(outcome, null);

    private sealed record AccountFacts(
        FinanceTreasuryAccountKindV1 Kind,
        Guid AccountId,
        string DisplayName,
        Guid CurrencyId,
        DateOnly ReportDay,
        IReadOnlyList<FinanceTreasuryLedgerEntry> Entries)
    {
        public IReadOnlyList<FinanceTreasuryLedgerEntry> Day { get; } =
            [.. Entries.Where(entry => entry.OccurredOn == ReportDay)];
    }

    /// <summary>Opening, the day's two sides and closing, each the exact sum of the same ledger facts.</summary>
    private sealed record Figures(string Opening, string Incoming, string Outgoing, string Closing)
    {
        public static Figures? Of(IReadOnlyList<FinanceTreasuryLedgerEntry> entries, DateOnly day)
        {
            var opening = Balance(entries.Where(entry => entry.OccurredOn < day));
            var closing = Balance(entries);
            var sides = Balance(entries.Where(entry => entry.OccurredOn == day));
            return opening is null || closing is null || sides is null
                ? null
                : new Figures(FinanceTreasuryBalanceReadService.SignedText(opening), sides.Incoming.Text, sides.Outgoing.Text,
                    FinanceTreasuryBalanceReadService.SignedText(closing));
        }

        private static FinanceTreasuryBalance? Balance(IEnumerable<FinanceTreasuryLedgerEntry> entries)
        {
            var list = entries.ToList();
            return FinanceTreasuryBalance.TryCreate(
                list.Where(entry => entry.Incoming).Select(entry => entry.AmountText),
                list.Where(entry => !entry.Incoming).Select(entry => entry.AmountText));
        }
    }

    private sealed record Detail(Guid Id, string? Number, string? Text);

    private sealed record Details(
        IReadOnlyDictionary<Guid, Detail> Receipts,
        IReadOnlyDictionary<Guid, Detail> Payments,
        IReadOnlyDictionary<Guid, Detail> Instruments,
        IReadOnlyDictionary<Guid, Detail> Credits)
    {
        // A blank (empty or whitespace-only) stored text is no text: the answer carries null, never a blank string.
        public string? Number(FinanceTreasuryLedgerEntry entry) => Text(entry.DocumentNumber) ?? Text(Lookup(entry)?.Number);

        public string? Description(FinanceTreasuryLedgerEntry entry) => Text(entry.Description) ?? Text(Lookup(entry)?.Text);

        private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

        private Detail? Lookup(FinanceTreasuryLedgerEntry entry) => entry.Source switch
        {
            FinanceTreasuryLedgerSource.Receipt or FinanceTreasuryLedgerSource.ReceiptReversal
                or FinanceTreasuryLedgerSource.CustomerInstrumentCollection => Receipts.GetValueOrDefault(entry.SourceId),
            FinanceTreasuryLedgerSource.Payment or FinanceTreasuryLedgerSource.PaymentReversal =>
                Payments.GetValueOrDefault(entry.SourceId),
            FinanceTreasuryLedgerSource.GivenInstrumentPayment => Instruments.GetValueOrDefault(entry.LookupId ?? Guid.Empty),
            FinanceTreasuryLedgerSource.CreditDrawdown or FinanceTreasuryLedgerSource.CreditRepayment =>
                Credits.GetValueOrDefault(entry.LookupId ?? Guid.Empty),
            _ => null,
        };
    }
}
