using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Modules.Accounting.Infrastructure.Shell;

/// <summary>
/// ACC-V0: Accounting's screens in the shell (UI catalog / Master §27): M-07 Dönem (the periods), M-04
/// Muhasebe Fişleri (the journals, read-only), M-06 Mizan and M-01 Muhasebe Kontrol Merkezi
/// (the posting queues, read-only). The ids and Turkish paths follow the Cari / Finance convention.
/// <para>
/// <b>Screen ids:</b> one per route. The catalog ids name the lists; the other routes carry technical
/// suffixes of the same screen (the Finance precedent): M-07-NEW, M-04-DETAIL. The approval and the close
/// are controls of the M-07 list and keep its screen.
/// </para>
/// <para>
/// <b>Published (ACC-V0c/ACC-V1):</b> the period list and its propose screen, the approve and close controls, the
/// M-04 journal list, the M-01 queues, and — ACC-V1 reversal slice — the M-04 journal DETAIL and M-06 Mizan, whose
/// real read routes (`GET /accounting/journals/{id}`, `GET /accounting/trial-balance`) and screens exist. Their
/// browser walk is the acc01 reversal case (ACC01-09), which needs the synthetic posted-journal fixture; the flip is
/// merge-gated on that hosted acceptance.
/// <b>Staged:</b> the reversal PROPOSE control of the journal detail (the POST exists; not yet browser-walked) and the
/// reversal APPROVAL route, which has no reopen read (`GET /accounting/journal-reversal-proposals/{id}`) yet; and
/// (FIN-S16) the M-05 Hesap Planı route over `GET /accounting/account-plan`, until a browser walk accepts it.
/// The staged-then-flip order is the FIN-UI-1c / MFG-UI-F pattern (card FIN-UI-1 §6). The approval
/// and the close are controls of the period list (<c>ParentCapabilityId</c>), not routes, and keep the
/// list's route, context and scope. A declaration grants nothing: each route's service measures its own
/// narrow permission afresh (persona rule: every read is its own name).
/// </para>
/// <para>
/// The host registers this provider together with its shell authority (the central writer's); this
/// module does not.
/// </para>
/// </summary>
public sealed class AccountingShellCapabilityProvider : IShellCapabilityProvider
{
    public const string OwnerId = "ACCOUNTING";

    /// <summary>
    /// 1.3 (ACC-V1 reversal UI, phase 1; #478 review 5327037504): the declaration set changed — the journal detail and
    /// M-06 are published, and the staged reversal propose control and approval route are declared — so the contract
    /// version moves with it (the host registry's revision rows are re-derived centrally).
    /// <para>
    /// 1.4 (FIN-S16, M-05 Hesap Planı): the declaration set changed again — the staged account plan route under its
    /// own narrow read name (<see cref="AccountPlanPermissionNamesV1.Read"/>) is declared.
    /// </para>
    /// <para>
    /// 1.11 (ROL-D12, K3-B finding 2): the period reopening approval is its own control on the period list under
    /// <see cref="AccountingPermissionManifestV1.PeriodsReopen"/>, apart from the opening approval control.
    /// </para>
    /// <para>1.12 (WP8): a standalone normal journal approval-purpose route, without general draft read access.</para>
    /// <para>1.13 (WP8): standalone period opening and reopening purpose routes under their native approval permissions.</para>
    /// <para>1.14 (WP8): the native journal reversal approval gains its paired standalone Work purpose route.</para>
    /// <para>1.15/1.16 (WP8): standalone catalog and account mapping decisions use their existing activation permissions.</para>
    /// <para>1.17 (WP8): a standalone manufacturing cost difference decision uses the existing journal approval permission.</para>
    /// <para>1.18 (WP8): invoice line COGS corrections use their existing approval permission on a standalone Work route.</para>
    /// <para>1.21 (WP8): source voucher approval has a standalone Work route with the existing normal journal approval permission.</para>
    /// <para>1.20 (WP8): inventory cost cancellation approval has its standalone Work route with the existing reversal approval permission.</para>
    /// <para>1.19 (WP8): both inventory cost approvals have standalone Work routes with their existing native permissions.</para>
    /// <para>
    /// 1.24 (S9a/S9b/S26b UX contract): the Finance rejection list route (<c>/muhasebe/finans-retleri</c>, existing
    /// <c>accounting.journals.read</c>) with its S9a-2 reversal proposal control (existing
    /// <c>accounting.journal.reverse.propose</c>, the command's own name), and the General Manager's read-only list route
    /// (existing <c>accounting.journal.gm-approve</c>, the decision's own name; a menu route, no Onaylarım inbox kind). No new
    /// permission name, no grant.
    /// </para>
    /// </summary>
    // 1.23: staged narrow classification route; no broad queue read or automatic grant.
    // 1.25 (İP-08 / M2): the staged reconciliation route under its own read name, with its manage and approve controls.
    // 1.26: the reconciliation and posting-mapping routes and their controls are open; no new name and no grant.
    public const string OwnerContractVersion = "1.26";

    public const string ReconciliationScreenId = "M-RECONCILIATION";
    public const string ReconciliationCapabilityId = "accounting.subledger-reconciliation";
    public const string ReconciliationRouteId = "accounting.subledger-reconciliation";
    public const string ReconciliationRoutePath = "/muhasebe/mutabakat";
    public const string ReconciliationManageCapabilityId = "accounting.subledger-reconciliation.manage";
    public const string ReconciliationApproveCapabilityId = "accounting.subledger-reconciliation.approve";

    public const string InvoicedShipmentPrepareCapabilityId = "accounting.invoiced-shipment-costs.prepare";
    public const string InvoicedShipmentPrepareRoutePath = "/muhasebe/sevk-smm-hazirla";
    public const string InvoicedShipmentApproveCapabilityId = "accounting.invoiced-shipment-costs.approve";
    public const string InvoicedShipmentApproveRoutePath = "/muhasebe/sevk-smm-onay";
    public const string InvoicedShipmentReverseCapabilityId = "accounting.invoiced-shipment-costs.reverse";
    public const string InvoicedShipmentReverseRoutePath = "/muhasebe/sevk-smm-ters-kayit";
    public const string InvoicedShipmentReverseApproveCapabilityId = "accounting.invoiced-shipment-costs.reverse-approve";
    public const string InvoicedShipmentReverseApproveRoutePath = "/muhasebe/sevk-smm-ters-kayit-onay";
    public const string PurchaseCostPrepareCapabilityId = "accounting.purchase-cost-differences.prepare";
    public const string PurchaseCostPrepareRoutePath = "/muhasebe/alis-maliyet-farki-hazirla";
    public const string PurchaseCostApproveCapabilityId = "accounting.purchase-cost-differences.approve";
    public const string PurchaseCostApproveRoutePath = "/muhasebe/alis-maliyet-farki-onay";

    public const string PostingMappingsReadCapabilityId = "accounting.posting-mappings.read";
    public const string PostingMappingsPrepareCapabilityId = "accounting.posting-mappings.prepare";
    public const string PostingMappingsActivateCapabilityId = "accounting.posting-mappings.activate";
    public const string PostingMappingsRoutePath = "/muhasebe/hesap-eslemeleri";
    public const string SourceVouchersCapabilityId = "accounting.source-vouchers.list";
    public const string SourceVouchersApproveCapabilityId = "accounting.source-vouchers.approve";
    public const string SourceVouchersRoutePath = "/muhasebe/kaynak-fisler";

    public const string InvoiceLineCogsPrepareCapabilityId = "accounting.invoice-line-cogs.prepare";
    public const string InvoiceLineCogsApproveCapabilityId = "accounting.invoice-line-cogs.approve";
    public const string InvoiceLineCogsPrepareRoutePath = "/muhasebe/fatura-satiri-smm";
    public const string InvoiceLineCogsApproveRoutePath = "/muhasebe/fatura-satiri-smm-onay";

    public const string CostDifferencePrepareCapabilityId = "accounting.manufacturing-cost-differences.prepare";
    public const string CostDifferenceApproveCapabilityId = "accounting.manufacturing-cost-differences.approve";
    public const string CostDifferencePrepareRoutePath = "/muhasebe/uretim-maliyet-farklari";
    public const string CostDifferenceApproveRoutePath = "/muhasebe/uretim-maliyet-farki-onay";

    public const string PeriodListScreenId = "M-07";
    public const string PeriodProposeScreenId = "M-07-NEW";
    public const string JournalListScreenId = "M-04";
    public const string JournalDetailScreenId = "M-04-DETAIL";
    public const string PostingQueuesScreenId = "M-01";
    public const string TrialBalanceScreenId = "M-06";
    public const string AccountPlanScreenId = "M-05";

    public const string PeriodListCapabilityId = "accounting.periods.list";
    public const string PeriodListRouteId = "accounting.periods";
    public const string PeriodListRoutePath = "/muhasebe/donemler";
    public const string PeriodProposeCapabilityId = "accounting.periods.propose";
    public const string PeriodProposeRouteId = "accounting.periods.new";
    public const string PeriodProposeRoutePath = "/muhasebe/donemler/yeni";
    public const string PeriodApproveCapabilityId = "accounting.periods.approve";
    public const string PeriodCloseCapabilityId = "accounting.periods.close";
    public const string PeriodReopenCapabilityId = "accounting.periods.reopen";

    public const string JournalListCapabilityId = "accounting.journals.list";
    public const string JournalListRouteId = "accounting.journals";
    public const string JournalListRoutePath = "/muhasebe/fisler";
    public const string JournalDetailCapabilityId = "accounting.journals.detail";
    public const string JournalDetailRouteId = "accounting.journals.detail";
    public const string JournalDetailRoutePath = "/muhasebe/fisler/:journalId";

    public const string FiscalClassificationRoutePath = "/muhasebe/mali-siniflandirma";
    public const string FiscalClassificationManageCapabilityId = "accounting.fiscal-classifications.manage";
    public const string PostingQueuesCapabilityId = "accounting.posting-queues";
    public const string PostingQueuesRouteId = "accounting.posting-queues";
    public const string PostingQueuesRoutePath = "/muhasebe/kontrol";

    public const string TrialBalanceCapabilityId = "accounting.trial-balance";
    public const string TrialBalanceRouteId = "accounting.trial-balance";
    public const string TrialBalanceRoutePath = "/muhasebe/mizan";

    public const string AccountPlanCapabilityId = "accounting.account-plan";
    public const string AccountPlanRouteId = "accounting.account-plan";
    public const string AccountPlanRoutePath = "/muhasebe/hesap-plani";

    public const string NormalDraftCreateScreenId = "M-04-NEW";
    public const string NormalDraftDetailScreenId = "M-04-DRAFT";
    public const string NormalDraftApproveScreenId = "M-04-APPROVE";
    public const string NormalDraftCreateCapabilityId = "accounting.normal-journal-drafts.create";
    public const string NormalDraftCreateRouteId = "accounting.normal-journal-drafts.new";
    public const string NormalDraftCreateRoutePath = "/muhasebe/normal-fisler/yeni";
    public const string NormalDraftDetailCapabilityId = "accounting.normal-journal-drafts.detail";
    public const string NormalDraftDetailRouteId = "accounting.normal-journal-drafts.detail";
    public const string NormalDraftDetailRoutePath = "/muhasebe/normal-fisler/:draftId";
    public const string NormalDraftApproveCapabilityId = "accounting.normal-journal-drafts.approve";
    public const string NormalDraftApproveRouteId = "accounting.normal-journal-drafts.approve";
    public const string NormalDraftApproveRoutePath = "/muhasebe/normal-fis-onay/:draftId";
    public const string SourceVoucherWorkDecisionCapabilityId = "accounting.source-voucher.work-decision";
    public const string SourceVoucherWorkDecisionRouteId = "accounting-source-voucher-work-decision";
    public const string SourceVoucherWorkDecisionRoutePath = "/onaylarim/accounting.source-voucher.v1/:approvalId";
    public const string SourceVoucherWorkDecisionScreenId = "M-SOURCE-VOUCHER-WORK-DECISION";
    public const string InventoryCostCancellationWorkDecisionCapabilityId = "accounting.inventory-cost-cancellation.work-decision";
    public const string InventoryCostCancellationWorkDecisionRouteId = "accounting-inventory-cost-cancellation-work-decision";
    public const string InventoryCostCancellationWorkDecisionRoutePath = "/onaylarim/accounting.inventory-cost-cancellation.v1/:approvalId";
    public const string InventoryCostCancellationWorkDecisionScreenId = "M-INVENTORY-COST-CANCELLATION-WORK-DECISION";
    public const string InvoicedShipmentCostWorkDecisionCapabilityId = "accounting.invoiced-shipment-cost.work-decision";
    public const string InvoicedShipmentCostWorkDecisionRouteId = "accounting-invoiced-shipment-cost-work-decision";
    public const string InvoicedShipmentCostWorkDecisionRoutePath = "/onaylarim/accounting.invoiced-shipment-cost.v1/:approvalId";
    public const string InvoicedShipmentCostWorkDecisionScreenId = "M-INVOICED-SHIPMENT-COST-WORK-DECISION";
    public const string PurchaseCostDifferenceWorkDecisionCapabilityId = "accounting.purchase-cost-difference.work-decision";
    public const string PurchaseCostDifferenceWorkDecisionRouteId = "accounting-purchase-cost-difference-work-decision";
    public const string PurchaseCostDifferenceWorkDecisionRoutePath = "/onaylarim/accounting.purchase-cost-difference.v1/:approvalId";
    public const string PurchaseCostDifferenceWorkDecisionScreenId = "M-PURCHASE-COST-DIFFERENCE-WORK-DECISION";
    public const string NormalDraftWorkDecisionCapabilityId = "accounting.normal-journal-draft.work-decision";
    public const string ManufacturingCostDifferenceWorkDecisionCapabilityId = "accounting.manufacturing-cost-difference.work-decision";
    public const string InvoiceLineCogsCorrectionWorkDecisionCapabilityId = "accounting.invoice-line-cogs-correction.work-decision";
    public const string ManufacturingCostDifferenceWorkDecisionRouteId = "accounting-manufacturing-cost-difference-work-decision";
    public const string InvoiceLineCogsCorrectionWorkDecisionRouteId = "accounting-invoice-line-cogs-correction-work-decision";
    public const string ManufacturingCostDifferenceWorkDecisionRoutePath = "/onaylarim/accounting.manufacturing-cost-difference.v1/:approvalId";
    public const string InvoiceLineCogsCorrectionWorkDecisionRoutePath = "/onaylarim/accounting.invoice-line-cogs-correction.v1/:approvalId";
    public const string ManufacturingCostDifferenceWorkDecisionScreenId = "M-MANUFACTURING-COST-DIFFERENCE-WORK-DECISION";
    public const string InvoiceLineCogsCorrectionWorkDecisionScreenId = "M-INVOICE-LINE-COGS-CORRECTION-WORK-DECISION";
    public const string PostingMappingWorkDecisionCapabilityId = "accounting.posting-mapping.work-decision";
    public const string PostingMappingWorkDecisionRouteId = "accounting-posting-mapping-work-decision";
    public const string PostingMappingWorkDecisionRoutePath = "/onaylarim/accounting.posting-mapping.v1/:approvalId";
    public const string PostingMappingWorkDecisionScreenId = "M-POSTING-MAPPING-WORK-DECISION";
    public const string ApprovedSourceCatalogWorkDecisionCapabilityId = "accounting.approved-source-catalog.work-decision";
    public const string ApprovedSourceCatalogWorkDecisionRouteId = "accounting-approved-source-catalog-work-decision";
    public const string ApprovedSourceCatalogWorkDecisionRoutePath = "/onaylarim/accounting.approved-source-catalog.v1/:approvalId";
    public const string ApprovedSourceCatalogWorkDecisionScreenId = "M-APPROVED-SOURCE-CATALOG-WORK-DECISION";
    public const string NormalDraftWorkDecisionRouteId = "accounting-normal-journal-draft-work-decision";
    public const string NormalDraftWorkDecisionRoutePath = "/onaylarim/accounting.normal-journal-draft.v1/:approvalId";
    public const string NormalDraftWorkDecisionScreenId = "M-NORMAL-JOURNAL-DRAFT-WORK-DECISION";

    public const string PeriodOpeningWorkDecisionCapabilityId = "accounting.period-opening.work-decision";
    public const string PeriodOpeningWorkDecisionRouteId = "accounting-period-opening-work-decision";
    public const string PeriodOpeningWorkDecisionRoutePath = "/onaylarim/accounting.period-opening.v1/:approvalId";
    public const string PeriodOpeningWorkDecisionScreenId = "M-PERIOD-OPENING-WORK-DECISION";
    public const string PeriodReopeningWorkDecisionCapabilityId = "accounting.period-reopening.work-decision";
    public const string PeriodReopeningWorkDecisionRouteId = "accounting-period-reopening-work-decision";
    public const string PeriodReopeningWorkDecisionRoutePath = "/onaylarim/accounting.period-reopening.v1/:approvalId";
    public const string PeriodReopeningWorkDecisionScreenId = "M-PERIOD-REOPENING-WORK-DECISION";

    // ACC-V1 journal reversal (#66/5827281417): propose and approve are two actions of two people.
    public const string JournalReversalWorkDecisionCapabilityId = "accounting.journal-reversal.work-decision";
    public const string JournalReversalWorkDecisionRouteId = "accounting-journal-reversal-work-decision";
    public const string JournalReversalWorkDecisionRoutePath = "/onaylarim/accounting.journal-reversal.v1/:approvalId";
    public const string JournalReversalWorkDecisionScreenId = "M-JOURNAL-REVERSAL-WORK-DECISION";
    public const string JournalReversalApproveScreenId = "M-04-REVERSAL-APPROVE";
    public const string JournalReversalProposeCapabilityId = "accounting.journal-reversals.propose";
    public const string JournalReversalApproveCapabilityId = "accounting.journal-reversals.approve";
    public const string JournalReversalApproveRouteId = "accounting.journal-reversals.approve";
    public const string JournalReversalApproveRoutePath = "/muhasebe/ters-kayit-onay/:proposalId";

    // S9a/S9b/S26b: the Finance rejections an accountant works on, and the General Manager's waiting list (menu, not inbox).
    public const string FinanceRejectionsScreenId = "M-04-FINANCE-REJECTIONS";
    public const string FinanceRejectionsCapabilityId = "accounting.finance-rejections.list";
    public const string FinanceRejectionsRouteId = "accounting.finance-rejections";
    public const string FinanceRejectionsRoutePath = "/muhasebe/finans-retleri";
    public const string FinanceRejectionReversalProposeCapabilityId = "accounting.finance-rejections.propose-reversal";
    public const string GeneralManagerReversalsScreenId = "M-04-REVERSAL-GM";
    public const string GeneralManagerReversalsCapabilityId = "accounting.journal-reversals.general-manager";
    public const string GeneralManagerReversalsRouteId = "accounting.journal-reversals.general-manager";
    public const string GeneralManagerReversalsRoutePath = "/muhasebe/genel-mudur-ters-kayit-onaylari";

    public string Owner => OwnerId;

    public string ContractVersion => OwnerContractVersion;

    public IReadOnlyCollection<ShellCapabilityDeclaration> GetDeclarations()
    {
        var periods = Declaration(PeriodListCapabilityId, PeriodListRouteId, PeriodListRoutePath, PeriodListScreenId,
            ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.PeriodsRead], available: true);
        var journalDetail = Declaration(JournalDetailCapabilityId, JournalDetailRouteId, JournalDetailRoutePath,
            JournalDetailScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            [AccountingPermissionManifestV1.JournalsRead], available: true);
        // The actual owner is composed; financial browser acceptance remains a separate staged gate.
        var sourceVouchers = Declaration(SourceVouchersCapabilityId, SourceVouchersCapabilityId, SourceVouchersRoutePath,
            "M-04-SOURCE", ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead], available: false);
        // S9a/S9b: the list reads under the journal read name; the S9a-2 proposal is its control under the command's own
        // name (POST /accounting/finance-rejections/{eventId}/reversal-proposals), so the button shows only to a caller the
        // server would let through. Source publication does not replace the train's real SQL/browser/CI/K3 acceptance.
        var financeRejections = Declaration(FinanceRejectionsCapabilityId, FinanceRejectionsRouteId, FinanceRejectionsRoutePath,
            FinanceRejectionsScreenId, ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead], available: true);
        // İP-08 / M2: the reconciliation screen and its control-account management. Open since 1.26;
        // the three names are registered, granted to nobody (FNS-D140 maker-checker stays in the service).
        var reconciliation = Declaration(ReconciliationCapabilityId, ReconciliationRouteId, ReconciliationRoutePath,
            ReconciliationScreenId, ShellCapabilityRoutePrecedence.Static,
            [AccountingSubledgerReconciliationPermissionNamesV1.Read], available: true);
        var mappings = Declaration(PostingMappingsReadCapabilityId, PostingMappingsReadCapabilityId, PostingMappingsRoutePath,
            "M-05-COGS-MAPPING", ShellCapabilityRoutePrecedence.Static, [AccountingPostingAccountMappingPermissionNamesV1.Read], available: true);
        return
        [
            Declaration(InvoicedShipmentPrepareCapabilityId, InvoicedShipmentPrepareCapabilityId, InvoicedShipmentPrepareRoutePath,
                "M-04-INVOICEDSHIPMENTPREPARE", ShellCapabilityRoutePrecedence.Static, [NormalJournalPermissionNamesV1.DraftCreate], available: false),
            Declaration(InvoicedShipmentApproveCapabilityId, InvoicedShipmentApproveCapabilityId, InvoicedShipmentApproveRoutePath,
                "M-04-INVOICEDSHIPMENTAPPROVE", ShellCapabilityRoutePrecedence.Static, [NormalJournalPermissionNamesV1.DraftApprove], available: false),
            Declaration(InvoicedShipmentReverseCapabilityId, InvoicedShipmentReverseCapabilityId, InvoicedShipmentReverseRoutePath,
                "M-04-INVOICEDSHIPMENTREVERSE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Propose], available: false),
            Declaration(InvoicedShipmentReverseApproveCapabilityId, InvoicedShipmentReverseApproveCapabilityId, InvoicedShipmentReverseApproveRoutePath,
                "M-04-INVOICEDSHIPMENTREVERSEAPPROVE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Approve], available: false),
            Declaration(PurchaseCostPrepareCapabilityId, PurchaseCostPrepareCapabilityId, PurchaseCostPrepareRoutePath,
                "M-04-PURCHASECOSTPREPARE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Propose], available: false),
            Declaration(PurchaseCostApproveCapabilityId, PurchaseCostApproveCapabilityId, PurchaseCostApproveRoutePath,
                "M-04-PURCHASECOSTAPPROVE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Approve], available: false),
            mappings,
            mappings with { CapabilityId = PostingMappingsPrepareCapabilityId, ParentCapabilityId = PostingMappingsReadCapabilityId,
                RequiredPermissions = [AccountingPostingAccountMappingPermissionNamesV1.Read, AccountingPostingAccountMappingPermissionNamesV1.Prepare] },
            mappings with { CapabilityId = PostingMappingsActivateCapabilityId, ParentCapabilityId = PostingMappingsReadCapabilityId,
                RequiredPermissions = [AccountingPostingAccountMappingPermissionNamesV1.Read, AccountingPostingAccountMappingPermissionNamesV1.Activate] },
            financeRejections,
            financeRejections with
            {
                CapabilityId = FinanceRejectionReversalProposeCapabilityId,
                ParentCapabilityId = FinanceRejectionsCapabilityId,
                RequiredPermissions = [AccountingPermissionManifestV1.JournalsRead, AccountingJournalReversalPermissionNamesV1.Propose],
            },
            // S26b (FNS-D238): the read-only list of reversals waiting for the General Manager under the decision's own name
            // (GET /accounting/journal-reversal-proposals/awaiting-general-manager); the approve/reject commands use the same
            // name, so they need no separate control. A menu route; there is no Onaylarım inbox kind for it.
            Declaration(GeneralManagerReversalsCapabilityId, GeneralManagerReversalsRouteId, GeneralManagerReversalsRoutePath,
                GeneralManagerReversalsScreenId, ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove], available: true),
            reconciliation,
            reconciliation with { CapabilityId = ReconciliationManageCapabilityId, ParentCapabilityId = ReconciliationCapabilityId,
                RequiredPermissions = [AccountingSubledgerReconciliationPermissionNamesV1.Read, AccountingSubledgerReconciliationPermissionNamesV1.Manage] },
            reconciliation with { CapabilityId = ReconciliationApproveCapabilityId, ParentCapabilityId = ReconciliationCapabilityId,
                RequiredPermissions = [AccountingSubledgerReconciliationPermissionNamesV1.Read, AccountingSubledgerReconciliationPermissionNamesV1.Approve] },
            sourceVouchers,
            sourceVouchers with { CapabilityId = SourceVouchersApproveCapabilityId, ParentCapabilityId = SourceVouchersCapabilityId,
                RequiredPermissions = [AccountingPermissionManifestV1.JournalsRead, NormalJournalPermissionNamesV1.DraftApprove] },
            periods,
            Declaration(PeriodProposeCapabilityId, PeriodProposeRouteId, PeriodProposeRoutePath, PeriodProposeScreenId,
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.PeriodsPropose], available: true),
            // Ö4: the approval is a control on the list — the list's route, context and scope, plus the approve name.
            periods with
            {
                CapabilityId = PeriodApproveCapabilityId,
                ParentCapabilityId = PeriodListCapabilityId,
                RequiredPermissions = [AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsApprove],
            },
            // Ö5: the close is a control on the list too.
            periods with
            {
                CapabilityId = PeriodCloseCapabilityId,
                ParentCapabilityId = PeriodListCapabilityId,
                RequiredPermissions = [AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsClose],
            },
            // ROL-D12: approving a period reopening is its own control and permission (General Manager; grant is a human gate).
            periods with
            {
                CapabilityId = PeriodReopenCapabilityId,
                ParentCapabilityId = PeriodListCapabilityId,
                RequiredPermissions = [AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsReopen],
            },
            Declaration(JournalListCapabilityId, JournalListRouteId, JournalListRoutePath, JournalListScreenId,
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead], available: true),
            // ACC-V1 reversal slice: the detail flips with the slice that first produces a journal (the acc01
            // synthetic posted-journal fixture, ACC01-09). Its real read route exists.
            journalDetail,
            // The reversal proposal is a CONTROL of the detail: its route, screen and scope, plus the propose name.
            // Staged until acc01 walks it.
            journalDetail with
            {
                CapabilityId = JournalReversalProposeCapabilityId,
                ParentCapabilityId = JournalDetailCapabilityId,
                RequiredPermissions =
                [
                    AccountingPermissionManifestV1.JournalsRead, AccountingJournalReversalPermissionNamesV1.Propose,
                ],
                ImplementationAvailable = false,
            },
            // Staged: the approval screen reopens a proposal by id, and the owner read it stands on
            // (GET /accounting/journal-reversal-proposals/{id}) does not exist yet.
            Declaration(JournalReversalApproveCapabilityId, JournalReversalApproveRouteId, JournalReversalApproveRoutePath,
                JournalReversalApproveScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: false),
            Declaration(NormalDraftCreateCapabilityId, NormalDraftCreateRouteId, NormalDraftCreateRoutePath,
                NormalDraftCreateScreenId, ShellCapabilityRoutePrecedence.Static,
                [NormalJournalPermissionNamesV1.DraftCreate], available: true),
            Declaration(NormalDraftDetailCapabilityId, NormalDraftDetailRouteId, NormalDraftDetailRoutePath,
                NormalDraftDetailScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [NormalJournalPermissionNamesV1.DraftCreate], available: true),
            Declaration(NormalDraftApproveCapabilityId, NormalDraftApproveRouteId, NormalDraftApproveRoutePath,
                NormalDraftApproveScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [NormalJournalPermissionNamesV1.DraftApprove], available: true),
            // WP8's standalone purpose view reuses the native approval permission, not its general list/read surface.
            // Source publication does not replace the train's real SQL/browser/CI/K3 acceptance.
            Declaration(NormalDraftWorkDecisionCapabilityId, NormalDraftWorkDecisionRouteId, NormalDraftWorkDecisionRoutePath,
                NormalDraftWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [NormalJournalPermissionNamesV1.DraftApprove], available: true),
            Declaration(ManufacturingCostDifferenceWorkDecisionCapabilityId, ManufacturingCostDifferenceWorkDecisionRouteId, ManufacturingCostDifferenceWorkDecisionRoutePath,
                ManufacturingCostDifferenceWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: true),
            Declaration(SourceVoucherWorkDecisionCapabilityId, SourceVoucherWorkDecisionRouteId, SourceVoucherWorkDecisionRoutePath,
                SourceVoucherWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [NormalJournalPermissionNamesV1.DraftApprove], available: true),
            Declaration(InventoryCostCancellationWorkDecisionCapabilityId, InventoryCostCancellationWorkDecisionRouteId, InventoryCostCancellationWorkDecisionRoutePath,
                InventoryCostCancellationWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: true),
            Declaration(InvoicedShipmentCostWorkDecisionCapabilityId, InvoicedShipmentCostWorkDecisionRouteId, InvoicedShipmentCostWorkDecisionRoutePath,
                InvoicedShipmentCostWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [NormalJournalPermissionNamesV1.DraftApprove], available: true),
            Declaration(PurchaseCostDifferenceWorkDecisionCapabilityId, PurchaseCostDifferenceWorkDecisionRouteId, PurchaseCostDifferenceWorkDecisionRoutePath,
                PurchaseCostDifferenceWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: true),
            Declaration(InvoiceLineCogsCorrectionWorkDecisionCapabilityId, InvoiceLineCogsCorrectionWorkDecisionRouteId, InvoiceLineCogsCorrectionWorkDecisionRoutePath,
                InvoiceLineCogsCorrectionWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: true),
            Declaration(PostingMappingWorkDecisionCapabilityId, PostingMappingWorkDecisionRouteId, PostingMappingWorkDecisionRoutePath,
                PostingMappingWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingPostingAccountMappingPermissionNamesV1.Activate], available: true),
            Declaration(ApprovedSourceCatalogWorkDecisionCapabilityId, ApprovedSourceCatalogWorkDecisionRouteId, ApprovedSourceCatalogWorkDecisionRoutePath,
                ApprovedSourceCatalogWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [ApprovedAccountingSourceCatalogPermissionNamesV1.Activate], available: true),
            Declaration(PeriodOpeningWorkDecisionCapabilityId, PeriodOpeningWorkDecisionRouteId, PeriodOpeningWorkDecisionRoutePath,
                PeriodOpeningWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingPermissionManifestV1.PeriodsApprove], available: true),
            Declaration(PeriodReopeningWorkDecisionCapabilityId, PeriodReopeningWorkDecisionRouteId, PeriodReopeningWorkDecisionRoutePath,
                PeriodReopeningWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingPermissionManifestV1.PeriodsReopen], available: true),
            Declaration(JournalReversalWorkDecisionCapabilityId, JournalReversalWorkDecisionRouteId, JournalReversalWorkDecisionRoutePath,
                JournalReversalWorkDecisionScreenId, ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: true),
            Declaration(PostingQueuesCapabilityId, PostingQueuesRouteId, PostingQueuesRoutePath, PostingQueuesScreenId,
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.PostingQueuesRead], available: true),
            Declaration(FiscalClassificationManageCapabilityId, FiscalClassificationManageCapabilityId, FiscalClassificationRoutePath,
                "M-FISCAL-CLASSIFICATION", ShellCapabilityRoutePrecedence.Static,
                [AccountingFiscalClassificationPermissionNamesV1.Manage], available: false),
            // M-06 Mizan: the real read route and screen exist (#456); walked by acc01 ACC01-09 over the fixture journal.
            Declaration(TrialBalanceCapabilityId, TrialBalanceRouteId, TrialBalanceRoutePath, TrialBalanceScreenId,
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead], available: true),
            // FIN-S16 M-05 Hesap Planı: the real read route and screen exist; staged until a browser walk accepts it
            // (the staged-then-flip order), and its read name is registered, not granted.
            Declaration(AccountPlanCapabilityId, AccountPlanRouteId, AccountPlanRoutePath, AccountPlanScreenId,
                ShellCapabilityRoutePrecedence.Static, [AccountPlanPermissionNamesV1.Read], available: false),
            // Source-complete routes stay staged until the train's final SQL/browser acceptance. No grants or production activation.
            Declaration(CostDifferencePrepareCapabilityId, CostDifferencePrepareCapabilityId, CostDifferencePrepareRoutePath,
                "M-01-COST-PREPARE", ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.Propose, AccountingPermissionManifestV1.PeriodsRead, AccountPlanPermissionNamesV1.Read], available: false),
            Declaration(CostDifferenceApproveCapabilityId, CostDifferenceApproveCapabilityId, CostDifferenceApproveRoutePath,
                "M-01-COST-APPROVE", ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: false),
            Declaration(InvoiceLineCogsPrepareCapabilityId, InvoiceLineCogsPrepareCapabilityId, InvoiceLineCogsPrepareRoutePath,
                "M-04-LINE-COGS-PREPARE", ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.Propose], available: false),
            Declaration(InvoiceLineCogsApproveCapabilityId, InvoiceLineCogsApproveCapabilityId, InvoiceLineCogsApproveRoutePath,
                "M-04-LINE-COGS-APPROVE", ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.Approve], available: false),
        ];
    }

    // Accounting records are one company's and have no site dimension: a single company, company-wide.
    private static ShellCapabilityDeclaration Declaration(string capabilityId, string routeId, string routePath,
        string screenId, ShellCapabilityRoutePrecedence precedence, IReadOnlyCollection<string> permissions,
        bool available) =>
        new(capabilityId, routeId, routePath, screenId, precedence,
            ShellCapabilityContextRequirement.SingleCompany, ShellCapabilityScopeRequirement.CompanyWide, permissions,
            ImplementationAvailable: available);
}
