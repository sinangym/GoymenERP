namespace GoymenERP.Modules.Counterparty.Domain.Parties;

/// <summary>The life of a <see cref="PartyForeignTaxIdentityChangeRequest"/>. A decided request never moves again.</summary>
public enum PartyForeignTaxIdentityChangeStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// KIM-D73 + KIM-D76 + KIM-D80 (Sinan 2026-12-04): a stored foreign tax identity (country + optional number) is changed
/// or removed only when a DIFFERENT person approves it; one approval is enough. Until then the party keeps its foreign
/// identity. A change proposes a new country (required) and, when known, its number (KIM-D77); a removal proposes neither,
/// so the party is left with no foreign identity. KIM-D84: a number added to the stored lone country is not a change; it
/// is entered directly (KIM-D78). Both carry a reason. The request is company-scoped, raised and decided
/// inside the company whose Cari card it was raised on, and records the identity and the party version that were current
/// when it was made, so an approval can tell that the party moved in the meantime (stale). The requester never decides
/// their own request, not even to reject it; the database enforces the same rule.
/// </summary>
public sealed class PartyForeignTaxIdentityChangeRequest
{
    public const int ReasonMaximumLength = 1000;
    public const int NoteMaximumLength = 1000;
    public const int ActorMaximumLength = 128;

    private PartyForeignTaxIdentityChangeRequest()
    {
    }

    public PartyForeignTaxIdentityChangeRequest(
        Guid id,
        Guid companyId,
        Guid partyId,
        string currentCountryCode,
        string? currentTaxNumber,
        string? proposedCountryCode,
        string? proposedTaxNumber,
        long partyVersionAtRequest,
        string reason,
        string requestedBy,
        DateTimeOffset requestedAtUtc)
    {
        Id = RequireId(id, nameof(id));
        CompanyId = RequireId(companyId, nameof(companyId));
        PartyId = RequireId(partyId, nameof(partyId));
        // The current identity is the party's stored one, a placeholder saved before KIM-D77 included: the approved
        // change or removal is how such a number leaves the card. The proposal never carries a placeholder.
        var (currentCountry, currentNumber) = Party.NormalizeStoredForeignTaxIdentity(currentCountryCode, currentTaxNumber);
        if (currentCountry is null)
        {
            throw new ArgumentException(
                "Kayıtlı yurt dışı vergi kimliği olmayan cari için değişiklik talebi açılamaz.", nameof(currentCountryCode));
        }

        var (proposedCountry, proposedNumber) = Party.NormalizeForeignTaxIdentity(proposedCountryCode, proposedTaxNumber);
        if (string.Equals(currentCountry, proposedCountry, StringComparison.Ordinal)
            && string.Equals(currentNumber, proposedNumber, StringComparison.Ordinal))
        {
            throw new ArgumentException("Önerilen yurt dışı vergi kimliği kayıtlı kimlikle aynı.", nameof(proposedCountryCode));
        }

        // KIM-D84 (Sinan 2026-12-04): a number added to the stored lone country is its direct first entry (KIM-D78); a
        // request never carries it, so the same work never has two routes.
        if (currentNumber is null && proposedNumber is not null
            && string.Equals(currentCountry, proposedCountry, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Kayıtlı ülkeye numara eklemek ilk giriştir; numara değişiklik talebiyle değil doğrudan girilir.",
                nameof(proposedTaxNumber));
        }

        if (partyVersionAtRequest < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(partyVersionAtRequest));
        }

        CurrentCountryCode = currentCountry;
        CurrentTaxNumber = currentNumber;
        ProposedCountryCode = proposedCountry;
        ProposedTaxNumber = proposedNumber;
        PartyVersionAtRequest = partyVersionAtRequest;
        Reason = RequireText(reason, nameof(reason), ReasonMaximumLength);
        RequestedBy = RequireText(requestedBy, nameof(requestedBy), ActorMaximumLength);
        RequestedAtUtc = requestedAtUtc;
        Status = PartyForeignTaxIdentityChangeStatus.Pending;
    }

    public Guid Id { get; private set; }

    public Guid CompanyId { get; private set; }

    public Guid PartyId { get; private set; }

    public string CurrentCountryCode { get; private set; } = string.Empty;

    public string? CurrentTaxNumber { get; private set; }

    /// <summary>Null for a removal (KIM-D80): the party is left with no foreign tax identity.</summary>
    public string? ProposedCountryCode { get; private set; }

    /// <summary>Null when the proposed country's number is unknown (KIM-D77) and always for a removal.</summary>
    public string? ProposedTaxNumber { get; private set; }

    public long PartyVersionAtRequest { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public PartyForeignTaxIdentityChangeStatus Status { get; private set; }

    public string RequestedBy { get; private set; } = string.Empty;

    public DateTimeOffset RequestedAtUtc { get; private set; }

    public string? DecidedBy { get; private set; }

    public DateTimeOffset? DecidedAtUtc { get; private set; }

    public string? DecisionNote { get; private set; }

    public long Version { get; private set; } = 1;

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>KIM-D80: a removal proposes no country (and so no number).</summary>
    public bool IsRemoval => ProposedCountryCode is null;

    public bool IsRequestedBy(string actorId) => string.Equals(RequestedBy, actorId, StringComparison.Ordinal);

    public void Approve(string decidedBy, string? note, DateTimeOffset utcNow) =>
        Decide(PartyForeignTaxIdentityChangeStatus.Approved, decidedBy, note, utcNow);

    public void Reject(string decidedBy, string? note, DateTimeOffset utcNow) =>
        Decide(PartyForeignTaxIdentityChangeStatus.Rejected, decidedBy, note, utcNow);

    private void Decide(PartyForeignTaxIdentityChangeStatus outcome, string decidedBy, string? note, DateTimeOffset utcNow)
    {
        var actor = RequireText(decidedBy, nameof(decidedBy), ActorMaximumLength);
        if (Status != PartyForeignTaxIdentityChangeStatus.Pending)
        {
            throw new InvalidOperationException(
                "Karara bağlanmış yurt dışı vergi kimliği talebi yeniden karara bağlanamaz.");
        }

        if (IsRequestedBy(actor))
        {
            throw new InvalidOperationException(
                "Talebi açan kişi kendi yurt dışı vergi kimliği talebini onaylayamaz veya reddedemez.");
        }

        var normalizedNote = note?.Trim();
        if (normalizedNote is { Length: > NoteMaximumLength })
        {
            throw new ArgumentOutOfRangeException(nameof(note));
        }

        Status = outcome;
        DecidedBy = actor;
        DecidedAtUtc = utcNow;
        DecisionNote = string.IsNullOrEmpty(normalizedNote) ? null : normalizedNote;
        Version++;
    }

    private static Guid RequireId(Guid value, string parameterName) =>
        value == Guid.Empty ? throw new ArgumentException("Kimlik boş olamaz.", parameterName) : value;

    private static string RequireText(string value, string parameterName, int maximumLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            throw new ArgumentException("Değer boş olamaz.", parameterName);
        }

        return normalized.Length <= maximumLength
            ? normalized
            : throw new ArgumentOutOfRangeException(parameterName, $"Değer {maximumLength} karakterden uzun olamaz.");
    }
}
