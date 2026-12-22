using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed record AccountingCompanyCardPayableV1(Guid OpenItemId, Guid PartyId);

/// <summary>AG-078: the keys Accounting reads of Finance's company card events (published contract V1). It carries no account or side.</summary>
public sealed record AccountingCompanyCardSpendEventV1(
    Guid EventId,
    Guid CompanyId,
    string? SourceKind,
    Guid SpendId,
    string? SpendVersion,
    Guid CardId,
    Guid CardBankPartyId,
    Guid CardBankCompanyAccountId,
    string? Kind,
    Guid? ExpenseItemId,
    AccountingCompanyCardPayableV1? Payable,
    AccountingFinanceMovementMoneyV1? Money,
    AccountingFinanceMovementTlV1? TlEquivalent,
    DateOnly EconomicDay,
    string? RecordedBy,
    string? CancelsSpendVersion);

public static class AccountingCompanyCardSpendInboxV1
{
    public const string ConsumerName = "accounting.company-card-spend-journal";
    public const string SpendRecorded = "finance.company-card.spend-recorded.v1";
    public const string PayableSpendRecorded = "finance.company-card.payable-spend-recorded.v1";
    public const string SpendCancelled = "finance.company-card.spend-cancelled.v1";

    /// <summary>The consumer's own caller identity and its audit name; not a grantable permission name.</summary>
    public const string ActorId = "inbox." + ConsumerName;

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
    [
        new(AccountingFinancePartyMovementEventV1.SourceName, SpendRecorded, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, PayableSpendRecorded, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, SpendCancelled, 1),
    ];
}

/// <summary>
/// AG-078: receives every company card spend and its cancellation and holds it with its content as <c>posting_rule_pending</c>. No side,
/// account or draft is made until the card rule is decided; the event is never passed over.
/// </summary>
public sealed class AccountingCompanyCardSpendInboxConsumerV1(
    IAccountingSourceDocumentAdmissionPortV1 admission,
    ICompanyContext companyContext)
    : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(WorkInboxEventV1 inboxEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        cancellationToken.ThrowIfCancellationRequested();
        AccountingInboxAdmissionAnswersV1.Complete(await admission.AdmitAsync(Read(inboxEvent, companyContext), cancellationToken));
    }

    /// <summary>Validates the envelope and decodes the offer; every refusal here is permanent and nothing missing is guessed.</summary>
    public static AccountingSourceDocumentAdmissionRequestV1 Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (!AccountingCompanyCardSpendInboxV1.Subscriptions.Contains(new(inboxEvent.SourceName, inboxEvent.EventType, inboxEvent.Version)))
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        AccountingCompanyCardSpendEventV1? spend;
        try
        {
            spend = JsonSerializer.Deserialize<AccountingCompanyCardSpendEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        var cancelled = inboxEvent.EventType == AccountingCompanyCardSpendInboxV1.SpendCancelled;
        if (spend is null || spend.EventId != inboxEvent.EventId || spend.CompanyId != inboxEvent.CompanyId
            || spend.SourceKind != AccountingSourceDocumentKindsV1.CompanyCardSpend || spend.SpendId == Guid.Empty || spend.CardId == Guid.Empty
            || spend.CardBankPartyId == Guid.Empty || spend.EconomicDay == default || string.IsNullOrWhiteSpace(inboxEvent.CorrelationId)
            || !IsVersion(spend.SpendVersion, out var version) || cancelled != IsVersion(spend.CancelsSpendVersion, out _)
            || spend.Kind switch
            {
                "Expense" => spend.Payable is not null || inboxEvent.EventType == AccountingCompanyCardSpendInboxV1.PayableSpendRecorded,
                "SupplierPayable" => spend.Payable is not { } payable || payable.PartyId == Guid.Empty || payable.OpenItemId == Guid.Empty
                    || inboxEvent.EventType == AccountingCompanyCardSpendInboxV1.SpendRecorded,
                _ => true,
            }
            || spend.Money is not { } money || money.CurrencyId == Guid.Empty
            || !AccountingSourceDocumentAmountsV1.TryParse(money.Amount, out var amount) || amount <= 0m
            || spend.TlEquivalent is not { } tl || string.IsNullOrWhiteSpace(tl.State)
            || tl.State == AccountingFinancePartyMovementEventV1.TlNotApplicable && tl.Amount != money.Amount)
        {
            throw Poison("invalid_payload", "Kart olayı kimlik, sürüm, kart, tür, tutar ve iş gününü tutarlı taşımalıdır.");
        }

        if (!Guid.TryParse(spend.RecordedBy, out var recordedBy) || recordedBy == Guid.Empty)
        {
            throw Poison("recorded_by_missing", "Olay hareketi kaydeden kullanıcıyı taşımıyor; kaynak aktör tahmin edilmez.");
        }

        const string kind = AccountingSourceDocumentKindsV1.CompanyCardSpend;
        var known = tl.State == AccountingFinancePartyMovementEventV1.TlNotApplicable;
        return new(
            inboxEvent.CompanyId,
            AccountingCompanyCardSpendInboxV1.ActorId,
            inboxEvent.CorrelationId.Trim(),
            inboxEvent.EventId.ToString("D"),
            AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, spend.SpendId, version),
            kind,
            AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, spend.SpendId, spend.SpendVersion!),
            spend.SpendId,
            version,
            recordedBy,
            spend.CardBankPartyId,
            money.CurrencyId,
            ExchangeRate: null,
            spend.EconomicDay,
            DueDate: null,
            new(money.Amount!, "0", "0", money.Amount!),
            known ? new(money.Amount!, "0", "0", money.Amount!) : new("", "", "", ""),
            Lines: [],
            Finance: new(AccountingFinanceMovementVoucherPlanV1.CardKey, spend.CardId, null, cancelled ? spend.SpendId : null,
                spend.CancelsSpendVersion, null, null, new(spend.Kind!, spend.ExpenseItemId, spend.Payable?.PartyId, spend.Payable?.OpenItemId)));
    }

    private static bool IsVersion(string? text, out long version) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version > 0;

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
