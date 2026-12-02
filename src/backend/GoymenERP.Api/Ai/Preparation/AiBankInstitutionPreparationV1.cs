using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Preparation;

/// <summary>Untrusted structured form intent, not a policy command or model instruction. One explicit add/edit;
/// all other actual latest entries are preserved. No deletion, assignment, approval or publication.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiBankInstitutionProposalV1(
    [property: JsonRequired] string ExpectedVersion, [property: JsonRequired] Guid? BankInstitutionId,
    [property: JsonRequired] string Name, [property: JsonRequired] string EftCode, [property: JsonRequired] bool Active,
    [property: JsonRequired] DateOnly ValidFrom, [property: JsonRequired] DateOnly? ValidThrough,
    [property: JsonRequired] string Reason);
public sealed record AiBankInstitutionFieldChangeV1(string Field, string? Before, string? After);
/// <summary>Only a handoff to the existing HUMAN form. Hash is freshness evidence, never an approval token.
/// Null assessment means unassessed. This type is deliberately not an IAiOwnerCommandToolV1.</summary>
public sealed record AiBankInstitutionPreparationV1(Guid CompanyId, string ActorId, string SourceSha256,
    string ScreenPath, PrepareSettingsBankInstitutionsV1 NativeRequest,
    IReadOnlyList<AiBankInstitutionFieldChangeV1> Changes,
    bool? HasSegregationOfDutiesConflict, IReadOnlyList<string>? AffectedOperations);
public sealed record AiBankInstitutionPreparationAnswerV1(int StatusCode, AiBankInstitutionPreparationV1? Preparation = null);

public sealed class AiBankInstitutionPreparationServiceV1(ISettingsBankInstitutionAdministrationV1 owner,
    ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority, IOptions<AiRuntimeOptions> runtime)
{
    public const string ScreenPath = "/ayarlar/banka-kurumlari";
    public async Task<AiBankInstitutionPreparationAnswerV1> PrepareAsync(AiBankInstitutionProposalV1? proposal,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!runtime.Value.Enabled) return new(503);
        var actor = user.UserId; var companyId = company.CompanyId;
        try
        {
            await Fence();
            if (proposal is null || !FinancePolicyRulesV1.TryVersion(proposal.ExpectedVersion, out var expected)
                || proposal.Name?.Trim() is not { Length: > 0 and <= 200 } name
                || proposal.EftCode?.Trim() is not { Length: > 0 and <= 32 } eft
                || proposal.Reason?.Trim() is not { Length: > 0 and <= FinancePolicyRulesV1.ReasonMaximumLength } reason
                || proposal.BankInstitutionId == Guid.Empty) return new(400);
            var first = await owner.GetBankInstitutionsAsync(token); await Fence();
            var firstJson = JsonSerializer.Serialize(first);
            var second = await owner.GetBankInstitutionsAsync(token); await Fence();
            if (first.CompanyId != companyId || second.CompanyId != companyId || firstJson != JsonSerializer.Serialize(second)
                || second.Versions.Any(x => x.CompanyId != companyId || x.Version < 1)
                || second.Versions.Select(x => x.Version).Distinct().Count() != second.Versions.Count) return new(503);
            var latest = second.Versions.OrderByDescending(x => x.Version).FirstOrDefault();
            if ((latest?.Version ?? 0) != expected) return new(409);
            if (!FinancePolicyRulesV1.IsWindow(proposal.ValidFrom, proposal.ValidThrough, second.BusinessDate)) return new(400);
            var current = latest?.Entries ?? [];
            var known = second.Versions.SelectMany(x => x.Entries).Select(x => x.BankInstitutionId).ToHashSet();
            if (proposal.BankInstitutionId is { } id && !known.Contains(id)) return new(409);
            // This family edits the current catalog only. An old retired identity is not silently reintroduced.
            var original = proposal.BankInstitutionId is { } selected ? current.SingleOrDefault(x => x.BankInstitutionId == selected) : null;
            if (proposal.BankInstitutionId is not null && original is null) return new(409);
            var entries = current.Select(x => new SettingsBankInstitutionInputV1(x.BankInstitutionId, x.Name, x.EftCode, x.Active)).ToList();
            var input = new SettingsBankInstitutionInputV1(proposal.BankInstitutionId, name, eft, proposal.Active);
            if (original is null) entries.Add(input);
            else entries[entries.FindIndex(x => x.BankInstitutionId == original.BankInstitutionId)] = input;
            if (entries.Count > 256 || entries.Select(x => x.EftCode).Distinct(StringComparer.Ordinal).Count() != entries.Count) return new(400);
            var changes = new List<AiBankInstitutionFieldChangeV1>();
            void Change(string field, string? before, string? after) { if (before != after) changes.Add(new(field, before, after)); }
            Change("name", original?.Name, name); Change("eftCode", original?.EftCode, eft);
            Change("active", original?.Active.ToString(), proposal.Active.ToString());
            Change("validFrom", latest?.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), proposal.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Change("validThrough", latest?.ValidThrough?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), proposal.ValidThrough?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await Fence();
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(firstJson)));
            return new(200, new(companyId, actor!, hash, ScreenPath,
                new(proposal.ExpectedVersion, proposal.ValidFrom, proposal.ValidThrough, entries, reason), changes, null, null));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Denied) { return new(403); }
        catch (Exception) { return new(503); }

        async Task Fence()
        {
            token.ThrowIfCancellationRequested(); RequireCurrent();
            foreach (var permission in new[] { ErpPermissions.AiPanelUse, SettingsFinancePolicyPermissionsV1.Prepare })
            {
                var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, token);
                token.ThrowIfCancellationRequested(); RequireCurrent();
                if (scope is not { IsGranted: true, IsCompanyWide: true }) throw new Denied();
            }
        }
        void RequireCurrent()
        {
            if (!runtime.Value.Enabled || !user.IsAuthenticated || string.IsNullOrWhiteSpace(actor) || user.UserId != actor
                || !company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId || !user.CanAccessCompany(companyId)) throw new Denied();
        }
    }
    /// <summary>Actual owner context for language preparation. No fabricated write request is used to obtain a read.</summary>
    internal async Task<AiBankInstitutionPreparationSourceV1?> ReadSourceAsync(string expectedVersion, Guid? bankId, CancellationToken token)
    {
        var actor = user.UserId; var companyId = company.CompanyId;
        async Task Fence()
        {
            token.ThrowIfCancellationRequested();
            if (!runtime.Value.Enabled || !user.IsAuthenticated || string.IsNullOrWhiteSpace(actor) || user.UserId != actor
                || !company.IsResolved || companyId == Guid.Empty || company.CompanyId != companyId || !user.CanAccessCompany(companyId)) throw new Denied();
            foreach (var permission in new[] { ErpPermissions.AiPanelUse, SettingsFinancePolicyPermissionsV1.Prepare })
            {
                var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, token);
                token.ThrowIfCancellationRequested();
                if (scope is not { IsGranted: true, IsCompanyWide: true } || !user.IsAuthenticated || user.UserId != actor
                    || !company.IsResolved || company.CompanyId != companyId || !user.CanAccessCompany(companyId) || !runtime.Value.Enabled) throw new Denied();
            }
        }
        try
        {
            if (!FinancePolicyRulesV1.TryVersion(expectedVersion, out var expected) || bankId == Guid.Empty) return null;
            await Fence(); var first = await owner.GetBankInstitutionsAsync(token); await Fence();
            var firstJson = JsonSerializer.Serialize(first);
            var second = await owner.GetBankInstitutionsAsync(token); await Fence();
            if (first.CompanyId != companyId || second.CompanyId != companyId || firstJson != JsonSerializer.Serialize(second)
                || second.Versions.Any(x => x.CompanyId != companyId || x.Version < 1)
                || second.Versions.Select(x => x.Version).Distinct().Count() != second.Versions.Count) return null;
            var latest = second.Versions.OrderByDescending(x => x.Version).FirstOrDefault();
            if ((latest?.Version ?? 0) != expected) return null;
            var selected = bankId is { } id ? latest?.Entries.SingleOrDefault(x => x.BankInstitutionId == id) : null;
            if (bankId is not null && selected is null) return null;
            return new(companyId, actor!, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(firstJson))),
                expectedVersion, second.BusinessDate, latest?.ValidFrom, latest?.ValidThrough, selected);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }
    }
    private sealed class Denied : Exception;
}

internal sealed record AiBankInstitutionPreparationSourceV1(Guid CompanyId, string ActorId, string SourceSha256,
    string ExpectedVersion, DateOnly BusinessDate, DateOnly? ValidFrom, DateOnly? ValidThrough, SettingsBankInstitutionSnapshotV1? Selected);
