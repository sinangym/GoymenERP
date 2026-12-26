namespace GoymenERP.Modules.Sales.Domain.Invoices;

public enum SalesOfficialCancellationDeclarationStatus { Entered = 1, Confirmed = 2, Withdrawn = 3 }

/// <summary>
/// FNS-D254: temporary evidence that an official invoice was cancelled outside the ERP. One person records the cancellation
/// date and the document; a different person confirms having seen it in the official system. Only a confirmed declaration
/// is evidence.
/// </summary>
public sealed class SalesOfficialCancellationDeclaration
{
    public const int MaximumDocumentReferenceLength = 256;
    public const int MaximumReasonLength = 1000;

    private SalesOfficialCancellationDeclaration() { }

    public Guid Id { get; private set; }
    public Guid CompanyId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public int Kind { get; private set; }
    public string OfficialInvoiceNo { get; private set; } = null!;
    public string Ettn { get; private set; } = null!;
    public DateOnly CancelledOn { get; private set; }
    public string DocumentReference { get; private set; } = null!;
    public string EnteredBy { get; private set; } = null!;
    public DateTimeOffset EnteredAtUtc { get; private set; }
    public string? ConfirmedBy { get; private set; }
    public DateTimeOffset? ConfirmedAtUtc { get; private set; }
    public string? WithdrawnBy { get; private set; }
    public DateTimeOffset? WithdrawnAtUtc { get; private set; }
    public string? WithdrawalReason { get; private set; }
    public SalesOfficialCancellationDeclarationStatus Status { get; private set; }
    public long Version { get; private set; }

    public static SalesOfficialCancellationDeclaration Enter(Guid id, Guid companyId, Guid invoiceId, int kind,
        string officialInvoiceNo, string ettn, DateOnly cancelledOn, string documentReference, string actorId, DateTimeOffset now)
    {
        if (id == Guid.Empty || companyId == Guid.Empty || invoiceId == Guid.Empty || kind is not (1 or 2)
            || cancelledOn == default || !Text(officialInvoiceNo, SalesInvoice.MaximumOfficialNoLength) || !Text(ettn, 36)
            || !Text(documentReference, MaximumDocumentReferenceLength) || !Text(actorId, 128))
        {
            throw new ArgumentException("The cancellation declaration is incomplete.");
        }

        return new()
        {
            Id = id, CompanyId = companyId, InvoiceId = invoiceId, Kind = kind, OfficialInvoiceNo = officialInvoiceNo, Ettn = ettn,
            CancelledOn = cancelledOn, DocumentReference = documentReference, EnteredBy = actorId, EnteredAtUtc = now,
            Status = SalesOfficialCancellationDeclarationStatus.Entered, Version = 1,
        };
    }

    public static SalesOfficialCancellationDeclaration Restore(Guid id, Guid companyId, Guid invoiceId, int kind,
        string officialInvoiceNo, string ettn, DateOnly cancelledOn, string documentReference, string enteredBy,
        DateTimeOffset enteredAtUtc, string? confirmedBy, DateTimeOffset? confirmedAtUtc, string? withdrawnBy,
        DateTimeOffset? withdrawnAtUtc, string? withdrawalReason, int status, long version) => new()
    {
        Id = id, CompanyId = companyId, InvoiceId = invoiceId, Kind = kind, OfficialInvoiceNo = officialInvoiceNo, Ettn = ettn,
        CancelledOn = cancelledOn, DocumentReference = documentReference, EnteredBy = enteredBy, EnteredAtUtc = enteredAtUtc,
        ConfirmedBy = confirmedBy, ConfirmedAtUtc = confirmedAtUtc, WithdrawnBy = withdrawnBy, WithdrawnAtUtc = withdrawnAtUtc,
        WithdrawalReason = withdrawalReason, Status = (SalesOfficialCancellationDeclarationStatus)status, Version = version,
    };

    /// <summary>False: the same person tried to confirm their own declaration.</summary>
    public bool CanBeConfirmedBy(string actorId) => !string.Equals(actorId, EnteredBy, StringComparison.Ordinal);

    public void Confirm(long expectedVersion, string actorId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        if (Status != SalesOfficialCancellationDeclarationStatus.Entered) throw StateConflict();
        if (!CanBeConfirmedBy(actorId)) throw new SalesRuleException(SalesRuleCodes.InvoiceSelfApproval, "Beyanı giren kişi onaylayamaz.");
        ConfirmedBy = actorId;
        ConfirmedAtUtc = now;
        Status = SalesOfficialCancellationDeclarationStatus.Confirmed;
        Version++;
    }

    public void Withdraw(long expectedVersion, string actorId, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        if (Status == SalesOfficialCancellationDeclarationStatus.Withdrawn) throw StateConflict();
        if (!Text(reason, MaximumReasonLength)) throw new ArgumentException("A withdrawal needs a reason.");
        WithdrawnBy = actorId;
        WithdrawnAtUtc = now;
        WithdrawalReason = reason;
        Status = SalesOfficialCancellationDeclarationStatus.Withdrawn;
        Version++;
    }

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion != Version) throw new SalesVersionConflictException(expectedVersion, Version);
    }

    private static SalesRuleException StateConflict() => new(SalesRuleCodes.StateConflict, "Beyanın durumu buna uygun değil.");

    private static bool Text(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value == value.Trim()
        && value.Length <= maximum && !value.Any(char.IsControl);
}
