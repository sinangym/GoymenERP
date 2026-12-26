namespace GoymenERP.Modules.Accounting.Application;

public enum AccountingOpeningPendingLinesStatusV1
{
    Read = 1,
    Unavailable = 2,
}

/// <summary>One line of an opening batch that is not yet in Finance's ledger, with the owner's reason.</summary>
public sealed record AccountingOpeningPendingLineV1(string BatchKind, Guid BatchId, int LineNumber, string DocumentNumber, string Amount,
    Guid CurrencyId, string ReasonCode);

public sealed record AccountingOpeningPendingLinesAnswerV1(AccountingOpeningPendingLinesStatusV1 Status,
    IReadOnlyList<AccountingOpeningPendingLineV1> Lines)
{
    public static AccountingOpeningPendingLinesAnswerV1 Unavailable() => new(AccountingOpeningPendingLinesStatusV1.Unavailable, []);
}

/// <summary>
/// Consumer-declared (Accounting) read answered over Finance's opening batches: every line that is neither applied nor excluded. A batch whose
/// 100.000 TL is in the ledger and 20.000 TL is not would otherwise pass the comparison, because the sub-ledger itself is short. It joins the
/// caller's transaction, or opens a serializable read of its own when the caller only reports. It carries no authority and never answers
/// "none" when it cannot tell; a host without it cannot approve an opening.
/// </summary>
public interface IAccountingOpeningPendingLinesReadPortV1
{
    Task<AccountingOpeningPendingLinesAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}
