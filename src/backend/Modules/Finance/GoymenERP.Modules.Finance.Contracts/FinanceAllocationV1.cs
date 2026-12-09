using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// F-03 allocation command. Product/account/open-item facts are server-owned; the caller supplies
/// identities, expected versions, the exact positive amount and an audit reason only.
/// FX-D (FNS-D159): a TRY source may settle a foreign open item and a foreign source a TRY open item. Then
/// <c>AmountCurrencyId</c> names the foreign side and <c>Amount</c> is in that currency; the TRY side is that amount at
/// the source day's TCMB forex selling rate, rounded per figure to kuruş (FNS-D164). Omitted, the amount is in the source
/// currency and both sides share it.
/// </summary>
public sealed record CreateFinanceAllocationRequest(
    Guid AllocationId,
    Guid SourceId,
    string ExpectedSourceVersion,
    Guid OpenItemId,
    string ExpectedOpenItemVersion,
    string Amount,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AllocationPartyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AllocationAccountId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? EconomicDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AmountCurrencyId = null);

public sealed record ReleaseFinanceAllocationRequest(
    Guid AllocationId,
    string ExpectedAllocationVersion,
    string ExpectedOpenItemVersion,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? EconomicDate = null);

[JsonConverter(typeof(JsonStringEnumConverter<FinanceAllocationStatus>))]
public enum FinanceAllocationStatus
{
    Active = 1,
    Released = 2,
}

public sealed record FinanceAllocationView(
    Guid Id,
    Guid CompanyId,
    Guid SourceId,
    Guid OpenItemId,
    Guid CurrencyId,
    string Amount,
    FinanceAllocationStatus Status,
    string Version,
    string Reason,
    string CreatedBy,
    DateTimeOffset CreatedAtUtc,
    string? ReleasedBy,
    DateTimeOffset? ReleasedAtUtc,
    string? ReleaseReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AllocationPartyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AllocationAccountId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? EconomicDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? ReleaseEconomicDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ItemCurrencyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ItemAmount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExchangeRate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? RateDay = null);

public sealed record FinanceAllocationCommandResult(
    CommandOutcome Outcome,
    FinanceAllocationView? Resource,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues);

public sealed record FinanceAllocationPage(
    Guid CompanyId,
    IReadOnlyList<FinanceAllocationView> Items,
    bool WindowFull);

public sealed record FinanceAllocationDetail(
    FinanceAllocationView Allocation,
    string OpenItemVersion);

public interface IFinanceAllocationReadService
{
    Task<ReadResult<FinanceAllocationPage>> ListAuthorizedAsync(
        FinanceContext context,
        CancellationToken cancellationToken);

    Task<ReadResult<FinanceAllocationDetail>> GetAuthorizedAsync(
        FinanceContext context,
        Guid allocationId,
        CancellationToken cancellationToken);
}

/// <summary>
/// Finance-owned allocation boundary. Runtime publication requires its own narrow permission and
/// central host/OpenAPI work; declaring this interface grants nothing and exposes no route.
/// </summary>
public interface IFinanceAllocationService
{
    Task<FinanceAllocationCommandResult> CreateAsync(
        FinanceContext context,
        CommandMetadata metadata,
        CreateFinanceAllocationRequest request,
        CancellationToken cancellationToken);

    Task<FinanceAllocationCommandResult> ReleaseAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ReleaseFinanceAllocationRequest request,
        CancellationToken cancellationToken);
}
