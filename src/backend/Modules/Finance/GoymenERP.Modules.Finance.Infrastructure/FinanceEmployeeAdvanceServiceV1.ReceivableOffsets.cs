using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// kural FNS-D285. A 10.000 claim offset 4.000 against an advance keeps that offset; its 6.000
/// cash payment rejected while the money was out became the employee's receivable (FNS-D249), and the claim is not paid a
/// second time while that receivable is open. When the claim is valid (approved) and the receivable was opened by the
/// rejection of a payment of this very claim (same employee, same claim, same currency), the claim's open rest is offset ONCE
/// against that receivable by an independent person — never the claim's preparer, savers, approvers, the payment's recorder or
/// decider, or the employee — with the expense payment approve permission. No money moves (no cash or bank movement). A
/// rejected claim, another claim's or another person's receivable, or a closed one is refused. The offset row's unique
/// (company, claim, advance) key holds "once" also under a race; the claim's event is its second offset event (version 2..).
/// </summary>
public sealed partial class FinanceEmployeeAdvanceServiceV1
{
    internal const string ReceivableOffsetCommand = "finance.employee-advance.claim-receivable-offset.v1";

    public async Task<FinanceEmployeeAdvanceOffsetResultV1> OffsetClaimWithReceivableAsync(FinanceContext context, CommandMetadata metadata,
        OffsetFinanceExpenseClaimWithReceivableV1 request, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } refusal) return OffsetRefused(refusal);
        if (!KeyValid(metadata) || request is null || request.ClaimId == Guid.Empty || request.ReceivableId == Guid.Empty
            || !TryVersion(request.ExpectedClaimVersion, out var expectedClaim) || !TryVersion(request.ExpectedReceivableVersion, out var expectedReceivable))
            return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = ReceivableOffsetCommand, request.ClaimId, request.ReceivableId, Claim = expectedClaim,
            Receivable = expectedReceivable });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            var prior = await database.EmployeeAdvanceCommands.AsNoTracking()
                .SingleOrDefaultAsync(x => x.CommandName == ReceivableOffsetCommand && x.IdempotencyKeyHash == keyHash, cancellationToken);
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
            if (claim.Version != expectedClaim) return OffsetRefused(CommandOutcome.VersionConflict);
            // A valid claim only (a rejected or withdrawn claim is no expense), with no live payment.
            if (claim.Status != FinanceExpenseClaimStatuses.Approved
                || await database.ExpenseClaimCashPayments.AsNoTracking().AnyAsync(x => x.ClaimId == claim.Id
                    && x.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected && x.Status != FinanceEmployeeAdvanceMovementStatuses.Reversed, cancellationToken))
                return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ClaimNotOffsettable);

            // The evidence: the receivable was opened by the rejection of a payment of THIS claim, for the same employee and
            // currency, and is still open.
            var receivable = await database.EmployeeAdvances.SingleOrDefaultAsync(x => x.Id == request.ReceivableId, cancellationToken);
            var payment = receivable?.ReceivableSourceKind == FinanceEmployeeReceivableSources.ClaimPayment && receivable.ReceivableSourceId is { } source
                ? await database.ExpenseClaimCashPayments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == source, cancellationToken)
                : null;
            if (receivable is null || payment is null || payment.ClaimId != claim.Id
                || payment.Status != FinanceEmployeeAdvanceMovementStatuses.Rejected
                || receivable.EmployeeId != claim.EmployeeId || receivable.CurrencyId != claim.CurrencyId
                || receivable.Status != FinanceEmployeeAdvanceStatuses.Approved || Value(receivable.RemainingText) <= 0m)
                return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReceivableNotThisClaim);
            if (receivable.Version != expectedReceivable) return OffsetRefused(CommandOutcome.VersionConflict);

            // The independent person (shared rule, people not roles), read inside this transaction.
            var employee = await employees.GetAsync(context.CompanyId, claim.EmployeeId, cancellationToken);
            if (employee.Employee is null || employee.Employee.Id != claim.EmployeeId)
                return OffsetRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            var workers = new List<string?> { claim.PreparedBy, claim.LastSavedBy, claim.SubmittedBy, claim.FirstApprovedBy, claim.ApprovedBy,
                payment.RecordedBy, payment.DecidedBy, claim.EmployeeUserId?.ToString("D"), employee.Employee.UserId?.ToString("D") };
            workers.AddRange(await ClaimSaversAsync(claim.Id, cancellationToken));
            if (!IndependentPersonV1.MayDecide(context.ActorId, workers.Where(x => !string.IsNullOrWhiteSpace(x))))
                return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.EarlierHandlerExcluded);

            var offsets = await database.EmployeeAdvanceOffsets.AsNoTracking().Where(x => x.ClaimId == claim.Id).ToListAsync(cancellationToken);
            if (offsets.Any(x => x.AdvanceId == receivable.Id))
                return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ClaimNotOffsettable);
            // inceleme: a refund of this receivable still waiting is decided first.
            if (await database.EmployeeAdvanceMovements.AsNoTracking().AnyAsync(x => x.AdvanceId == receivable.Id
                    && x.Kind == FinanceEmployeeAdvanceMovementKinds.Refund && x.Status == FinanceEmployeeAdvanceMovementStatuses.Pending, cancellationToken))
                return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.ReceivableRefundPending);
            // inceleme: the event version is fixed by definition — the general offset (never against the claim's own
            // receivables) is the claim's version 1; its offsets against its own receivables are 2, 3, ... in their order.
            var claimPayments = database.ExpenseClaimCashPayments.AsNoTracking().Where(x => x.ClaimId == claim.Id).Select(x => (Guid?)x.Id);
            var ownReceivables = await database.EmployeeAdvances.AsNoTracking()
                .Where(x => x.ReceivableSourceKind == FinanceEmployeeReceivableSources.ClaimPayment && claimPayments.Contains(x.ReceivableSourceId))
                .Select(x => x.Id).ToListAsync(cancellationToken);
            var eventVersion = FinanceEmployeeAdvanceOffsetVersions.FirstOwnReceivable + offsets.Count(x => ownReceivables.Contains(x.AdvanceId));
            var earlier = offsets.Sum(x => Value(x.AmountText));
            var due = Value(claim.TotalText) - earlier;
            if (due <= 0m) return OffsetRefused(CommandOutcome.ValidationFailed, FinanceEmployeeAdvanceCodesV1.NothingToOffset);

            if (!FinanceBusinessDay.TryToday(clock, out var offsetOn))
                return OffsetRefused(CommandOutcome.Unavailable, FinanceEmployeeAdvanceCodesV1.Unavailable);
            var period = await periodRule.CheckAsync(context, offsetOn, null, clock.GetUtcNow(), cancellationToken);
            if (period.Outcome != RecordPeriodOutcome.Open)
                return OffsetRefused(period.Outcome == RecordPeriodOutcome.Unavailable ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                    period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode);
            if (await RefusalAsync(context, FinanceAction.ApproveExpensePayment, cancellationToken) is { } late) return OffsetRefused(late);

            var now = clock.GetUtcNow();
            var before = JsonSerializer.Serialize(Image(receivable), Json);
            var remaining = Value(receivable.RemainingText);
            var take = Math.Min(remaining, due);
            receivable.RemainingText = Canonical(remaining - take);
            receivable.Version = checked(receivable.Version + 1);
            database.EmployeeAdvanceOffsets.Add(new FinanceEmployeeAdvanceOffsetRow
            {
                CompanyId = context.CompanyId, ClaimId = claim.Id, AdvanceId = receivable.Id, Sequence = offsets.Count + 1,
                AmountText = Canonical(take), RecordedBy = context.ActorId, RecordedAtUtc = now,
            });
            var parts = new List<FinanceEmployeeAdvanceOffsetPartV1>
            {
                new(receivable.Id, Canonical(take), receivable.RemainingText, ClosingSourceOf(receivable)),
            };
            var rest = SplitLines(await ClaimLinesAsync(context, claim, cancellationToken), earlier).Remainder;
            var view = new FinanceEmployeeAdvanceOffsetViewV1(claim.Id, claim.EmployeeId, claim.CurrencyId, claim.TotalText,
                Canonical(take), Canonical(due - take), parts, context.ActorId, now, AccountingPending: true, SplitLines(rest, take).First, offsetOn);
            var result = new FinanceEmployeeAdvanceOffsetResultV1(CommandOutcome.Succeeded, view, null, false, context.CorrelationId);
            FinanceFinancialMovementOutboxV1.EmployeeAdvanceOffset(database, context, view, eventVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            database.EmployeeAdvanceCommands.Add(new FinanceEmployeeAdvanceCommandRow
            {
                Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = ReceivableOffsetCommand, IdempotencyKeyHash = keyHash,
                ActorId = context.ActorId, PayloadHash = payload, AdvanceId = receivable.Id,
                ResultJson = JsonSerializer.Serialize(result, Json), CorrelationId = context.CorrelationId, RecordedAtUtc = now,
            });
            audit.Enqueue(new AuditEventDraft(context.CompanyId, ReceivableOffsetCommand, OffsetEntityType, claim.Id.ToString("D"),
                "OffsetClaimWithReceivable", null, offsets.Count + 1, AuditActorTypes.User, context.ActorId,
                FinancePermissionNames.ExpensePaymentApprove, permissions.RoleCodesOf(FinanceAction.ApproveExpensePayment), before,
                JsonSerializer.Serialize(view, Json), "Masraf beyanının kalanı kendi reddedilen ödemesinden doğan alacaktan mahsup edildi.",
                null, AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
                context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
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

    /// <summary>Everyone whose save of the claim's draft succeeded (stored command answers).</summary>
    private async Task<IReadOnlyList<string>> ClaimSaversAsync(Guid claimId, CancellationToken cancellationToken) =>
        await database.ExpenseClaimCommands.AsNoTracking().Where(x => x.ClaimId == claimId).Select(x => x.ActorId).Distinct()
            .ToListAsync(cancellationToken);
}

/// <summary>
/// inceleme (FNS-D285): the source version of a claim's offset events, fixed by definition — the general offset (against
/// paid advances and other receivables, never the claim's own) is version 1; the offsets against the receivables of the
/// claim's own rejected payments are 2, 3, ... in their order. One general offset per claim; one offset per own receivable.
/// </summary>
internal static class FinanceEmployeeAdvanceOffsetVersions
{
    internal const int General = 1;
    internal const int FirstOwnReceivable = 2;
}
