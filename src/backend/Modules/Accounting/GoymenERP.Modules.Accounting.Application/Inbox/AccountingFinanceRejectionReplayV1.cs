namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// S9b / FNS-D227/D229: where Accounting's one-time re-read of Finance's outbox stands for the ambient company.
/// <see cref="Position"/> is the source's opaque position after the last handled page (null: from the start);
/// <see cref="Completed"/> is true once a pass reached the end of the outbox.
/// </summary>
public sealed record AccountingFinanceRejectionReplayStateV1(string? Position, bool Completed);

/// <summary>A rejection event the consumer refused permanently during the re-read (as the dispatcher would poison it).</summary>
public sealed record AccountingFinanceRejectionReplayRefusalV1(Guid EventId, string EventType, string Code);

/// <summary>Durable, company-scoped progress of the re-read; Accounting-owned (no Finance or Work table is written).</summary>
public interface IAccountingFinanceRejectionReplayStoreV1
{
    Task<AccountingFinanceRejectionReplayStateV1> ReadReplayAsync(Guid companyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the position from <paramref name="expectedPosition"/> to <paramref name="nextPosition"/> after a page was
    /// handled. Another instance that moved it first wins: the call throws <see cref="AccountingFinanceRejectionReplayRaceException"/>
    /// and changes nothing (the page's events were handled idempotently, so nothing is lost or doubled).
    /// </summary>
    Task AdvanceReplayAsync(Guid companyId, string? expectedPosition, string? nextPosition, int read, int handled,
        IReadOnlyList<AccountingFinanceRejectionReplayRefusalV1> refused, bool reachedEnd, CancellationToken cancellationToken = default);
}

public sealed class AccountingFinanceRejectionReplayRaceException(string message) : Exception(message);
