using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// AG-046 permission name, the Counterparty owner's spelling. The central catalogue registers it; registering grants
/// nothing (human gate). Company-wide only: the account belongs to the server-resolved company.
/// </summary>
public static class CounterpartyAccountResponsiblePermissionsV1
{
    /// <summary>Assign (or clear) the responsible person of a Cari card's company account.</summary>
    public const string Assign = "counterparty.accounts.responsible.assign";
}

/// <summary>
/// AG-046: the person responsible for a Cari card in one company, held on the company's account. The field feeds the
/// "my accounts" list filter; it never decides who may see the card. ASSUMPTION-AG046-1: any active member of the company
/// may be named responsible; a person who later becomes passive stays recorded and is shown as passive.
/// </summary>
public interface ICounterpartyAccountResponsibleService
{
    /// <summary>The active company's account with its responsible person; null when the company holds no account.</summary>
    Task<CounterpartyAccountResponsibleView?> GetAccountResponsibleAsync(
        Guid partyId,
        CancellationToken cancellationToken);

    /// <summary>The active people of the company an assigner may choose from (assign permission required).</summary>
    Task<CounterpartyResponsibleCandidateList> SearchResponsibleCandidatesAsync(
        string? query,
        CancellationToken cancellationToken);

    Task<CounterpartyCommandExecution> AssignAccountResponsibleAsync(
        Guid partyId,
        AssignCounterpartyAccountResponsible command,
        CounterpartyCommandMetadata metadata,
        CancellationToken cancellationToken);
}

/// <summary>
/// <c>expectedVersion</c> is the company ACCOUNT version (decimal text). <c>responsibleUserId</c> must be present: an active
/// member of the active company, or an explicit null to clear it.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssignCounterpartyAccountResponsible(
    [property: JsonRequired] string ExpectedVersion,
    [property: JsonRequired] Guid? ResponsibleUserId);

/// <summary>
/// The recorded person. <c>displayName</c> and <c>isActiveInCompany</c> are both null when the directory could not answer:
/// the screen says the name could not be read and never shows "active" by default.
/// </summary>
public sealed record CounterpartyResponsiblePersonView(
    Guid UserId,
    string? DisplayName,
    bool? IsActiveInCompany);

public sealed record CounterpartyAccountResponsibleViewer(bool CanAssign);

/// <summary><c>version</c> is the ACCOUNT version the assign command is fenced on.</summary>
public sealed record CounterpartyAccountResponsibleView(
    Guid PartyId,
    Guid AccountId,
    Guid CompanyId,
    string Version,
    bool AccountIsActive,
    CounterpartyResponsiblePersonView? Responsible,
    CounterpartyAccountResponsibleViewer Viewer);

public sealed record CounterpartyResponsibleCandidate(Guid UserId, string DisplayName);

/// <summary><c>hasMore</c>: more people match than the page holds; the caller narrows the search.</summary>
public sealed record CounterpartyResponsibleCandidateList(
    IReadOnlyList<CounterpartyResponsibleCandidate> Items,
    bool HasMore);

/// <summary>The user directory could not answer; nothing was decided or recorded, so the same key may be sent again.</summary>
public sealed class CounterpartyUserDirectoryUnavailableException()
    : InvalidOperationException("Kullanıcı rehberi okunamadı.");
