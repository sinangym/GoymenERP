using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Shell;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// ACC-V0's staged shell declarations: M-07 (periods; the approval and the close as controls), M-04
/// (journals, read-only) and M-01 (queues, read-only), exactly as mapped, every one still unavailable
/// until the ACC-01 browser acceptance and its separate flip PR. The host registry's own rules are proven
/// where the host registers it (central).
/// </summary>
public sealed class AccountingShellCapabilityProviderTests
{
    [Fact]
    public void The_journal_detail_and_trial_balance_are_published_and_the_reversal_actions_stay_staged()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();

        Assert.Equal(49, declarations.Count);
        // ACC-V0c published what acc01 walked; the ACC-V1 reversal slice adds the journal DETAIL and M-06, whose real
        // read routes exist and which acc01 ACC01-09 walks over the synthetic posted-journal fixture.
        Assert.Equal(
            [
                AccountingShellCapabilityProvider.ApprovedSourceCatalogWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.FinanceRejectionsCapabilityId,
                AccountingShellCapabilityProvider.FinanceRejectionReversalProposeCapabilityId,
                AccountingShellCapabilityProvider.InventoryCostCancellationWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.InvoiceLineCogsCorrectionWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.InvoicedShipmentCostWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.JournalReversalWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.GeneralManagerReversalsCapabilityId,
                AccountingShellCapabilityProvider.JournalDetailCapabilityId,
                AccountingShellCapabilityProvider.JournalListCapabilityId,
                AccountingShellCapabilityProvider.ManufacturingCostDifferenceWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.NormalDraftWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.NormalDraftApproveCapabilityId,
                AccountingShellCapabilityProvider.NormalDraftCreateCapabilityId,
                AccountingShellCapabilityProvider.NormalDraftDetailCapabilityId,
                AccountingShellCapabilityProvider.PeriodOpeningWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.PeriodReopeningWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.PeriodApproveCapabilityId,
                AccountingShellCapabilityProvider.PeriodCloseCapabilityId,
                AccountingShellCapabilityProvider.PeriodListCapabilityId,
                AccountingShellCapabilityProvider.PeriodProposeCapabilityId,
                AccountingShellCapabilityProvider.PeriodReopenCapabilityId,
                AccountingShellCapabilityProvider.PostingMappingWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.PostingMappingsActivateCapabilityId,
                AccountingShellCapabilityProvider.PostingMappingsPrepareCapabilityId,
                AccountingShellCapabilityProvider.PostingMappingsReadCapabilityId,
                AccountingShellCapabilityProvider.PostingQueuesCapabilityId,
                AccountingShellCapabilityProvider.PurchaseCostDifferenceWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.SourceVoucherWorkDecisionCapabilityId,
                AccountingShellCapabilityProvider.ReconciliationCapabilityId,
                AccountingShellCapabilityProvider.ReconciliationApproveCapabilityId,
                AccountingShellCapabilityProvider.ReconciliationManageCapabilityId,
                AccountingShellCapabilityProvider.TrialBalanceCapabilityId,
            ],
            declarations.Where(declaration => declaration.ImplementationAvailable)
                .Select(declaration => declaration.CapabilityId).Order(StringComparer.Ordinal).ToArray());
        // The reversal PROPOSE control is not browser-walked yet, the APPROVAL screen has no reopen read yet, and the
        // FIN-S16 M-05 account plan waits for its browser walk.
        Assert.All(
            new[]
            {
                AccountingShellCapabilityProvider.JournalReversalProposeCapabilityId,
                AccountingShellCapabilityProvider.JournalReversalApproveCapabilityId,
                AccountingShellCapabilityProvider.AccountPlanCapabilityId,
                AccountingShellCapabilityProvider.CostDifferencePrepareCapabilityId,
                AccountingShellCapabilityProvider.CostDifferenceApproveCapabilityId,
                AccountingShellCapabilityProvider.InvoiceLineCogsPrepareCapabilityId,
                AccountingShellCapabilityProvider.InvoiceLineCogsApproveCapabilityId,
                AccountingShellCapabilityProvider.SourceVouchersCapabilityId,
                AccountingShellCapabilityProvider.SourceVouchersApproveCapabilityId,
                AccountingShellCapabilityProvider.InvoicedShipmentPrepareCapabilityId,
                AccountingShellCapabilityProvider.InvoicedShipmentApproveCapabilityId,
                AccountingShellCapabilityProvider.InvoicedShipmentReverseCapabilityId,
                AccountingShellCapabilityProvider.InvoicedShipmentReverseApproveCapabilityId,
                AccountingShellCapabilityProvider.PurchaseCostPrepareCapabilityId,
                AccountingShellCapabilityProvider.PurchaseCostApproveCapabilityId,
                AccountingShellCapabilityProvider.FiscalClassificationManageCapabilityId,
            },
            id => Assert.False(Assert.Single(declarations, item => item.CapabilityId == id).ImplementationAvailable));
    }

    [Fact]
    public void The_routes_screens_and_narrow_permissions_are_the_cards()
    {
        var provider = new AccountingShellCapabilityProvider();
        var byId = provider.GetDeclarations().ToDictionary(declaration => declaration.CapabilityId, StringComparer.Ordinal);

        // 1.3: the reversal slice changed the declaration set (detail and M-06 published, reversal actions declared staged).
        // 1.4: FIN-S16 declares the staged M-05 account plan route.
        // 1.25: İP-08 / M2 declares the staged reconciliation route and its manage/approve controls.
        // 1.26: the reconciliation and posting-mapping routes and their controls are open.
        Assert.Equal(("ACCOUNTING", "1.26"), (provider.Owner, provider.ContractVersion));
        (string Capability, string Route, string Path, string Screen, ShellCapabilityRoutePrecedence Precedence, string[] Permissions)[] expected =
        [
            ("accounting.invoiced-shipment-costs.prepare", "accounting.invoiced-shipment-costs.prepare", "/muhasebe/sevk-smm-hazirla",
                "M-04-INVOICEDSHIPMENTPREPARE", ShellCapabilityRoutePrecedence.Static, [NormalJournalPermissionNamesV1.DraftCreate]),
            ("accounting.invoiced-shipment-costs.approve", "accounting.invoiced-shipment-costs.approve", "/muhasebe/sevk-smm-onay",
                "M-04-INVOICEDSHIPMENTAPPROVE", ShellCapabilityRoutePrecedence.Static, [NormalJournalPermissionNamesV1.DraftApprove]),
            ("accounting.invoiced-shipment-costs.reverse-approve", "accounting.invoiced-shipment-costs.reverse-approve", "/muhasebe/sevk-smm-ters-kayit-onay",
                "M-04-INVOICEDSHIPMENTREVERSEAPPROVE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.invoiced-shipment-costs.reverse", "accounting.invoiced-shipment-costs.reverse", "/muhasebe/sevk-smm-ters-kayit",
                "M-04-INVOICEDSHIPMENTREVERSE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Propose]),
            ("accounting.purchase-cost-differences.prepare", "accounting.purchase-cost-differences.prepare", "/muhasebe/alis-maliyet-farki-hazirla",
                "M-04-PURCHASECOSTPREPARE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Propose]),
            ("accounting.purchase-cost-differences.approve", "accounting.purchase-cost-differences.approve", "/muhasebe/alis-maliyet-farki-onay",
                "M-04-PURCHASECOSTAPPROVE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.posting-mappings.read", "accounting.posting-mappings.read", "/muhasebe/hesap-eslemeleri",
                "M-05-COGS-MAPPING", ShellCapabilityRoutePrecedence.Static, [AccountingPostingAccountMappingPermissionNamesV1.Read]),
            ("accounting.posting-mappings.prepare", "accounting.posting-mappings.read", "/muhasebe/hesap-eslemeleri",
                "M-05-COGS-MAPPING", ShellCapabilityRoutePrecedence.Static,
                [AccountingPostingAccountMappingPermissionNamesV1.Read, AccountingPostingAccountMappingPermissionNamesV1.Prepare]),
            ("accounting.posting-mappings.activate", "accounting.posting-mappings.read", "/muhasebe/hesap-eslemeleri",
                "M-05-COGS-MAPPING", ShellCapabilityRoutePrecedence.Static,
                [AccountingPostingAccountMappingPermissionNamesV1.Read, AccountingPostingAccountMappingPermissionNamesV1.Activate]),
            ("accounting.subledger-reconciliation", "accounting.subledger-reconciliation", "/muhasebe/mutabakat",
                "M-RECONCILIATION", ShellCapabilityRoutePrecedence.Static, [AccountingSubledgerReconciliationPermissionNamesV1.Read]),
            ("accounting.subledger-reconciliation.manage", "accounting.subledger-reconciliation", "/muhasebe/mutabakat",
                "M-RECONCILIATION", ShellCapabilityRoutePrecedence.Static,
                [AccountingSubledgerReconciliationPermissionNamesV1.Read, AccountingSubledgerReconciliationPermissionNamesV1.Manage]),
            ("accounting.subledger-reconciliation.approve", "accounting.subledger-reconciliation", "/muhasebe/mutabakat",
                "M-RECONCILIATION", ShellCapabilityRoutePrecedence.Static,
                [AccountingSubledgerReconciliationPermissionNamesV1.Read, AccountingSubledgerReconciliationPermissionNamesV1.Approve]),
            ("accounting.source-vouchers.list", "accounting.source-vouchers.list", "/muhasebe/kaynak-fisler",
                "M-04-SOURCE", ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead]),
            ("accounting.source-vouchers.approve", "accounting.source-vouchers.list", "/muhasebe/kaynak-fisler",
                "M-04-SOURCE", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.JournalsRead, NormalJournalPermissionNamesV1.DraftApprove]),
            ("accounting.invoice-line-cogs.prepare", "accounting.invoice-line-cogs.prepare", "/muhasebe/fatura-satiri-smm",
                "M-04-LINE-COGS-PREPARE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Propose]),
            ("accounting.invoice-line-cogs.approve", "accounting.invoice-line-cogs.approve", "/muhasebe/fatura-satiri-smm-onay",
                "M-04-LINE-COGS-APPROVE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.manufacturing-cost-differences.prepare", "accounting.manufacturing-cost-differences.prepare", "/muhasebe/uretim-maliyet-farklari",
                "M-01-COST-PREPARE", ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.Propose, AccountingPermissionManifestV1.PeriodsRead, AccountPlanPermissionNamesV1.Read]),
            ("accounting.manufacturing-cost-differences.approve", "accounting.manufacturing-cost-differences.approve", "/muhasebe/uretim-maliyet-farki-onay",
                "M-01-COST-APPROVE", ShellCapabilityRoutePrecedence.Static, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.periods.list", "accounting.periods", "/muhasebe/donemler", "M-07", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.PeriodsRead]),
            ("accounting.periods.propose", "accounting.periods.new", "/muhasebe/donemler/yeni", "M-07-NEW",
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.PeriodsPropose]),
            ("accounting.periods.approve", "accounting.periods", "/muhasebe/donemler", "M-07", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsApprove]),
            ("accounting.periods.close", "accounting.periods", "/muhasebe/donemler", "M-07", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsClose]),
            ("accounting.periods.reopen", "accounting.periods", "/muhasebe/donemler", "M-07", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsReopen]),
            ("accounting.journals.list", "accounting.journals", "/muhasebe/fisler", "M-04", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.JournalsRead]),
            ("accounting.journals.detail", "accounting.journals.detail", "/muhasebe/fisler/:journalId", "M-04-DETAIL",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingPermissionManifestV1.JournalsRead]),
            ("accounting.normal-journal-drafts.create", "accounting.normal-journal-drafts.new", "/muhasebe/normal-fisler/yeni", "M-04-NEW",
                ShellCapabilityRoutePrecedence.Static, [NormalJournalPermissionNamesV1.DraftCreate]),
            ("accounting.normal-journal-drafts.detail", "accounting.normal-journal-drafts.detail", "/muhasebe/normal-fisler/:draftId", "M-04-DRAFT",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [NormalJournalPermissionNamesV1.DraftCreate]),
            ("accounting.normal-journal-drafts.approve", "accounting.normal-journal-drafts.approve", "/muhasebe/normal-fis-onay/:draftId", "M-04-APPROVE",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [NormalJournalPermissionNamesV1.DraftApprove]),
            ("accounting.normal-journal-draft.work-decision", "accounting-normal-journal-draft-work-decision", "/onaylarim/accounting.normal-journal-draft.v1/:approvalId", "M-NORMAL-JOURNAL-DRAFT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [NormalJournalPermissionNamesV1.DraftApprove]),
            ("accounting.manufacturing-cost-difference.work-decision", "accounting-manufacturing-cost-difference-work-decision", "/onaylarim/accounting.manufacturing-cost-difference.v1/:approvalId", "M-MANUFACTURING-COST-DIFFERENCE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.invoice-line-cogs-correction.work-decision", "accounting-invoice-line-cogs-correction-work-decision", "/onaylarim/accounting.invoice-line-cogs-correction.v1/:approvalId", "M-INVOICE-LINE-COGS-CORRECTION-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.source-voucher.work-decision", "accounting-source-voucher-work-decision", "/onaylarim/accounting.source-voucher.v1/:approvalId", "M-SOURCE-VOUCHER-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [NormalJournalPermissionNamesV1.DraftApprove]),
            ("accounting.inventory-cost-cancellation.work-decision", "accounting-inventory-cost-cancellation-work-decision", "/onaylarim/accounting.inventory-cost-cancellation.v1/:approvalId", "M-INVENTORY-COST-CANCELLATION-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.invoiced-shipment-cost.work-decision", "accounting-invoiced-shipment-cost-work-decision", "/onaylarim/accounting.invoiced-shipment-cost.v1/:approvalId", "M-INVOICED-SHIPMENT-COST-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [NormalJournalPermissionNamesV1.DraftApprove]),
            ("accounting.purchase-cost-difference.work-decision", "accounting-purchase-cost-difference-work-decision", "/onaylarim/accounting.purchase-cost-difference.v1/:approvalId", "M-PURCHASE-COST-DIFFERENCE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.posting-mapping.work-decision", "accounting-posting-mapping-work-decision", "/onaylarim/accounting.posting-mapping.v1/:approvalId", "M-POSTING-MAPPING-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingPostingAccountMappingPermissionNamesV1.Activate]),
            ("accounting.approved-source-catalog.work-decision", "accounting-approved-source-catalog-work-decision", "/onaylarim/accounting.approved-source-catalog.v1/:approvalId", "M-APPROVED-SOURCE-CATALOG-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ApprovedAccountingSourceCatalogPermissionNamesV1.Activate]),
            ("accounting.period-opening.work-decision", "accounting-period-opening-work-decision", "/onaylarim/accounting.period-opening.v1/:approvalId", "M-PERIOD-OPENING-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingPermissionManifestV1.PeriodsApprove]),
            ("accounting.period-reopening.work-decision", "accounting-period-reopening-work-decision", "/onaylarim/accounting.period-reopening.v1/:approvalId", "M-PERIOD-REOPENING-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingPermissionManifestV1.PeriodsReopen]),
            ("accounting.journal-reversal.work-decision", "accounting-journal-reversal-work-decision", "/onaylarim/accounting.journal-reversal.v1/:approvalId", "M-JOURNAL-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.posting-queues", "accounting.posting-queues", "/muhasebe/kontrol", "M-01",
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.PostingQueuesRead]),
            ("accounting.fiscal-classifications.manage", "accounting.fiscal-classifications.manage", "/muhasebe/mali-siniflandirma", "M-FISCAL-CLASSIFICATION",
                ShellCapabilityRoutePrecedence.Static, [AccountingFiscalClassificationPermissionNamesV1.Manage]),
            ("accounting.trial-balance", "accounting.trial-balance", "/muhasebe/mizan", "M-06",
                ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead]),
            ("accounting.account-plan", "accounting.account-plan", "/muhasebe/hesap-plani", "M-05",
                ShellCapabilityRoutePrecedence.Static, [AccountPlanPermissionNamesV1.Read]),
            ("accounting.journal-reversals.propose", "accounting.journals.detail", "/muhasebe/fisler/:journalId", "M-04-DETAIL",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingPermissionManifestV1.JournalsRead, AccountingJournalReversalPermissionNamesV1.Propose]),
            ("accounting.journal-reversals.approve", "accounting.journal-reversals.approve", "/muhasebe/ters-kayit-onay/:proposalId",
                "M-04-REVERSAL-APPROVE", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [AccountingJournalReversalPermissionNamesV1.Approve]),
            ("accounting.finance-rejections.list", "accounting.finance-rejections", "/muhasebe/finans-retleri",
                "M-04-FINANCE-REJECTIONS", ShellCapabilityRoutePrecedence.Static, [AccountingPermissionManifestV1.JournalsRead]),
            ("accounting.finance-rejections.propose-reversal", "accounting.finance-rejections", "/muhasebe/finans-retleri",
                "M-04-FINANCE-REJECTIONS", ShellCapabilityRoutePrecedence.Static,
                [AccountingPermissionManifestV1.JournalsRead, AccountingJournalReversalPermissionNamesV1.Propose]),
            ("accounting.journal-reversals.general-manager", "accounting.journal-reversals.general-manager",
                "/muhasebe/genel-mudur-ters-kayit-onaylari", "M-04-REVERSAL-GM", ShellCapabilityRoutePrecedence.Static,
                [AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove]),
        ];

        Assert.Equal(expected.Select(item => item.Capability).Order(StringComparer.Ordinal), byId.Keys.Order(StringComparer.Ordinal));
        var ownerPermissions = AccountingPermissionManifestV1.All
            .Concat(NormalJournalPermissionNamesV1.All)
            .Concat([AccountingJournalReversalPermissionNamesV1.Propose, AccountingJournalReversalPermissionNamesV1.Approve,
                AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove])
            .Concat(AccountPlanPermissionNamesV1.All)
            .Concat(AccountingPostingAccountMappingPermissionNamesV1.All)
            .Concat(AccountingSubledgerReconciliationPermissionNamesV1.All)
            .Concat([ApprovedAccountingSourceCatalogPermissionNamesV1.Activate, AccountingFiscalClassificationPermissionNamesV1.Manage])
            .ToHashSet(StringComparer.Ordinal);

        foreach (var item in expected)
        {
            var declaration = byId[item.Capability];
            Assert.Equal((item.Route, item.Path, item.Screen, item.Precedence),
                (declaration.RouteId, declaration.RoutePath, declaration.ScreenId, declaration.RoutePrecedence));
            Assert.Equal(item.Permissions, declaration.RequiredPermissions);
            Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, declaration.ContextRequirement);
            Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, declaration.ScopeRequirement);
            Assert.Null(declaration.GlobalProductOperation);
            // Only the owner's own narrow names; the central registry registers exactly these (CARİ).
            Assert.All(declaration.RequiredPermissions, permission => Assert.Contains(permission, ownerPermissions));
        }
    }

    [Fact]
    public void The_approval_and_the_close_are_controls_of_the_period_list_that_keep_its_access()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();
        var list = Assert.Single(declarations, item => item.CapabilityId == AccountingShellCapabilityProvider.PeriodListCapabilityId);
        foreach (var controlId in new[]
                 {
                     AccountingShellCapabilityProvider.PeriodApproveCapabilityId, AccountingShellCapabilityProvider.PeriodCloseCapabilityId,
                     AccountingShellCapabilityProvider.PeriodReopenCapabilityId,
                 })
        {
            var control = Assert.Single(declarations, item => item.CapabilityId == controlId);
            Assert.Equal(list.CapabilityId, control.ParentCapabilityId);
            // Exactly the list's route, screen, precedence, context and scope (the registry's control rule).
            Assert.Equal(control with { CapabilityId = list.CapabilityId, ParentCapabilityId = null, RequiredPermissions = list.RequiredPermissions },
                list);
            Assert.Superset(list.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
                control.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        }

        Assert.Equal(10, declarations.Count(item => item.ParentCapabilityId is not null));
    }

    [Fact]
    public void Fiscal_classification_is_a_staged_narrow_route_without_queue_mapping_or_journal_authority()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();
        var route = Assert.Single(declarations, x => x.CapabilityId == AccountingShellCapabilityProvider.FiscalClassificationManageCapabilityId);
        Assert.Null(route.ParentCapabilityId);
        Assert.Equal("/muhasebe/mali-siniflandirma", route.RoutePath);
        Assert.False(route.ImplementationAvailable);
        Assert.Equal([AccountingFiscalClassificationPermissionNamesV1.Manage], route.RequiredPermissions);
        Assert.DoesNotContain(AccountingPermissionManifestV1.PostingQueuesRead, route.RequiredPermissions);
        Assert.DoesNotContain(AccountingPostingAccountMappingPermissionNamesV1.Read, route.RequiredPermissions);
        Assert.DoesNotContain(NormalJournalPermissionNamesV1.DraftApprove, route.RequiredPermissions);
    }

    [Fact]
    public void Source_voucher_approval_keeps_read_access_and_remains_staged()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();
        var list = Assert.Single(declarations, item => item.CapabilityId == AccountingShellCapabilityProvider.SourceVouchersCapabilityId);
        var approve = Assert.Single(declarations, item => item.CapabilityId == AccountingShellCapabilityProvider.SourceVouchersApproveCapabilityId);
        Assert.False(list.ImplementationAvailable);
        Assert.False(approve.ImplementationAvailable);
        Assert.Equal(list.CapabilityId, approve.ParentCapabilityId);
        Assert.Equal(list, approve with
        {
            CapabilityId = list.CapabilityId,
            ParentCapabilityId = null,
            RequiredPermissions = list.RequiredPermissions,
        });
        Assert.Equal([AccountingPermissionManifestV1.JournalsRead, NormalJournalPermissionNamesV1.DraftApprove], approve.RequiredPermissions);
    }

    [Fact]
    public void The_reversal_proposal_is_a_control_of_the_journal_detail_and_the_approval_its_own_route()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();
        var detail = Assert.Single(declarations,
            item => item.CapabilityId == AccountingShellCapabilityProvider.JournalDetailCapabilityId);
        var propose = Assert.Single(declarations,
            item => item.CapabilityId == AccountingShellCapabilityProvider.JournalReversalProposeCapabilityId);
        Assert.Equal(detail.CapabilityId, propose.ParentCapabilityId);
        Assert.Equal(propose with
            {
                CapabilityId = detail.CapabilityId,
                ParentCapabilityId = null,
                RequiredPermissions = detail.RequiredPermissions,
                ImplementationAvailable = detail.ImplementationAvailable,
            },
            detail);
        Assert.Superset(detail.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            propose.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        // Maker ≠ checker at the declaration level too: proposing never carries the approve name and vice versa.
        Assert.DoesNotContain(AccountingJournalReversalPermissionNamesV1.Approve, propose.RequiredPermissions);
        var approve = Assert.Single(declarations,
            item => item.CapabilityId == AccountingShellCapabilityProvider.JournalReversalApproveCapabilityId);
        Assert.Null(approve.ParentCapabilityId);
        Assert.Equal([AccountingJournalReversalPermissionNamesV1.Approve], approve.RequiredPermissions);
    }

    [Fact]
    public void The_finance_rejection_list_carries_the_proposal_control_under_the_commands_own_name_and_the_general_manager_list_is_its_own_route()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();
        var list = Assert.Single(declarations, item => item.CapabilityId == AccountingShellCapabilityProvider.FinanceRejectionsCapabilityId);
        var propose = Assert.Single(declarations,
            item => item.CapabilityId == AccountingShellCapabilityProvider.FinanceRejectionReversalProposeCapabilityId);
        var generalManager = Assert.Single(declarations,
            item => item.CapabilityId == AccountingShellCapabilityProvider.GeneralManagerReversalsCapabilityId);

        Assert.True(list.ImplementationAvailable);
        Assert.Equal([AccountingPermissionManifestV1.JournalsRead], list.RequiredPermissions);
        // The control keeps the list's route, screen, context and scope and adds exactly the S9a-2 command's permission.
        Assert.Equal(list.CapabilityId, propose.ParentCapabilityId);
        Assert.Equal(list, propose with
        {
            CapabilityId = list.CapabilityId,
            ParentCapabilityId = null,
            RequiredPermissions = list.RequiredPermissions,
        });
        Assert.Equal([AccountingPermissionManifestV1.JournalsRead, AccountingJournalReversalPermissionNamesV1.Propose],
            propose.RequiredPermissions);
        Assert.DoesNotContain(AccountingJournalReversalPermissionNamesV1.Approve, propose.RequiredPermissions);
        Assert.DoesNotContain(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove, propose.RequiredPermissions);

        // The General Manager list: a standalone menu route under the decision's own name, nothing broader.
        Assert.Null(generalManager.ParentCapabilityId);
        Assert.True(generalManager.ImplementationAvailable);
        Assert.Equal([AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove], generalManager.RequiredPermissions);
        Assert.False(generalManager.RoutePath.StartsWith("/onaylarim/", StringComparison.Ordinal));

        // The journal detail's general reversal control is unchanged (staged until acc01 walks it).
        Assert.False(Assert.Single(declarations,
            item => item.CapabilityId == AccountingShellCapabilityProvider.JournalReversalProposeCapabilityId).ImplementationAvailable);
    }

    [Theory]
    [InlineData("accounting.period-opening.work-decision", AccountingPermissionManifestV1.PeriodsApprove)]
    [InlineData("accounting.period-reopening.work-decision", AccountingPermissionManifestV1.PeriodsReopen)]
    [InlineData("accounting.journal-reversal.work-decision", AccountingJournalReversalPermissionNamesV1.Approve)]
    [InlineData("accounting.approved-source-catalog.work-decision", ApprovedAccountingSourceCatalogPermissionNamesV1.Activate)]
    [InlineData("accounting.manufacturing-cost-difference.work-decision", AccountingJournalReversalPermissionNamesV1.Approve)]
    [InlineData("accounting.invoice-line-cogs-correction.work-decision", AccountingJournalReversalPermissionNamesV1.Approve)]
    [InlineData("accounting.posting-mapping.work-decision", AccountingPostingAccountMappingPermissionNamesV1.Activate)]
    [InlineData("accounting.source-voucher.work-decision", NormalJournalPermissionNamesV1.DraftApprove)]
    [InlineData("accounting.inventory-cost-cancellation.work-decision", AccountingJournalReversalPermissionNamesV1.Approve)]
    [InlineData("accounting.invoiced-shipment-cost.work-decision", NormalJournalPermissionNamesV1.DraftApprove)]
    [InlineData("accounting.purchase-cost-difference.work-decision", AccountingJournalReversalPermissionNamesV1.Approve)]
    public void Work_approval_routes_are_standalone_and_do_not_require_general_period_read(string capability, string permission)
    {
        var route = Assert.Single(new AccountingShellCapabilityProvider().GetDeclarations(), x => x.CapabilityId == capability);
        Assert.Null(route.ParentCapabilityId);
        Assert.True(route.ImplementationAvailable);
        Assert.Equal([permission], route.RequiredPermissions);
        Assert.DoesNotContain(AccountingPermissionManifestV1.PeriodsRead, route.RequiredPermissions);
        Assert.DoesNotContain(AccountingPermissionManifestV1.JournalsRead, route.RequiredPermissions);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, route.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, route.ScopeRequirement);
    }

    [Fact]
    public void Every_route_has_its_own_screen_id()
    {
        var routes = new AccountingShellCapabilityProvider().GetDeclarations().Where(item => item.ParentCapabilityId is null).ToArray();

        Assert.Equal(["M-01", "M-01-COST-APPROVE", "M-01-COST-PREPARE", "M-04", "M-04-APPROVE", "M-04-DETAIL", "M-04-DRAFT", "M-04-FINANCE-REJECTIONS", "M-04-INVOICEDSHIPMENTAPPROVE", "M-04-INVOICEDSHIPMENTPREPARE", "M-04-INVOICEDSHIPMENTREVERSE", "M-04-INVOICEDSHIPMENTREVERSEAPPROVE", "M-04-LINE-COGS-APPROVE", "M-04-LINE-COGS-PREPARE", "M-04-NEW", "M-04-PURCHASECOSTAPPROVE", "M-04-PURCHASECOSTPREPARE", "M-04-REVERSAL-APPROVE", "M-04-REVERSAL-GM", "M-04-SOURCE", "M-05", "M-05-COGS-MAPPING", "M-06", "M-07", "M-07-NEW", "M-APPROVED-SOURCE-CATALOG-WORK-DECISION", "M-FISCAL-CLASSIFICATION", "M-INVENTORY-COST-CANCELLATION-WORK-DECISION", "M-INVOICE-LINE-COGS-CORRECTION-WORK-DECISION", "M-INVOICED-SHIPMENT-COST-WORK-DECISION", "M-JOURNAL-REVERSAL-WORK-DECISION", "M-MANUFACTURING-COST-DIFFERENCE-WORK-DECISION", "M-NORMAL-JOURNAL-DRAFT-WORK-DECISION", "M-PERIOD-OPENING-WORK-DECISION", "M-PERIOD-REOPENING-WORK-DECISION", "M-POSTING-MAPPING-WORK-DECISION", "M-PURCHASE-COST-DIFFERENCE-WORK-DECISION", "M-RECONCILIATION", "M-SOURCE-VOUCHER-WORK-DECISION"], routes.Select(item => item.ScreenId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_frontends_capability_file_names_every_declared_id_and_route()
    {
        // ACC-V0b: src/accounting/capabilities.ts read from the repository, so a drift is red here.
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(),
            "src/frontend/goymen-erp-web/src/accounting/capabilities.ts"));
        foreach (var declaration in new AccountingShellCapabilityProvider().GetDeclarations())
        {
            Assert.Contains($"'{declaration.CapabilityId}'", source);
            Assert.Contains($"'{declaration.RoutePath}'", source);
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void The_reconciliation_route_is_open_and_its_controls_keep_its_read()
    {
        var declarations = new AccountingShellCapabilityProvider().GetDeclarations();
        var route = Assert.Single(declarations, item => item.CapabilityId == AccountingShellCapabilityProvider.ReconciliationCapabilityId);
        Assert.True(route.ImplementationAvailable);
        Assert.Null(route.ParentCapabilityId);
        Assert.Equal([AccountingSubledgerReconciliationPermissionNamesV1.Read], route.RequiredPermissions);
        foreach (var (id, permission) in new[]
                 {
                     (AccountingShellCapabilityProvider.ReconciliationManageCapabilityId, AccountingSubledgerReconciliationPermissionNamesV1.Manage),
                     (AccountingShellCapabilityProvider.ReconciliationApproveCapabilityId, AccountingSubledgerReconciliationPermissionNamesV1.Approve),
                 })
        {
            var control = Assert.Single(declarations, item => item.CapabilityId == id);
            Assert.Equal(route.CapabilityId, control.ParentCapabilityId);
            Assert.Equal(route, control with { CapabilityId = route.CapabilityId, ParentCapabilityId = null, RequiredPermissions = route.RequiredPermissions });
            Assert.Equal([AccountingSubledgerReconciliationPermissionNamesV1.Read, permission], control.RequiredPermissions);
        }
    }
}
