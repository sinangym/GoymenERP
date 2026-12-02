using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>The durable Finance state of an admitted open item.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FinanceOpenItemStatusV1>))]
public enum FinanceOpenItemStatusV1
{
    Open = 1,
    Closed = 2,

    /// <summary>F2b (SAT-D96): closed by its invoice's cancellation; outstanding zero, reversed by its own fact.</summary>
    Cancelled = 3,
}

/// <summary>
/// FI04 read projection over the Finance-owned open-item row. It exposes stored identities independently.
/// <paramref name="Status"/> is derived from the remaining amount by the Finance allocation policy, so it and
/// the money in <paramref name="InitialAmount"/> and <paramref name="OutstandingAmount"/> are returned only when
/// the caller holds the separate open-item amount-read authority. No total, difference or converted amount is derived.
/// <paramref name="Direction"/> (MOD-15) is stored metadata: a receivable or a payable, never derived from money.
/// </summary>
public sealed record FinanceOpenItemViewV1(
    Guid Id,
    Guid CompanyId,
    string SourceKind,
    Guid SourceId,
    Guid SourceLineId,
    string SourceVersion,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid CurrencyId,
    string Version,
    DateOnly? DueOn,
    FinanceOpenItemStatusV1? Status,
    DateTimeOffset CreatedAtUtc,
    AmountView InitialAmount,
    AmountView OutstandingAmount,
    FinanceOpenItemDirectionV1 Direction,
    // Native owner-to-report projection only; the existing HTTP list/detail contract is unchanged.
    [property: JsonIgnore]
    IReadOnlyList<FinanceOpenItemHistoricalPositionV1>? HistoricalPositions = null);

/// <summary>One real beneficiary of the same source open item; no new economic event or duplicated initial value.</summary>
public sealed record FinanceOpenItemHistoricalPositionV1(Guid PartyId, Guid CompanyAccountId, AmountView OutstandingAmount);

/// <summary>One stable page, newest admitted item first.</summary>
public sealed record FinanceOpenItemPageV1(
    Guid CompanyId,
    IReadOnlyList<FinanceOpenItemViewV1> Items,
    string? NextCursor);

/// <summary>
/// Independent FI04 list/detail read. The read authority reveals stored metadata that is independent of money;
/// the amount authority controls <see cref="FinanceOpenItemViewV1.Status"/> and the two <see cref="AmountView"/>
/// disclosures. Neither operation writes, allocates or posts money.
/// </summary>
public interface IFinanceOpenItemReadServiceV1
{
    /// <summary>YOL-D45 economic-date owner read. Missing historical date/effect proof is unavailable, never today's balance.</summary>
    Task<ReadResult<FinanceOpenItemPageV1>> ListAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf,
        FinanceOpenItemDirectionV1 direction, SourceListRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new ReadResult<FinanceOpenItemPageV1>(ReadOutcome.Unavailable, null));

    /// <summary>Source-preserving dated positions. Unsupported owners cannot replace these with today's balances.</summary>
    Task<ReadResult<FinanceOpenItemPageV1>> ListPositionsAsOfAuthorizedAsync(FinanceContext context, DateOnly asOf,
        FinanceOpenItemDirectionV1 direction, SourceListRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new ReadResult<FinanceOpenItemPageV1>(ReadOutcome.Unavailable, null));

    Task<ReadResult<FinanceOpenItemPageV1>> ListAuthorizedAsync(
        FinanceContext context,
        SourceListRequest request,
        CancellationToken cancellationToken);

    Task<ReadResult<FinanceOpenItemViewV1>> DetailAuthorizedAsync(
        FinanceContext context,
        Guid openItemId,
        CancellationToken cancellationToken);
}
