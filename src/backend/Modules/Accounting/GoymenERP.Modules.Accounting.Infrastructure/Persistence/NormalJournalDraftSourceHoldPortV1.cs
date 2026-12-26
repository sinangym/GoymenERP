using System.Text.Json;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// AG-078: the approval-time check of a draft made from a Finance source. Finance compares and locks its own record
/// (<see cref="IFinanceJournalSourceHoldPortV1"/>); here the draft is compared with what Accounting itself stores about the source: the
/// received fact, the package that names it and a known advance. Who approves does not matter, so no Finance permission is asked.
/// </summary>
public sealed class NormalJournalDraftSourceHoldPortV1(
    AccountingDbContext db,
    IApprovedNormalJournalSourceBindingCatalogV1 packageRules,
    IApprovedNormalJournalSourceKindCatalogV1 packageKinds,
    FinanceNormalJournalRuleResolverV1 rules,
    IFinanceJournalSourceHoldPortV1? finance) : INormalJournalDraftSourceHoldPortV1
{
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<INormalJournalDraftSourceHoldV1> HoldAsync(NormalJournalDraftRecordV1 draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var source = draft.Request.Source;
        if (finance is null || source.CompanyId != draft.CompanyId) return Hold.Unavailable;
        var packaged = await packageKinds.ResolveKindAsync(draft.CompanyId, source.SourceId, cancellationToken);
        // Its rule came from a package that no longer names the source: the approval cannot tell whether it still applies.
        if (packaged is null && !FinanceNormalJournalRulePlanV1.IsFinanceSourcePurpose(source.PostingPurpose)) return Hold.Unavailable;
        var received = await db.FinanceJournalSources.AsNoTracking()
            .Where(row => row.CompanyId == draft.CompanyId && row.SourceId == source.SourceId).ToListAsync(cancellationToken);
        var credit = await db.CreditMovementProposals.AsNoTracking().SingleOrDefaultAsync(row => row.CompanyId == draft.CompanyId
            && row.Id == source.SourceId && !row.IsReversal, cancellationToken);
        var kind = packaged ?? (received.Count > 0 ? received.Select(row => row.SourceKind).Distinct().Count() == 1 ? received[0].SourceKind : null
            : credit is not null ? NormalJournalSourceKindsV1.RecordedCreditMovement : NormalJournalSourceKindsV1.RecordedManualReceipt);
        received = [.. received.Where(row => row.SourceKind == kind)];
        if (Expect(draft, kind, received, credit) is not { } expected) return Hold.Changed;

        var held = await finance.HoldAsync(draft.CompanyId, expected, cancellationToken);
        var state = NormalJournalDraftSourceStateV1.Unavailable;
        try
        {
            state = held.State switch
            {
                FinanceJournalSourceHoldStateV1.Matches when held is { Version: { } version, Profile: { } profile } =>
                    await StoredAsync(draft, kind!, packaged is not null, version, profile, received, credit, cancellationToken),
                FinanceJournalSourceHoldStateV1.Changed or FinanceJournalSourceHoldStateV1.Withdrawn => NormalJournalDraftSourceStateV1.Changed,
                _ => NormalJournalDraftSourceStateV1.Unavailable,
            };
            return state == NormalJournalDraftSourceStateV1.Stands ? new Hold(state, held) : new Hold(state, null);
        }
        finally
        {
            if (state != NormalJournalDraftSourceStateV1.Stands) await held.DisposeAsync();
        }
    }

    /// <summary>What Finance compares; null when the draft already differs from the fact Accounting received.</summary>
    private static FinanceJournalSourceExpectationV1? Expect(NormalJournalDraftRecordV1 draft, string? kind,
        List<FinanceJournalSourceRow> received, CreditMovementProposalRow? credit)
    {
        var sourceId = draft.Request.Source.SourceId;
        var currency = draft.Request.CurrencyId;
        var lines = draft.Request.Lines;
        if (Total(lines, PostingSide.Debit) is not { } total || Total(lines, PostingSide.Credit) != total) return null;
        switch (kind)
        {
            case NormalJournalSourceKindsV1.RecordedManualReceipt:
                // Under the mapping's own rule a POS split is Finance's; a package keeps its own keys and only the total binds it.
                var split = draft.Request.Source.PostingPurpose == FinanceNormalJournalRulePlanV1.BankReceiptPurpose;
                return new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.BankReceipt, sourceId, currency, total,
                    split ? Line(lines, FinanceNormalJournalRulePlanV1.BankKey) ?? 0m : null,
                    split ? Line(lines, FinanceNormalJournalRulePlanV1.CommissionKey) ?? 0m : null);
            case NormalJournalSourceKindsV1.RecordedExpensePayment:
                return new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.ExpensePayment, sourceId, currency, total);
            case NormalJournalSourceKindsV1.RecordedCashTransfer:
                return new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.CashTransfer, sourceId, currency, total);
            case NormalJournalSourceKindsV1.ApprovedCashExchangeBookValue:
                return received is [var row] && currency == SettingsCurrencyIdentitiesV1.TurkishLira && Intact(row.SourceHash, row.SourceJson)
                    && Read<FinanceCashExchangeBookValueApprovedV1>(row.SourceJson) is { Source: { } exchange, BookValue: { } value } && value.Id == sourceId
                    && FinanceJournalSourceReaderV1.TargetFunctionalAmount(exchange, value) is { } target
                    && CashExchangeJournalAmountsV1.TryCreate(value.SourceBookValueTl, target) is { } exact
                    && NormalJournalExactSourceAmountsV1.Matches(exact, lines)
                    ? new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.CashExchangeBookValue, sourceId, currency, EventId: row.Id, EventSha256: row.SourceHash) : null;
            case NormalJournalSourceKindsV1.RecordedCreditMovement:
                return credit is not null && Intact(credit.SourceHash, credit.SourceJson)
                    ? new FinanceJournalSourceExpectationV1(FinanceJournalSourceHoldKindV1.CreditMovement, sourceId, currency, EventId: credit.Id, EventSha256: credit.SourceHash) : null;
            default:
                return null;
        }
    }

    /// <summary>Finance's record matches; now Accounting's own stored facts about this exact version.</summary>
    private async Task<NormalJournalDraftSourceStateV1> StoredAsync(NormalJournalDraftRecordV1 draft, string kind, bool packaged, string version,
        ProfileReference profile, List<FinanceJournalSourceRow> received, CreditMovementProposalRow? credit, CancellationToken cancellationToken)
    {
        var source = draft.Request.Source;
        // An advance learned after the draft was prepared stops it: its credit side is no longer the party's.
        if (kind == NormalJournalSourceKindsV1.RecordedManualReceipt
            && await rules.HeldReasonAsync(draft.CompanyId, source.SourceId, cancellationToken) is not null
            || received.Count > 0 && received.All(row => row.SourceVersion != version)) return NormalJournalDraftSourceStateV1.Changed;
        if (packaged && await packageRules.ResolveAsync(draft.CompanyId, source.SourceId, kind, version, profile.ProfileId, profile.Version,
                draft.Request.CurrencyId, cancellationToken) is null) return NormalJournalDraftSourceStateV1.Changed;
        if (kind != NormalJournalSourceKindsV1.RecordedCreditMovement) return NormalJournalDraftSourceStateV1.Stands;
        // Which component stands on which side is the rule's; without it the lines cannot be compared.
        var rule = await rules.ResolveAsync(draft.CompanyId, source.SourceId, kind, version, profile.ProfileId, profile.Version,
            draft.Request.CurrencyId, cancellationToken);
        if (rule is null) return NormalJournalDraftSourceStateV1.Unavailable;
        return Read<CreditMovementSourceV1>(credit!.SourceJson) is { } movement && movement.EventId == source.SourceId && movement.CompanyId == draft.CompanyId
            && CreditMovementJournalComponentsV1.TryCreate(movement, rule, Money.MaximumScale) is { } exact
            && NormalJournalExactSourceAmountsV1.Matches(exact, draft.Request.Lines)
            ? NormalJournalDraftSourceStateV1.Stands : NormalJournalDraftSourceStateV1.Changed;
    }

    private static decimal? Total(IReadOnlyList<ProposedLine> lines, PostingSide side)
    {
        try
        {
            var total = lines.Where(line => line.Side == side).Sum(line => line.Amount ?? 0m);
            return total > 0m && NormalJournalExactSourceAmountsV1.TotalMatches(lines.Where(line => line.Side == side).Select(line => line.Amount ?? 0m), total)
                ? total : null;
        }
        catch (OverflowException) { return null; }
    }

    private static decimal? Line(IReadOnlyList<ProposedLine> lines, string key) =>
        lines.Where(line => line.MappingKey == key && line.Side == PostingSide.Debit).ToArray() is [{ Amount: { } amount }] ? amount : null;

    private static bool Intact(string hash, string json) => hash == AccountingInventoryCostSourceValidationV1.Sha256(json);

    private static T? Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    private sealed class Hold(NormalJournalDraftSourceStateV1 state, IFinanceJournalSourceHoldV1? held) : INormalJournalDraftSourceHoldV1
    {
        public static Hold Unavailable => new Hold(NormalJournalDraftSourceStateV1.Unavailable, null);
        public static Hold Changed => new Hold(NormalJournalDraftSourceStateV1.Changed, null);
        public NormalJournalDraftSourceStateV1 State => state;
        public ValueTask DisposeAsync() => held?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
