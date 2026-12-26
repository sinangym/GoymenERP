using System.Data.Common;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// YOL-D259 / ASSUMPTION-YOLD259-2: has the opening journal of this currency been released in
/// Accounting? Finance asks it for each currency of an opening record (an open-item or instrument opening batch line, an
/// opening balance or its reversal) on its OWN open connection and transaction, before the first row of that record is
/// written; the answer holds a shared lock that the transaction releases. Released never turns back. Before release an
/// opening record dated on the cut-off is free; after it only a line of a late opening batch with an approved late-day decision passes.
/// A host adapter answers it from Accounting's release fence; until one is registered Finance treats it as Unavailable.
/// </summary>
public enum FinanceOpeningReleaseStateV1
{
    NotReleased = 1,
    Released = 2,
    Unavailable = 3,
}

public interface IFinanceOpeningReleaseReadPortV1
{
    Task<FinanceOpeningReleaseStateV1> ReadAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        Guid currencyId, CancellationToken cancellationToken = default);
}
