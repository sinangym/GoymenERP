using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// FNS-D224/D235/D236/D237: Finance publishes the counter event of another person's rejection of a recorded expense
/// payment. Accounting keeps it once and turns it into a journal reversal proposal: at once when the original journal is
/// posted and the rejection day's period is open, otherwise it waits (original not posted: FNS-D236; period closed or
/// missing: FNS-D235). Nothing here posts a journal; the existing reversal approval does, by another person.
/// </summary>
public static class AccountingFinanceRejectionReversalInboxV1
{
    public const string ConsumerName = "accounting.finance-rejection-reversal";
    public const string SourceName = "finance.outbox.v1";
    public const string ExpensePaymentRejectionReversed = "finance.expense-payment.rejection-reversed.v1";
    public const int Version = 1;
    public const string ActorId = "inbox." + ConsumerName;
    public const string ExpensePaymentKind = "expense-payment";
    public const int ReasonMaximumLength = 1000;

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
        [new(SourceName, ExpensePaymentRejectionReversed, Version)];
}

/// <summary>Where a received rejection stands. Stored as its integer; the names are the API words.</summary>
public enum AccountingFinanceRejectionReversalStatusV1
{
    /// <summary>FNS-D236: the original journal is not posted yet (draft or not prepared).</summary>
    WaitingOriginal = 1,
    /// <summary>FNS-D235: the rejection day's period is closed or missing; an accountant chooses an open date.</summary>
    WaitingPeriod = 2,
    /// <summary>A reversal proposal exists and waits for another person's approval.</summary>
    Proposed = 3,
}

/// <summary>The rejection as Accounting keeps it. Actor ids are the Finance user ids (FNS-D237 excludes both).</summary>
public sealed record AccountingFinanceRejectionV1(
    Guid CompanyId,
    Guid EventId,
    string SourceKind,
    Guid SourceId,
    Guid RejectedBy,
    Guid RecordedBy,
    DateTimeOffset RejectedAtUtc,
    DateOnly ReversalOn,
    string Reason,
    string CorrelationId,
    string CausationId);

public interface IAccountingFinanceRejectionReversalStoreV1
{
    /// <summary>Keeps the rejection once (event id) and advances it as far as the current books allow.</summary>
    Task<AccountingFinanceRejectionReversalStatusV1> AcceptAsync(AccountingFinanceRejectionV1 rejection,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Only the fields Accounting needs are read from the Finance payload (unknown fields are ignored); the Finance
/// contract assembly is not referenced, as for the sales cancellation consumer.
/// </summary>
public sealed record AccountingFinanceExpensePaymentRejectionEventV1(Guid EventId, AccountingFinanceExpensePaymentSourceV1? Source);
public sealed record AccountingFinanceExpensePaymentSourceV1(Guid Id, Guid CompanyId, string? RecordedBy,
    AccountingFinanceRecordApprovalV1? RecordApproval);
public sealed record AccountingFinanceRecordApprovalV1(string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? RejectionReason,
    DateOnly? ReversalOn);

public sealed class AccountingFinanceRejectionReversalInboxConsumerV1(IAccountingFinanceRejectionReversalStoreV1 store,
    ICompanyContext company) : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        var rejection = Read(envelope, company);
        await store.AcceptAsync(rejection, cancellationToken);
        if (!company.IsResolved || company.CompanyId != rejection.CompanyId)
            throw new AccountingInvoiceJournalRetryException("company_context_mismatch",
                "Muhasebe ret kabulü sırasında şirket bağlamı değişti.");
    }

    public static AccountingFinanceRejectionV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.SourceName != AccountingFinanceRejectionReversalInboxV1.SourceName
            || envelope.EventType != AccountingFinanceRejectionReversalInboxV1.ExpensePaymentRejectionReversed
            || envelope.Version != AccountingFinanceRejectionReversalInboxV1.Version || envelope.EventId == Guid.Empty
            || !company.IsResolved || envelope.CompanyId != company.CompanyId)
            throw Invalid("finance_rejection_envelope_invalid", "Finans ret zarfı uyuşmuyor.");
        AccountingFinanceExpensePaymentRejectionEventV1? payload;
        try { payload = JsonSerializer.Deserialize<AccountingFinanceExpensePaymentRejectionEventV1>(envelope.PayloadJson, Json); }
        catch (JsonException) { throw Invalid("finance_rejection_payload_invalid", "Finans ret olayı okunamadı."); }
        if (payload?.Source is not { } source || payload.EventId != envelope.EventId || source.CompanyId != envelope.CompanyId
            || source.Id == Guid.Empty || source.RecordApproval is not { } decision)
            throw Invalid("finance_rejection_payload_invalid", "Finans ret olayının kimliği uyuşmuyor.");
        // FNS-D237 needs both people as real user ids; an unreadable id must never let anyone through.
        if (!Guid.TryParse(decision.DecidedBy, out var rejectedBy) || rejectedBy == Guid.Empty
            || !Guid.TryParse(source.RecordedBy, out var recordedBy) || recordedBy == Guid.Empty || recordedBy == rejectedBy
            || decision.DecidedAtUtc is not { } rejectedAt || decision.ReversalOn is not { } reversalOn
            || string.IsNullOrWhiteSpace(decision.RejectionReason)
            || decision.RejectionReason.Trim().Length > AccountingFinanceRejectionReversalInboxV1.ReasonMaximumLength)
            throw Invalid("finance_rejection_payload_invalid", "Finans ret olayında ret kanıtı eksik.");
        return new AccountingFinanceRejectionV1(envelope.CompanyId, envelope.EventId,
            AccountingFinanceRejectionReversalInboxV1.ExpensePaymentKind, source.Id, rejectedBy, recordedBy,
            rejectedAt.ToUniversalTime(), reversalOn, decision.RejectionReason.Trim(), envelope.CorrelationId,
            envelope.CausationId ?? envelope.EventId.ToString("D"));
    }

    private static OutboxPermanentFailureException Invalid(string code, string message) => new(code, message);
}
