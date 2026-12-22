using System.Globalization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>AG-078: the Accounting side of Finance's party movement events (consumer name, subscriptions, caller identity).</summary>
public static class AccountingFinancePartyMovementInboxV1
{
    public const string ConsumerName = "accounting.finance-party-movement-journal";

    /// <summary>The consumer's own caller identity and its audit name; not a grantable permission name.</summary>
    public const string ActorId = "inbox." + ConsumerName;

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
        [.. AccountingFinancePartyMovementEventV1.EventTypes.Select(eventType =>
            new WorkInboxSubscriptionV1(AccountingFinancePartyMovementEventV1.SourceName, eventType, AccountingFinancePartyMovementEventV1.Version))];
}

/// <summary>
/// AG-078: offers one recorded cash receipt, party payment, instrument step or offset to Accounting's admission port. A missing mapping or
/// TL amount is held by Accounting with its frozen content, so it does not hold back later events. A bank receipt is prepared by a person
/// from Finance's own record and is only acknowledged here, so it can never be booked twice.
/// </summary>
public sealed class AccountingFinancePartyMovementInboxConsumerV1(
    IAccountingSourceDocumentAdmissionPortV1 admission,
    ICompanyContext companyContext)
    : IWorkInboxConsumerV1
{
    public async Task HandleAsync(WorkInboxEventV1 inboxEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        cancellationToken.ThrowIfCancellationRequested();
        if (Read(inboxEvent, companyContext) is not { } request)
        {
            return;
        }

        var answer = await admission.AdmitAsync(request, cancellationToken);
        switch (answer.Outcome)
        {
            case AccountingSourceDocumentAdmissionOutcomeV1.Admitted:
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused when answer.Parked:
                return;
            case AccountingSourceDocumentAdmissionOutcomeV1.Unavailable:
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused
                when answer.Retryable || answer.Reason == AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied:
                throw new AccountingInvoiceJournalRetryException(answer.Reason,
                    "Muhasebe Finans hareketini henüz kabul edemedi; aynı anahtarla yeniden denenecek.");
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused:
                throw new OutboxPermanentFailureException(
                    OutboxPermanentFailureException.IsValidCode(answer.Reason) ? answer.Reason : "accounting_admission_refused",
                    "Muhasebe bu Finans hareketini kesin olarak reddetti; aynı anahtar yeniden denenmez.");
            default:
                throw new InvalidOperationException("Muhasebe Finans hareketi kabulünün bilinmeyen sonucu.");
        }
    }

    /// <summary>The admission offer, or null for a movement whose voucher a person prepares; every refusal here is permanent.</summary>
    public static AccountingSourceDocumentAdmissionRequestV1? Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        var movement = AccountingFinancePartyMovementEventV1.Read(inboxEvent, companyContext);
        if (string.IsNullOrWhiteSpace(inboxEvent.CorrelationId))
        {
            throw new OutboxPermanentFailureException("invalid_envelope", "Olay zarfı correlation taşımalıdır.");
        }

        if (AccountingFinanceMovementVoucherPlanV1.From(movement) is not { } plan)
        {
            return null;
        }

        if (!Guid.TryParse(movement.RecordedBy, out var recordedBy) || recordedBy == Guid.Empty)
        {
            throw new OutboxPermanentFailureException("recorded_by_missing",
                "Olay hareketi kaydeden kullanıcıyı taşımıyor; kaynak aktör tahmin edilmez.");
        }

        var kind = movement.SourceKind is "receipt" or "payment" ? plan.Purpose : plan.SourceKind;
        var version = long.Parse(plan.SourceVersion, NumberStyles.None, CultureInfo.InvariantCulture);
        var amount = movement.Money!.Amount!;
        var functional = movement.PostableTlAmount;
        return new AccountingSourceDocumentAdmissionRequestV1(
            inboxEvent.CompanyId,
            AccountingFinancePartyMovementInboxV1.ActorId,
            inboxEvent.CorrelationId.Trim(),
            inboxEvent.EventId.ToString("D"),
            AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, plan.SourceId, version),
            kind,
            plan.SourceDocumentId,
            plan.SourceId,
            version,
            recordedBy,
            movement.PartyId,
            movement.Money.CurrencyId,
            ExchangeRate: null,
            plan.VoucherDate,
            DueDate: null,
            new(amount, "0", "0", amount),
            functional is null ? new("", "", "", "") : new(functional, "0", "0", functional),
            Lines: [],
            Finance: new(
                plan.TreasuryAccountId is null ? null : movement.Treasury!.Kind == "Cash" ? AccountingFinanceMovementVoucherPlanV1.CashKey
                    : AccountingFinanceMovementVoucherPlanV1.BankKey,
                plan.TreasuryAccountId,
                movement.Instrument is { } instrument ? AccountingFinanceMovementVoucherPlanV1.Step(instrument.FromStatus, instrument.ToStatus!) : null,
                movement.ReversesSourceId,
                movement.ReversesSourceVersion,
                movement.Profile?.ProfileId,
                movement.Profile?.Version));
    }
}
