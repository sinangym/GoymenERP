using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D142: the
/// cash payment of an approved claim's part no advance covered. Offset first, then pay: while the employee has a paid, open
/// advance in the claim's currency and the claim is not offset, the payment is refused (409, offset first); once a payment
/// is live the claim is no longer offset. The amount is exactly the claim total less its offset (no partial payment), one
/// live payment per claim, record-first with another person's approval or rejection (FNS-D249: a rejection brings no cash
/// back — the amount becomes the employee's receivable on its day — and frees the claim, which is then offset against that
/// receivable first). Cash only. While an advance payment of the
/// employee in the claim's currency waits for its decision, the claim's payment waits too.
/// ASSUMPTION-FNS142-1 (reversible technical rule): when an offset covers part of a claim, the claim lines are consumed in
/// line order by the offset and the last line touched is split; the payment carries the rest. Exact to the last unit, no
/// rounding. The lines are gross amounts: a claim records no VAT split or document number (Q-17).
/// </summary>
public sealed partial class FinanceEmployeeAdvanceServiceV1
{
    internal const string RecordClaimPaymentCommand = "finance.expense-claim.payment-record.v1";
    internal const string DecideClaimPaymentCommand = "finance.expense-claim.payment-decide.v1";
    private const string ClaimPaymentEntityType = "Finance.ExpenseClaimCashPayment";

    public async Task<FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceExpenseClaimPaymentViewV1>>> ListClaimPaymentsAsync(
        FinanceContext context, Guid? claimId, CancellationToken cancellationToken)
    {
        var read = await CheckAsync(context, FinanceAction.ReadExpensePayments, cancellationToken);
        if (read == PermissionDecision.Unavailable)
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceExpenseClaimPaymentViewV1>>(ReadOutcome.Unavailable, null);
        if (read != PermissionDecision.Allowed && await ReadRefusalAsync(context, cancellationToken) is { } refused)
            return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceExpenseClaimPaymentViewV1>>(refused, null);
        var rows = await database.ExpenseClaimCashPayments.AsNoTracking().Where(x => claimId == null || x.ClaimId == claimId)
            .OrderByDescending(x => x.RecordedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var views = new List<FinanceExpenseClaimPaymentViewV1>();
        foreach (var row in rows)
        {
            var claim = await database.ExpenseClaims.AsNoTracking().SingleAsync(x => x.Id == row.ClaimId, cancellationToken);
            views.Add(PresentClaimPayment(row, claim.EmployeeId, StoredLines(row)));
        }

        return new FinanceExpenseClaimReadResultV1<IReadOnlyList<FinanceExpenseClaimPaymentViewV1>>(ReadOutcome.Found, views);
    }

    public async Task<FinanceExpenseClaimPaymentResultV1> RecordClaimPaymentAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceExpenseClaimPaymentV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is { } refusal) return ClaimPaymentRefused(refusal);
        if (!KeyValid(metadata) || request is null || request.PaymentId == Guid.Empty || request.ClaimId == Guid.Empty
            || request.TreasuryAccountId == Guid.Empty || !TryVersion(request.ExpectedClaimVersion, out var expected)
            || !Enum.IsDefined(request.SourceKind) || request.OccurredOn == default || !TryAmount(request.Amount, out var amount))
            return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        if (request.SourceKind != ExpensePaymentSourceKind.Cash)
            return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.BankNotAvailable);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new
        {
            Command = RecordClaimPaymentCommand, request.PaymentId, request.ClaimId, Expected = expected,
            Source = request.SourceKind.ToString(), request.TreasuryAccountId, Amount = amount, request.OccurredOn,
        });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ClaimPaymentReplayAsync(context, RecordClaimPaymentCommand, keyHash, payload, FinanceAction.RecordExpensePayment,
                    cancellationToken) is { } replay) return replay;
            if (await database.ExpenseClaimCashPayments.AsNoTracking().AnyAsync(x => x.Id == request.PaymentId, cancellationToken))
                return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
            var claim = await database.ExpenseClaims.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.ClaimId, cancellationToken);
            if (claim is null) return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (claim.Version != expected) return ClaimPaymentRefused(CommandOutcome.VersionConflict);
            if (await ClaimActorRefusalAsync(context, claim, cancellationToken) is { } actor) return actor;
            if (claim.Status != FinanceExpenseClaimStatuses.Approved
                || await database.ExpenseClaimCashPayments.AsNoTracking().AnyAsync(x => x.ClaimId == claim.Id
                    && x.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected && x.Status != FinanceEmployeeAdvanceMovementStatuses.Reversed, cancellationToken))
                return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ClaimPaymentStateInvalid);

            // inceleme (FNS-D142; S28/S34 say nothing of it): while an advance payment of the employee in the claim's
            // currency waits for its decision the claim's cash is not paid (409); decided, the payment goes on (offset first
            // when the advance was paid, the full claim when it was rejected).
            if (await AdvancePaymentPendingQuery(claim).AnyAsync(cancellationToken))
                return ClaimPaymentRefused(CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimAdvancePaymentPending);
            // FNS-D249 safe rule: the employee still owes a rejected payment of this very claim — it is not paid a second time.
            if (await (from receivable in database.EmployeeAdvances
                       join rejected in database.ExpenseClaimCashPayments on receivable.ReceivableSourceId equals rejected.Id
                       where receivable.ReceivableSourceKind == FinanceEmployeeReceivableSources.ClaimPayment
                           && rejected.ClaimId == claim.Id && receivable.RemainingText != "0"
                       select receivable.Id).AnyAsync(cancellationToken))
                return ClaimPaymentRefused(CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimReceivableOpen);
            var offsets = await database.EmployeeAdvanceOffsets.AsNoTracking().Where(x => x.ClaimId == claim.Id)
                .Select(x => x.AmountText).ToListAsync(cancellationToken);
            if (offsets.Count == 0 && await PaidOpenAdvancesQuery(claim).AnyAsync(cancellationToken))
                return ClaimPaymentRefused(CommandOutcome.VersionConflict, FinanceEmployeeAdvanceCodesV1.ClaimOffsetFirst);
            var due = Value(claim.TotalText) - offsets.Sum(Value);
            if (due <= 0m) return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ClaimPaymentStateInvalid);
            if (Value(amount) != due)
                return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.MovementAmountInvalid);

            var cash = await database.CashAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.TreasuryAccountId, cancellationToken);
            if (cash is null || cash.Status != ApprovedCashAccountStatus || cash.CurrencyId != claim.CurrencyId
                || (cash.ChangeKind == CashAccountPassivationChange && cash.ChangeStatus == CashAccountChangePending))
                return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.TreasuryAccountInvalid);
            var now = clock.GetUtcNow();
            if (FinanceCashMovementDate.Refusal(request.OccurredOn, now) is { } date) return ClaimPaymentRefused(date.Outcome, date.Issue.Code);
            var period = await periodRule.CheckAsync(context, request.OccurredOn, null, now, cancellationToken);
            if (period.Outcome != RecordPeriodOutcome.Open)
                return ClaimPaymentRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                    period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);
            if (await CoverRefusalAsync(context, cash.Id, amount, claim.CurrencyId, cancellationToken) is { } cover)
                return ClaimPaymentRefused(cover.Outcome, cover.Code);

            var envelope = Envelope(FinancePermissionNames.ExpensePaymentRecord, FinanceAction.RecordExpensePayment);
            var numbering = await FinanceDocumentNumbering.ReserveAsync(database, documentNumbers, context, metadata, envelope,
                SettingsFinanceDocumentPurposeV1.ExpenseClaimCashPaymentRecord, request.PaymentId, request.OccurredOn, cancellationToken);
            if (numbering.Number is not { } number)
                return ClaimPaymentRefused(numbering.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable,
                    numbering.Code ?? SettingsDocumentNumberSeriesProblemCodesV1.Unavailable);
            if (await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is { } late) return ClaimPaymentRefused(late);

            var row = new FinanceExpenseClaimCashPaymentRow
            {
                Id = request.PaymentId, CompanyId = context.CompanyId, ClaimId = claim.Id, Version = 1, SourceKind = ExpensePaymentSourceKinds.Cash,
                TreasuryAccountId = cash.Id, CurrencyId = claim.CurrencyId, AmountText = amount, OccurredOn = request.OccurredOn,
                DocumentNumber = number.Number, DocumentNumberFormatVersion = number.FormatVersion,
                Status = FinanceEmployeeAdvanceMovementStatuses.Pending, RecordedBy = context.ActorId, RecordedAtUtc = now,
                LinesJson = JsonSerializer.Serialize(await PaymentLinesAsync(context, claim, cancellationToken), Json),
            };
            database.ExpenseClaimCashPayments.Add(row);
            var view = PresentClaimPayment(row, claim.EmployeeId, StoredLines(row));
            FinanceFinancialMovementOutboxV1.ExpenseClaimPayment(database, context, view, FinanceFinancialMovementEventsV1.ExpenseClaimPaymentRecorded, now);
            return await CompleteClaimPaymentAsync(context, metadata, RecordClaimPaymentCommand, keyHash, payload, view, envelope,
                "finance.expense-claim.payment-recorded.v1", "RecordClaimPayment", "Masraf beyanı ödemesi kaydedildi.", cancellationToken);
        }, () => Task.FromResult(ClaimPaymentRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken, successful: result => result.Outcome == CommandOutcome.Succeeded);
    }

    public async Task<FinanceExpenseClaimPaymentResultV1> DecideClaimPaymentAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceEmployeeAdvanceMovementV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } refusal) return ClaimPaymentRefused(refusal);
        var reason = request?.Reason?.Trim();
        if (!KeyValid(metadata) || request is null || request.MovementId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected)
            || (request.Approve ? request.Reason is not null
                : reason is null || reason.Length is 0 or > FinanceEmployeeAdvanceLimitsV1.ReasonMaximumLength || reason.Any(char.IsControl)))
            return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = DecideClaimPaymentCommand, request.MovementId, Expected = expected, request.Approve, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ClaimPaymentReplayAsync(context, DecideClaimPaymentCommand, keyHash, payload, FinanceAction.ApproveExpensePayment,
                    cancellationToken) is { } replay) return replay;
            var row = await database.ExpenseClaimCashPayments.SingleOrDefaultAsync(x => x.Id == request.MovementId, cancellationToken);
            if (row is null) return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (row.Version != expected) return ClaimPaymentRefused(CommandOutcome.VersionConflict);
            if (row.Status != FinanceEmployeeAdvanceMovementStatuses.Pending)
                return ClaimPaymentRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.StatusInvalid);
            var claim = await database.ExpenseClaims.AsNoTracking().SingleAsync(x => x.Id == row.ClaimId, cancellationToken);
            if (WorkInboxRulesV1.SameUser(row.RecordedBy, context.ActorId))
                return ClaimPaymentRefused(CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded);
            if (await ClaimActorRefusalAsync(context, claim, cancellationToken) is { } actor) return actor;
            // FNS-D249 (1): a rejection no longer brings the cash back; the amount becomes the employee's receivable on the
            // rejection day (not before the payment's own day), in an open period.
            DateOnly? receivableOn = null;
            if (!request.Approve)
            {
                if (!FinanceBusinessDay.TryToday(clock, out var today))
                    return ClaimPaymentRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
                receivableOn = today < row.OccurredOn ? row.OccurredOn : today;
                var period = await periodRule.CheckAsync(context, receivableOn.Value, null, clock.GetUtcNow(), cancellationToken);
                if (period.Outcome != RecordPeriodOutcome.Open)
                    return ClaimPaymentRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                        period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);
            }

            if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } late) return ClaimPaymentRefused(late);
            var now = clock.GetUtcNow();
            row.Version = 2;
            row.Status = request.Approve ? FinanceEmployeeAdvanceMovementStatuses.Approved : FinanceEmployeeAdvanceMovementStatuses.Rejected;
            row.DecidedBy = context.ActorId;
            row.DecidedAtUtc = now;
            row.RejectionReason = request.Approve ? null : reason;
            row.ReversalOn = null;
            row.ReceivableOn = receivableOn;
            // S49: the rejection carries exactly the lines (and departments) frozen when the payment was recorded.
            var view = PresentClaimPayment(row, claim.EmployeeId, StoredLines(row));
            if (!request.Approve)
            {
                var receivable = FinanceEmployeeReceivables.Open(database, context, FinanceEmployeeReceivableSources.ClaimPayment, row.Id,
                    claim.EmployeeId, claim.EmployeeUserId, row.CurrencyId, row.AmountText, receivableOn!.Value, now, row.SourceKind,
                    row.TreasuryAccountId, row.DocumentNumber, row.DocumentNumberFormatVersion);
                FinanceFinancialMovementOutboxV1.ExpenseClaimPaymentRejectedToReceivable(database, context, view, receivable.Id, now);
            }
            var envelope = Envelope(FinancePermissionNames.ExpensePaymentApprove, FinanceAction.ApproveExpensePayment);
            return await CompleteClaimPaymentAsync(context, metadata, DecideClaimPaymentCommand, keyHash, payload, view, envelope,
                request.Approve ? "finance.expense-claim.payment-approved.v1" : "finance.expense-claim.payment-rejected.v1",
                request.Approve ? "ApproveClaimPayment" : "RejectClaimPayment", reason ?? "Onaylandı.", cancellationToken);
        }, () => Task.FromResult(ClaimPaymentRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    /// <summary>
    /// The employee's paid advances (approved payment) with a remainder in the claim's currency, oldest approval first. FNS-D249:
    /// an open receivable from a rejected payment is offset the same way (the employee owes it).
    /// </summary>
    private IQueryable<FinanceEmployeeAdvanceRow> PaidOpenAdvancesQuery(FinanceExpenseClaimRow claim) =>
        from advance in database.EmployeeAdvances
        where advance.EmployeeId == claim.EmployeeId && advance.CurrencyId == claim.CurrencyId
            && advance.Status == FinanceEmployeeAdvanceStatuses.Approved && advance.RemainingText != "0"
            && database.EmployeeAdvanceMovements.Any(movement => movement.AdvanceId == advance.Id
                && (movement.Kind == FinanceEmployeeAdvanceMovementKinds.Payment
                    || movement.Kind == FinanceEmployeeAdvanceMovementKinds.Receivable)
                // FNS-D284: a payment rejected with its money kept stands as paid (the employee owes the advance).
                && (movement.Status == FinanceEmployeeAdvanceMovementStatuses.Approved
                    || movement.Status == FinanceEmployeeAdvanceMovementStatuses.MoneyKept))
        orderby advance.ApprovedAtUtc, advance.PreparedAtUtc, advance.Id
        select advance;

    /// <summary>The employee's approved advances in the claim's currency whose payment is recorded and not yet decided.</summary>
    private IQueryable<FinanceEmployeeAdvanceRow> AdvancePaymentPendingQuery(FinanceExpenseClaimRow claim) =>
        from advance in database.EmployeeAdvances
        where advance.EmployeeId == claim.EmployeeId && advance.CurrencyId == claim.CurrencyId
            && database.EmployeeAdvanceMovements.Any(movement => movement.AdvanceId == advance.Id
                && movement.Kind == FinanceEmployeeAdvanceMovementKinds.Payment
                && movement.Status == FinanceEmployeeAdvanceMovementStatuses.Pending)
        select advance;

    private async Task<FinanceExpenseClaimPaymentResultV1?> ClaimActorRefusalAsync(FinanceContext context, FinanceExpenseClaimRow claim,
        CancellationToken cancellationToken)
    {
        var employee = await employees.GetAsync(context.CompanyId, claim.EmployeeId, cancellationToken);
        if (employee.Employee is null || employee.Employee.Id != claim.EmployeeId)
            return ClaimPaymentRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        return new[] { claim.EmployeeUserId, employee.Employee.UserId }
                .Any(user => user is { } id && WorkInboxRulesV1.SameUser(id.ToString("D"), context.ActorId))
            ? ClaimPaymentRefused(CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded)
            : null;
    }

    /// <summary>FNS-D11: the cash account covers the outflow now; never clipped.</summary>
    private async Task<(CommandOutcome Outcome, string Code)?> CoverRefusalAsync(FinanceContext context, Guid cash, string amount, Guid currency,
        CancellationToken cancellationToken)
    {
        TreasuryBalanceAnswer? balance;
        try
        {
            balance = await balanceGuard.CheckOutgoingAsync(context, ExpensePaymentSourceKind.Cash, cash, new MoneyText(amount, currency),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            balance = null;
        }

        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
            return (CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        return balance.Outcome == TreasuryBalanceOutcome.Sufficient
            ? null
            : (CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.BalanceInsufficient);
    }

    /// <summary>
    /// The claim's current lines as facts (gross amounts, line order), each with its cost center's department (S49) as the
    /// Settings owner answers now; a department the owner cannot answer stays null (the event is still written).
    /// </summary>
    private async Task<IReadOnlyList<FinanceExpenseClaimLineFactV1>> ClaimLinesAsync(FinanceContext context, FinanceExpenseClaimRow claim,
        CancellationToken cancellationToken)
    {
        var rows = await database.ExpenseClaimLines.AsNoTracking().Where(x => x.ClaimId == claim.Id && x.Revision == claim.LinesRevision)
            .OrderBy(x => x.LineNo).ToListAsync(cancellationToken);
        var departments = new Dictionary<Guid, (Guid? Id, string? Kind)>();
        foreach (var costCenterId in rows.Select(x => x.CostCenterId).Distinct())
            departments[costCenterId] = await DepartmentOfAsync(context, costCenterId, cancellationToken);
        return rows.Select(x => new FinanceExpenseClaimLineFactV1(x.LineNo, x.ExpenseItemId, x.CostCenterId, x.SpentOn, x.AmountText,
            x.ReceiptDocumentId, departments[x.CostCenterId].Id, departments[x.CostCenterId].Kind)).ToArray();
    }

    /// <summary>
    /// S49: the department of a cost center (itself for a department, its parent for a line) and its kind code, from the
    /// Settings owner. An inactive cost center still answers (the line was recorded while it was active); not found,
    /// unavailable, malformed or a refused read answers (null, null).
    /// </summary>
    private async Task<(Guid? Id, string? Kind)> DepartmentOfAsync(FinanceContext context, Guid costCenterId, CancellationToken cancellationToken)
    {
        if (costCenters is null) return (null, null);
        SettingsCostCenterLookupV1 lookup;
        try
        {
            lookup = await costCenters.GetAsync(context.CompanyId, costCenterId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, null);
        }

        if (lookup.Outcome is not (SettingsCostCenterLookupOutcomeV1.Found or SettingsCostCenterLookupOutcomeV1.Inactive)
            || lookup.CostCenter is not { } center || center.Id != costCenterId
            || !Enum.IsDefined(center.DepartmentKind))
            return (null, null);
        Guid? department = center.Level switch
        {
            SettingsCostCenterLevelV1.Department when center.ParentId is null => center.Id,
            SettingsCostCenterLevelV1.Line when center.ParentId is { } parent && parent != Guid.Empty => parent,
            _ => null,
        };
        return department is null ? (null, null) : (department, SettingsCostCenterDepartmentKindsV1.CodeOf(center.DepartmentKind));
    }

    /// <summary>The lines the payment carries: what remains after the offset consumed the first lines in order.</summary>
    private async Task<IReadOnlyList<FinanceExpenseClaimLineFactV1>> PaymentLinesAsync(FinanceContext context, FinanceExpenseClaimRow claim, CancellationToken cancellationToken)
    {
        var offset = (await database.EmployeeAdvanceOffsets.AsNoTracking().Where(x => x.ClaimId == claim.Id).Select(x => x.AmountText)
            .ToListAsync(cancellationToken)).Sum(Value);
        return SplitLines(await ClaimLinesAsync(context, claim, cancellationToken), offset).Remainder;
    }

    /// <summary>The lines frozen on the payment when it was recorded (S49); a malformed store fails, never re-derived.</summary>
    private static IReadOnlyList<FinanceExpenseClaimLineFactV1> StoredLines(FinanceExpenseClaimCashPaymentRow row) =>
        JsonSerializer.Deserialize<FinanceExpenseClaimLineFactV1[]>(row.LinesJson, Json)
        ?? throw new InvalidOperationException("Masraf beyanı ödemesinin satırları okunamadı.");

    /// <summary>ASSUMPTION-FNS142-1: the first <paramref name="first"/> of the lines in line order, and the rest; exact.</summary>
    internal static (IReadOnlyList<FinanceExpenseClaimLineFactV1> First, IReadOnlyList<FinanceExpenseClaimLineFactV1> Remainder) SplitLines(
        IReadOnlyList<FinanceExpenseClaimLineFactV1> lines, decimal first)
    {
        var head = new List<FinanceExpenseClaimLineFactV1>();
        var tail = new List<FinanceExpenseClaimLineFactV1>();
        var left = first;
        foreach (var line in lines)
        {
            var amount = Value(line.Amount);
            var take = Math.Min(amount, Math.Max(left, 0m));
            left -= take;
            if (take > 0m) head.Add(line with { Amount = Canonical(take) });
            if (amount - take > 0m) tail.Add(line with { Amount = Canonical(amount - take) });
        }

        return (head, tail);
    }

    private async Task<FinanceExpenseClaimPaymentResultV1> CompleteClaimPaymentAsync(FinanceContext context, CommandMetadata metadata,
        string command, string keyHash, string payload, FinanceExpenseClaimPaymentViewV1 view, FinanceAuditEnvelope envelope,
        string eventName, string auditAction, string reason, CancellationToken cancellationToken)
    {
        var result = new FinanceExpenseClaimPaymentResultV1(CommandOutcome.Succeeded, view, null, false, context.CorrelationId);
        database.EmployeeAdvanceCommands.Add(new FinanceEmployeeAdvanceCommandRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId, PayloadHash = payload, AdvanceId = null, ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId, RecordedAtUtc = clock.GetUtcNow(),
        });
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventName, ClaimPaymentEntityType, view.Id.ToString("D"), auditAction,
            view.Version == "1" ? null : 1, long.Parse(view.Version, System.Globalization.CultureInfo.InvariantCulture), AuditActorTypes.User,
            context.ActorId, envelope.PermissionCode, envelope.RoleCodes, "{}", JsonSerializer.Serialize(view, Json), reason, null,
            AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (!FinanceTreasuryTransaction.RequiresFullRollback(database))
        {
            database.ChangeTracker.Clear();
            return ClaimPaymentRefused(CommandOutcome.VersionConflict);
        }

        return result;
    }

    private async Task<FinanceExpenseClaimPaymentResultV1?> ClaimPaymentReplayAsync(FinanceContext context, string command, string keyHash,
        string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var prior = await database.EmployeeAdvanceCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null) return null;
        if (await RefusalAsync(context, action, cancellationToken) is { } refusal) return ClaimPaymentRefused(refusal);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return ClaimPaymentRefused(CommandOutcome.IdempotencyConflict);
        try
        {
            return (JsonSerializer.Deserialize<FinanceExpenseClaimPaymentResultV1>(prior.ResultJson, Json) ?? throw new JsonException())
                with { Replayed = true };
        }
        catch (JsonException)
        {
            return ClaimPaymentRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
        }
    }

    private static FinanceExpenseClaimPaymentViewV1 PresentClaimPayment(FinanceExpenseClaimCashPaymentRow row, Guid employeeId,
        IReadOnlyList<FinanceExpenseClaimLineFactV1> lines) =>
        new FinanceExpenseClaimPaymentViewV1(row.Id, row.ClaimId, employeeId, Text(row.Version), row.TreasuryAccountId, row.CurrencyId,
            row.AmountText, row.OccurredOn, row.DocumentNumber,
            row.Status switch
            {
                FinanceEmployeeAdvanceMovementStatuses.Pending => FinanceEmployeeAdvanceMovementStatusV1.Pending,
                FinanceEmployeeAdvanceMovementStatuses.Approved => FinanceEmployeeAdvanceMovementStatusV1.Approved,
                FinanceEmployeeAdvanceMovementStatuses.Rejected => FinanceEmployeeAdvanceMovementStatusV1.Rejected,
                _ => throw new InvalidOperationException("Masraf beyanı ödeme durumu tanınmıyor."),
            },
            row.RecordedBy, row.RecordedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.RejectionReason, row.ReversalOn, lines,
            AccountingPending: true, ReceivableOn: row.ReceivableOn);

    private static FinanceExpenseClaimPaymentResultV1 ClaimPaymentRefused(CommandOutcome outcome, string? code = null) =>
        new FinanceExpenseClaimPaymentResultV1(outcome, null, code);
}
