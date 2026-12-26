using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class CounterpartyShellCapabilityProviderContractTests
{
    private const string ContractPath =
        "docs/features/CARI_UI_VERTICAL_SLICE_v1.json";

    [Fact]
    public void StagedListDeclaration_MatchesTheAcceptedRepositoryOwnerSource()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), ContractPath)));
        var root = document.RootElement;
        var provider = new CounterpartyShellCapabilityProvider();
        var declarations = provider.GetDeclarations();
        // Existing eight declarations, the native merge control (Counterparty 1.9), the two P2-c opening batch
        // screens (Counterparty 1.10), the KIM-D72 integration code control (Counterparty 1.11), the AG-034 IBAN request
        // decision control (Counterparty 1.12) and the KLN-D158 list export control (Counterparty 1.13), the KIM-D63 draft activation control (1.14).
        Assert.Equal(15, declarations.Count);
        var activate = Assert.Single(declarations, x => x.CapabilityId == CounterpartyShellCapabilityProvider.DraftActivateCapabilityId);
        Assert.Equal(new[] { ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartiesActivate }, activate.RequiredPermissions);
        var declaration = Assert.Single(
            declarations,
            item => item.CapabilityId
                == CounterpartyShellCapabilityProvider.ListCapabilityId);

        Assert.Equal(
            root.GetProperty("owners")
                .GetProperty("businessAndCariFeature")
                .GetString(),
            provider.Owner);
        // The accepted 1.6 browse declarations remain unchanged; 1.8 publishes only the separately tested native purposes.
        Assert.Equal("1.6", root.GetProperty("contractVersion").GetString());
        Assert.Equal("1.14", provider.ContractVersion);

        var route = root.GetProperty("routes")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "cari.list");
        Assert.Equal(route.GetProperty("id").GetString(), declaration.RouteId);
        Assert.Equal(route.GetProperty("path").GetString(), declaration.RoutePath);
        Assert.Equal(route.GetProperty("screen").GetString(), declaration.ScreenId);
        Assert.Equal(route.GetProperty("capability").GetString(), declaration.CapabilityId);
        Assert.Equal("static", route.GetProperty("priority").GetString());
        Assert.Equal(ShellCapabilityRoutePrecedence.Static, declaration.RoutePrecedence);
        Assert.Equal(
            "single-or-authorized-multi-company-read",
            route.GetProperty("context").GetString());
        Assert.Equal(
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            declaration.ContextRequirement);

        var capability = root.GetProperty("capabilities")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == declaration.CapabilityId);
        Assert.Equal(
            capability.GetProperty("permissions")
                .EnumerateArray()
                .Select(item => item.GetString()!)
                .ToArray(),
            declaration.RequiredPermissions);
        Assert.Equal(
            [ErpPermissions.CounterpartyPartiesRead],
            declaration.RequiredPermissions);
        Assert.Equal(
            "company-or-authorized-multi-company-read",
            capability.GetProperty("scope").GetString());
        Assert.Equal(
            ShellCapabilityScopeRequirement.CompanyWide,
            declaration.ScopeRequirement);
        Assert.Equal(
            "blocked",
            root.GetProperty("implementationReadiness").GetString());
        Assert.Equal(
            "no_go",
            root.GetProperty("productionActivation").GetString());
        Assert.True(declaration.ImplementationAvailable);
    }

    [Fact]
    public void StagedCreateDeclaration_MatchesTheAcceptedRepositoryOwnerSource()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), ContractPath)));
        var root = document.RootElement;
        var provider = new CounterpartyShellCapabilityProvider();
        var declaration = Assert.Single(
            provider.GetDeclarations(),
            item => item.CapabilityId
                == CounterpartyShellCapabilityProvider.CreateCapabilityId);

        Assert.Equal(
            root.GetProperty("owners")
                .GetProperty("businessAndCariFeature")
                .GetString(),
            provider.Owner);
        // The accepted 1.6 browse declarations remain unchanged; 1.8 publishes only the separately tested native purposes.
        Assert.Equal("1.6", root.GetProperty("contractVersion").GetString());
        Assert.Equal("1.14", provider.ContractVersion);

        var route = root.GetProperty("routes")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "cari.create");
        Assert.Equal(route.GetProperty("id").GetString(), declaration.RouteId);
        Assert.Equal(route.GetProperty("path").GetString(), declaration.RoutePath);
        Assert.Equal(route.GetProperty("screen").GetString(), declaration.ScreenId);
        Assert.Equal(route.GetProperty("capability").GetString(), declaration.CapabilityId);
        Assert.Equal("static-before-parameter", route.GetProperty("priority").GetString());
        Assert.Equal(ShellCapabilityRoutePrecedence.Static, declaration.RoutePrecedence);
        Assert.Equal("create-subset", route.GetProperty("scopeVariant").GetString());
        Assert.Equal("single-company", route.GetProperty("context").GetString());
        Assert.Equal(
            ShellCapabilityContextRequirement.SingleCompany,
            declaration.ContextRequirement);

        var capability = root.GetProperty("capabilities")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == declaration.CapabilityId);
        Assert.Equal(
            capability.GetProperty("permissions")
                .EnumerateArray()
                .Select(item => item.GetString()!)
                .ToArray(),
            declaration.RequiredPermissions);
        Assert.Equal(
            [ErpPermissions.CounterpartyPartiesCreate],
            declaration.RequiredPermissions);
        Assert.Equal("company-wide", capability.GetProperty("scope").GetString());
        Assert.Equal(
            ShellCapabilityScopeRequirement.CompanyWide,
            declaration.ScopeRequirement);
        Assert.Equal("blocked", root.GetProperty("implementationReadiness").GetString());
        Assert.Equal("no_go", root.GetProperty("productionActivation").GetString());
        Assert.True(declaration.ImplementationAvailable);
    }

    [Fact]
    public void StagedCompanyLinkDeclaration_MatchesTheAcceptedRepositoryOwnerSource()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), ContractPath)));
        var root = document.RootElement;
        var provider = new CounterpartyShellCapabilityProvider();
        var declaration = Assert.Single(
            provider.GetDeclarations(),
            item => item.CapabilityId
                == CounterpartyShellCapabilityProvider.LinkCapabilityId);

        Assert.Equal(
            root.GetProperty("owners")
                .GetProperty("businessAndCariFeature")
                .GetString(),
            provider.Owner);
        // The accepted 1.6 browse declarations remain unchanged; 1.8 publishes only the separately tested native purposes.
        Assert.Equal("1.6", root.GetProperty("contractVersion").GetString());
        Assert.Equal("1.14", provider.ContractVersion);

        var route = root.GetProperty("routes")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "cari.company-link");
        Assert.Equal(route.GetProperty("id").GetString(), declaration.RouteId);
        Assert.Equal(route.GetProperty("path").GetString(), declaration.RoutePath);
        Assert.Equal(route.GetProperty("screen").GetString(), declaration.ScreenId);
        Assert.Equal(route.GetProperty("capability").GetString(), declaration.CapabilityId);
        Assert.Equal("static-before-parameter", route.GetProperty("priority").GetString());
        Assert.Equal(ShellCapabilityRoutePrecedence.Static, declaration.RoutePrecedence);
        Assert.Equal("single-target-company", route.GetProperty("context").GetString());
        Assert.Equal(
            ShellCapabilityContextRequirement.SingleCompany,
            declaration.ContextRequirement);

        var capability = root.GetProperty("capabilities")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == declaration.CapabilityId);
        Assert.Equal(
            capability.GetProperty("permissions")
                .EnumerateArray()
                .Select(item => item.GetString()!)
                .ToArray(),
            declaration.RequiredPermissions);
        Assert.Equal(
            [
                ErpPermissions.CounterpartyAccountsCreate,
                ErpPermissions.CounterpartyPartiesRead,
            ],
            declaration.RequiredPermissions);
        Assert.Equal("both-company-wide-on-target", capability.GetProperty("scope").GetString());
        Assert.Equal(
            ShellCapabilityScopeRequirement.CompanyWide,
            declaration.ScopeRequirement);
        Assert.Equal("blocked", root.GetProperty("implementationReadiness").GetString());
        Assert.Equal("no_go", root.GetProperty("productionActivation").GetString());
        Assert.False(declaration.ImplementationAvailable);
    }

    [Fact]
    public void StagedDetailDeclaration_MatchesTheAcceptedRepositoryOwnerSource()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), ContractPath)));
        var root = document.RootElement;
        var provider = new CounterpartyShellCapabilityProvider();
        var declaration = Assert.Single(
            provider.GetDeclarations(),
            item => item.CapabilityId
                == CounterpartyShellCapabilityProvider.DetailCapabilityId);

        Assert.Equal(
            root.GetProperty("owners")
                .GetProperty("businessAndCariFeature")
                .GetString(),
            provider.Owner);
        // The accepted 1.6 browse declarations remain unchanged; 1.8 publishes only the separately tested native purposes.
        Assert.Equal("1.6", root.GetProperty("contractVersion").GetString());
        Assert.Equal("1.14", provider.ContractVersion);

        var route = root.GetProperty("routes")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "cari.detail");
        Assert.Equal(route.GetProperty("id").GetString(), declaration.RouteId);
        Assert.Equal(route.GetProperty("path").GetString(), declaration.RoutePath);
        Assert.Equal(route.GetProperty("screen").GetString(), declaration.ScreenId);
        Assert.Equal(route.GetProperty("capability").GetString(), declaration.CapabilityId);
        Assert.Equal("parameter-after-static", route.GetProperty("priority").GetString());
        Assert.Equal(
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            declaration.RoutePrecedence);
        Assert.Equal(
            "single-or-authorized-multi-company-read",
            route.GetProperty("context").GetString());
        Assert.Equal(
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            declaration.ContextRequirement);

        var capability = root.GetProperty("capabilities")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == declaration.CapabilityId);
        Assert.Equal(
            capability.GetProperty("permissions")
                .EnumerateArray()
                .Select(item => item.GetString()!)
                .ToArray(),
            declaration.RequiredPermissions);
        Assert.Equal(
            [ErpPermissions.CounterpartyPartiesRead],
            declaration.RequiredPermissions);
        Assert.Equal(
            "company-or-authorized-multi-company-read",
            capability.GetProperty("scope").GetString());
        Assert.Equal(
            ShellCapabilityScopeRequirement.CompanyWide,
            declaration.ScopeRequirement);
        Assert.Equal("blocked", root.GetProperty("implementationReadiness").GetString());
        Assert.Equal("no_go", root.GetProperty("productionActivation").GetString());
        Assert.True(declaration.ImplementationAvailable);
    }

    [Fact]
    public void Fns_d121_iban_controls_sit_inside_the_detail_and_need_their_own_permissions()
    {
        var provider = new CounterpartyShellCapabilityProvider();
        var declarations = provider.GetDeclarations();
        var detail = Assert.Single(declarations,
            item => item.CapabilityId == CounterpartyShellCapabilityProvider.DetailCapabilityId);
        var read = Assert.Single(declarations,
            item => item.CapabilityId == CounterpartyShellCapabilityProvider.PartyIbansReadCapabilityId);
        var manage = Assert.Single(declarations,
            item => item.CapabilityId == CounterpartyShellCapabilityProvider.PartyIbansManageCapabilityId);
        var approve = Assert.Single(declarations,
            item => item.CapabilityId == CounterpartyShellCapabilityProvider.PartyIbansApproveCapabilityId);

        Assert.Equal("1.14", provider.ContractVersion);
        foreach (var control in new[] { read, manage, approve })
        {
            Assert.Equal(CounterpartyShellCapabilityProvider.DetailCapabilityId, control.ParentCapabilityId);
            Assert.Equal(detail.RouteId, control.RouteId);
            Assert.Equal(detail.RoutePath, control.RoutePath);
            Assert.Equal(detail.ContextRequirement, control.ContextRequirement);
            Assert.Equal(detail.ScopeRequirement, control.ScopeRequirement);
        }
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartyIbansRead],
            read.RequiredPermissions);
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartyIbansRead,
            ErpPermissions.CounterpartyPartyIbansManage], manage.RequiredPermissions);
        // AG-034 (KIM-D64): deciding is its own permission; managing never implies it.
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartyIbansRead,
            ErpPermissions.CounterpartyPartyIbansApprove], approve.RequiredPermissions);
        Assert.DoesNotContain(ErpPermissions.CounterpartyPartyIbansApprove, manage.RequiredPermissions);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void Native_identity_decision_purposes_are_standalone_and_keep_both_native_companywide_permissions(bool tax)
    {
        var provider = new CounterpartyShellCapabilityProvider();
        var capability = tax ? CounterpartyShellCapabilityProvider.TaxIdentityWorkDecisionCapabilityId : CounterpartyShellCapabilityProvider.LegalNameWorkDecisionCapabilityId;
        var value = Assert.Single(provider.GetDeclarations(), item => item.CapabilityId == capability);
        Assert.True(value.ImplementationAvailable); Assert.Null(value.ParentCapabilityId);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, value.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, value.ScopeRequirement);
        Assert.Equal(tax ? CounterpartyShellCapabilityProvider.TaxIdentityWorkDecisionRoutePath : CounterpartyShellCapabilityProvider.LegalNameWorkDecisionRoutePath, value.RoutePath);
        Assert.EndsWith("/:approvalId", value.RoutePath);
        Assert.Equal([tax ? GoymenERP.Modules.Counterparty.Application.Contracts.CounterpartyTaxIdentityPermissionsV1.Approve
            : GoymenERP.Modules.Counterparty.Application.Contracts.CounterpartyLegalNamePermissionsV1.Approve,
            ErpPermissions.CounterpartyPartiesRead], value.RequiredPermissions);
        Assert.True(ErpPermissions.IsCritical(GoymenERP.Modules.Counterparty.Application.Contracts.CounterpartyTaxIdentityPermissionsV1.Approve));
    }

    [Fact]
    public void Merge_control_requires_both_existing_companywide_permissions_and_preserves_the_native_detail_route()
    {
        var provider = new CounterpartyShellCapabilityProvider();
        var declarations = provider.GetDeclarations();
        var detail = Assert.Single(declarations, x => x.CapabilityId == CounterpartyShellCapabilityProvider.DetailCapabilityId);
        var merge = Assert.Single(declarations, x => x.CapabilityId == CounterpartyShellCapabilityProvider.PartyMergeCapabilityId);
        Assert.Equal("cari.parties.merge", merge.CapabilityId); Assert.Equal(detail.CapabilityId, merge.ParentCapabilityId);
        Assert.Equal(detail.RouteId, merge.RouteId); Assert.Equal("/cari/:partyId", merge.RoutePath); Assert.Equal(detail.ScreenId, merge.ScreenId);
        Assert.Equal(detail.ContextRequirement, merge.ContextRequirement); Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, merge.ScopeRequirement);
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartiesMergeApprove], merge.RequiredPermissions);
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead], detail.RequiredPermissions); Assert.True(merge.ImplementationAvailable);
    }

    [Fact]
    public void Opening_batch_screens_separate_the_preparer_from_the_approver_and_grant_nothing()
    {
        var declarations = new CounterpartyShellCapabilityProvider().GetDeclarations();
        var prepare = Assert.Single(declarations,
            x => x.CapabilityId == CounterpartyShellCapabilityProvider.OpeningBatchPrepareCapabilityId);
        var approve = Assert.Single(declarations,
            x => x.CapabilityId == CounterpartyShellCapabilityProvider.OpeningBatchApproveCapabilityId);
        Assert.Equal(("cari.opening-batches.prepare", "/cari/acilis", "CARI-OPEN-BATCH-PREPARE"),
            (prepare.RouteId, prepare.RoutePath, prepare.ScreenId));
        Assert.Equal(("cari.opening-batches.approve", "/cari/acilis/toplu-onaylar", "CARI-OPEN-BATCH-APPROVE"),
            (approve.RouteId, approve.RoutePath, approve.ScreenId));
        foreach (var screen in new[] { prepare, approve })
        {
            Assert.Null(screen.ParentCapabilityId);
            Assert.True(screen.ImplementationAvailable);
            Assert.Equal(ShellCapabilityRoutePrecedence.Static, screen.RoutePrecedence);
            Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, screen.ContextRequirement);
            Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, screen.ScopeRequirement);
        }

        Assert.Equal([ErpPermissions.CounterpartyPartiesCreate, ErpPermissions.CounterpartyPartiesRead],
            prepare.RequiredPermissions);
        Assert.Equal([ErpPermissions.CounterpartyOpeningBatchesApprove, ErpPermissions.CounterpartyPartiesRead],
            approve.RequiredPermissions);
        Assert.DoesNotContain(ErpPermissions.CounterpartyPartiesCreate, approve.RequiredPermissions);
        Assert.False(ErpPermissions.IsCritical(ErpPermissions.CounterpartyOpeningBatchesApprove));
    }

    [Fact]
    public void Integration_code_control_sits_on_the_detail_route_and_needs_its_own_registered_permission()
    {
        var declarations = new CounterpartyShellCapabilityProvider().GetDeclarations();
        var detail = Assert.Single(declarations, x => x.CapabilityId == CounterpartyShellCapabilityProvider.DetailCapabilityId);
        var control = Assert.Single(declarations,
            x => x.CapabilityId == CounterpartyShellCapabilityProvider.IntegrationCodeUpdateCapabilityId);
        Assert.Equal("cari.accounts.integration-code.update", control.CapabilityId);
        Assert.Equal(detail.CapabilityId, control.ParentCapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId), (control.RouteId, control.RoutePath, control.ScreenId));
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, control.ScopeRequirement);
        Assert.True(control.ImplementationAvailable);
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyAccountsIntegrationCodeUpdate],
            control.RequiredPermissions);
        // KIM-D72: its own name, not the basic edit, contact or tax identity names, and not Critical.
        Assert.DoesNotContain(ErpPermissions.CounterpartyPartiesUpdateBasic, control.RequiredPermissions);
        Assert.False(ErpPermissions.IsCritical(ErpPermissions.CounterpartyAccountsIntegrationCodeUpdate));
    }

    /// <summary>KLN-D158: the list's read alone does not show the export button.</summary>
    [Fact]
    public void Export_control_sits_on_the_list_route_and_needs_its_own_permission_beside_the_read()
    {
        var declarations = new CounterpartyShellCapabilityProvider().GetDeclarations();
        var list = Assert.Single(declarations, x => x.CapabilityId == CounterpartyShellCapabilityProvider.ListCapabilityId);
        var control = Assert.Single(declarations, x => x.CapabilityId == CounterpartyShellCapabilityProvider.PartiesExportCapabilityId);
        Assert.Equal(("cari.parties.export", list.CapabilityId), (control.CapabilityId, control.ParentCapabilityId));
        Assert.Equal((list.RouteId, list.RoutePath, list.ScreenId, list.ContextRequirement),
            (control.RouteId, control.RoutePath, control.ScreenId, control.ContextRequirement));
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartiesExport], control.RequiredPermissions);
        Assert.Equal([ErpPermissions.CounterpartyPartiesRead], list.RequiredPermissions);
        Assert.False(ErpPermissions.IsCritical(ErpPermissions.CounterpartyPartiesExport));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            "Göymen ERP repository root was not found.");
    }
}
