using System.Data.Common;

namespace GoymenERP.Modules.Accounting.Application;

public enum AccountingOpeningCutoffReadStatusV1
{
    /// <summary>Another person approved the date; it is effective.</summary>
    Approved = 1,

    /// <summary>The company has no definition, or only a first proposal that waits for the second person.</summary>
    Missing = 2,

    Unavailable = 3,
}

public sealed record AccountingOpeningCutoffAnswerV1(AccountingOpeningCutoffReadStatusV1 Status, DateOnly? CutoffDate);

/// <summary>
/// YOL-D259 / K-114: the opening approval's one read of the company's approved cutoff date. Its only source is the two-person definition
/// (<see cref="IAccountingOpeningCutoffStoreV1"/>, migration 52751); no second date is kept. A host without this read stays closed.
/// </summary>
public interface IAccountingOpeningCutoffReadV1
{
    /// <summary>Joins the caller's transaction. Throws the store's concurrent change when it loses a race with a change of the date.</summary>
    Task<AccountingOpeningCutoffAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// ASSUMPTION-YOLD259-2: the opening approval's side of the release fence. Held (exclusive) from before the first read of the gate until the
/// approval's own transaction ends, so an opening record of Finance is either committed before the gate reads it or sees the posted journal.
/// </summary>
public interface IAccountingOpeningReleaseLockV1
{
    /// <summary>False when the lock was not granted in time; the approval then answers 503 and records nothing. A deadlock victim throws the store's concurrent change (409).</summary>
    Task<bool> HoldAsync(Guid companyId, CancellationToken cancellationToken = default);
}

public enum AccountingOpeningReleaseStateV1
{
    /// <summary>No opening journal of this currency is posted, and none can be until the caller's transaction ends.</summary>
    NotReleased = 1,

    /// <summary>The opening journal of this currency is posted. It has no reversal, so this never changes back.</summary>
    Released = 2,

    /// <summary>The fence was not granted in time or the journals could not be read. The caller refuses its write.</summary>
    Unavailable = 3,
}

/// <summary>
/// ASSUMPTION-YOLD259-2: Finance's side of the release fence. The caller passes its OWN open connection and transaction and asks before its
/// first write; the shared fence is released with that transaction. The answer carries no authority and no figure.
/// </summary>
public interface IAccountingOpeningReleaseReadV1
{
    Task<AccountingOpeningReleaseStateV1> ReadAsync(DbConnection connection, DbTransaction transaction, Guid companyId, Guid currencyId,
        CancellationToken cancellationToken = default);
}

public static class AccountingOpeningReleaseFenceContractV1
{
    /// <summary>One wait for both sides, the approval and Finance.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromMilliseconds(15000);

    public static string ResourceName(Guid companyId) => "goymen:accounting:opening-release:" + companyId.ToString("N");
}
