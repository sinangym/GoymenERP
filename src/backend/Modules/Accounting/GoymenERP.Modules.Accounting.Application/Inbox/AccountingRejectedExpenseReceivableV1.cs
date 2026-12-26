using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed record AccountingRejectedPayeeV1(string? Kind, Guid? EmployeeId, Guid? PartyId, Guid? PartyAccountId);

public sealed record AccountingRejectedTlEquivalentV1(string? State, string? Amount);

public sealed record AccountingRejectedTreasuryV1(string? SourceKind, Guid AccountId);

/// <summary>
/// FNS-D249: the keys Accounting reads of a rejected expense payment whose money is still out. A claim payment names its claim and its
/// employee; an expense payment names its payee.
/// </summary>
public sealed record AccountingRejectedExpenseEventV1(Guid EventId, Guid CompanyId, Guid PaymentId, string? PaymentVersion, AccountingRejectedPayeeV1? Payee,
    Guid? ClaimId, Guid? EmployeeId, Guid? ReceivableAdvanceId, Guid CurrencyId, string? Amount, AccountingRejectedTlEquivalentV1? TlEquivalent,
    DateOnly RejectedOn, Guid RejectedBy, string? Reason, AccountingRejectedTreasuryV1? OriginalTreasury);

/// <summary>What the first payment's own posted voucher booked on one account.</summary>
public sealed record AccountingPostedExpenseLineV1(string MappingKey, int Side, Guid AccountId, decimal Amount);

/// <summary>
/// FNS-D249: the money did not come back, so the payment is not taken back: whoever received it owes it. The receivable is debited and the
/// first payment's own posted expense and VAT lines are credited, on the accounts they were booked on, so they close to the last kuruş. Cash
/// and bank are not touched.
/// </summary>
public static class AccountingRejectedExpenseReceivableV1
{
    internal const string ExpensePaymentRejected = AccountingEmployeeExpenseInboxV1.ExpensePaymentRejectedToReceivable;
    internal const string ClaimPaymentRejected = AccountingEmployeeExpenseInboxV1.ClaimPaymentRejectedToReceivable;
    internal const string ReceivableKey = "rejected-expense-receivable";
    public const string PostedLineKey = "posted-expense";

    internal const string OriginalPending = AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalPending;
    internal const string OriginalMismatch = AccountingSourceDocumentAdmissionReasonsV1.RejectedExpenseOriginalMismatch;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static AccountingRejectedExpenseEventV1 Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (inboxEvent.SourceName != AccountingFinancePartyMovementEventV1.SourceName || inboxEvent.Version != 1
            || inboxEvent.EventType is not (ExpensePaymentRejected or ClaimPaymentRejected))
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        AccountingRejectedExpenseEventV1? value;
        try
        {
            value = JsonSerializer.Deserialize<AccountingRejectedExpenseEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        if (value is null || value.EventId != inboxEvent.EventId || value.CompanyId != inboxEvent.CompanyId || value.PaymentId == Guid.Empty
            || string.IsNullOrWhiteSpace(value.PaymentVersion) || value.CurrencyId == Guid.Empty || value.RejectedOn == default || value.RejectedBy == Guid.Empty
            || string.IsNullOrWhiteSpace(value.Reason) || value.OriginalTreasury is not { SourceKind: "Bank" or "Cash" } treasury || treasury.AccountId == Guid.Empty
            || !AccountingSourceDocumentAmountsV1.TryParse(value.Amount, out var amount) || amount <= 0m || !IsOwedBySomeone(value, inboxEvent.EventType)
            || string.IsNullOrWhiteSpace(inboxEvent.CorrelationId) || !IsTlStated(value, amount))
        {
            throw Poison("invalid_payload", "Reddedilen masraf ödemesi ödeme, borçlu, gün, neden, kasa/banka ve tutarı tutarlı taşımalıdır.");
        }

        return value;
    }

    /// <summary>One payment is rejected this way once, so its document has one version whatever version the payment itself has.</summary>
    internal static AccountingSourceDocumentAdmissionRequestV1 ReadOffer(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        const string kind = AccountingSourceDocumentKindsV1.RejectedExpenseReceivable;
        var value = Read(inboxEvent, companyContext);
        var amount = value.Amount!;
        return new(inboxEvent.CompanyId, AccountingEmployeeExpenseInboxV1.ActorId, inboxEvent.CorrelationId.Trim(), inboxEvent.EventId.ToString("D"),
            AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, value.PaymentId, 1), kind,
            AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, value.PaymentId, "1"), value.PaymentId, 1, value.RejectedBy,
            value.Payee?.PartyId ?? Guid.Empty, value.CurrencyId, ExchangeRate: null, value.RejectedOn, DueDate: null, new(amount, "0", "0", amount),
            value.TlEquivalent!.State == "Missing" ? new("", "", "", "") : new(amount, "0", "0", amount), Lines: [],
            Finance: new(null, null, null, null, null, null, null, EmployeeId: value.EmployeeId ?? value.Payee?.EmployeeId,
                RejectedPayment: new(value.PaymentId, value.PaymentVersion!, value.ClaimId, value.Payee?.PartyAccountId, value.ReceivableAdvanceId,
                    value.OriginalTreasury!.SourceKind!, value.OriginalTreasury.AccountId, value.Reason!)));
    }

    /// <summary>
    /// The lines of the receivable voucher, or the reason it waits. <paramref name="posted"/> is the first payment's posted voucher, null when
    /// it was never posted; <paramref name="receivableAccount"/> comes from the approved mapping only.
    /// </summary>
    internal static (IReadOnlyList<AccountingPostedExpenseLineV1> Lines, string? Reason) Lines(decimal total,
        IReadOnlyList<AccountingPostedExpenseLineV1>? posted, Guid? receivableAccount)
    {
        if (posted is null) return ([], OriginalPending);
        var booked = posted.Where(line => line.Side == AccountingSourceDocumentSidesV1.Debit).ToArray();
        if (booked.Length == 0 || booked.Any(line => line.Amount <= 0m || line.AccountId == Guid.Empty) || booked.Sum(line => line.Amount) != total
            || posted.Where(line => line.Side == AccountingSourceDocumentSidesV1.Credit).Sum(line => line.Amount) != total)
        {
            return ([], OriginalMismatch);
        }

        if (receivableAccount is not { } account || account == Guid.Empty) return ([], AccountingSourceDocumentAdmissionReasonsV1.MappingPending);
        if (booked.Any(line => line.AccountId == account)) return ([], AccountingSourceDocumentAdmissionReasonsV1.MappingAccountsNotDistinct);
        return ([new(ReceivableKey, AccountingSourceDocumentSidesV1.Debit, account, total),
            .. booked.Select(line => line with { Side = AccountingSourceDocumentSidesV1.Credit })], null);
    }

    /// <summary>The approval's refusal: the expense voucher this one closes is reversed, being reversed or no longer the same.</summary>
    public const string OriginalNotStanding = "source_voucher_original_not_standing";

    /// <summary>True only while the prepared lines are exactly what the standing expense voucher would give today.</summary>
    public static bool StillCloses(IReadOnlyList<AccountingPostedExpenseLineV1> prepared, IReadOnlyList<AccountingPostedExpenseLineV1>? standing)
    {
        var debits = prepared.Where(line => line.Side == AccountingSourceDocumentSidesV1.Debit).ToArray();
        return debits.Length == 1 && Lines(debits[0].Amount, standing, debits[0].AccountId) is { Reason: null } now && now.Lines.SequenceEqual(prepared);
    }

    /// <summary>An employee's debt names the advance Finance opened for it; a party's debt stands on the party's own account.</summary>
    private static bool IsOwedBySomeone(AccountingRejectedExpenseEventV1 value, string eventType)
    {
        var advance = value.ReceivableAdvanceId is { } opened && opened != Guid.Empty;
        if (eventType == ClaimPaymentRejected)
            return value is { Payee: null, ClaimId: { } claim, EmployeeId: { } claimant } && claim != Guid.Empty && claimant != Guid.Empty && advance;
        return value is { ClaimId: null, EmployeeId: null } && value.Payee switch
        {
            { Kind: "Employee", EmployeeId: { } employee, PartyId: null, PartyAccountId: null } => employee != Guid.Empty && advance,
            { Kind: "Party", EmployeeId: null, PartyId: { } party, PartyAccountId: { } account } =>
                party != Guid.Empty && account != Guid.Empty && value.ReceivableAdvanceId is null,
            _ => false,
        };
    }

    /// <summary>A TL payment states its own amount; a foreign one says that its TL amount is missing, and no rate is chosen here.</summary>
    private static bool IsTlStated(AccountingRejectedExpenseEventV1 value, decimal amount) =>
        value.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            ? value.TlEquivalent is { State: "NotApplicable" } tl && AccountingSourceDocumentAmountsV1.TryParse(tl.Amount, out var stated) && stated == amount
            : value.TlEquivalent is { State: "Missing", Amount: null };

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
