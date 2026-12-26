using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// FNS-D249: the debt an offset part or a refund closes, as Finance always names it: a paid advance (<c>EmployeeAdvance</c>, no payment), or
/// the receivable of the named rejected payment (<c>ClaimPayment</c>, <c>ExpensePayment</c>). An event from before the key has none: an advance.
/// </summary>
public sealed record AccountingReceivableSourceV1(string? Kind, Guid? PaymentId)
{
    private const string EmployeeAdvance = "EmployeeAdvance";

    internal bool IsKnown => Kind switch
    {
        EmployeeAdvance => PaymentId is null,
        "ClaimPayment" or "ExpensePayment" => PaymentId is { } payment && payment != Guid.Empty,
        _ => false,
    };

    /// <summary>The rejected payment; null when a paid advance is closed.</summary>
    internal Guid? RejectedPayment => Kind == EmployeeAdvance ? null : PaymentId;
}

public sealed record AccountingAdvanceOffsetPartV1(Guid AdvanceId, string? Amount, AccountingReceivableSourceV1? ReceivableSource = null);

public sealed record AccountingClaimOffsetV1(Guid ClaimId, Guid EmployeeId, Guid CurrencyId, string? Offset,
    IReadOnlyList<AccountingAdvanceOffsetPartV1>? Parts, string? RecordedBy, DateTimeOffset RecordedAtUtc,
    IReadOnlyList<AccountingExpenseClaimLineV1>? Lines, DateOnly? OffsetOn = null);

/// <summary>AG-078: the keys Accounting reads of a claim covered by paid advances. No money moves. A claim is offset once
/// against advances and once against each receivable (FNS-D285).</summary>
public sealed record AccountingClaimOffsetEventV1(Guid EventId, AccountingClaimOffsetV1? Offset);

public sealed record AccountingClaimPaymentV1(Guid Id, Guid ClaimId, Guid EmployeeId, string? Version, Guid TreasuryAccountId, Guid CurrencyId,
    string? Amount, DateOnly OccurredOn, string? RecordedBy, DateOnly? ReversalOn, IReadOnlyList<AccountingExpenseClaimLineV1>? Lines);

/// <summary>AG-078: the keys Accounting reads of the cash payment of the part of a claim that no advance covered.</summary>
public sealed record AccountingClaimPaymentEventV1(Guid EventId, AccountingClaimPaymentV1? Payment);

public static class AccountingEmployeeExpenseInboxV1
{
    public const string ConsumerName = "accounting.employee-expense-journal";
    public const string ClaimOffset = "finance.employee-advance.claim-offset.v1";
    public const string ClaimPaymentRecorded = "finance.expense-claim.payment-recorded.v1";
    public const string ClaimPaymentRejected = "finance.expense-claim.payment-rejection-reversed.v1";


    /// <summary>FNS-D249: the payment was rejected and its money is still out.</summary>
    public const string ExpensePaymentRejectedToReceivable = "finance.expense-payment.rejected-to-receivable.v1";
    public const string ClaimPaymentRejectedToReceivable = "finance.expense-claim-payment.rejected-to-receivable.v1";

    /// <summary>The consumer's own caller identity and its audit name; not a grantable permission name.</summary>
    public const string ActorId = "inbox." + ConsumerName;

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
    [
        new(AccountingFinancePartyMovementEventV1.SourceName, AccountingEmployeeAdvanceMovementEventV1.PaymentRecorded, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, AccountingEmployeeAdvanceMovementEventV1.RefundRecorded, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, AccountingEmployeeAdvanceMovementEventV1.RejectionReversed, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, ClaimOffset, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, ClaimPaymentRecorded, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, ClaimPaymentRejected, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, ExpensePaymentRejectedToReceivable, 1),
        new(AccountingFinancePartyMovementEventV1.SourceName, ClaimPaymentRejectedToReceivable, 1),
    ];
}

/// <summary>
/// AG-078: an employee advance paid or paid back becomes one draft on the mapped accounts. A claim's offset and payment are held with
/// their lines as <c>expense_vat_pending</c>: the claim states no VAT, so its gross amount is never booked as expense. A rejection is
/// held; its counter voucher belongs to the original's reversal path. A rejection whose money is still out becomes its receiver's debt.
/// </summary>
public sealed class AccountingEmployeeExpenseInboxConsumerV1(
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
        if (!AccountingEmployeeExpenseInboxV1.Subscriptions.Contains(new(inboxEvent.SourceName, inboxEvent.EventType, inboxEvent.Version)))
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        if (string.IsNullOrWhiteSpace(inboxEvent.CorrelationId))
        {
            throw Poison("invalid_envelope", "Olay zarfı correlation taşımalıdır.");
        }

        return inboxEvent.EventType switch
        {
            AccountingEmployeeExpenseInboxV1.ClaimOffset => Offset(inboxEvent),
            AccountingEmployeeExpenseInboxV1.ClaimPaymentRecorded or AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected => ClaimPayment(inboxEvent),
            AccountingRejectedExpenseReceivableV1.ExpensePaymentRejected or AccountingRejectedExpenseReceivableV1.ClaimPaymentRejected =>
                AccountingRejectedExpenseReceivableV1.ReadOffer(inboxEvent, companyContext),
            _ => Advance(inboxEvent, companyContext),
        };
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Advance(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        var advance = AccountingEmployeeAdvanceMovementEventV1.Read(inboxEvent, companyContext);
        var movement = advance.Movement!;
        var rejected = movement.ReversalOn is not null;
        return Request(inboxEvent, AccountingSourceDocumentKindsV1.EmployeeAdvance, movement.Id, movement.Version, movement.RecordedBy,
            movement.CurrencyId, movement.ReversalOn ?? movement.OccurredOn, movement.Amount!,
            new(AccountingFinanceMovementVoucherPlanV1.TreasuryKeyOf(movement), movement.TreasuryAccountId, movement.Kind, rejected ? movement.Id : null,
                rejected ? "1" : null, null, null, EmployeeId: advance.EmployeeId, RefundedReceivableOf: advance.ClosedReceivableOf));
    }

    /// <summary>
    /// The offset's own business day dates the voucher. An event from before that key carries none: its day is the Istanbul day it was
    /// recorded on.
    /// </summary>
    private static AccountingSourceDocumentAdmissionRequestV1 Offset(WorkInboxEventV1 inboxEvent)
    {
        var payload = Decode<AccountingClaimOffsetEventV1>(inboxEvent);
        if (payload?.Offset is not { } offset || payload.EventId != inboxEvent.EventId || offset.ClaimId == Guid.Empty
            || offset.EmployeeId == Guid.Empty || offset.CurrencyId == Guid.Empty || offset.RecordedAtUtc == default || offset.OffsetOn == default(DateOnly)
            || !Covers(offset.Offset, offset.Lines) || offset.Parts is not { Count: > 0 } parts
            || parts.Any(part => part is null || part.AdvanceId == Guid.Empty || part.ReceivableSource is { IsKnown: false }) || !Sums(offset.Offset, parts.Select(part => part.Amount))
            || AiReadToolSupportV1.BusinessDay(offset.RecordedAtUtc) is not { } day)
        {
            throw Poison("invalid_payload", "Masraf mahsubu beyan, çalışan, avans payları, satırlar ve tutarı tutarlı taşımalıdır.");
        }

        // A claim is offset against one receivable once, so the two name that offset; its general advance offset keeps the claim's own id.
        var source = parts is [{ ReceivableSource.RejectedPayment: not null } only]
            ? AccountingFinanceMovementVoucherPlanV1.DocumentId($"{ReceivableOffsetIdentity}:{offset.ClaimId:N}", only.AdvanceId, "1") : offset.ClaimId;
        return Request(inboxEvent, AccountingSourceDocumentKindsV1.ExpenseClaimOffset, source, 1, offset.RecordedBy, offset.CurrencyId,
            offset.OffsetOn ?? day, offset.Offset!, new(null, null, null, null, null, null, null, EmployeeId: offset.EmployeeId,
                Expense: new(offset.ClaimId, offset.Lines!, ReceivablePart(parts))));
    }

    private const string ReceivableOffsetIdentity = "expense-claim-receivable-offset";

    /// <summary>What closes receivables of rejected payments instead of paid advances; null when nothing does.</summary>
    private static string? ReceivablePart(IReadOnlyList<AccountingAdvanceOffsetPartV1> parts)
    {
        var closed = parts.Where(part => part.ReceivableSource?.RejectedPayment is not null).ToArray();
        return closed.Length == 0 ? null : closed.Sum(part => AccountingSourceDocumentAmountsV1.TryParse(part.Amount, out var amount) ? amount
            : throw Poison("invalid_payload", "Masraf mahsubunun alacak payı okunamadı.")).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 ClaimPayment(WorkInboxEventV1 inboxEvent)
    {
        var rejected = inboxEvent.EventType == AccountingEmployeeExpenseInboxV1.ClaimPaymentRejected;
        var payload = Decode<AccountingClaimPaymentEventV1>(inboxEvent);
        if (payload?.Payment is not { } payment || payload.EventId != inboxEvent.EventId || payment.Id == Guid.Empty || payment.ClaimId == Guid.Empty
            || payment.EmployeeId == Guid.Empty || payment.TreasuryAccountId == Guid.Empty || payment.CurrencyId == Guid.Empty
            || payment.OccurredOn == default || payment.Version != (rejected ? "2" : "1")
            || rejected != (payment.ReversalOn is { } reversed && reversed != default) || !Covers(payment.Amount, payment.Lines))
        {
            throw Poison("invalid_payload", "Masraf ödemesi kimlik, sürüm, kasa, gün, satırlar ve tutarı tutarlı taşımalıdır.");
        }

        return Request(inboxEvent, AccountingSourceDocumentKindsV1.ExpenseClaimPayment, payment.Id, rejected ? 2 : 1, payment.RecordedBy,
            payment.CurrencyId, payment.ReversalOn ?? payment.OccurredOn, payment.Amount!,
            new(AccountingFinanceMovementVoucherPlanV1.CashKey, payment.TreasuryAccountId, null, rejected ? payment.Id : null,
                rejected ? "1" : null, null, null, EmployeeId: payment.EmployeeId, Expense: new(payment.ClaimId, payment.Lines!)));
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Request(WorkInboxEventV1 inboxEvent, string kind, Guid sourceId, long version,
        string? recorder, Guid currencyId, DateOnly day, string amount, AccountingFinanceDocumentV1 finance)
    {
        if (!Guid.TryParse(recorder, out var recordedBy) || recordedBy == Guid.Empty)
        {
            throw Poison("recorded_by_missing", "Olay hareketi kaydeden kullanıcıyı taşımıyor; kaynak aktör tahmin edilmez.");
        }

        return new(inboxEvent.CompanyId, AccountingEmployeeExpenseInboxV1.ActorId, inboxEvent.CorrelationId!.Trim(), inboxEvent.EventId.ToString("D"),
            AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, sourceId, version), kind,
            AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, sourceId, version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            sourceId, version, recordedBy, Guid.Empty, currencyId, ExchangeRate: null, day, DueDate: null, new(amount, "0", "0", amount),
            currencyId == SettingsCurrencyIdentitiesV1.TurkishLira ? new(amount, "0", "0", amount) : new("", "", "", ""), Lines: [],
            Finance: finance);
    }

    private static bool Covers(string? total, IReadOnlyList<AccountingExpenseClaimLineV1>? lines) =>
        lines is { Count: > 0 } && lines.All(line => line is { LineNo: > 0 } && line.ExpenseItemId != Guid.Empty && line.CostCenterId != Guid.Empty
            && line.DepartmentId != Guid.Empty) && Sums(total, lines.Select(line => line.Amount));

    private static bool Sums(string? total, IEnumerable<string?> parts)
    {
        var sum = 0m;
        foreach (var part in parts)
        {
            if (!AccountingSourceDocumentAmountsV1.TryParse(part, out var amount) || amount <= 0m)
            {
                return false;
            }

            sum += amount;
        }

        return AccountingSourceDocumentAmountsV1.TryParse(total, out var expected) && expected == sum;
    }

    private static T? Decode<T>(WorkInboxEventV1 inboxEvent)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }
    }

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
