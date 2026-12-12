namespace GoymenERP.Modules.Sales.Application.Contracts;

public interface ISalesReferenceReadService
{
    // Session binding must come from server authentication, never the HTTP query.
    Task<SalesReferenceReadResult<SalesAccountOptionsV1>> GetAccountsAsync(
        SalesAccountQueryV1 query, string sessionBinding, CancellationToken cancellationToken = default);
    Task<SalesReferenceReadResult<SalesCurrencyReferenceV1>> GetCurrencyAsync(
        SalesCurrencyQueryV1 query, CancellationToken cancellationToken = default);
    Task<SalesReferenceReadResult<SalesProductReferenceV1>> GetProductAsync(
        SalesProductQueryV1 query, CancellationToken cancellationToken = default);

    // SALES-A2a: the two LIST reads the create form's selects need — the Cari owner's active delivery
    // addresses and contacts of the chosen account, and the Settings owner's currency candidates of the
    // company, each revalidated for the Sales operation on the business date. Read-only; nothing here is
    // a default or a price.
    Task<SalesReferenceReadResult<SalesContactInformationOptionsV1>> GetContactInformationAsync(
        SalesContactInformationQueryV1 query, CancellationToken cancellationToken = default);
    Task<SalesReferenceReadResult<SalesCurrencyOptionsV1>> GetCurrenciesAsync(
        SalesCurrencyListQueryV1 query, CancellationToken cancellationToken = default);

    // #1189 7657376509 item 7: the currency a new order or quote of the chosen customer account starts in — the customer's
    // credit-limit currency when the customer-finance owner records exactly one, otherwise the company's functional currency.
    // Read-only and a suggestion only: the form lets the user change it, and no limit amount ever leaves.
    Task<SalesReferenceReadResult<SalesAccountDefaultCurrencyV1>> GetAccountDefaultCurrencyAsync(
        SalesAccountDefaultCurrencyQueryV1 query, CancellationToken cancellationToken = default);

    // SAT-D27 (1): the satış sorumlusu picker — the company's active people who hold the eligibility binding, as the
    // Identity owner measures them. Read-only; the list is not a grant and selects no default.
    Task<SalesReferenceReadResult<SalesOwnerOptionsV1>> GetSalesOwnersAsync(
        SalesOwnerQueryV1 query, CancellationToken cancellationToken = default);
}

public sealed record SalesAccountQueryV1(string? Q = null, int PageSize = 50, string? Cursor = null);
public sealed record SalesCurrencyQueryV1(Guid CurrencyId, DateOnly EffectiveOn);
public sealed record SalesProductQueryV1(Guid ProductId, string ExpectedProductVersion,
    Guid OrderUnitId, DateOnly EffectiveOn);
public sealed record SalesReferenceReadResult<T>(int StatusCode, T? Value, string? Code) where T : class;
public sealed record SalesContactInformationQueryV1(Guid PartyId, Guid CompanyAccountId);
public sealed record SalesCurrencyListQueryV1(DateOnly EffectiveOn);
public sealed record SalesAccountDefaultCurrencyQueryV1(Guid PartyId, Guid CompanyAccountId);

/// <summary>
/// #1189 7657376509 item 7: the suggested currency of a new order or quote of one customer account and where it came from
/// (<see cref="SalesAccountDefaultCurrencySourcesV1"/>). Never an amount; the user may choose another currency.
/// </summary>
public sealed record SalesAccountDefaultCurrencyV1(Guid CompanyId, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId,
    string Source);

/// <summary>The stable names of <see cref="SalesAccountDefaultCurrencyV1.Source"/>.</summary>
public static class SalesAccountDefaultCurrencySourcesV1
{
    /// <summary>The customer-finance owner records exactly one credit-limit currency for the account.</summary>
    public const string CustomerCreditLimit = "CustomerCreditLimit";

    /// <summary>No single credit-limit currency is recorded (no limit, or several currencies): the company's functional currency.</summary>
    public const string CompanyFunctionalCurrency = "CompanyFunctionalCurrency";
}

public sealed record SalesAccountOptionV1(Guid PartyId, Guid CompanyAccountId,
    string Label, string PartyVersion, string AccountVersion);
public sealed record SalesAccountOptionsV1(Guid CompanyId,
    IReadOnlyList<SalesAccountOptionV1> Accounts, string? NextCursor);
public sealed record SalesCurrencyReferenceV1(Guid CompanyId, DateOnly EffectiveOn,
    Guid CurrencyId, string Code, string Label, Guid ProfileId, string ProfileVersion);
public sealed record SalesUnitReferenceV1(Guid UnitId, string Label, Guid ProfileId, string ProfileVersion);

/// <summary>SALES-A2a: the Cari owner's ACTIVE addresses and contacts of one party account, with the versions a draft stores.</summary>
public sealed record SalesContactInformationOptionsV1(Guid CompanyId, Guid PartyId, Guid CompanyAccountId, string AccountVersion,
    IReadOnlyList<SalesAddressOptionV1> Addresses, IReadOnlyList<SalesContactOptionV1> Contacts);
/// <summary><paramref name="Text"/> is the owner's address joined for display ("Line1, Line2, District City PostalCode, CountryCode"; empty parts left out).</summary>
public sealed record SalesAddressOptionV1(Guid Id, string Version, string Purpose, string Text, string CountryCode,
    string Line1, string? Line2, string? City, string? District, string? PostalCode);
public sealed record SalesContactOptionV1(Guid Id, string Version, string DisplayName, string? JobTitle, string Purpose);
/// <summary>SALES-A2a: the company's currencies usable for a sales draft on <paramref name="EffectiveOn"/> (Settings candidates, each revalidated).</summary>
public sealed record SalesCurrencyOptionsV1(Guid CompanyId, DateOnly EffectiveOn, IReadOnlyList<SalesCurrencyReferenceV1> Currencies);
public sealed record SalesProductReferenceV1(Guid CompanyId, DateOnly EffectiveOn,
    Guid ProductId, string ProductVersion, string Label, IReadOnlyList<SalesUnitReferenceV1> OrderUnits);

// Server composition only. These values are accepted Identity/Settings bindings,
// not UI capability IDs or a new permission catalogue. Missing binding denies.
// SAT-D27 (2): AlternativePermissions — each customer / product / currency reference read (and the product candidate search)
// is ALSO answered for a holder of any one of these names (the request / quote write names), beside the read's own binding;
// it never stands in for a missing own binding, and the sales-owner picker ignores it (its own binding alone). SAT-D27 (1): OwnerEligibilityPermission — the name a person must hold to be listed by the sales-owner
// picker; missing, the picker answers 503 (a setup problem, never "everyone").
public sealed record SalesReferenceReadBindings(
    string? AccountsPermission = null, string? CurrencyPermission = null,
    string? ProductPermission = null, string? MoneyOperation = null,
    IReadOnlyList<string>? AlternativePermissions = null, string? OwnerEligibilityPermission = null)
{
    /// <summary>The names that answer a read bound to <paramref name="own"/>: none when the own binding is missing.</summary>
    public IReadOnlyList<string> AnswerableBy(string? own) => string.IsNullOrWhiteSpace(own)
        ? []
        : [own, .. (AlternativePermissions ?? []).Where(name => !string.IsNullOrWhiteSpace(name) && name != own).Distinct(StringComparer.Ordinal)];
}
