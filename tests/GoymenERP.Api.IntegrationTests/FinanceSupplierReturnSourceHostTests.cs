using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-080 bridge, host side (SENTETIK): the one-to-one mapping of Purchasing's answer and the acceptance authority.</summary>
public sealed class FinanceSupplierReturnSourceHostTests
{
    private static readonly Guid Company = Guid.Parse("c0820000-0000-4000-8000-000000000001");

    [Fact]
    public void Purchasing_answer_maps_one_to_one_and_keeps_each_return_document_once()
    {
        var (invoice, currency, document) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        PurchaseSupplierReturnPendingReturnV1 Return(Guid? id) => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1m, id, false);
        var mapped = PurchasingFinanceSupplierReturnSourceV1.Map(new(invoice, PurchaseSupplierReturnPendingStatesV1.Amount, 40500.00m, currency,
            9, [Return(document), Return(document), Return(null)]));
        Assert.Equal((invoice, FinanceSupplierReturnSourceStatesV1.Amount, "40500.00", (Guid?)currency, (long?)9),
            (mapped.InvoiceId, mapped.State, mapped.PendingPayable, mapped.CurrencyId, mapped.InvoiceVersion));
        Assert.Equal([document], mapped.ReturnInvoiceIds);
        var unavailable = PurchasingFinanceSupplierReturnSourceV1.Map(new(invoice, PurchaseSupplierReturnPendingStatesV1.AmountUnavailable,
            null, currency, 9, [Return(null)]));
        Assert.Equal((FinanceSupplierReturnSourceStatesV1.AmountUnavailable, (string?)null, 0),
            (unavailable.State, unavailable.PendingPayable, unavailable.ReturnInvoiceIds.Count));
    }

    [Theory]
    [InlineData(FinanceInvoiceProducerV1.Purchasing, FinanceInvoiceAcceptanceKindV2.SupplierReturn, ErpPermissions.PurchasingSupplierReturnInvoicesFinalize)]
    [InlineData(FinanceInvoiceProducerV1.Sales, FinanceInvoiceAcceptanceKindV2.CustomerReturn, ErpPermissions.SalesReturnsFinalize)]
    public async Task Each_return_kind_is_measured_under_its_own_existing_finalize_permission(FinanceInvoiceProducerV1 producer,
        FinanceInvoiceAcceptanceKindV2 kind, string permission)
    {
        var grant = new Grant(true);
        Assert.Equal(PermissionDecision.Allowed, await Authority(grant).CheckAsync(Context(), producer, kind, Guid.NewGuid(), default));
        Assert.Equal([permission], grant.Asked);
        Assert.Equal(PermissionDecision.Denied, await Authority(new Grant(false)).CheckAsync(Context(), producer, kind, Guid.NewGuid(), default));
    }

    [Theory]
    [InlineData(FinanceInvoiceProducerV1.Purchasing, FinanceInvoiceAcceptanceKindV2.CustomerReturn)]
    [InlineData(FinanceInvoiceProducerV1.Sales, FinanceInvoiceAcceptanceKindV2.SupplierReturn)]
    public async Task Any_other_producer_and_kind_pair_stays_unavailable_and_asks_nothing(FinanceInvoiceProducerV1 producer,
        FinanceInvoiceAcceptanceKindV2 kind)
    {
        var grant = new Grant(true);
        Assert.Equal(PermissionDecision.Unavailable, await Authority(grant).CheckAsync(Context(), producer, kind, Guid.NewGuid(), default));
        Assert.Empty(grant.Asked);
    }

    [Theory]
    [InlineData("finance_customer_return_allocation_exceeds_open_amount")]
    [InlineData("finance_customer_return_allocation_required")]
    [InlineData("finance_customer_return_allocation_not_applicable")]
    [InlineData("finance_customer_return_allocation_item_unknown")]
    [InlineData("finance_customer_return_allocation_total_mismatch")]
    [InlineData("finance_customer_return_identity_conflict")]
    public void A_Finance_refusal_reaches_Purchasing_with_its_first_issue_code_unchanged(string code)
    {
        var answer = PurchasingSupplierReturnFinanceAdapterV1.Map(Result(CommandOutcome.ValidationFailed,
            new ValidationIssue("allocations", code), new ValidationIssue("amount", "finance_customer_return_amount_invalid")));
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, code), (answer.Outcome, answer.Reason));
        Assert.Equal(code.StartsWith(PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix, StringComparison.Ordinal),
            answer.RefusesInstallments);
    }

    [Theory]
    [InlineData(CommandOutcome.Succeeded, PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted)]
    [InlineData(CommandOutcome.Denied, PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused)]
    [InlineData(CommandOutcome.Unavailable, PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable)]
    [InlineData(CommandOutcome.IdempotencyConflict, PurchaseInvoiceFinanceAdmissionOutcomeV1.KeyConflict)]
    [InlineData(CommandOutcome.VersionConflict, PurchaseInvoiceFinanceAdmissionOutcomeV1.Retry)]
    public void Only_a_succeeded_Finance_outcome_is_an_acceptance(CommandOutcome finance, PurchaseInvoiceFinanceAdmissionOutcomeV1 expected)
    {
        var answer = PurchasingSupplierReturnFinanceAdapterV1.Map(Result(finance));
        Assert.Equal(expected, answer.Outcome);
        Assert.False(answer.RefusesInstallments);
        if (finance == CommandOutcome.Denied) Assert.Equal(PurchasingSupplierReturnFinanceAdapterV1.DeniedReason, answer.Reason);
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, PurchasingSupplierReturnFinanceAdapterV1.RefusedReason),
            (PurchasingSupplierReturnFinanceAdapterV1.Map(Result(CommandOutcome.ValidationFailed)).Outcome,
                PurchasingSupplierReturnFinanceAdapterV1.Map(Result(CommandOutcome.ValidationFailed)).Reason));
    }

    [Fact]
    public void The_offer_is_accepted_as_a_Purchasing_supplier_return_under_the_document_identity_and_the_prefill_maps_one_to_one()
    {
        var (document, invoice, item) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var offer = new PurchaseSupplierReturnFinanceOfferV1(Company, "SENTETIK-actor", "c", null, "key", document, "6", invoice, "3",
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "42000.00", null, new DateOnly(2026, 12, 22), [new(item, "42000.00")]);
        var acceptance = PurchasingSupplierReturnFinanceAdapterV1.ToAcceptance(offer);
        Assert.Equal((document, FinanceInvoiceProducerV1.Purchasing, FinanceInvoiceAcceptanceKindV2.SupplierReturn, document, invoice, "3", "42000.00"),
            (acceptance.AcceptanceId, acceptance.Producer, acceptance.Kind, acceptance.DocumentId, acceptance.OriginalInvoiceId,
                acceptance.OriginalInvoiceVersion, acceptance.Amount));
        Assert.Equal(item, Assert.Single(acceptance.Allocations!).OpenItemId);

        var prefill = PurchasingSupplierReturnFinanceAdapterV1.Map(new FinanceCustomerReturnInstallmentPrefillV2(CommandOutcome.Succeeded,
            [new(item, new DateOnly(2026, 12, 31), "30000.00", "30000.00", "30000.00")], true, "42000.00", "12000.00", []));
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, true, "42000.00", "12000.00"),
            (prefill.Outcome, prefill.Installments!.SelectionAllowed, prefill.Installments.AppliedAmount, prefill.Installments.DueFromSupplierAmount));
        var malformed = PurchasingSupplierReturnFinanceAdapterV1.Map(new FinanceCustomerReturnInstallmentPrefillV2(CommandOutcome.Succeeded,
            null!, true, "42000.00", "0", []));
        Assert.Equal((PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, (PurchaseSupplierReturnInvoiceInstallmentsV1?)null),
            (malformed.Outcome, malformed.Installments));
    }

    private static FinanceInvoiceAcceptanceResultV2 Result(CommandOutcome outcome, params ValidationIssue[] issues) =>
        new(outcome, Guid.NewGuid(), [], null, false, "SENTETIK-correlation", issues, null);

    private static FinanceContext Context() => new(Company, "SENTETIK-actor", "SENTETIK-correlation", null);

    private static FinanceInvoiceAcceptanceAuthority Authority(Grant grant)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new FinanceInvoiceAcceptanceAuthority(grant, company, new User());
    }

    private sealed class Grant(bool granted) : IErpAuthorityRevalidationService
    {
        public List<string> Asked { get; } = [];

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Asked.Add(permission);
            return Task.FromResult(granted
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
        }
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
