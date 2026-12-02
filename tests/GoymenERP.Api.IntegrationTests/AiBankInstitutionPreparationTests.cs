using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Preparation;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiBankInstitutionPreparationTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Bank = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateOnly Day = new(2026, 11, 29);
    private static AiBankInstitutionProposalV1 Proposal() => new("1", Bank, "SENTETIK yeni", "0007", false, Day, null, "SENTETIK gerekçe");

    [Fact]
    public async Task Actual_latest_catalog_is_preserved_and_only_explicit_fields_are_prepared_without_any_owner_write()
    {
        var rig = new Rig(); var result = await rig.Service.PrepareAsync(Proposal());
        Assert.Equal(200, result.StatusCode); var draft = Assert.IsType<AiBankInstitutionPreparationV1>(result.Preparation);
        Assert.Equal(AiBankInstitutionPreparationServiceV1.ScreenPath, draft.ScreenPath);
        Assert.Equal("1", draft.NativeRequest.ExpectedVersion); Assert.Equal(Company, draft.CompanyId);
        Assert.Equal("SyntheticActor", draft.ActorId); Assert.Matches("^[0-9a-f]{64}$", draft.SourceSha256);
        Assert.Null(draft.HasSegregationOfDutiesConflict); Assert.Null(draft.AffectedOperations);
        Assert.Equal("SENTETIK yeni", Assert.Single(draft.NativeRequest.Entries!).Name);
        Assert.Contains(draft.Changes, x => x.Field == "active" && x.Before == "True" && x.After == "False");
        Assert.Equal(2, rig.Owner.Reads); Assert.Equal(0, rig.Owner.Writes);
    }

    [Fact]
    public async Task Native_source_version_and_add_identity_are_not_invented()
    {
        var rig = new Rig();
        Assert.Equal(409, (await rig.Service.PrepareAsync(Proposal() with { ExpectedVersion = "0" })).StatusCode);
        Assert.Equal(409, (await rig.Service.PrepareAsync(Proposal() with { BankInstitutionId = Guid.NewGuid() })).StatusCode);
        var added = await rig.Service.PrepareAsync(Proposal() with { BankInstitutionId = null, EftCode = "0008" });
        Assert.Equal(200, added.StatusCode); Assert.Equal(2, added.Preparation!.NativeRequest.Entries!.Count);
        Assert.Null(added.Preparation.NativeRequest.Entries![1].BankInstitutionId);
        Assert.Equal(0, rig.Owner.Writes);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("changed")]
    [InlineData("authority")]
    [InlineData("member")]
    public async Task Unproven_or_late_changed_source_never_releases_a_handoff(string mutation)
    {
        var rig = new Rig();
        rig.Owner.OnRead = call => {
            if (mutation == "foreign") rig.Owner.Workspace = rig.Owner.Workspace with { CompanyId = Guid.NewGuid() };
            if (mutation == "changed" && call == 1) rig.Owner.Workspace = rig.Owner.Workspace with { BusinessDate = Day.AddDays(1) };
            if (mutation == "authority" && call == 2) rig.Authority.Allowed = false;
            if (mutation == "member" && call == 2) rig.User.Member = false;
        };
        var answer = await rig.Service.PrepareAsync(Proposal());
        Assert.True(answer.StatusCode is 403 or 503); Assert.Null(answer.Preparation); Assert.Equal(0, rig.Owner.Writes);
    }

    [Fact]
    public async Task Disabled_AI_and_late_cancellation_do_not_create_drafts_or_false_success()
    {
        var rig = new Rig(); rig.Options.Enabled = false;
        Assert.Equal(503, (await rig.Service.PrepareAsync(Proposal())).StatusCode); Assert.Equal(0, rig.Owner.Reads);
        rig.Options.Enabled = true; using var cancellation = new CancellationTokenSource();
        rig.Owner.OnRead = call => { if (call == 2) cancellation.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Service.PrepareAsync(Proposal(), cancellation.Token));
        Assert.Equal(0, rig.Owner.Writes);
    }

    private sealed class Rig
    {
        public Owner Owner { get; } = new(); public User User { get; } = new(); public Authority Authority { get; } = new();
        public AiRuntimeOptions Options { get; } = new() { Enabled = true };
        public AiBankInstitutionPreparationServiceV1 Service => new(Owner, new CompanyContext(), User, Authority, Microsoft.Extensions.Options.Options.Create(Options));
    }
    private sealed class Owner : ISettingsBankInstitutionAdministrationV1
    {
        public int Reads { get; private set; } public int Writes { get; private set; } public Action<int>? OnRead { get; set; }
        public SettingsBankInstitutionsWorkspaceV1 Workspace { get; set; } = new(Company, Day,
            [new(Company, Guid.Parse("33333333-3333-4333-8333-333333333333"), 1, 1, SettingsFinancePolicyStateV1.Published,
                Day, null, null, "SyntheticActor", DateTimeOffset.Parse("2026-11-29T00:00:00Z"), "SyntheticPublisher", DateTimeOffset.Parse("2026-11-29T00:00:00Z"), "Synthetic reason",
                [new(Bank, "SENTETIK eski", "0007", true, "settings.bank-institutions:synthetic:1")])]);
        public Task<SettingsBankInstitutionsWorkspaceV1> GetBankInstitutionsAsync(CancellationToken cancellationToken = default)
        { var value = Workspace; Reads++; OnRead?.Invoke(Reads); return Task.FromResult(value); }
        private Task<SettingsFinancePolicyCommandResultV1> NoWrite() { Writes++; throw new InvalidOperationException("Preparation must not execute native commands."); }
        public Task<SettingsFinancePolicyCommandResultV1> PrepareBankInstitutionsAsync(PrepareSettingsBankInstitutionsV1 request, SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default) => NoWrite();
        public Task<SettingsFinancePolicyCommandResultV1> PublishBankInstitutionsAsync(Guid policyId, PublishSettingsFinancePolicyV1 request, SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default) => NoWrite();
        public Task<SettingsFinancePolicyCommandResultV1> RetireBankInstitutionsAsync(Guid policyId, RetireSettingsFinancePolicyV1 request, SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default) => NoWrite();
    }
    private sealed class CompanyContext : ICompanyContext
    { public bool IsResolved => true; public Guid CompanyId { get; private set; } = Company; public void Set(Guid companyId) => CompanyId = companyId; }
    private sealed class User : ICurrentUser
    { public bool Member { get; set; } = true; public bool IsAuthenticated => true; public string UserId => "SyntheticActor"; public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid>([Company]); public bool CanAccessCompany(Guid companyId) => Member && companyId == Company; }
    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public bool Allowed { get; set; } = true;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(
            Allowed && companyId == Company && permission is ErpPermissions.AiPanelUse or SettingsFinancePolicyPermissionsV1.Prepare
                ? new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
    }
}
