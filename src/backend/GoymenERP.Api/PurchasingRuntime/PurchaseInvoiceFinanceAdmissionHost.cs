using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>Producer-specific composition. Does not replace Sales' admission authority or its audit envelope.</summary>
public static class PurchaseInvoiceFinanceAdmissionHost
{
    public static IServiceCollection AddPurchaseInvoiceFinanceAdmissionHost(this IServiceCollection services)
    {
        services.AddScoped<PurchaseInvoiceFinanceAdmissionAuthority>();
        services.AddScoped<IFinancePurchaseOrderReadPortV1, PurchaseOrderFinanceReadPort>();
        // FNS-D277: without this port no order share is known, so Finance proposes and approves no advance for an invoice.
        services.AddScoped<IFinanceInvoiceOrderSharePortV1, PurchaseInvoiceOrderShareFinancePort>();
        services.AddScoped<IPurchaseInvoiceFinanceAdmissionPortV1>(provider =>
        {
            var authority = provider.GetRequiredService<PurchaseInvoiceFinanceAdmissionAuthority>();
            var correlation = provider.GetRequiredService<ICorrelationContext>();
            var finance = new FinanceInvoiceOpenItemAdmissionService(provider.GetRequiredService<FinanceDbContext>(),
                provider.GetRequiredService<ICompanyContext>(), provider.GetRequiredService<ICurrentUser>(),
                provider.GetRequiredService<IFinancePartyAccountPort>(), authority,
                provider.GetRequiredService<IAuditEventCollector>(),
                new FinanceAuditEnvelope(PurchaseIncomingInvoicePermissionNamesV1.Finalize, authority.RoleCodes,
                    correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<IFinanceOpeningCutoffDateReadPortV1>(),
                orderShares: provider.GetService<IFinanceInvoiceOrderSharePortV1>());
            return new PurchaseInvoiceFinanceAdmissionAdapter(finance, provider.GetRequiredService<IPurchaseOrderAdvanceReadPortV1>());
        });
        return services;
    }
}

public sealed class PurchaseInvoiceFinanceAdmissionAdapter(IFinanceInvoiceOpenItemAdmissionPortV1 finance,
    IPurchaseOrderAdvanceReadPortV1 orders)
    : IPurchaseInvoiceFinanceAdmissionPortV1
{
    public async Task<PurchaseInvoiceFinanceAdmissionAnswerV1> AdmitAsync(PurchaseInvoiceFinanceAdmissionRequestV1 request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // A member service order's advance is linked to its mixed parent; a failed read leaves the invoice pending for its retry.
        var purchaseOrders = request.PurchaseOrderIds is { Count: > 0 } billed
            ? await orders.WithParentOrdersAsync(request.CompanyId, billed, cancellationToken) : null;
        var result = await finance.AdmitAsync(new FinanceContext(request.CompanyId, request.ActorId, request.CorrelationId, request.CausationId),
            new CommandMetadata(request.IdempotencyKey), new FinanceInvoiceOpenItemAdmissionV1(request.AdmissionId, FinanceInvoiceProducerV1.Purchasing, request.InvoiceId,
                request.FinalizedVersion, request.SupplierPartyId, request.CompanyAccountId, request.CurrencyId, request.OfficialRate,
                request.Installments.Select(item => new FinanceInvoiceInstallmentV1(item.OpenItemId, item.InstallmentId,
                    item.Sequence, item.DueOn, item.Amount, item.FunctionalAmount)).ToArray(), EconomicDate: request.EconomicDate,
                // YOL-D259: the supplier's own invoice number and date (Purchasing 178196cb) are the document identity the
                // opening cut-off and the opening lines are compared with. Only a real document date is passed: an offer
                // without one carries none (the economic date never stands in), so against a found cut-off Finance refuses it
                // with finance_invoice_date_required_for_opening_cutoff.
                DocumentDate: request.DocumentDate,
                SourceDocumentNo: request.SourceDocumentNo,
                ClosesEarlierDocument: request.ClosesEarlierDocument, PurchaseOrderIds: purchaseOrders), cancellationToken);
        return result.Outcome switch
        {
            CommandOutcome.Succeeded => new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted"),
            CommandOutcome.IdempotencyConflict => new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.KeyConflict, "key_conflict"),
            CommandOutcome.VersionConflict => new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Retry, "version_conflict"),
            CommandOutcome.Denied => new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, "denied"),
            // YOL-D259: a cutoff that is not approved yet, or a document the opening still has to take in, may be answered differently later.
            // The invoice waits and is sent again. Any other finding, such as an invoice the opening already holds, is the refusal.
            CommandOutcome.ValidationFailed => result.Issues.FirstOrDefault(issue => !CutoffWaits(issue.Code)) is null && result.Issues.Count > 0
                ? new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, result.Issues[0].Code)
                : new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused,
                    result.Issues.FirstOrDefault(issue => !CutoffWaits(issue.Code))?.Code ?? "refused"),
            // YOL-D259: an Unavailable answer is a wait (FinancePending, retried), not a
            // refusal; its first reason (e.g. finance_invoice_opening_cutoff_not_configured or _unavailable) is carried so
            // the invoice screen can say why. Without a reason it stays the plain Unavailable answer.
            _ when result.Issues.FirstOrDefault()?.Code is { Length: > 0 } reason
                => new PurchaseInvoiceFinanceAdmissionAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, reason),
            _ => PurchaseInvoiceFinanceAdmissionAnswerV1.Unavailable,
        };
    }

    private static bool CutoffWaits(string code) => code is "finance_invoice_before_opening_cutoff"
        or "finance_invoice_opening_cutoff_not_configured" or "finance_invoice_opening_cutoff_unavailable";
}

public sealed class PurchaseInvoiceFinanceAdmissionAuthority(IErpAuthorityRevalidationService authority,
    ICompanyContext company, ICurrentUser user) : IFinanceInvoiceOpenItemAdmissionAuthorityV1
{
    private IReadOnlyCollection<string> currentRoles = [];
    public IReadOnlyCollection<string> RoleCodes => new RoleView(this);

    public async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
        Guid invoiceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context) || invoiceId == Guid.Empty) return PermissionDecision.Denied;
        if (producer != FinanceInvoiceProducerV1.Purchasing || !ErpPermissions.IsKnown(PurchaseIncomingInvoicePermissionNamesV1.Finalize))
            return PermissionDecision.Unavailable;
        var scope = await authority.RevalidatePermissionScopeAsync(PurchaseIncomingInvoicePermissionNamesV1.Finalize,
            context.CompanyId, cancellationToken);
        if (!SameContext(context) || !scope.IsGranted || !scope.IsCompanyWide) return PermissionDecision.Denied;
        currentRoles = scope.RoleCodes.Order(StringComparer.Ordinal).ToArray();
        return PermissionDecision.Allowed;
    }

    private bool SameContext(FinanceContext context) => company.IsResolved && company.CompanyId != Guid.Empty
        && company.CompanyId == context.CompanyId && user.IsAuthenticated && !string.IsNullOrWhiteSpace(user.UserId)
        && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);

    private sealed class RoleView(PurchaseInvoiceFinanceAdmissionAuthority owner) : IReadOnlyCollection<string>
    {
        public int Count => owner.currentRoles.Count;
        public IEnumerator<string> GetEnumerator() => owner.currentRoles.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
