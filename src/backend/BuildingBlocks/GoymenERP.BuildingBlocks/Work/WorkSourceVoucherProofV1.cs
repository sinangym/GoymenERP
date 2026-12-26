namespace GoymenERP.BuildingBlocks.Work;

/// <summary>
/// Private identity/readiness only. Full owner facts or a genuine original receipt bind the stored payable.
/// KLN-D124/KLN-D129: the voucher's counterpart is its party or, for an employee document, its employee: exactly one of
/// <see cref="PartyId"/> and <see cref="EmployeeId"/> is set (<see cref="HasOneCounterpart"/>). A party voucher is unchanged.
/// </summary>
public sealed record WorkSourceVoucherProofV1(Guid CompanyId, Guid VoucherId, Guid SourceDocumentId,
    Guid InvoiceId, Guid SourceActorId, DateTimeOffset CreatedAtUtc, string DocumentKind, long FinalizedVersion,
    Guid? PartyId, Guid CurrencyId, string Status, bool SourceCancelled, bool PeriodOpen,
    string SourceFactsDigest, string PreviewDigest, string? OfficialInvoiceNo, Guid? EmployeeId = null)
{
    /// <summary>True when exactly one non-empty counterpart (the party or the employee) is set.</summary>
    public bool HasOneCounterpart => IsOneCounterpart(PartyId, EmployeeId);

    /// <summary>Exactly one of <paramref name="partyId"/> and <paramref name="employeeId"/> is set, and it is not empty.</summary>
    public static bool IsOneCounterpart(Guid? partyId, Guid? employeeId) =>
        partyId is { } party ? party != Guid.Empty && employeeId is null : employeeId is { } employee && employee != Guid.Empty;
}
