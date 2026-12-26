using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Shell;

public sealed class CounterpartyShellCapabilityProvider : IShellCapabilityProvider
{
    public const string OwnerId = "CHATGPT-BUSINESS/CARI";
    /// <summary>1.12 (AG-034; KIM-D64): adds the IBAN request decision control (cari.party-ibans.approve). 1.13 (KLN-D158): the
    /// C-01 list export control (cari.parties.export).
    /// 1.14 (KIM-D63): the closed draft activation control (cari.parties.activate).</summary>
    public const string OwnerContractVersion = "1.14";
    public const string ListCapabilityId = "cari.parties.list";
    public const string ListRouteId = "cari.list";
    public const string ListRoutePath = "/cari";
    public const string ListScreenId = "C-01";
    public const string CreateCapabilityId = "cari.parties.create";
    public const string CreateRouteId = "cari.create";
    public const string CreateRoutePath = "/cari/yeni";
    public const string CreateScreenId = "C-02";
    public const string LinkCapabilityId = "cari.accounts.link";
    public const string LinkRouteId = "cari.company-link";
    public const string LinkRoutePath = "/cari/sirkete-bagla";
    public const string LinkScreenId = "CARI-LINK-WORKSPACE-001";
    public const string DetailCapabilityId = "cari.parties.detail";
    public const string DetailRouteId = "cari.detail";
    public const string DetailRoutePath = "/cari/:partyId";
    public const string DetailScreenId = "C-03";

    /// <summary>
    /// FNS-D121 (Counterparty 1.6): controls inside the C-03 detail. <c>cari.party-ibans.read</c> shows the IBAN list panel,
    /// <c>cari.party-ibans.manage</c> its add/deactivate buttons. A declaration grants nothing; the API re-checks each
    /// permission per request.
    /// </summary>
    public const string PartyMergeCapabilityId = "cari.parties.merge";
    public const string PartyIbansReadCapabilityId = "cari.party-ibans.read";
    public const string PartyIbansManageCapabilityId = "cari.party-ibans.manage";

    /// <summary>
    /// KIM-D64 / CARI-DEC-004 (AG-034, Counterparty 1.12): the approve/reject buttons of another person's pending IBAN
    /// request. Grants nothing; the API re-checks the approve permission and refuses the requester's own request.
    /// </summary>
    public const string PartyIbansApproveCapabilityId = "cari.party-ibans.approve";

    public const string TaxIdentityWorkDecisionCapabilityId = "cari.tax-identity-change.work-decision";
    public const string LegalNameWorkDecisionCapabilityId = "cari.legal-name-change.work-decision";
    public const string TaxIdentityWorkDecisionRoutePath = "/onaylarim/counterparty.tax-identity-change.v1/:approvalId";
    public const string LegalNameWorkDecisionRoutePath = "/onaylarim/counterparty.legal-name-change.v1/:approvalId";

    /// <summary>
    /// W5-MIGRASYON/CUTOVER P2-c (Counterparty 1.10): the Cari opening file. The preparer's screen needs
    /// <c>counterparty.parties.create</c>; the approver's queue needs <c>counterparty.opening-batches.approve</c> (registered,
    /// held by nobody until a human grants it), so maker and checker are separate screens. Both also need
    /// <c>counterparty.parties.read</c>. A declaration grants nothing; the API re-checks each permission per request.
    /// </summary>
    public const string OpeningBatchPrepareCapabilityId = "cari.opening-batches.prepare";
    public const string OpeningBatchPrepareRouteId = "cari.opening-batches.prepare";
    public const string OpeningBatchPrepareRoutePath = "/cari/acilis";
    public const string OpeningBatchPrepareScreenId = "CARI-OPEN-BATCH-PREPARE";
    public const string OpeningBatchApproveCapabilityId = "cari.opening-batches.approve";
    public const string OpeningBatchApproveRouteId = "cari.opening-batches.approve";
    public const string OpeningBatchApproveRoutePath = "/cari/acilis/toplu-onaylar";
    public const string OpeningBatchApproveScreenId = "CARI-OPEN-BATCH-APPROVE";

    /// <summary>
    /// KIM-D72 (Counterparty 1.11): a control inside the C-03 detail. <c>cari.accounts.integration-code.update</c> shows
    /// the edit form of the accounting program (Mikro) Cari code on the active company's account; it needs
    /// <c>counterparty.accounts.integration-code.update</c> (registered, held by nobody until a human grants it) and
    /// <c>counterparty.parties.read</c>. A declaration grants nothing; the API re-checks each permission per request.
    /// </summary>
    public const string IntegrationCodeUpdateCapabilityId = "cari.accounts.integration-code.update";

    /// <summary>
    /// KLN-D158 (Counterparty 1.13): a control inside the C-01 list. <c>cari.parties.export</c> shows the Excel button; it needs
    /// <c>counterparty.parties.export</c> (registered, held by nobody until a human grants it) and
    /// <c>counterparty.parties.read</c>. A declaration grants nothing; the API re-checks both permissions per request.
    /// </summary>
    public const string PartiesExportCapabilityId = "cari.parties.export";

    /// <summary>
    /// KIM-D63 (1.14): the draft activation control of the card, behind the closed counterparty.parties.activate (registered,
    /// held by nobody until a human grants it) and counterparty.parties.read.
    /// </summary>
    public const string DraftActivateCapabilityId = "cari.parties.activate";

    public string Owner => OwnerId;

    public string ContractVersion => OwnerContractVersion;

    public IReadOnlyCollection<ShellCapabilityDeclaration> GetDeclarations()
    {
        var detail = new ShellCapabilityDeclaration(
            DetailCapabilityId,
            DetailRouteId,
            DetailRoutePath,
            DetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.CounterpartyPartiesRead],
            ImplementationAvailable: true);
        var list = new ShellCapabilityDeclaration(
            ListCapabilityId,
            ListRouteId,
            ListRoutePath,
            ListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.CounterpartyPartiesRead],
            ImplementationAvailable: true);
        return
        [
            list,
            list with
            {
                CapabilityId = PartiesExportCapabilityId,
                ParentCapabilityId = ListCapabilityId,
                RequiredPermissions = [ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartiesExport],
            },
            new ShellCapabilityDeclaration(
                CreateCapabilityId,
                CreateRouteId,
                CreateRoutePath,
                CreateScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [ErpPermissions.CounterpartyPartiesCreate],
                ImplementationAvailable: true),
            new ShellCapabilityDeclaration(
                LinkCapabilityId,
                LinkRouteId,
                LinkRoutePath,
                LinkScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [
                    ErpPermissions.CounterpartyAccountsCreate,
                    ErpPermissions.CounterpartyPartiesRead,
                ],
                ImplementationAvailable: false),
            new ShellCapabilityDeclaration(TaxIdentityWorkDecisionCapabilityId, "cari.tax-identity-change.work-decision",
                TaxIdentityWorkDecisionRoutePath, "CARI-TAXIDENTITY-WORK-DECISION-001",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [CounterpartyTaxIdentityPermissionsV1.Approve, ErpPermissions.CounterpartyPartiesRead], ImplementationAvailable: true),
            new ShellCapabilityDeclaration(LegalNameWorkDecisionCapabilityId, "cari.legal-name-change.work-decision",
                LegalNameWorkDecisionRoutePath, "CARI-LEGALNAME-WORK-DECISION-001",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [CounterpartyLegalNamePermissionsV1.Approve, ErpPermissions.CounterpartyPartiesRead], ImplementationAvailable: true),
            new ShellCapabilityDeclaration(OpeningBatchPrepareCapabilityId, OpeningBatchPrepareRouteId,
                OpeningBatchPrepareRoutePath, OpeningBatchPrepareScreenId, ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany, ShellCapabilityScopeRequirement.CompanyWide,
                [ErpPermissions.CounterpartyPartiesCreate, ErpPermissions.CounterpartyPartiesRead], ImplementationAvailable: true),
            new ShellCapabilityDeclaration(OpeningBatchApproveCapabilityId, OpeningBatchApproveRouteId,
                OpeningBatchApproveRoutePath, OpeningBatchApproveScreenId, ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany, ShellCapabilityScopeRequirement.CompanyWide,
                [ErpPermissions.CounterpartyOpeningBatchesApprove, ErpPermissions.CounterpartyPartiesRead],
                ImplementationAvailable: true),
            detail,
            detail with
            {
                CapabilityId = PartyMergeCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartiesMergeApprove],
            },
            detail with
            {
                CapabilityId = PartyIbansReadCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartyIbansRead],
            },
            detail with
            {
                CapabilityId = IntegrationCodeUpdateCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions =
                [
                    ErpPermissions.CounterpartyPartiesRead,
                    ErpPermissions.CounterpartyAccountsIntegrationCodeUpdate,
                ],
            },
            detail with
            {
                CapabilityId = DraftActivateCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.CounterpartyPartiesRead, ErpPermissions.CounterpartyPartiesActivate],
            },
            detail with
            {
                CapabilityId = PartyIbansManageCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions =
                [
                    ErpPermissions.CounterpartyPartiesRead,
                    ErpPermissions.CounterpartyPartyIbansRead,
                    ErpPermissions.CounterpartyPartyIbansManage,
                ],
            },
            detail with
            {
                CapabilityId = PartyIbansApproveCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions =
                [
                    ErpPermissions.CounterpartyPartiesRead,
                    ErpPermissions.CounterpartyPartyIbansRead,
                    ErpPermissions.CounterpartyPartyIbansApprove,
                ],
            },
        ];
    }
}
