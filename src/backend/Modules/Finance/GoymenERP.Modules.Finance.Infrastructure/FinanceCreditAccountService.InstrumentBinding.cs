using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

public sealed partial class FinanceCreditAccountService
{
    // FNS-D126: only Proposed -> Approved/Rejected exists. An Approved row's source profile is immutable;
    // it remains a reservation, including after repayments or a portfolio status change. No release is inferred.
    private async Task<CreditAccountCommandResult?> InstrumentBindingRefusalAsync(FinanceContext context,
        FinanceAction action, CreditAccountRow candidate, CreditAccountProfileV1? profile, CancellationToken token)
    {
        if (candidate.CreditGroup != InstrumentAndFactoringGroup) return null;
        var selected = InstrumentBindingIds(profile);
        if (selected is null) return UnreadableInstrumentBinding(context);
        if (selected.Count == 0) return null; // Factoring without portfolio instruments retains its existing path.

        token.ThrowIfCancellationRequested();
        var before = await FenceAsync(context, action, token);
        token.ThrowIfCancellationRequested();
        if (before is not null) return before;
        // The native approval already owns SERIALIZABLE. Read the entire matching company/group/status range,
        // including an empty range, before changing this proposal's status; concurrent approvals cannot both claim it.
        var retained = await dbContext.CreditAccounts.AsNoTracking()
            .Where(row => row.CompanyId == context.CompanyId && row.CreditGroup == InstrumentAndFactoringGroup
                && row.Status == Approved && row.Id != candidate.Id)
            .OrderBy(row => row.Id).Select(row => row.SourceProfileJson).ToArrayAsync(token);
        token.ThrowIfCancellationRequested();
        var after = await FenceAsync(context, action, token);
        token.ThrowIfCancellationRequested();
        if (after is not null) return after;
        foreach (var json in retained)
        {
            CreditAccountProfileV1? source;
            try { source = json is null ? null : JsonSerializer.Deserialize<CreditAccountProfileV1>(json, Json); }
            catch (JsonException) { return UnreadableInstrumentBinding(context); }
            var ids = InstrumentBindingIds(source);
            if (ids is null) return UnreadableInstrumentBinding(context);
            // Identity is the actual company portfolio instrument id, not the selectable credit subtype.
            if (ids.Overlaps(selected)) return Refused(context, CommandOutcome.ValidationFailed,
                Issue("profile.instrumentAndFactoring.instrumentIds", "credit_instrument_already_bound"));
        }
        return null;
    }

    private static HashSet<Guid>? InstrumentBindingIds(CreditAccountProfileV1? profile)
    {
        if (profile?.InstrumentAndFactoring is not { } source || profile.Cash is not null
            || profile.NonCash is not null || profile.Leasing is not null || !Enum.IsDefined(source.Kind)
            || source.InstrumentIds is null || source.InstrumentIds.Count > 600
            || source.InstrumentIds.Any(id => id == Guid.Empty)
            || source.Kind != CreditInstrumentKindV1.Factoring && source.InstrumentIds.Count == 0) return null;
        var ids = source.InstrumentIds.ToHashSet();
        return ids.Count == source.InstrumentIds.Count ? ids : null;
    }

    private static CreditAccountCommandResult UnreadableInstrumentBinding(FinanceContext context) =>
        Refused(context, CommandOutcome.Unavailable,
            Issue("profile.instrumentAndFactoring.instrumentIds", "credit_instrument_binding_source_unavailable"));
}
