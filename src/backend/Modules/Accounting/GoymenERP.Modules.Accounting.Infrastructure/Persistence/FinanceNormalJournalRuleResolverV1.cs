using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// AG-078 (S1): the rule of one Finance source. An approved package that names the source always wins; a source no package names
/// gets its rule from the active posting account mapping. It takes the place of the package catalog behind the existing source
/// providers, which keep reading the amounts, the permissions and the exact version themselves. Without Finance's reads: no rule.
/// </summary>
public sealed class FinanceNormalJournalRuleResolverV1(
    AccountingDbContext db,
    IApprovedNormalJournalSourceBindingCatalogV1 packageRules,
    IApprovedNormalJournalSourceKindCatalogV1 packageKinds,
    IFinanceNormalJournalAccountReaderV1 accounts,
    IManualReceiptService? receipts,
    IExpensePaymentService? expenses,
    ICashTransferService? transfers,
    ICompanyContext company,
    ICurrentUser user,
    ICorrelationContext correlation) : IApprovedNormalJournalSourceBindingCatalogV1, IApprovedNormalJournalSourceKindCatalogV1
{
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();
    private static readonly FinanceNormalJournalRuleAnswerV1 AdvanceHeld = new(null, FinanceNormalJournalWaitingReasonsV1.AdvanceRulePending);
    private static readonly FinanceNormalJournalRuleAnswerV1 TlHeld = new(null, FinanceNormalJournalWaitingReasonsV1.TlAmountPending);
    private static readonly FinanceNormalJournalRuleAnswerV1 NotEligible = new(null, FinanceNormalJournalWaitingReasonsV1.SourceNotEligible);

    public async Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default)
    {
        if (await packageKinds.ResolveKindAsync(companyId, sourceId, cancellationToken) is { } named) return named;
        if (Context(companyId) is not { } context || sourceId == Guid.Empty) return null;
        var received = await db.FinanceJournalSources.AsNoTracking().Where(row => row.CompanyId == companyId && row.SourceId == sourceId)
            .Select(row => row.SourceKind).Distinct().ToListAsync(cancellationToken);
        if (received.Count > 0) return received.Count == 1 && NormalJournalSourceKindsV1.IsSupported(received[0]) ? received[0] : null;
        if (await db.CreditMovementProposals.AsNoTracking().AnyAsync(row => row.CompanyId == companyId && row.Id == sourceId && !row.IsReversal, cancellationToken))
            return NormalJournalSourceKindsV1.RecordedCreditMovement;
        // Bank receipts are not received as Accounting sources; Finance's own authorized read decides.
        var receipt = receipts is null ? null : await receipts.DetailAuthorizedAsync(context, new SourceDetailRequest(sourceId), cancellationToken);
        return receipt is { Outcome: ReadOutcome.Found, Resource: { } detail } && detail.Source.Id == sourceId
            && detail.Source.CompanyId == companyId && detail.Source.TreasuryKind is null && Same(context)
            ? NormalJournalSourceKindsV1.RecordedManualReceipt : null;
    }

    public async Task<NormalJournalPostingRuleV1?> ResolveAsync(Guid companyId, Guid sourceId, string sourceKind, string sourceVersion,
        string ownerProfileId, string ownerProfileVersion, Guid currencyId, CancellationToken cancellationToken = default) =>
        (await AnswerAsync(companyId, sourceId, sourceKind, sourceVersion, ownerProfileId, ownerProfileVersion, currencyId, cancellationToken)).Rule;

    /// <summary>The same answer with its reason, for the screens that list waiting sources.</summary>
    public async Task<FinanceNormalJournalRuleAnswerV1> AnswerAsync(Guid companyId, Guid sourceId, string sourceKind, string sourceVersion,
        string ownerProfileId, string ownerProfileVersion, Guid currencyId, CancellationToken cancellationToken = default)
    {
        // Before any package: neither path may credit an advance to the party or book a receipt without a TL amount. An approval asks here
        // again, so a late event stops an open draft.
        if (sourceKind == NormalJournalSourceKindsV1.RecordedManualReceipt && await HeldReasonAsync(companyId, sourceId, cancellationToken) is { } held)
            return held == AccountingSourceDocumentAdmissionReasonsV1.FinanceTlPending ? TlHeld : AdvanceHeld;
        // FNS-D259: every Finance normal journal is a TL journal. A source in another currency has no TL equivalent here, so it waits
        // with its reason and no draft is prepared, also when an approved package names it (a package never books a foreign amount).
        if (currencyId != SettingsCurrencyIdentitiesV1.TurkishLira) return TlHeld;
        if (await packageRules.ResolveAsync(companyId, sourceId, sourceKind, sourceVersion, ownerProfileId, ownerProfileVersion,
                currencyId, cancellationToken) is { } packaged) return new(packaged, null);
        // A package that names this source with another version, profile or currency is not bypassed.
        if (await packageKinds.ResolveKindAsync(companyId, sourceId, cancellationToken) is not null
            || Context(companyId) is not { } context) return NotEligible;
        var plan = await PlanAsync(context, sourceId, sourceKind, sourceVersion, cancellationToken);
        if (plan is null || !Same(context)) return NotEligible;
        var known = plan.WaitingReason is null
            ? await accounts.ReadAsync(companyId, plan.BusinessDate, plan.Questions, cancellationToken) : null;
        return Same(context) ? plan.Build(companyId, known) : NotEligible;
    }

    private async Task<FinanceNormalJournalRulePlanV1?> PlanAsync(FinanceContext context, Guid sourceId, string kind, string version,
        CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case NormalJournalSourceKindsV1.RecordedManualReceipt:
                var receipt = receipts is null ? null : await receipts.DetailAuthorizedAsync(context, new SourceDetailRequest(sourceId), cancellationToken);
                if (receipt is null or { Outcome: ReadOutcome.Unavailable }) return FinanceNormalJournalRulePlanV1.Unavailable();
                return receipt is { Outcome: ReadOutcome.Found, Resource: { } detail } && detail.Source.Id == sourceId
                    && detail.Source.CompanyId == context.CompanyId && detail.Source.Version == version
                    ? FinanceNormalJournalRulePlanV1.From(detail) : null;
            case NormalJournalSourceKindsV1.RecordedExpensePayment:
                var expense = expenses is null ? null : await expenses.DetailAuthorizedAsync(context, sourceId, cancellationToken);
                if (expense is null or { Outcome: ReadOutcome.Unavailable }) return FinanceNormalJournalRulePlanV1.Unavailable();
                return expense is { Outcome: ReadOutcome.Found, Resource: { Preparation: { } paid } payment } && payment.Id == sourceId
                    && payment.CompanyId == context.CompanyId && payment.Version == version
                    ? FinanceNormalJournalRulePlanV1.From(paid) : null;
            case NormalJournalSourceKindsV1.RecordedCashTransfer:
                var transfer = transfers is null ? null : await transfers.DetailAuthorizedAsync(context, sourceId, cancellationToken);
                if (transfer is null or { Outcome: ReadOutcome.Unavailable }) return FinanceNormalJournalRulePlanV1.Unavailable();
                return transfer is { Outcome: ReadOutcome.Found, Resource: { Preparation: { } moved } movement } && movement.Id == sourceId
                    && movement.CompanyId == context.CompanyId && movement.Version == version
                    ? FinanceNormalJournalRulePlanV1.From(moved) : null;
            case NormalJournalSourceKindsV1.ApprovedCashExchangeBookValue:
                var row = await db.FinanceJournalSources.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == context.CompanyId
                    && x.SourceId == sourceId && x.SourceKind == kind && x.SourceVersion == version, cancellationToken);
                return row is not null && row.SourceHash == AccountingInventoryCostSourceValidationV1.Sha256(row.SourceJson)
                    && Read<FinanceCashExchangeBookValueApprovedV1>(row.SourceJson) is { Source: { } source, BookValue: { } value }
                    && value.Id == sourceId && FinanceJournalSourceReaderV1.TargetFunctionalAmount(source, value) is { } target
                    ? FinanceNormalJournalRulePlanV1.FromExchange(source.Preparation, value.SourceBookValueTl, target) : null;
            case NormalJournalSourceKindsV1.RecordedCreditMovement:
                // The credit provider has already compared this stored source with Finance's actual movement and its version.
                var proposal = await db.CreditMovementProposals.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == context.CompanyId
                    && x.Id == sourceId && !x.IsReversal, cancellationToken);
                return proposal is not null && proposal.SourceHash == AccountingInventoryCostSourceValidationV1.Sha256(proposal.SourceJson)
                    && Read<CreditMovementSourceV1>(proposal.SourceJson) is { } credit && credit.EventId == sourceId
                    && credit.CompanyId == context.CompanyId && credit.ReversesMovementId is null
                    ? FinanceNormalJournalRulePlanV1.From(credit) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// A bank receipt is held under its own id only for its known advance or its missing TL amount; its taking back carries the counter
    /// record's id.
    /// </summary>
    internal Task<string?> HeldReasonAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken) =>
        db.SourceDocumentAdmissions.AsNoTracking().Where(row => row.CompanyId == companyId && row.InvoiceId == sourceId
            && row.DocumentKind == AccountingSourceDocumentKindsV1.PartyBankReceipt
            && row.ReasonCode != AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending)
            .OrderByDescending(row => row.FinalizedVersion).Select(row => (string?)row.ReasonCode).FirstOrDefaultAsync(cancellationToken);

    private static T? Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    private FinanceContext? Context(Guid companyId) => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId
        && correlation.IsResolved && user.IsAuthenticated && user.CanAccessCompany(companyId)
        && Guid.TryParse(user.UserId, CultureInfo.InvariantCulture, out var actor) && actor != Guid.Empty
            ? new FinanceContext(companyId, user.UserId!, correlation.CorrelationId, correlation.CausationId) : null;

    private bool Same(FinanceContext context) => Context(context.CompanyId)?.ActorId == context.ActorId;
}
