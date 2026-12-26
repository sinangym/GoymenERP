using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-15 3b-2: the employee
/// work advance ledger. This slice holds the draft, its approval and its withdrawal.
/// <list type="bullet">
/// <item><b>Draft</b>: <see cref="FinanceExpenseClaimPermissionsV1.Manage"/>; an active employee, a Settings currency, a
/// positive exact amount. A draft can be saved while the Settings advance policy is missing (S28.2).</item>
/// <item><b>Approval</b> (S28.1): <see cref="FinanceExpenseClaimPermissionsV1.Approve"/>, never by the preparer, a reviser,
/// the employee's user when the draft was saved or the employee's user now. S28.2: a missing policy refuses with the missing
/// parts named; a policy in another currency refuses (no limit is known for this one). S34: the remaining amounts of the
/// employee's approved advances in the same company and currency plus the new amount, once, must not exceed the limit
/// (equal passes); the refusal carries the three. The range is read under SERIALIZABLE on its index: a concurrent approval
/// of the same employee and currency either sees this one or fails (unavailable, no key stored; a retry sees it).</item>
/// <item><b>Every command</b>: one Idempotency-Key, the expected version, one SERIALIZABLE save with its receipt and one
/// audit event. A refusal changes nothing and is not stored. No money moves here: payment and offset are separate.</item>
/// </list>
/// </summary>
public sealed partial class FinanceEmployeeAdvanceServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    FinancePermissionPort permissions,
    IFinanceExpenseClaimEmployeePortV1 employees,
    IFinanceExpenseClaimCurrencyPortV1 currencies,
    ISettingsEmployeeAdvancePolicyProviderV1 policies,
    ISettingsPrerequisiteProvider settings,
    IFinanceTreasuryBalanceGuard balanceGuard,
    IFinanceRecordPeriodRule periodRule,
    IAuditEventCollector audit,
    ICorrelationContext correlation,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceDocumentNumberReservationV1? documentNumbers = null,
    ISettingsCostCenterReaderV1? costCenters = null,
    IFinanceBankTransactionEvidenceV1? bankEvidence = null) : IFinanceEmployeeAdvanceServiceV1
{
    internal const string SaveCommand = "finance.employee-advance.save-draft.v1";
    internal const string ApproveCommand = "finance.employee-advance.approve.v1";
    internal const string WithdrawCommand = "finance.employee-advance.withdraw.v1";
    private const string EntityType = "Finance.EmployeeAdvance";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>> GetAsync(FinanceContext context, Guid advanceId,
        CancellationToken cancellationToken)
    {
        var manage = await CheckAsync(context, FinanceAction.ManageExpenseClaims, cancellationToken);
        var approve = await CheckAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken);
        if (manage == PermissionDecision.Unavailable || approve == PermissionDecision.Unavailable)
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>(ReadOutcome.Unavailable, null);
        if (manage != PermissionDecision.Allowed && approve != PermissionDecision.Allowed) return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>(ReadOutcome.Denied, null);
        if (advanceId == Guid.Empty) return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>(ReadOutcome.NotFound, null);
        var row = await database.EmployeeAdvances.AsNoTracking().SingleOrDefaultAsync(x => x.Id == advanceId, cancellationToken);
        return row is null ? new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>(ReadOutcome.NotFound, null) : new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceViewV1>(ReadOutcome.Found, Present(row));
    }

    public async Task<FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>> ListAsync(FinanceContext context,
        Guid? employeeId, CancellationToken cancellationToken)
    {
        if (await ReadRefusalAsync(context, cancellationToken) is { } refused)
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>(refused, null);
        if (!FinanceBusinessDay.TryToday(clock, out var today))
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>(ReadOutcome.Unavailable, null);
        var rows = await database.EmployeeAdvances.AsNoTracking()
            .Where(x => employeeId == null || x.EmployeeId == employeeId)
            .OrderByDescending(x => x.PreparedAtUtc).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var ids = rows.Select(x => x.Id).ToList();
        var movements = (await database.EmployeeAdvanceMovements.AsNoTracking()
            .Where(x => ids.Contains(x.AdvanceId) && x.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected && x.Status != FinanceEmployeeAdvanceMovementStatuses.Reversed)
            .Select(x => new { x.AdvanceId, x.Kind, x.Status, x.AmountText }).ToListAsync(cancellationToken))
            .ToLookup(x => x.AdvanceId);
        var offsets = (await database.EmployeeAdvanceOffsets.AsNoTracking().Where(x => ids.Contains(x.AdvanceId))
            .Select(x => new { x.AdvanceId, x.AmountText }).ToListAsync(cancellationToken)).ToLookup(x => x.AdvanceId);
        var items = new List<FinanceEmployeeAdvanceListItemV1>(rows.Count);
        try
        {
            foreach (var row in rows)
            {
                var offset = Sum(offsets[row.Id].Select(x => x.AmountText));
                // inceleme N3 (FNS-D258): money back only once approved; a refund waiting for the second person is shown apart.
                var refunds = movements[row.Id].Where(x => x.Kind == FinanceEmployeeAdvanceMovementKinds.Refund).ToList();
                var refund = Sum(refunds.Where(x => x.Status == FinanceEmployeeAdvanceMovementStatuses.Approved).Select(x => x.AmountText));
                var waiting = Sum(refunds.Where(x => x.Status == FinanceEmployeeAdvanceMovementStatuses.Pending).Select(x => x.AmountText));
                items.Add(new FinanceEmployeeAdvanceListItemV1(Present(row), OverdueDays(row, today),
                    StageOf(row, movements[row.Id].Select(x => (x.Kind, x.Status)).ToList(), offsets[row.Id].Any()), offset, refund, waiting));
            }
        }
        catch (Exception exception) when (exception is OverflowException or FormatException)
        {
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>(ReadOutcome.Unavailable, null);
        }

        return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>(ReadOutcome.Found, items);
    }

    /// <summary>FNS-D258 (ASSUMPTION-FNS-D258-STAGE-1): the screen's stage of an advance from its live (not rejected) movements.</summary>
    internal static FinanceEmployeeAdvanceStageV1 StageOf(FinanceEmployeeAdvanceRow row, IReadOnlyList<(int Kind, int Status)> live,
        bool offset = false)
    {
        if (row.Status == FinanceEmployeeAdvanceStatuses.Draft) return FinanceEmployeeAdvanceStageV1.Draft;
        if (row.Status == FinanceEmployeeAdvanceStatuses.Withdrawn) return FinanceEmployeeAdvanceStageV1.Withdrawn;
        if (row.Status == FinanceEmployeeAdvanceStatuses.Cancelled) return FinanceEmployeeAdvanceStageV1.Cancelled;
        // FNS-D249: a receivable's opening stands where a paid advance's payment does.
        var payments = live.Where(x => x.Kind is FinanceEmployeeAdvanceMovementKinds.Payment
            or FinanceEmployeeAdvanceMovementKinds.Receivable).ToList();
        if (payments.Count == 0) return FinanceEmployeeAdvanceStageV1.AwaitingPayment;
        if (payments.All(x => x.Status == FinanceEmployeeAdvanceMovementStatuses.Pending)) return FinanceEmployeeAdvanceStageV1.Given;
        var remaining = Value(row.RemainingText);
        if (remaining == Value(row.AmountText)) return FinanceEmployeeAdvanceStageV1.Open;
        if (remaining > 0) return FinanceEmployeeAdvanceStageV1.PartlySettled;
        // kural: "İade edildi" only when the whole amount came back as money; any claim offset makes it closed.
        // inceleme N3: only an approved refund is money back.
        return !offset && live.Any(x => x.Kind == FinanceEmployeeAdvanceMovementKinds.Refund
                && x.Status == FinanceEmployeeAdvanceMovementStatuses.Approved)
            ? FinanceEmployeeAdvanceStageV1.Refunded : FinanceEmployeeAdvanceStageV1.Closed;
    }

    public async Task<FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>> ApprovalCheckAsync(FinanceContext context,
        Guid advanceId, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } refusal)
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(
                refusal == CommandOutcome.Denied ? ReadOutcome.Denied : ReadOutcome.Unavailable, null);
        if (!FinanceBusinessDay.TryToday(clock, out var today))
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(ReadOutcome.Unavailable, null);
        var row = advanceId == Guid.Empty ? null
            : await database.EmployeeAdvances.AsNoTracking().SingleOrDefaultAsync(x => x.Id == advanceId, cancellationToken);
        if (row is null || row.Status != FinanceEmployeeAdvanceStatuses.Draft)
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(ReadOutcome.NotFound, null);

        SettingsEmployeeAdvancePolicyReadV1 policy;
        try
        {
            policy = await policies.GetEmployeeAdvancePolicyAsync(context.CompanyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(ReadOutcome.Unavailable, null);
        }

        if (policy.Outcome == SettingsEmployeeAdvancePolicyOutcomeV1.Unavailable)
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(ReadOutcome.Unavailable, null);
        // kural FNS-D286: the open debt of a rejected payment (a receivable) counts toward the limit, one risk once;
        // a refund still waiting for its approval has not happened (its amount still counts).
        var open = await OpenRiskAsync(row, cancellationToken);
        // S28.4: the overdue open balance and the largest overdue day count, shown, never a refusal.
        var overdue = open.Select(x => (Row: x, Days: OverdueDays(x, today))).Where(x => x.Days is not null).ToArray();
        string openBalance, overdueBalance, total;
        try
        {
            openBalance = Sum(open.Select(x => x.RemainingText));
            overdueBalance = Sum(overdue.Select(x => x.Row.RemainingText));
            total = Sum([openBalance, row.AmountText]);
        }
        catch (Exception exception) when (exception is OverflowException or FormatException)
        {
            return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(ReadOutcome.Unavailable, null);
        }

        var missing = policy.Outcome == SettingsEmployeeAdvancePolicyOutcomeV1.Missing
            ? new[] { FinanceEmployeeAdvanceSettingsV1.Currency, FinanceEmployeeAdvanceSettingsV1.Limit, FinanceEmployeeAdvanceSettingsV1.OpenDays }
            : [];
        var mismatch = policy.Outcome == SettingsEmployeeAdvancePolicyOutcomeV1.Available && policy.CurrencyId != row.CurrencyId;
        FinanceEmployeeAdvanceLimitCheckV1? limit = null;
        var exceeded = false;
        if (missing.Length == 0 && !mismatch && policy.Limit is { } limitText && TryAmount(limitText, out var canonicalLimit))
        {
            exceeded = Value(total) > Value(canonicalLimit);
            limit = new FinanceEmployeeAdvanceLimitCheckV1(openBalance, row.AmountText, canonicalLimit, total,
                exceeded ? Canonical(Value(total) - Value(canonicalLimit)) : "0");
        }

        return new FinanceExpenseClaimReadResultV1<FinanceEmployeeAdvanceApprovalCheckV1>(ReadOutcome.Found,
            new FinanceEmployeeAdvanceApprovalCheckV1(row.Id, missing, mismatch, limit, exceeded, overdueBalance,
                overdue.Length == 0 ? null : overdue.Max(x => x.Days)));
    }

    public async Task<FinanceEmployeeAdvanceCommandResultV1> SaveDraftAsync(FinanceContext context, CommandMetadata metadata,
        SaveFinanceEmployeeAdvanceDraftV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ManageExpenseClaims, cancellationToken) is { } refusal) return Refused(refusal);
        var description = request?.Description?.Trim() ?? string.Empty;
        long? expected = null;
        if (request?.ExpectedVersion is { } expectedText)
        {
            if (!TryVersion(expectedText, out var parsed))
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
            expected = parsed;
        }

        if (!KeyValid(metadata) || request is null || request.AdvanceId == Guid.Empty || request.EmployeeId == Guid.Empty
            || request.CurrencyId == Guid.Empty || !TryAmount(request.Amount, out var amount) || !Enum.IsDefined(request.Purpose)
            || description.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.DescriptionMaximumLength || description.Any(char.IsControl))
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        if (currencies.Currencies.All(currency => currency.Id != request.CurrencyId))
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.CurrencyInvalid);
        if (await ScaleRefusalAsync(context, request.CurrencyId, amount, cancellationToken) is { } scale) return scale;
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new
        {
            Command = SaveCommand, request.AdvanceId, Expected = expected, request.EmployeeId, request.CurrencyId, Amount = amount,
            Description = description,
            // FNS-D258: a work advance keeps the earlier payload (its stored replays still match); a travel advance is named.
            Purpose = request.Purpose == FinanceEmployeeAdvancePurposeV1.Business ? null : request.Purpose.ToString(),
        });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, SaveCommand, keyHash, payload, FinanceAction.ManageExpenseClaims, cancellationToken) is { } replay)
                return replay;
            var employee = await employees.GetAsync(context.CompanyId, request.EmployeeId, cancellationToken);
            if (employee.Outcome == FinanceExpenseClaimEmployeeOutcomeV1.Unavailable)
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            if (employee.Employee is not { Active: true } found || found.Id != request.EmployeeId)
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EmployeeInvalid);
            var row = await database.EmployeeAdvances.SingleOrDefaultAsync(x => x.Id == request.AdvanceId, cancellationToken);
            var now = clock.GetUtcNow();
            string before;
            if (row is null)
            {
                if (expected is not null) return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
                before = "{}";
                row = new FinanceEmployeeAdvanceRow
                {
                    Id = request.AdvanceId, CompanyId = context.CompanyId, Version = 1, EmployeeId = request.EmployeeId,
                    PreparedBy = context.ActorId, PreparedAtUtc = now, Status = FinanceEmployeeAdvanceStatuses.Draft,
                };
                database.EmployeeAdvances.Add(row);
            }
            else
            {
                if (expected is null) return Refused(CommandOutcome.VersionConflict);
                if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
                if (row.Status != FinanceEmployeeAdvanceStatuses.Draft)
                    return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid);
                // The employee of an advance never changes; another employee is another advance.
                if (row.EmployeeId != request.EmployeeId)
                    return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EmployeeInvalid);
                before = JsonSerializer.Serialize(Image(row), Json);
                row.Version = checked(row.Version + 1);
            }

            row.EmployeeUserId = found.UserId;
            row.CurrencyId = request.CurrencyId;
            row.AmountText = amount;
            row.RemainingText = amount;
            row.Description = description;
            row.Purpose = (int)request.Purpose;
            row.LastSavedBy = context.ActorId;
            row.LastSavedAtUtc = now;
            if (await RefusalAsync(context, FinanceAction.ManageExpenseClaims, cancellationToken) is { } late) return Refused(late);
            return await CompleteAsync(context, FinanceExpenseClaimPermissionsV1.Manage, FinanceAction.ManageExpenseClaims, metadata,
                SaveCommand, keyHash, payload, row, "finance.employee-advance.draft-saved.v1", row.Version == 1 ? "Create" : "Revise",
                row.Version == 1 ? null : row.Version - 1, before, description, cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public async Task<FinanceEmployeeAdvanceCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata,
        ApproveFinanceEmployeeAdvanceV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } refusal) return Refused(refusal);
        if (!KeyValid(metadata) || request is null || request.AdvanceId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected))
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = ApproveCommand, request.AdvanceId, Expected = expected });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, ApproveCommand, keyHash, payload, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } replay)
                return replay;
            var row = await database.EmployeeAdvances.SingleOrDefaultAsync(x => x.Id == request.AdvanceId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            if (row.Status != FinanceEmployeeAdvanceStatuses.Draft)
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid);

            // S28.1: an independent approver. The employee's link is read now too (a link made after the draft excludes).
            var employee = await employees.GetAsync(context.CompanyId, row.EmployeeId, cancellationToken);
            if (employee.Employee is null || employee.Employee.Id != row.EmployeeId)
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            if ((await ExcludedDecidersAsync(database, row, employee.Employee.UserId, cancellationToken))
                .Any(actor => WorkInboxRulesV1.SameUser(actor, context.ActorId)))
                return Refused(CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.DeciderExcluded);

            // S28.2: the policy (currency, limit, open days) must be recorded; nothing is defaulted.
            SettingsEmployeeAdvancePolicyReadV1 policy;
            try
            {
                policy = await policies.GetEmployeeAdvancePolicyAsync(context.CompanyId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            }

            if (policy.Outcome == SettingsEmployeeAdvancePolicyOutcomeV1.Missing)
                return new FinanceEmployeeAdvanceCommandResultV1(CommandOutcome.ValidationFailed, null,
                    FinanceEmployeeAdvanceCodesV1.PolicyMissing, MissingSettings:
                    [FinanceEmployeeAdvanceSettingsV1.Currency, FinanceEmployeeAdvanceSettingsV1.Limit, FinanceEmployeeAdvanceSettingsV1.OpenDays]);
            if (policy is not { Outcome: SettingsEmployeeAdvancePolicyOutcomeV1.Available, CurrencyId: { } policyCurrency, Limit: { } limitText,
                    OpenDays: { } openDays } || policy.Version < 1 || openDays < 1 || !TryAmount(limitText, out var limit))
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            if (policyCurrency != row.CurrencyId)
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.PolicyCurrencyMismatch);
            if (!FinanceBusinessDay.TryToday(clock, out var today))
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);

            // S34: the open remaining amounts of this employee in this currency, plus the new amount once.
            // kural FNS-D286: receivables count; a refund waiting for approval has not happened.
            var open = (await OpenRiskAsync(row, cancellationToken)).Select(x => x.RemainingText).ToList();
            string openBalance, total;
            try
            {
                openBalance = Sum(open);
                total = Sum([openBalance, row.AmountText]);
            }
            catch (Exception exception) when (exception is OverflowException or FormatException)
            {
                return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            }

            if (Value(total) > Value(limit))
                return new FinanceEmployeeAdvanceCommandResultV1(CommandOutcome.ValidationFailed, null,
                    FinanceEmployeeAdvanceCodesV1.LimitExceeded,
                    Limit: new FinanceEmployeeAdvanceLimitCheckV1(openBalance, row.AmountText, limit, total,
                        Canonical(Value(total) - Value(limit))));

            if (await RefusalAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken) is { } late) return Refused(late);
            var before = JsonSerializer.Serialize(Image(row), Json);
            row.Version = checked(row.Version + 1);
            row.Status = FinanceEmployeeAdvanceStatuses.Approved;
            row.ApprovedBy = context.ActorId;
            row.ApprovedAtUtc = clock.GetUtcNow();
            row.ApprovedOn = today;
            row.DueOn = today.AddDays(openDays);
            row.PolicyVersion = policy.Version;
            row.PolicyLimitText = limit;
            row.PolicyOpenDays = openDays;
            row.OpenBalanceAtApprovalText = openBalance;
            return await CompleteAsync(context, FinanceExpenseClaimPermissionsV1.Approve, FinanceAction.ApproveExpenseClaim, metadata,
                ApproveCommand, keyHash, payload, row, "finance.employee-advance.approved.v1", "Approve", row.Version - 1, before,
                "Avans onaylandı.", cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public async Task<FinanceEmployeeAdvanceCommandResultV1> WithdrawAsync(FinanceContext context, CommandMetadata metadata,
        WithdrawFinanceEmployeeAdvanceV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ManageExpenseClaims, cancellationToken) is { } refusal) return Refused(refusal);
        var reason = request?.Reason?.Trim() ?? string.Empty;
        if (!KeyValid(metadata) || request is null || request.AdvanceId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected)
            || reason.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.ReasonMaximumLength || reason.Any(char.IsControl))
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = WithdrawCommand, request.AdvanceId, Expected = expected, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, WithdrawCommand, keyHash, payload, FinanceAction.ManageExpenseClaims, cancellationToken) is { } replay)
                return replay;
            var row = await database.EmployeeAdvances.SingleOrDefaultAsync(x => x.Id == request.AdvanceId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            // Only a draft is withdrawn; an approved advance stays in the ledger (its closing is the offset, a later slice).
            if (row.Status != FinanceEmployeeAdvanceStatuses.Draft)
                return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid);
            if (await RefusalAsync(context, FinanceAction.ManageExpenseClaims, cancellationToken) is { } late) return Refused(late);
            var before = JsonSerializer.Serialize(Image(row), Json);
            row.Version = checked(row.Version + 1);
            row.Status = FinanceEmployeeAdvanceStatuses.Withdrawn;
            row.WithdrawnBy = context.ActorId;
            row.WithdrawnAtUtc = clock.GetUtcNow();
            row.WithdrawReason = reason;
            return await CompleteAsync(context, FinanceExpenseClaimPermissionsV1.Manage, FinanceAction.ManageExpenseClaims, metadata,
                WithdrawCommand, keyHash, payload, row, "finance.employee-advance.withdrawn.v1", "Withdraw", row.Version - 1, before,
                reason, cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    /// <summary>
    /// The general money rule (as for a claim line): the amount is exact at the Settings money profile of the claim's own
    /// operation (<see cref="FinanceExpenseClaimMoneyV1.Operation"/>) for the currency on the company business day of the save
    /// (Europe/Istanbul); never rounded. No profile means no amount; nothing is guessed.
    /// </summary>
    private async Task<FinanceEmployeeAdvanceCommandResultV1?> ScaleRefusalAsync(FinanceContext context, Guid currencyId, string amount,
        CancellationToken cancellationToken)
    {
        if (!FinanceBusinessDay.TryToday(clock, out var today))
            return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        MoneyProfileV1 profile;
        try
        {
            profile = await settings.GetMoneyProfileAsync(currencyId, FinanceExpenseClaimMoneyV1.Operation, today, cancellationToken);
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == "settings_access_denied")
        {
            return Refused(CommandOutcome.Denied);
        }
        catch (SettingsPrerequisiteException)
        {
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.MoneyProfileUnavailable);
        }

        if (profile.CompanyId != context.CompanyId || profile.CurrencyId != currencyId || !profile.IsActive
            || !string.Equals(profile.Operation, FinanceExpenseClaimMoneyV1.Operation, StringComparison.Ordinal)
            || profile.Scale is < 0 or > Money.MaximumScale)
            return Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.MoneyProfileUnavailable);
        return Money.TryOf(Value(amount), currencyId, profile.Scale, out _)
            ? null
            : Refused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.AmountScaleInvalid);
    }

    /// <summary>
    /// S28.1: who may not approve this advance — the preparer, every person who saved a revision, the employee's user when
    /// the draft was last saved and the employee's user now.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> ExcludedDecidersAsync(FinanceDbContext db, FinanceEmployeeAdvanceRow row,
        Guid? currentEmployeeUser, CancellationToken cancellationToken)
    {
        var savers = await db.EmployeeAdvanceCommands.AsNoTracking()
            .Where(x => x.AdvanceId == row.Id && x.CommandName == SaveCommand).Select(x => x.ActorId).Distinct()
            .ToListAsync(cancellationToken);
        var excluded = new List<string> { row.PreparedBy, row.LastSavedBy };
        excluded.AddRange(savers);
        if (row.EmployeeUserId is { } stored) excluded.Add(stored.ToString("D"));
        if (currentEmployeeUser is { } now) excluded.Add(now.ToString("D"));
        return excluded.Where(actor => !string.IsNullOrWhiteSpace(actor)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private async Task<FinanceEmployeeAdvanceCommandResultV1> CompleteAsync(FinanceContext context, string permission, FinanceAction action,
        CommandMetadata metadata, string command, string keyHash, string payload, FinanceEmployeeAdvanceRow row, string eventName,
        string auditAction, long? versionBefore, string before, string reason, CancellationToken cancellationToken)
    {
        var result = new FinanceEmployeeAdvanceCommandResultV1(CommandOutcome.Succeeded, Present(row), null, false, context.CorrelationId);
        database.EmployeeAdvanceCommands.Add(new FinanceEmployeeAdvanceCommandRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId, PayloadHash = payload, AdvanceId = row.Id, ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId, RecordedAtUtc = clock.GetUtcNow(),
        });
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventName, EntityType, row.Id.ToString("D"), auditAction, versionBefore,
            row.Version, AuditActorTypes.User, context.ActorId, permission, permissions.RoleCodesOf(action), before,
            JsonSerializer.Serialize(Image(row), Json), reason, null, AuditAiInvolvement.None, null, correlation.SourceChannel,
            correlation.ClientIpAddress, correlation.UserAgent, context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(database)) throw;
            database.ChangeTracker.Clear();
            return Refused(CommandOutcome.VersionConflict);
        }

        return result;
    }

    private async Task<FinanceEmployeeAdvanceCommandResultV1?> ReplayAsync(FinanceContext context, string command, string keyHash,
        string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var prior = await database.EmployeeAdvanceCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null) return null;
        if (await RefusalAsync(context, action, cancellationToken) is { } refusal) return Refused(refusal);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return Refused(CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinanceEmployeeAdvanceCommandResultV1>(prior.ResultJson, Json) ?? throw new JsonException();
            return stored with { Replayed = true };
        }
        catch (JsonException)
        {
            return Refused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        }
    }

    /// <summary>S28.4: days past the due day of an approved advance with an open remainder; null when not overdue.</summary>
    private static int? OverdueDays(FinanceEmployeeAdvanceRow row, DateOnly today) =>
        row.Status == FinanceEmployeeAdvanceStatuses.Approved && row.DueOn is { } due && today > due && Value(row.RemainingText) > 0m
            ? today.DayNumber - due.DayNumber
            : null;

    /// <summary>A list or a view opens to a holder of either name (the preparer side or the approver side).</summary>
    private async Task<ReadOutcome?> ReadRefusalAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        var manage = await CheckAsync(context, FinanceAction.ManageExpenseClaims, cancellationToken);
        var approve = await CheckAsync(context, FinanceAction.ApproveExpenseClaim, cancellationToken);
        if (manage == PermissionDecision.Unavailable || approve == PermissionDecision.Unavailable) return ReadOutcome.Unavailable;
        return manage != PermissionDecision.Allowed && approve != PermissionDecision.Allowed ? ReadOutcome.Denied : null;
    }

    /// <summary>A fresh measurement of the one name the command stands on: denied, unavailable, or null when granted.</summary>
    private async Task<CommandOutcome?> RefusalAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken) =>
        await CheckAsync(context, action, cancellationToken) switch
        {
            PermissionDecision.Allowed => null,
            PermissionDecision.Unavailable => CommandOutcome.Unavailable,
            _ => CommandOutcome.Denied,
        };

    private async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return PermissionDecision.Denied;
        var decision = await permissions.CheckAsync(context, action, null, cancellationToken);
        return Same(context) ? decision : PermissionDecision.Denied;
    }

    private bool Same(FinanceContext context) => context is not null && company.IsResolved && company.CompanyId == context.CompanyId
        && context.CompanyId != Guid.Empty && user.IsAuthenticated && user.UserId == context.ActorId
        && user.CanAccessCompany(context.CompanyId) && Text(context.ActorId, 128) && Text(context.CorrelationId, 128)
        && (context.CausationId is null || Text(context.CausationId, 128));

    internal static FinanceEmployeeAdvanceViewV1 Present(FinanceEmployeeAdvanceRow row) => new FinanceEmployeeAdvanceViewV1(row.Id, Text(row.Version), row.EmployeeId,
        row.CurrencyId, row.AmountText, row.RemainingText, row.Description, Status(row.Status), row.PreparedBy, row.PreparedAtUtc,
        row.ApprovedBy, row.ApprovedAtUtc, row.ApprovedOn, row.DueOn, row.PolicyVersion is { } version ? Text(version) : null,
        row.PolicyLimitText, row.OpenBalanceAtApprovalText, (FinanceEmployeeAdvancePurposeV1)row.Purpose,
        row.ReceivableSourceKind switch
        {
            null => null,
            FinanceEmployeeReceivableSources.ClaimPayment => new FinanceEmployeeReceivableSourceV1(
                FinanceEmployeeReceivableSourceKindV1.ClaimPayment, row.ReceivableSourceId!.Value),
            FinanceEmployeeReceivableSources.ExpensePayment => new FinanceEmployeeReceivableSourceV1(
                FinanceEmployeeReceivableSourceKindV1.ExpensePayment, row.ReceivableSourceId!.Value),
            _ => throw new InvalidOperationException("Çalışan alacağının kaynağı tanınmıyor."),
        },
        row is { CancelledBy: { } cancelledBy, CancelledAtUtc: { } cancelledAt, CancelReason: { } cancelReason }
            ? new FinanceEmployeeAdvanceCancellationV1(cancelledBy, cancelledAt, cancelReason) : null);

    private static object Image(FinanceEmployeeAdvanceRow row) => new
    {
        row.Id, row.EmployeeId, row.CurrencyId, row.AmountText, row.RemainingText, row.Description, row.Purpose,
        Status = Status(row.Status).ToString(), row.Version, row.ApprovedBy, row.ApprovedOn, row.DueOn, row.PolicyVersion,
        row.PolicyLimitText, row.PolicyOpenDays, row.OpenBalanceAtApprovalText, row.WithdrawReason, row.CancelReason,
    };

    private static FinanceEmployeeAdvanceStatusV1 Status(int status) => status switch
    {
        FinanceEmployeeAdvanceStatuses.Draft => FinanceEmployeeAdvanceStatusV1.Draft,
        FinanceEmployeeAdvanceStatuses.Approved => FinanceEmployeeAdvanceStatusV1.Approved,
        FinanceEmployeeAdvanceStatuses.Withdrawn => FinanceEmployeeAdvanceStatusV1.Withdrawn,
        FinanceEmployeeAdvanceStatuses.Cancelled => FinanceEmployeeAdvanceStatusV1.Cancelled,
        _ => throw new InvalidOperationException("İş avansı durumu tanınmıyor."),
    };

    /// <summary>A positive plain decimal text that decimal holds exactly (never rounded); answered in canonical form.</summary>
    internal static bool TryAmount(string? text, out string canonical)
    {
        canonical = string.Empty;
        if (text is null || text.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.AmountMaximumLength
            || !System.Text.RegularExpressions.Regex.IsMatch(text, "^[0-9]+(\\.[0-9]+)?$")
            || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value <= 0m)
            return false;
        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var integer = (dot < 0 ? text : text[..dot]).TrimStart('0');
        var fraction = dot < 0 ? string.Empty : text[(dot + 1)..].TrimEnd('0');
        var expected = (integer.Length == 0 ? "0" : integer) + (fraction.Length == 0 ? string.Empty : "." + fraction);
        if (!string.Equals(Canonical(value), expected, StringComparison.Ordinal)) return false;
        canonical = expected;
        return true;
    }

    private static decimal Value(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static string Canonical(decimal value) => (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    private static string Sum(IEnumerable<string> amounts) => Canonical(amounts.Aggregate(0m, (sum, amount) => checked(sum + Value(amount))));

    private static bool KeyValid(CommandMetadata? metadata) => metadata is not null && Text(metadata.IdempotencyKey, 128);

    private static bool TryVersion(string? text, out long version) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1
        && string.Equals(version.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);

    private static string Hash(object payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim() && !value.Any(char.IsControl);

    private static FinanceEmployeeAdvanceCommandResultV1 Refused(CommandOutcome outcome, string? code = null) => new FinanceEmployeeAdvanceCommandResultV1(outcome, null, code);

    /// <summary>
    /// kural FNS-D286 (FNS-D249): the employee's open risk in the advance's
    /// currency, the advance itself left out — every approved advance AND every open receivable (the debt of a rejected payment),
    /// each once, at its remainder (a refund still waiting for its approval is not money back yet; since kural the remainder
    /// moves only at that approval).
    /// 20.000 limit, 6.000 owed: 14.000 is left. The rows come back detached, with RemainingText holding that risk.
    /// </summary>
    private async Task<List<FinanceEmployeeAdvanceRow>> OpenRiskAsync(FinanceEmployeeAdvanceRow row, CancellationToken cancellationToken)
    {
        var open = await database.EmployeeAdvances.AsNoTracking()
            .Where(x => x.EmployeeId == row.EmployeeId && x.CurrencyId == row.CurrencyId
                && x.Status == FinanceEmployeeAdvanceStatuses.Approved && x.Id != row.Id)
            .ToListAsync(cancellationToken);
        // kural: a refund lowers the remainder only at its approval, so a waiting refund already counts in the remainder.
        return open;
    }
}
