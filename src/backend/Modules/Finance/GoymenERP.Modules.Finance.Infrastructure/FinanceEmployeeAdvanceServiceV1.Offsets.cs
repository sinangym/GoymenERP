using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-15 3b-2 d (kural, S28.3 = a; decision "offsetting creates no
/// new money movement"): an approved expense claim is offset against the employee's PAID advances (an approved payment) in
/// the same company and currency, the oldest open advance first; the excess moves to the next. The part no advance covers
/// stays for the claim's own payment. A claim is offset once. Recorded with the expense payment record permission (the
/// offset stands in for paying that part); never by the employee. The offset publishes one event (expense debit / employee
/// advance credit); the claim itself publishes none, so the expense is never carried twice.
/// </summary>
public sealed partial class FinanceEmployeeAdvanceServiceV1
{
    internal const string OffsetCommand = "finance.employee-advance.claim-offset.v1";
    /// <summary>
    /// The audit entity of an offset: one per claim (a claim is offset once), keyed by the claim id, so EntityType and EntityId
    /// name the same record.
    /// </summary>
    private const string OffsetEntityType = "Finance.ExpenseClaimAdvanceOffset";

    public async Task<FinanceEmployeeAdvanceOffsetResultV1> OffsetClaimAsync(FinanceContext context, CommandMetadata metadata,
        OffsetFinanceExpenseClaimV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is { } refusal) return OffsetRefused(refusal);
        if (!KeyValid(metadata) || request is null || request.ClaimId == Guid.Empty || !TryVersion(request.ExpectedClaimVersion, out var expected))
            return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = OffsetCommand, request.ClaimId, Expected = expected });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            var prior = await database.EmployeeAdvanceCommands.AsNoTracking()
                .SingleOrDefaultAsync(x => x.CommandName == OffsetCommand && x.IdempotencyKeyHash == keyHash, cancellationToken);
            if (prior is not null)
            {
                if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return OffsetRefused(CommandOutcome.IdempotencyConflict);
                try
                {
                    return (JsonSerializer.Deserialize<FinanceEmployeeAdvanceOffsetResultV1>(prior.ResultJson, Json) ?? throw new JsonException())
                        with { Replayed = true };
                }
                catch (JsonException)
                {
                    return OffsetRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
                }
            }

            var claim = await database.ExpenseClaims.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.ClaimId, cancellationToken);
            if (claim is null) return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NotFound);
            if (claim.Version != expected) return OffsetRefused(CommandOutcome.VersionConflict);
            // Offset first, then pay: a claim with a live (not rejected) payment is no longer offset.
            if (claim.Status != FinanceExpenseClaimStatuses.Approved
                || await database.EmployeeAdvanceOffsets.AsNoTracking().AnyAsync(x => x.ClaimId == claim.Id, cancellationToken)
                || await database.ExpenseClaimCashPayments.AsNoTracking().AnyAsync(x => x.ClaimId == claim.Id
                    && x.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected && x.Status != FinanceEmployeeAdvanceMovementStatuses.Reversed, cancellationToken))
                return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ClaimNotOffsettable);

            var employee = await employees.GetAsync(context.CompanyId, claim.EmployeeId, cancellationToken);
            if (employee.Employee is null || employee.Employee.Id != claim.EmployeeId)
                return OffsetRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            if (new[] { claim.EmployeeUserId, employee.Employee.UserId }
                .Any(user => user is { } id && WorkInboxRulesV1.SameUser(id.ToString("D"), context.ActorId)))
                return OffsetRefused(CommandOutcome.Denied, FinanceEmployeeAdvanceCodesV1.ActorExcluded);

            // S28.3: the employee's paid advances in the claim's currency with a remainder, oldest approval first.
            var paid = await PaidOpenAdvancesQuery(claim).ToListAsync(cancellationToken);
            // FNS-D285: the receivable this claim's own rejected payment opened is offset only by an independent person
            // (OffsetClaimWithReceivableAsync), never here.
            var ownPayments = (await database.ExpenseClaimCashPayments.AsNoTracking().Where(x => x.ClaimId == claim.Id).Select(x => x.Id)
                .ToListAsync(cancellationToken)).ToHashSet();
            // kural: a refund waiting for its approval is reserved; the offset takes only what is left beside it.
            var paidIds = paid.Select(x => x.Id).ToList();
            var reserved = (await database.EmployeeAdvanceMovements.AsNoTracking()
                    .Where(x => paidIds.Contains(x.AdvanceId) && x.Kind == FinanceEmployeeAdvanceMovementKinds.Refund
                        && x.Status == FinanceEmployeeAdvanceMovementStatuses.Pending)
                    .Select(x => new { x.AdvanceId, x.AmountText }).ToListAsync(cancellationToken))
                .GroupBy(x => x.AdvanceId).ToDictionary(x => x.Key, x => x.Sum(y => Value(y.AmountText)));
            decimal Available(FinanceEmployeeAdvanceRow advance) => Value(advance.RemainingText) - reserved.GetValueOrDefault(advance.Id);
            var open = paid.Where(advance => Available(advance) > 0m
                && !(advance.ReceivableSourceKind == FinanceEmployeeReceivableSources.ClaimPayment
                    && advance.ReceivableSourceId is { } source && ownPayments.Contains(source))).ToList();
            if (open.Count == 0) return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NothingToOffset);

            // inceleme: the offset is dated on today's business day and refused in a closed period, like the other records.
            if (!FinanceBusinessDay.TryToday(clock, out var offsetOn))
                return OffsetRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            var period = await periodRule.CheckAsync(context, offsetOn, null, clock.GetUtcNow(), cancellationToken);
            if (period.Outcome != RecordPeriodOutcome.Open)
                return OffsetRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                    period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);

            if (await RefusalAsync(context, FinanceAction.RecordExpensePayment, cancellationToken) is { } late) return OffsetRefused(late);
            var now = clock.GetUtcNow();
            var left = Value(claim.TotalText);
            var parts = new List<FinanceEmployeeAdvanceOffsetPartV1>();
            var before = JsonSerializer.Serialize(open.Select(Image).ToArray(), Json);
            foreach (var advance in open)
            {
                if (left <= 0m) break;
                var remaining = Value(advance.RemainingText);
                var take = Math.Min(Available(advance), left);
                left -= take;
                advance.RemainingText = Canonical(remaining - take);
                advance.Version = checked(advance.Version + 1);
                database.EmployeeAdvanceOffsets.Add(new FinanceEmployeeAdvanceOffsetRow
                {
                    CompanyId = context.CompanyId, ClaimId = claim.Id, AdvanceId = advance.Id, Sequence = parts.Count + 1,
                    AmountText = Canonical(take), RecordedBy = context.ActorId, RecordedAtUtc = now,
                });
                parts.Add(new FinanceEmployeeAdvanceOffsetPartV1(advance.Id, Canonical(take), advance.RemainingText, ClosingSourceOf(advance)));
            }

            var offsetTotal = Value(claim.TotalText) - left;
            var view = new FinanceEmployeeAdvanceOffsetViewV1(claim.Id, claim.EmployeeId, claim.CurrencyId, claim.TotalText,
                Canonical(offsetTotal), Canonical(left), parts, context.ActorId, now, AccountingPending: true,
                SplitLines(await ClaimLinesAsync(context, claim, cancellationToken), offsetTotal).First, offsetOn);
            var result = new FinanceEmployeeAdvanceOffsetResultV1(CommandOutcome.Succeeded, view, null, false, context.CorrelationId);
            FinanceFinancialMovementOutboxV1.EmployeeAdvanceOffset(database, context, view);
            database.EmployeeAdvanceCommands.Add(new FinanceEmployeeAdvanceCommandRow
            {
                Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = OffsetCommand, IdempotencyKeyHash = keyHash,
                ActorId = context.ActorId, PayloadHash = payload, AdvanceId = parts[0].AdvanceId,
                ResultJson = JsonSerializer.Serialize(result, Json), CorrelationId = context.CorrelationId, RecordedAtUtc = now,
            });
            audit.Enqueue(new AuditEventDraft(context.CompanyId, "finance.employee-advance.claim-offset.v1", OffsetEntityType, claim.Id.ToString("D"),
                "OffsetClaim", null, 1, AuditActorTypes.User, context.ActorId, FinancePermissionNames.ExpensePaymentRecord,
                permissions.RoleCodesOf(FinanceAction.RecordExpensePayment), before, JsonSerializer.Serialize(view, Json),
                "Masraf beyanı avanstan mahsup edildi.", null, AuditAiInvolvement.None, null, correlation.SourceChannel,
                correlation.ClientIpAddress, correlation.UserAgent, context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
            try
            {
                await database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException) when (!FinanceTreasuryTransaction.RequiresFullRollback(database))
            {
                database.ChangeTracker.Clear();
                return OffsetRefused(CommandOutcome.VersionConflict);
            }

            return result;
        }, () => Task.FromResult(OffsetRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private static FinanceEmployeeAdvanceOffsetResultV1 OffsetRefused(CommandOutcome outcome, string? code = null) =>
        new FinanceEmployeeAdvanceOffsetResultV1(outcome, null, code);
}
