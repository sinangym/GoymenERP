using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// KIM-D72 permission name, the Counterparty owner's spelling. The central catalogue (ErpPermissions) registers it;
/// registering grants nothing — no role, seed or user receives it (human gate; the decision names the accounting
/// specialist as the intended holder). Company-wide only: the code sits on the server-resolved company's account. Not
/// Critical.
/// </summary>
public static class CounterpartyIntegrationCodePermissionsV1
{
    /// <summary>Set, change or clear the accounting program (Mikro) Cari code of a Cari card's company account.</summary>
    public const string Update = "counterparty.accounts.integration-code.update";
}

/// <summary>
/// KIM-D72 (Sinan, 2026-12-03). <c>expectedVersion</c> is the active company's ACCOUNT version (decimal text) from the Cari
/// detail the form opened on. <c>integrationCode</c> is required as a member; null or blank clears it. It is trimmed, at
/// most 128 characters and has no control characters (400 otherwise). A code another account of the company holds is
/// refused 409 <c>integration_code_taken</c>. A save of the stored value is a no-op (204, no new version, no audit).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCounterpartyIntegrationCode(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] string? IntegrationCode);
