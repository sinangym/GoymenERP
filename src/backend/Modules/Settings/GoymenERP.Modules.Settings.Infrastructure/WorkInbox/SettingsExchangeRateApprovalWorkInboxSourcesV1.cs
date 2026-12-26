using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;

namespace GoymenERP.Modules.Settings.Infrastructure.WorkInbox;

/// <summary>
/// Manual exchange rates and full/half-day marks (FNS-D283) without their independent second approval, as the Work inbox shows them. Both kinds read the owner's records and
/// published duties afresh and list a rate only to the person it concerns; the decision itself is given on the Kurlar screen.
/// </summary>
internal abstract class SettingsExchangeRateApprovalWorkInboxSourceV1(SettingsDbContext database, SettingsWorkInboxFence fence,
    TimeProvider? timeProvider) : IWorkInboxSourceV1
{
    private const string ScreenPath = "/ayarlar/kurlar";

    public string Module => SettingsPolicyWorkInboxSourceV1.ModuleName;

    public abstract string Kind { get; }

    public abstract string ApproverPermission { get; }

    /// <summary>The rule under which the caller sees this rate, or null when it does not concern the caller.</summary>
    protected abstract Task<Func<ExchangeRateApproverV1, string?>> RuleForAsync(WorkInboxSourceContextV1 context,
        ExchangeRateApprovalDutiesRow? duties, CancellationToken cancellationToken);

    public async Task<WorkInboxSourceResultV1> ListPendingAsync(WorkInboxSourceContextV1 context, int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (await fence.CheckAsync(context, [ApproverPermission], cancellationToken) is { } refused)
        {
            return refused;
        }

        List<WorkInboxItemV1> items;
        try
        {
            items = await ReadItemsAsync(context, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return await fence.CheckAsync(context, [ApproverPermission], cancellationToken) ?? WorkInboxSourceResultV1.Unavailable();
        }

        return await fence.CheckAsync(context, [ApproverPermission], cancellationToken)
            ?? WorkInboxSourceResultV1.Found(context.CompanyId, items.Take(maxCount).ToArray(), items.Count > maxCount);
    }

    private async Task<List<WorkInboxItemV1>> ReadItemsAsync(WorkInboxSourceContextV1 context, CancellationToken cancellationToken)
    {
        var days = await ExchangeRateRows.ReadUndecidedDaysAsync(database, cancellationToken);
        if (days.Count == 0)
        {
            return [];
        }

        var duties = await ExchangeRateApprovalDuties.ReadAsync(database, timeProvider ?? TimeProvider.System, cancellationToken);
        var ruleFor = await RuleForAsync(context, duties.Current, cancellationToken);
        var items = new List<WorkInboxItemV1>();
        foreach (var (date, rows) in days)
        {
            foreach (var (currencyCode, record) in rows.Waiting(date))
            {
                var approver = duties.Approver(rows, date, currencyCode, record);
                if (ruleFor(approver) is { } rule)
                {
                    items.Add(new WorkInboxItemV1(Module, Kind, record.Id, $"{currencyCode ?? "Tam gün/yarım gün"} {date:dd.MM.yyyy}",
                        record.RecordedAtUtc.ToUniversalTime(), ScreenPath, PreparedBy: null,
                        [new WorkApprovalRuleResultV1(rule, null, null, null, null)], []));
                }
            }
        }

        return [.. items.OrderBy(item => item.WaitingSinceUtc).ThenBy(item => item.ItemId)];
    }
}

/// <summary>The rates whose independent approval is the caller's to give.</summary>
internal sealed class SettingsExchangeRateApprovalPendingWorkInboxSourceV1(SettingsDbContext database, SettingsWorkInboxFence fence,
    TimeProvider? timeProvider = null) : SettingsExchangeRateApprovalWorkInboxSourceV1(database, fence, timeProvider)
{
    public const string KindName = "settings.exchange-rate-approval.v1";
    public const string AwaitingRule = "settings.exchange-rate-awaiting-approval";

    public override string Kind => KindName;

    public override string ApproverPermission => SettingsExchangeRatePermissionManifestV1.Approve;

    protected override Task<Func<ExchangeRateApproverV1, string?>> RuleForAsync(WorkInboxSourceContextV1 context,
        ExchangeRateApprovalDutiesRow? duties, CancellationToken cancellationToken) =>
        Task.FromResult<Func<ExchangeRateApproverV1, string?>>(approver => approver.UserId is { } person
            && ExchangeRateApprovalRuleV1.IsPerson(context.UserId, person) ? AwaitingRule : null);
}

/// <summary>
/// The rates nobody independent can approve: the notice of the second manager named in the duties. While no duties are published, the
/// people who may start their first setup get it instead. A duty whose person is no longer active in the company counts as nobody.
/// </summary>
internal sealed class SettingsExchangeRateApproverMissingWorkInboxSourceV1(SettingsDbContext database, SettingsWorkInboxFence fence,
    ISettingsPersonDirectoryV1? personDirectory = null, TimeProvider? timeProvider = null)
    : SettingsExchangeRateApprovalWorkInboxSourceV1(database, fence, timeProvider)
{
    public const string KindName = "settings.exchange-rate-approver-missing.v1";
    public const string DutiesNotDefinedRule = "settings.exchange-rate-approval-duties-not-defined";
    public const string NoIndependentApproverRule = "settings.exchange-rate-no-independent-approver";
    public const string ApproverNotActiveRule = "settings.exchange-rate-approver-not-active";
    private readonly SettingsWorkInboxFence workInboxFence = fence;

    public override string Kind => KindName;

    public override string ApproverPermission => SettingsExchangeRatePermissionManifestV1.Read;

    protected override async Task<Func<ExchangeRateApproverV1, string?>> RuleForAsync(WorkInboxSourceContextV1 context,
        ExchangeRateApprovalDutiesRow? duties, CancellationToken cancellationToken)
    {
        if (duties is null)
        {
            var maySetDuties = await workInboxFence.CheckAsync(context, [SettingsExchangeRatePermissionManifestV1.ApprovalDutiesSetupStart],
                cancellationToken) is null;
            return _ => maySetDuties ? DutiesNotDefinedRule : null;
        }

        if (!ExchangeRateApprovalRuleV1.IsPerson(context.UserId, duties.SecondManagerUserId))
        {
            return _ => null;
        }

        var directory = personDirectory ?? throw new SettingsPrerequisiteException(ExchangeRateProblemCodesV1.ProviderUnavailable);
        var inactive = new HashSet<Guid>();
        foreach (var person in new[] { duties.FinanceApproverUserId, duties.GeneralApproverUserId }.Distinct())
        {
            if (!await SettingsExchangeRateAdministration.IsActiveAsync(directory, context.CompanyId, context.UserId, person, cancellationToken))
            {
                inactive.Add(person);
            }
        }

        return approver => approver.UserId is not { } required ? NoIndependentApproverRule
            : inactive.Contains(required) ? ApproverNotActiveRule : null;
    }
}
