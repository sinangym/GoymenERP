using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Shared native schedule/budget preflight; callers supply their own current-user or system-owner fence.</summary>
internal static class AiScheduledTaskSettingsReadV1
{
    internal static async Task<AiScheduledTaskSettingsV1?> ReadAsync(Guid companyId, Action fresh,
        IOptions<AiScheduledTaskApiOptions> options, TimeProvider time, IWorkDigestScheduleReaderV1? schedules,
        ISettingsAiGatewayPolicyProviderV1? policies, ISettingsAiBudgetLedgerV1? budget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Fresh();
        var optionMaximum = ReadMaximum();
        var maximum = optionMaximum;
        SettingsAiGatewayPolicyV1? limitPolicy = null;
        if (optionMaximum is not > 0 || schedules is null) return null;
        var now = time.GetUtcNow();
        WorkDigestScheduleV1 snapshot;
        try
        {
            var read = await schedules.ReadAsync(cancellationToken);
            // Capture mutable owner collections before any subsequent callback.
            snapshot = read with { LocalTimes = read.LocalTimes.ToArray(), Holidays = read.Holidays?.ToHashSet() };
        }
        catch (OperationCanceledException) { throw; }
        catch { Fresh(); return null; }
        Fresh();
        if (!snapshot.Available || snapshot.CompanyId != companyId || snapshot.LocalTimes.Count == 0
            || string.IsNullOrWhiteSpace(snapshot.TimeZoneId)
            || string.IsNullOrWhiteSpace(snapshot.Version) || snapshot.Version.Length > 256
            || snapshot.Version != snapshot.Version.Trim() || snapshot.Version.Any(char.IsControl)) return null;
        // Identical native morning-slot semantics; never infer a slot from an AI clock or a digest's absence.
        var slot = WorkDigestSlotsV1.LatestSlotAtOrBefore(snapshot with { LocalTimes = [snapshot.LocalTimes.Min()] }, now);
        if (slot is null) return null;
        var available = await BudgetAvailable();
        Fresh();
        if (limitPolicy is null || maximum is not > 0 || ReadMaximum() != optionMaximum) return null;
        // Schedule may have changed during budget I/O. Do not bind a task to an obsolete slot/version.
        WorkDigestScheduleV1 current;
        try { current = await schedules.ReadAsync(cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch { Fresh(); return null; }
        Fresh();
        if (current is null || !current.Available || current.CompanyId != companyId || current.Version != snapshot.Version
            || string.IsNullOrWhiteSpace(current.TimeZoneId)
            || current.LocalTimes is not { Count: > 0 }
            || WorkDigestSlotsV1.LatestSlotAtOrBefore(current with { LocalTimes = [current.LocalTimes.Min()] }, now) != slot
            || ReadMaximum() != optionMaximum) return null;
        // The limit is a native Settings fact even when budget/feature admission is closed. Never
        // fall back to options after an unreadable policy, or release a limit changed during later reads.
        SettingsAiGatewayPolicyV1 latestLimit;
        try { latestLimit = await policies!.GetAiGatewayPolicyAsync(companyId, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch { Fresh(); return null; }
        Fresh();
        if (latestLimit is null || latestLimit.CompanyId != companyId
            || latestLimit.MaximumActiveMorningTasks != limitPolicy.MaximumActiveMorningTasks
            || latestLimit.MaximumActiveMorningTasks is <= 0 || ReadMaximum() != optionMaximum) return null;
        available = available && latestLimit.Version == limitPolicy.Version;
        return new(companyId, snapshot.Version, slot.Value, maximum, available);

        int? ReadMaximum()
        {
            try { return options?.Value?.MaximumActiveMorningTasks; }
            catch (InvalidOperationException) { return null; }
        }
        void Fresh() { cancellationToken.ThrowIfCancellationRequested(); fresh(); }
        async Task<bool> BudgetAvailable()
        {
            if (policies is null) return false;
            try
            {
                Fresh();
                var first = await policies.GetAiGatewayPolicyAsync(companyId, cancellationToken);
                Fresh();
                if (first is null || first.CompanyId != companyId) return false;
                limitPolicy = first;
                maximum = first.MaximumActiveMorningTasks ?? optionMaximum;
                if (maximum is not > 0 || budget is null || first.Version <= 0
                    || first.MonthlyUsageCeiling is not > 0 || first.MaxUnitsPerRequest is not > 0
                    || first.EnabledFeatures is null || !first.EnabledFeatures.Contains(AiFeatureV1.Scheduled)) return false;
                var version = first.Version; var ceiling = first.MonthlyUsageCeiling.Value; var reservation = first.MaxUnitsPerRequest.Value;
                var month = SettingsAiBudgetMonthV1.Of(now);
                var usage = await budget.GetCurrentMonthUsageAsync(companyId, cancellationToken);
                Fresh();
                if (usage is null || usage.CompanyId != companyId || usage.BudgetMonth != month
                    || usage.CommittedUnits < 0 || usage.EntryCount < 0) return false;
                var currentPolicy = await policies.GetAiGatewayPolicyAsync(companyId, cancellationToken);
                Fresh();
                return currentPolicy is not null && currentPolicy.CompanyId == companyId && currentPolicy.Version == version
                    && currentPolicy.MaximumActiveMorningTasks == first.MaximumActiveMorningTasks
                    && currentPolicy.MonthlyUsageCeiling == ceiling && currentPolicy.MaxUnitsPerRequest == reservation
                    && currentPolicy.EnabledFeatures?.Contains(AiFeatureV1.Scheduled) == true
                    && SettingsAiBudgetMonthV1.Of(time.GetUtcNow()) == month
                    && ceiling >= reservation && usage.CommittedUnits <= ceiling - reservation;
            }
            catch (OperationCanceledException) { throw; }
            catch { Fresh(); return false; }
        }
    }
}
