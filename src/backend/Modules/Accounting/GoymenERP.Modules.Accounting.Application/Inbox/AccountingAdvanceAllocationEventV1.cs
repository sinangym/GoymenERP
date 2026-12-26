using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed record AccountingAdvanceAllocationSourceV1(string? Kind, Guid Id);

/// <summary>
/// FNS-D150: the keys Accounting reads of Finance's two advance allocation events. An advance (of a payment, a receipt, an instrument or
/// an opening balance) closed an open item, or that allocation was released. It carries no account, side or posting instruction.
/// ASSUMPTION-FNSD291-1: a release is booked on <paramref name="ReleasedOn"/>, the day it was reversed; its economic day stays the first day
/// of the offset. An event without that day, from before Finance sent it, is booked on its economic day.
/// </summary>
public sealed record AccountingAdvanceAllocationEventV1(
    Guid EventId,
    Guid CompanyId,
    Guid AllocationId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long AllocationVersion,
    AccountingAdvanceAllocationSourceV1? Source,
    string? Direction,
    Guid OpenItemId,
    Guid PartyId,
    AccountingFinanceMovementMoneyV1? Money,
    AccountingFinanceMovementTlV1? TlEquivalent,
    DateOnly EconomicDay,
    string? RecordedBy,
    Guid? ReleasesAllocationId = null,
    DateOnly? ReleasedOn = null)
{
    public const string Applied = "finance.advance-allocation.applied.v1";
    public const string Released = "finance.advance-allocation.released.v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static IReadOnlyCollection<string> EventTypes { get; } = [Applied, Released];

    /// <summary>Validates the envelope and answers the admission offer; every refusal is permanent and nothing missing is guessed.</summary>
    internal static AccountingSourceDocumentAdmissionRequestV1 ReadOffer(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        if (inboxEvent.SourceName != AccountingFinancePartyMovementEventV1.SourceName || inboxEvent.Version != AccountingFinancePartyMovementEventV1.Version
            || !EventTypes.Contains(inboxEvent.EventType))
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        AccountingAdvanceAllocationEventV1? payload;
        try
        {
            payload = JsonSerializer.Deserialize<AccountingAdvanceAllocationEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        var step = payload?.Direction + (inboxEvent.EventType == Applied ? AccountingAdvanceVoucherRulesV1.AppliedStep : AccountingAdvanceVoucherRulesV1.ReleasedStep);
        if (payload is null || payload.EventId != inboxEvent.EventId || payload.CompanyId != inboxEvent.CompanyId || payload.AllocationId == Guid.Empty
            || payload.AllocationVersion < 1 || payload.PartyId == Guid.Empty || payload.OpenItemId == Guid.Empty || payload.EconomicDay == default
            || payload.Source is not { } source || source.Id == Guid.Empty || string.IsNullOrWhiteSpace(source.Kind)
            // FNS-D263: a direction without a rule here is not refused; the document waits in sight.
            || string.IsNullOrWhiteSpace(payload.Direction)
            || inboxEvent.EventType == Applied && (payload.ReleasesAllocationId is not null || payload.ReleasedOn is not null)
            || payload.ReleasedOn == default(DateOnly))
        {
            throw Poison("invalid_payload", "Avans kullanımı kimlik, sürüm, kaynak, yön, cari, açık kalem ve iş gününü eksiksiz taşımalıdır.");
        }

        if (payload.Money is not { } money || money.CurrencyId == Guid.Empty
            || !AccountingSourceDocumentAmountsV1.TryParse(money.Amount, out var amount) || amount <= 0m
            || payload.TlEquivalent is not { } tl || string.IsNullOrWhiteSpace(tl.State)
            || tl.State == AccountingFinancePartyMovementEventV1.TlNotApplicable && tl.Amount != money.Amount)
        {
            throw Poison("invalid_payload", "Avans kullanımı kesin tutarını ve TL karşılığının durumunu taşımalıdır.");
        }

        if (!Guid.TryParse(payload.RecordedBy, out var recordedBy) || recordedBy == Guid.Empty)
        {
            throw Poison("recorded_by_missing", "Olay kaydeden kullanıcıyı taşımıyor; kaynak aktör tahmin edilmez.");
        }

        if (string.IsNullOrWhiteSpace(inboxEvent.CorrelationId))
        {
            throw Poison("invalid_envelope", "Olay zarfı correlation taşımalıdır.");
        }

        const string kind = AccountingSourceDocumentKindsV1.AdvanceAllocation;
        var functional = tl.State == AccountingFinancePartyMovementEventV1.TlNotApplicable ? tl.Amount : null;
        return new AccountingSourceDocumentAdmissionRequestV1(inboxEvent.CompanyId, AccountingFinancePartyMovementInboxV1.ActorId,
            inboxEvent.CorrelationId.Trim(), inboxEvent.EventId.ToString("D"),
            AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, payload.AllocationId, payload.AllocationVersion), kind,
            AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, payload.AllocationId, payload.AllocationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            payload.AllocationId, payload.AllocationVersion, recordedBy, payload.PartyId, money.CurrencyId, ExchangeRate: null,
            payload.ReleasedOn ?? payload.EconomicDay, DueDate: null,
            new(money.Amount!, "0", "0", money.Amount!), functional is null ? new("", "", "", "") : new(functional, "0", "0", functional), Lines: [],
            Finance: new(null, null, step, null, null, null, null, AdvanceSource: new(source.Kind, source.Id)));
    }

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
