using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

public sealed record CompanyPartyAccountView(
    Guid Id,
    Guid CompanyId,
    PartyRole Roles,
    string? ExternalIntegrationCode,
    string? ExternalPurchaseIntegrationCode,
    bool IsActive,
    long Version);

public sealed record PartyCoreView(
    Guid Id,
    string Code,
    PartyKind Kind,
    string LegalName,
    string? TradeName,
    bool IsActive,
    long Version,
    IReadOnlyList<CompanyPartyAccountView> CompanyAccounts);

/// <summary>
/// Read-only C-03 projection. Version values are opaque decimal strings so a
/// JavaScript client cannot silently round an Int64 concurrency token.
/// <paramref name="ExternalIntegrationCode"/> is the account's integration (accounting program) code in that company,
/// or null: KIM-D60 shows it on the Cari card with the Cari read permission, for each authorized company's account. Since
/// KIM-D92 it is the Mikro sales (customer) code; <paramref name="ExternalPurchaseIntegrationCode"/> is the Mikro purchase
/// (supplier) code of the same account, or null, shown the same way.
/// </summary>
public sealed record CounterpartyDetailAccountView(
    Guid Id,
    Guid CompanyId,
    PartyRole Roles,
    bool IsActive,
    string Version,
    string? ExternalIntegrationCode,
    string? ExternalPurchaseIntegrationCode);

/// <summary>
/// Authorized Cari 360 core summary. KIM-D60: each account carries its integration code; the party's tax identity, tax
/// office and foreign tax identity are read from the tax identity route (<c>…/{partyId}/tax-identity</c>).
/// </summary>
public sealed record CounterpartyDetailView(
    Guid Id,
    string Code,
    PartyKind Kind,
    string LegalName,
    string? TradeName,
    bool IsActive,
    string Version,
    IReadOnlyList<CounterpartyDetailAccountView> CompanyAccounts);

public sealed record CreatePartyDraft(
    PartyKind Kind,
    string LegalName,
    string? TradeName,
    Guid InitialCompanyId,
    PartyRole InitialRoles,
    string? ExternalIntegrationCode);
