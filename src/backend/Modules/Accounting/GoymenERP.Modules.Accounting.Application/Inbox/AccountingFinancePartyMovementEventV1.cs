using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed record AccountingFinanceMovementMoneyV1(string? Amount, Guid CurrencyId);

public sealed record AccountingFinanceMovementTlV1(string? State, string? Amount);

public sealed record AccountingFinanceMovementTreasuryV1(string? Kind, Guid AccountId);

public sealed record AccountingFinanceMovementProfileV1(string? ProfileId, string? Version);

public sealed record AccountingFinanceMovementPosV1(string? CommissionAmount, string? BankNetAmount, string? Bearer);

public sealed record AccountingFinanceMovementInstrumentV1(string? Kind, string? FromStatus, string? ToStatus, DateOnly? DueOn,
    Guid? CollectionSourceId, Guid? EndorseePartyId, Guid? EndorseeCompanyAccountId);

/// <summary>
/// AG-078: the keys Accounting reads of Finance's party movement events (published contract V1). It carries no account, side or
/// posting instruction.
/// </summary>
public sealed record AccountingFinancePartyMovementEventV1(
    Guid EventId,
    Guid CompanyId,
    string? SourceKind,
    Guid SourceId,
    string? SourceVersion,
    Guid PartyId,
    Guid CompanyAccountId,
    AccountingFinanceMovementTreasuryV1? Treasury,
    AccountingFinanceMovementMoneyV1? Money,
    AccountingFinanceMovementTlV1? TlEquivalent,
    DateOnly EconomicDay,
    string? RecordedBy,
    AccountingFinanceMovementProfileV1? Profile,
    Guid? ReversesSourceId,
    string? ReversesSourceVersion,
    AccountingFinanceMovementPosV1? Pos = null,
    AccountingFinanceMovementInstrumentV1? Instrument = null,
    string? Purpose = null,
    string? AdvanceAmount = null,
    string? AdvanceSide = null)
{
    public const string SourceName = "finance.outbox.v1";
    public const int Version = 1;
    public const string ReceiptRecorded = "finance.party-receipt.recorded.v1";
    public const string ReceiptReversed = "finance.party-receipt.reversed.v1";
    public const string PaymentRecorded = "finance.party-payment.recorded.v1";
    public const string PaymentReversed = "finance.party-payment.reversed.v1";
    public const string CustomerInstrumentMoved = "finance.customer-instrument.moved.v1";
    public const string GivenInstrumentMoved = "finance.given-instrument.moved.v1";
    public const string OffsetApproved = "finance.party-offset.approved.v1";
    public const string OffsetReversalApproved = "finance.party-offset.reversal-approved.v1";
    public const string TlNotApplicable = "NotApplicable";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, (string SourceKind, bool Reversal)> Events = new(StringComparer.Ordinal)
    {
        [ReceiptRecorded] = ("receipt", false),
        [ReceiptReversed] = ("receipt", true),
        [PaymentRecorded] = ("payment", false),
        [PaymentReversed] = ("payment", true),
        [CustomerInstrumentMoved] = ("customer-instrument", false),
        [GivenInstrumentMoved] = ("given-instrument", false),
        [OffsetApproved] = ("party-offset", false),
        [OffsetReversalApproved] = ("party-offset-reversal", true),
    };

    internal static IReadOnlyCollection<string> EventTypes => Events.Keys;

    /// <summary>
    /// The exact TL amount, or null while Finance has none: any state other than <see cref="TlNotApplicable"/> waits and is never
    /// estimated here. <see cref="TlNotApplicable"/> means the movement itself is in the functional currency (TL), so it is accepted
    /// only for a TL movement; a foreign amount saying so has no TL equivalent and waits (FNS-D259: a foreign amount is never booked
    /// as TL). The functional currency is identified as the employee-advance plan does, by the company-independent TL identity.
    /// </summary>
    public string? PostableTlAmount => PostableTlAmountIn(SettingsCurrencyIdentitiesV1.TurkishLira);

    /// <summary>The exact TL amount when the movement is in <paramref name="functionalCurrencyId"/>; null otherwise.</summary>
    public string? PostableTlAmountIn(Guid functionalCurrencyId) =>
        TlEquivalent?.State == TlNotApplicable && Money?.CurrencyId is { } currency && currency != Guid.Empty
        && currency == functionalCurrencyId ? TlEquivalent.Amount : null;

    /// <summary>Validates the envelope and decodes the payload; every refusal is permanent and nothing missing is guessed.</summary>
    public static AccountingFinancePartyMovementEventV1 Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (inboxEvent.SourceName != SourceName || inboxEvent.Version != Version
            || !Events.TryGetValue(inboxEvent.EventType, out var expected))
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        AccountingFinancePartyMovementEventV1? payload;
        try
        {
            payload = JsonSerializer.Deserialize<AccountingFinancePartyMovementEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        if (payload is null || payload.EventId != inboxEvent.EventId || payload.CompanyId != inboxEvent.CompanyId
            || payload.SourceKind != expected.SourceKind || payload.SourceId == Guid.Empty || !IsVersion(payload.SourceVersion)
            || payload.PartyId == Guid.Empty || payload.CompanyAccountId == Guid.Empty || payload.EconomicDay == default
            || string.IsNullOrWhiteSpace(payload.RecordedBy))
        {
            throw Poison("invalid_payload", "Olay kimlik, sürüm, cari, iş günü ve kaydeden bilgisini eksiksiz taşımalıdır.");
        }

        if (payload.Money is not { } money || money.CurrencyId == Guid.Empty || !IsAmount(money.Amount)
            || payload.TlEquivalent is not { } tl || string.IsNullOrWhiteSpace(tl.State)
            || tl.State == TlNotApplicable && tl.Amount != money.Amount)
        {
            throw Poison("invalid_payload", "Olay kesin tutarı ve TL karşılığının durumunu taşımalıdır.");
        }

        if (payload.AdvanceAmount is not null && (!AccountingSourceDocumentAmountsV1.TryParse(payload.AdvanceAmount, out var advance) || advance < 0m
                || AccountingSourceDocumentAmountsV1.TryParse(money.Amount, out var total) && advance > total))
        {
            throw Poison("invalid_payload", "Avans payı sıfır ile hareketin tutarı arasında okunabilir bir tutar olmalıdır.");
        }

        var instrument = expected.SourceKind is "customer-instrument" or "given-instrument";
        var offset = expected.SourceKind is "party-offset" or "party-offset-reversal";
        if (expected.Reversal != (payload.ReversesSourceId is { } reversed && reversed != Guid.Empty && IsVersion(payload.ReversesSourceVersion))
            || !expected.Reversal && (payload.ReversesSourceId is not null || payload.ReversesSourceVersion is not null)
            || instrument != (payload.Instrument is not null)
            || instrument && string.IsNullOrWhiteSpace(payload.Instrument!.ToStatus)
            || offset != (payload.Profile is null)
            || payload.Profile is { } profile && (string.IsNullOrWhiteSpace(profile.ProfileId) || string.IsNullOrWhiteSpace(profile.Version)))
        {
            throw Poison("invalid_payload", "Olay türünün gerektirdiği ters kayıt, çek/senet ya da profil bilgisi tutarsız.");
        }

        return payload;
    }

    private static bool IsAmount(string? text) => AccountingSourceDocumentAmountsV1.TryParse(text, out var amount) && amount > 0m;

    private static bool IsVersion(string? text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version > 0;

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
