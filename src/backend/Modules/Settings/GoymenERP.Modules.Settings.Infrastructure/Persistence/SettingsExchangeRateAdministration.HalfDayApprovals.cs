using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Idempotency.Domain.Executions;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// FNS-D283: the independent second approval of a manual full/half-day mark, under the same duties and rule as a manual rate's, and what
/// the approver sees before deciding. The effect is read only: nothing already decided or stored on a document is recalculated here.
/// </summary>
internal sealed partial class SettingsExchangeRateAdministration
{
    private async Task<ExchangeRateCommandResultV1> DecideHalfDayAsync(DateOnly date, ExchangeRateRecordRow mark, string decision,
        string reason, long expectedVersion, ExchangeRateRows rows, ExchangeRateApprovalDuties duties, PermissionScope scope, string subject,
        string keyHash, string requestHash, SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.Approve;
        var companyId = mark.CompanyId;
        var header = rows.Days.Single(day => day.Date == date);
        var approver = duties.Approver(rows, date, null, mark);
        var refusal = header.Version != expectedVersion ? VersionConflict()
            : rows.PendingHalfDayMark(date)?.Id != mark.Id ? Problem(409, ExchangeRateProblemCodesV1.ApprovalNotPending,
                "İşaret onay beklemiyor.", "Bu gün işareti karara bağlanmış, yerine yenisi girilmiş veya günü resmî kaynak belirlemiş; güncel hâlini okuyun.")
            : ApproverRefusal(approver, metadata.ActorId);
        if (refusal is not null)
        {
            await RequireStillAsync(permission, companyId, cancellationToken);
            return Done("decide", metadata, subject,
                await StoreRefusalAsync(DecideCommandName, refusal, keyHash, requestHash, metadata, cancellationToken));
        }

        var approved = decision == ExchangeRateApprovalStatesV1.Approved;
        var previous = PreviousHalfDayState(rows, date);
        var now = timeProvider.GetUtcNow();
        var versionBefore = header.Version;
        header.Version = checked(header.Version + 1);
        header.UpdatedAtUtc = now;
        header.UpdatedBy = metadata.ActorId;
        database.ExchangeRateHalfDayApprovals.Add(new ExchangeRateHalfDayApprovalRow
        {
            CompanyId = companyId, RecordId = mark.Id, Date = date, Decision = decision, Duty = approver.Duty!,
            DutiesVersion = duties.Current!.Version, ChangedBy = mark.RecordedBy, DecidedBy = metadata.ActorId, DecidedAtUtc = now,
            Reason = reason.Length == 0 ? null : reason, PreviousState = previous, NewState = mark.State,
        });
        Audit(companyId, approved ? "settings.exchange-rate.half-day-approved.v1" : "settings.exchange-rate.half-day-rejected.v1", subject,
            approved ? "ApproveExchangeRateHalfDay" : "RejectExchangeRateHalfDay", versionBefore, header.Version, permission, scope,
            new { Date = date, HalfDayState = previous },
            new { Date = date, HalfDayState = mark.State, RecordId = mark.Id, mark.RecordVersion, mark.RecordedBy, EntryReason = mark.Reason,
                Decision = decision, approver.Duty, DutiesVersion = duties.Current.Version },
            reason, metadata);
        await RequireStillAsync(permission, companyId, cancellationToken);
        return Done("decide", metadata, subject,
            await SaveChangeAsync(DecideCommandName, NoContent(), keyHash, requestHash, metadata, cancellationToken, duties.Latest!.Version));
    }

    public async Task<ExchangeRateHalfDayEffectViewV1> ReadHalfDayEffectAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        const string permission = SettingsExchangeRatePermissionManifestV1.Approve;
        var companyId = RequireContextCompany();
        await RequireAsync(permission, companyId, cancellationToken);
        ExchangeRateHalfDayEffectViewV1? view = null;
        try
        {
            var day = await ExchangeRateRows.ReadAsync(database, date, date, track: false, cancellationToken);
            if (day.PendingHalfDayMark(date) is { } mark)
            {
                var previous = PreviousHalfDayState(day, date);
                var answers = new List<(string Module, IReadOnlyList<ExchangeRateOpenAmountV1> Amounts)>();
                foreach (var source in openAmountSources ?? [])
                {
                    if (await source.ReadAsync(companyId, date, cancellationToken) is { } answer)
                    {
                        answers.Add((source.Module, answer));
                    }
                }

                // A currency with open amounts and no rate on either side is named with its amount, never left out.
                string[] wanted = [.. answers.SelectMany(answer => answer.Amounts)
                    .Where(amount => amount.Amount != 0 && amount.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira)
                    .Select(amount => ExchangeRateCurrencyIdentitiesV1.FindIsoCode(amount.CurrencyId)
                        ?? throw new InvalidOperationException("An open amount names a currency that is no ISO code.")).Distinct(StringComparer.Ordinal)];
                var lines = await ExchangeRateResolution.CompareHalfDayAsync(database, date, previous, mark.State, wanted, cancellationToken);
                string[] counted = [.. ExchangeRateOpenAmountModulesV1.All.Where(module => answers.Any(answer => answer.Module == module))];

                view = new ExchangeRateHalfDayEffectViewV1(companyId, date, Text(day.Days.Single(row => row.Date == date).Version), mark.Id,
                    previous, mark.State,
                    [.. lines.Select(line => Line(line, [.. counted.Select(module => (module, answers.Where(answer => answer.Module == module)
                        .SelectMany(answer => answer.Amounts)
                        .Where(amount => amount.CurrencyId == ExchangeRateCurrencyIdentitiesV1.ForIsoCode(line.CurrencyCode)).Sum(amount => amount.Amount)))]))],
                    counted, [.. ExchangeRateOpenAmountModulesV1.All.Except(counted)]);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        {
            throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        }

        await RequireStillAsync(permission, companyId, cancellationToken);
        return view ?? throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ApprovalNotPending);
    }

    private static ExchangeRateHalfDayEffectLineV1 Line(ExchangeRateHalfDayComparison line, IReadOnlyList<(string Module, decimal Amount)> modules)
    {
        decimal? amount = modules.Count == 0 ? null : modules.Sum(item => item.Amount);
        var difference = line.Proposed?.Rate - line.Previous?.Rate;
        return new ExchangeRateHalfDayEffectLineV1(line.CurrencyCode, Optional(line.Previous?.Rate), line.Previous?.BulletinDate,
            Optional(line.Proposed?.Rate), line.Proposed?.BulletinDate, Optional(difference), Optional(amount), Optional(amount * difference),
            [.. modules.Select(item => new ExchangeRateHalfDayEffectAmountV1(item.Module, Text(item.Amount), Optional(item.Amount * difference)))]);

        static string? Optional(decimal? value) => value is { } known ? Text(known) : null;
    }

    /// <summary>The mark in use before the waiting one; "Undetermined" when nothing approved stands.</summary>
    private static string PreviousHalfDayState(ExchangeRateRows rows, DateOnly date) =>
        rows.ApprovedHalfDayMark(date)?.State ?? ExchangeRateHalfDayStatesV1.Undetermined;

    private ExchangeRatePendingHalfDayViewV1? PendingHalfDayView(ExchangeRateRows rows, DateOnly date, ExchangeRateApprovalDuties duties)
    {
        if (rows.PendingHalfDayMark(date) is not { } mark)
        {
            return null;
        }

        var approver = duties.Approver(rows, date, null, mark);
        return new ExchangeRatePendingHalfDayViewV1(mark.Id, PreviousHalfDayState(rows, date), mark.State, mark.RecordedBy, mark.RecordedAtUtc,
            mark.Reason, approver.Situation, approver.Duty,
            approver.UserId is { } person && ExchangeRateApprovalRuleV1.IsPerson(currentUser.UserId, person));
    }

    private static ExchangeRateApprovalViewV1? ApprovalView(ExchangeRateHalfDayApprovalRow? row) => row is null ? null
        : new ExchangeRateApprovalViewV1(row.Decision, row.Duty, Text(row.DutiesVersion), row.DecidedBy, row.DecidedAtUtc, row.Reason, null, null);
}
