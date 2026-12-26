namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>The Finance record a journal draft was prepared from.</summary>
public enum FinanceJournalSourceHoldKindV1 { BankReceipt = 1, ExpensePayment, CashTransfer, CashExchangeBookValue, CreditMovement }

/// <summary>
/// What the draft says about its source; a null part is not compared. <c>EventId</c> and <c>EventSha256</c> name the published fact of the
/// two kinds whose journal is made from it.
/// </summary>
public sealed record FinanceJournalSourceExpectationV1(
    FinanceJournalSourceHoldKindV1 Kind,
    Guid SourceId,
    Guid CurrencyId,
    decimal? Amount = null,
    decimal? BankNet = null,
    decimal? Commission = null,
    Guid? EventId = null,
    string? EventSha256 = null);

public enum FinanceJournalSourceHoldStateV1
{
    /// <summary>The record could not be read or locked; it says nothing about the source.</summary>
    Unreadable = 0,
    Matches,
    /// <summary>The record stands, but its amount, currency or content is not the draft's.</summary>
    Changed,
    /// <summary>No standing record of this company: taken back, not recorded, or not this company's.</summary>
    Withdrawn,
}

/// <summary>
/// The answer and its lock. Only the version keys come with <see cref="FinanceJournalSourceHoldStateV1.Matches"/>; no amount, party or
/// account leaves Finance. Disposing releases the source.
/// </summary>
public interface IFinanceJournalSourceHoldV1 : IAsyncDisposable
{
    FinanceJournalSourceHoldStateV1 State { get; }
    string? Version { get; }
    ProfileReference? Profile { get; }
}

/// <summary>
/// The integrity check of a journal draft's source, for the module itself and not for a person: no endpoint, no permission, no write.
/// The caller has authorized its own command. Every read is limited to the resolved company, which must be the named one.
/// </summary>
public interface IFinanceJournalSourceHoldPortV1
{
    /// <summary>Locks the source until the answer is disposed, so that no reversal of it commits meanwhile, and compares it.</summary>
    Task<IFinanceJournalSourceHoldV1> HoldAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken = default);

    /// <summary>Who recorded the transfer (the four-eyes rule excludes that person), or null when it cannot be read.</summary>
    Task<Guid?> CashTransferRecorderAsync(Guid companyId, Guid transferId, CancellationToken cancellationToken = default);
}
