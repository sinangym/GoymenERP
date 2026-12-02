using System.Data.Common;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    // Real provider/native owner/actual same-scoped Audit writer. These sources have NOT been executed.
    [SqlServerFact]
    public async Task Noncash_bank_own_compensation_and_partial_repayments_keep_one_actual_bank_leg_and_original_replay()
    {
        await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
        var original = await NonCashActualApprove(run, NonCashActualClaim(account, bank, "claim"), "claim");
        await NonCashActualBalance(run, bank, "1000.00", "1000.01");
        await using (var maker = run.OpenMovement(Maker))
        {
            var unbacked = await maker.Service.ProposeAsync(maker.Context, Key("unbacked-principal-p"),
                NonCashActualPayment(account, bank, original.Resource!.Id, "unbacked-principal", "100.00", "1.00"), default);
            Assert.Equal(CommandOutcome.ValidationFailed, unbacked.Outcome);
            Assert.Contains(unbacked.Issues, issue => issue.Field == "components"
                && issue.Code == FinanceCreditNonCashActualPolicyV1.InvalidSettlementCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a", ("@a", account.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", original.Resource!.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands WHERE KeyHash=@k", ("@k", FinanceCommandKeys.Hash("unbacked-principal-p"))));
        await NonCashActualBalance(run, bank, "1000.00", "1000.01");
        var first = await NonCashActualApprove(run, NonCashActualPayment(account, bank, original.Resource!.Id, "pay-1", "40.00", "41.00"), "pay-1");
        await NonCashActualApprove(run, NonCashActualPayment(account, bank, original.Resource.Id, "pay-2", "60.00", "61.00"), "pay-2");
        await NonCashActualBalance(run, bank, "898.00", "898.01");
        await using (var restarted = new MovementDecisionScope(run))
        {
            var replay = await restarted.Decide(first.Resource!.Id, "pay-1-a", true);
            Assert.True(replay.IsReplay); Assert.Equal(first.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(JsonSerializer.Serialize(first.Resource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
            restarted.AssertClean();
        }
        await using (var maker = run.OpenMovement(Maker))
        {
            var excess = await maker.Service.ProposeAsync(maker.Context, Key("pay-excess"),
                NonCashActualPayment(account, bank, original.Resource.Id, "pay-3", "0.01", "1.01"), default);
            Assert.Equal(CommandOutcome.ValidationFailed, excess.Outcome);
            Assert.Contains(excess.Issues, x => x.Code == "credit_non_cash_repayment_exceeds_remaining_principal");
        }
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM finance.CreditMovements WHERE Id=@id", ("@id", original.Resource.Id)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a AND Status=2", ("@a", account.Id)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId IN (SELECT Id FROM finance.CreditMovements WHERE CreditAccountId=@a)", ("@a", account.Id)));
        await NonCashActualNoMoneyCopies(run);
    }

    [SqlServerFact]
    public async Task Noncash_direct_debit_settles_only_explicit_principal_and_actual_bank_reference_cannot_move_to_another_credit()
    {
        await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
        var source = NonCashActualClaim(account, bank, "direct", CreditNonCashFundingV1.CompanyDirectDebit, "40.00", "48.00");
        var original = await NonCashActualApprove(run, source, "direct");
        var other = await NonCashActualSecondAccount(run);
        await using (var maker = run.OpenMovement(Maker))
        {
            var duplicate = NonCashActualClaim(other, bank, "other-occurrence", CreditNonCashFundingV1.CompanyDirectDebit, "40.00", "48.00")
                with { BankEffect = source.BankEffect };
            var refused = await maker.Service.ProposeAsync(maker.Context, Key("duplicate-bank"), duplicate, default);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Contains(refused.Issues, x => x.Code == "credit_non_cash_bank_payment_already_recorded");
            var duplicateOccurrence = source with { CreditAccountId = other.Id, SourceDocument = source.SourceDocument with { Revision = "2" }, BankEffect = source.BankEffect! with { SourceReference = "another-bank-line" } };
            var repeated = await maker.Service.ProposeAsync(maker.Context, Key("duplicate-occurrence"), duplicateOccurrence, default);
            Assert.Equal(CommandOutcome.ValidationFailed, repeated.Outcome);
            Assert.Contains(repeated.Issues, x => x.Code == "credit_non_cash_occurrence_already_recorded");
        }
        await NonCashActualApprove(run, NonCashActualPayment(account, bank, original.Resource!.Id, "rest", "60.00", "61.00"), "rest");
        await NonCashActualBalance(run, bank, "891.00", "891.01");
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a", ("@a", account.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a", ("@a", other.Id)));
        await NonCashActualNoMoneyCopies(run);
    }

    [SqlServerFact]
    public async Task Noncash_two_SQL_sessions_cannot_both_settle_the_same_remaining_principal_and_loser_never_mutates_twice()
    {
        await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
        var original = await NonCashActualApprove(run, NonCashActualClaim(account, bank, "race-debt"), "race-debt");
        var a = await NonCashActualPropose(run, NonCashActualPayment(account, bank, original.Resource!.Id, "race-a", "60", "61"), "race-a-p");
        var b = await NonCashActualPropose(run, NonCashActualPayment(account, bank, original.Resource.Id, "race-b", "60", "61"), "race-b-p");
        var barrier = new NonCashActualRangeBarrier(); var saveA = new MovementDecisionSave(a); var saveB = new MovementDecisionSave(b);
        await using var first = new MovementDecisionScope(run, save: saveA, extra: barrier);
        await using var second = new MovementDecisionScope(run, save: saveB, extra: barrier);
        var results = await Task.WhenAll(first.Decide(a, "race-a-a", true), second.Decide(b, "race-b-a", true));
        Assert.Equal(2, barrier.Reads); Assert.Single(results, x => x.Outcome == CommandOutcome.Succeeded);
        Assert.Single(results, x => x.Outcome == CommandOutcome.VersionConflict);
        var winner = results[0].Outcome == CommandOutcome.Succeeded ? 0 : 1; var loser = 1 - winner;
        var attempts = new[] { saveA.Attempts, saveB.Attempts };
        Assert.Equal(1, attempts[winner]); Assert.InRange(attempts[loser], 0, 1); // The real deadlock may precede EF Save in the actual Audit flush; neither path retries mutation.
        first.AssertClean(); second.AssertClean();
        var ids = new[] { a, b }; var keys = new[] { "race-a-a", "race-b-a" };
        await using var restarted = new MovementDecisionScope(run);
        var refused = await restarted.Decide(ids[loser], keys[loser], true);
        Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        Assert.Contains(refused.Issues, x => x.Code == "credit_non_cash_repayment_exceeds_remaining_principal");
        var replay = await restarted.Decide(ids[winner], keys[winner], true);
        Assert.True(replay.IsReplay); Assert.Equal(results[winner].OriginalCorrelationId, replay.OriginalCorrelationId); restarted.AssertClean();
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE Id IN (@a,@b) AND Status=2", ("@a", a), ("@b", b)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId IN (@a,@b)", ("@a", a), ("@b", b)));
        await NonCashActualBalance(run, bank, "939", "939.01"); await NonCashActualNoMoneyCopies(run);
    }

    [SqlServerFact]
    public async Task Noncash_retained_range_read_revalidates_company_actor_membership_permission_and_completed_cancellation_before_mutation()
    {
        foreach (var fault in new[] { "company", "actor", "membership", "permission", "cancellation" })
        {
            await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
            var id = await NonCashActualPropose(run, NonCashActualClaim(account, bank, "late-read"), "late-read-p");
            var boundary = new NonCashActualRangeBoundary(); var save = new MovementDecisionSave(id);
            await using var scope = new MovementDecisionScope(run, save: save, extra: boundary);
            using var cancellation = new CancellationTokenSource(); var denied = false;
            scope.Permission.Check = () => denied ? PermissionDecision.Denied : PermissionDecision.Allowed;
            boundary.AfterRead = () =>
            {
                if (fault == "company") scope.Company.Set(CompanyB);
                if (fault == "actor") scope.User.Actor = Maker;
                if (fault == "membership") scope.User.Member = false;
                if (fault == "permission") denied = true;
                if (fault == "cancellation") cancellation.Cancel();
            };
            var context = new FinanceContext(CompanyA, Checker, scope.OriginalCorrelation, null);
            if (fault == "cancellation")
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.DecideAsync(context, Key("late-read-a"), new(id, "1", true, null), cancellation.Token));
            else Assert.Equal(CommandOutcome.Denied, (await scope.Decide(id, "late-read-a", true)).Outcome);
            Assert.Equal(1, boundary.Reads); Assert.Equal(0, save.Attempts); scope.AssertClean();
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditMovements WHERE Id=@id", ("@id", id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands WHERE KeyHash=@k", ("@k", FinanceCommandKeys.Hash("late-read-a"))));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", id)));
            boundary.AfterRead = null; denied = false; scope.Company.Set(CompanyA); scope.User.Actor = Checker; scope.User.Member = true;
            var success = await scope.Decide(id, "late-read-a", true); Assert.Equal(CommandOutcome.Succeeded, success.Outcome); Assert.False(success.IsReplay);
            Assert.True((await scope.Decide(id, "late-read-a", true)).IsReplay); Assert.Equal(1, save.Attempts); scope.AssertClean();
        }
    }

    [SqlServerFact]
    public async Task Noncash_owned_after_save_and_precommit_refusals_roll_back_while_postcommit_refusal_retains_original_key_once()
    {
        foreach (var phase in new[] { "after-save", "precommit", "postcommit", "cancel-after-save" })
        {
            await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
            var finalSavedFence = 0;
            if (phase == "precommit")
            {
                var calibrationId = await NonCashActualPropose(run, NonCashActualClaim(account, bank, "calibration"), "calibration-p");
                var calibrationSave = new MovementDecisionSave(calibrationId); var calibrationCommit = new NonCashActualCommitBoundary();
                await using var calibration = new MovementDecisionScope(run, save: calibrationSave, extra: calibrationCommit);
                var observations = 0;
                calibration.Permission.Check = () => { if (calibrationSave.Saved) observations++; return PermissionDecision.Allowed; };
                calibrationCommit.BeforeCommit = () => finalSavedFence = observations;
                Assert.Equal(CommandOutcome.Succeeded, (await calibration.Decide(calibrationId, "calibration-a", true)).Outcome);
                Assert.True(finalSavedFence > 0); calibration.AssertClean();
            }
            var id = await NonCashActualPropose(run, NonCashActualClaim(account, bank, phase), phase + "-p");
            var save = new MovementDecisionSave(id); var boundary = new NonCashActualCommitBoundary();
            await using var scope = new MovementDecisionScope(run, save: save, extra: boundary); using var cancellation = new CancellationTokenSource();
            var armed = true; var fired = false; var savedFences = 0;
            scope.Permission.Check = () =>
            {
                if (save.Saved) savedFences++;
                if (!armed || !save.Saved || phase == "postcommit"
                    || phase == "precommit" && savedFences < finalSavedFence) return PermissionDecision.Allowed;
                fired = true; if (phase == "cancel-after-save") { cancellation.Cancel(); return PermissionDecision.Allowed; }
                return PermissionDecision.Denied;
            };
            boundary.AfterCommit = () => { if (armed && phase == "postcommit") { fired = true; scope.Permission.Check = () => PermissionDecision.Denied; } };
            var context = new FinanceContext(CompanyA, Checker, scope.OriginalCorrelation, null); var request = new CreditMovementDecisionV1(id, "1", true, null);
            if (phase == "cancel-after-save")
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.DecideAsync(context, Key("late-actual-a"), request, cancellation.Token));
            else Assert.Equal(CommandOutcome.Denied, (await scope.Decide(id, "late-actual-a", true)).Outcome);
            Assert.True(fired); Assert.True(save.Saved); scope.AssertClean();
            if (phase == "precommit") Assert.Equal(finalSavedFence, savedFences); // Calibrated last native permission fence before the actual Commit call.
            var durable = phase == "postcommit";
            Assert.Equal(durable ? 2 : 1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditMovements WHERE Id=@id", ("@id", id)));
            Assert.Equal(durable ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", id)));
            Assert.Equal(durable ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands WHERE KeyHash=@k", ("@k", FinanceCommandKeys.Hash("late-actual-a"))));
            Assert.Equal(durable ? 1 : 0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.CreditMovement' AND EntityId=@id AND EventType=N'finance.credit-movement.approved.v1'", ("@id", id.ToString("D"))));
            armed = false; scope.Permission.Check = null;
            var recovered = await scope.Decide(id, "late-actual-a", true);
            Assert.Equal(CommandOutcome.Succeeded, recovered.Outcome); Assert.Equal(durable, recovered.IsReplay);
            Assert.Equal(scope.OriginalCorrelation, recovered.OriginalCorrelationId);
            Assert.True((await scope.Decide(id, "late-actual-a", true)).IsReplay); scope.AssertClean();
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", id)));
        }
    }

    [SqlServerFact]
    public async Task Noncash_legacy_cash_kinds_are_refused_without_affecting_opening_or_accrual_or_creating_money()
    {
        await using var run = await Run.StartAsync(); var account = await ApprovedGroupMovementAccount(run, CreditAccountGroup.NonCash);
        foreach (var kind in new[] { CreditMovementKindV1.Drawdown, CreditMovementKindV1.Repayment })
        {
            await using var maker = run.OpenMovement(Maker);
            var answer = await maker.Service.ProposeAsync(maker.Context, Key("legacy-" + kind), ActualInput(account) with { Kind = kind }, default);
            Assert.Equal(CommandOutcome.ValidationFailed, answer.Outcome);
            Assert.Contains(answer.Issues, x => x.Code == "credit_non_cash_actual_kind_required");
        }
        await NonCashActualApprove(run, ActualInput(account) with { Kind = CreditMovementKindV1.InterestAccrual, Components = [new("commission", "1", null)] }, "legacy-accrual");
        await NonCashActualApprove(run, ActualInput(account) with { Kind = CreditMovementKindV1.OpeningBalance, SourceDocument = new("SENTETIK historical opening", new(2026, 11, 16), "1") }, "legacy-opening");
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements WHERE CreditAccountId=@a", ("@a", account.Id)));
        await NonCashActualNoMoneyCopies(run);
    }

    [SqlServerFact]
    public async Task Noncash_migration_Down_refuses_retained_compensation_and_repayment_without_losing_native_facts()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddNonCashCreditActuals().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard); // A store without either new kind is safe for this first guard.
        var (account, bank) = await NonCashActualSetup(run);
        var original = await NonCashActualApprove(run, NonCashActualClaim(account, bank, "down-claim"), "down-claim");
        Assert.Equal(52362, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        var payment = await NonCashActualApprove(run, NonCashActualPayment(account, bank, original.Resource!.Id, "down-pay", "1", "2"), "down-pay");
        var before = await run.ScalarAsync<string>("SELECT (SELECT Id,Version,Status,SourceJson,SourceIdentityHash FROM finance.CreditMovements WHERE CreditAccountId=@a ORDER BY Id FOR JSON PATH)", ("@a", account.Id));
        var commands = await run.ScalarAsync<string>("SELECT (SELECT Command,KeyHash,ActorId,PayloadHash,ResultJson FROM finance.CreditMovementCommands WHERE CompanyId=@c ORDER BY Command,KeyHash FOR JSON PATH)", ("@c", CompanyA));
        Assert.Equal(52362, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(before, await run.ScalarAsync<string>("SELECT (SELECT Id,Version,Status,SourceJson,SourceIdentityHash FROM finance.CreditMovements WHERE CreditAccountId=@a ORDER BY Id FOR JSON PATH)", ("@a", account.Id)));
        Assert.Equal(commands, await run.ScalarAsync<string>("SELECT (SELECT Command,KeyHash,ActorId,PayloadHash,ResultJson FROM finance.CreditMovementCommands WHERE CompanyId=@c ORDER BY Command,KeyHash FOR JSON PATH)", ("@c", CompanyA)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId IN (@a,@b)", ("@a", original.Resource.Id), ("@b", payment.Resource!.Id)));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.CreditMovement' AND EntityId IN (@a,@b)", ("@a", original.Resource.Id.ToString("D")), ("@b", payment.Resource.Id.ToString("D"))));
    }

    [SqlServerFact]
    public async Task Noncash_and_legacy_credit_bank_legs_refuse_the_same_actual_reference_in_both_directions_and_replay_original_keys()
    {
        foreach (var kind in new[] { CreditMovementKindV1.Drawdown, CreditMovementKindV1.Repayment })
        foreach (var actualKind in new[] { CreditMovementKindV1.NonCashCompensation, CreditMovementKindV1.NonCashRepayment })
        foreach (var legacyFirst in new[] { true, false })
        {
            await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
            var cash = await NonCashCrossLegacyAccount(run);
            var actual = NonCashActualClaim(account, bank, "cross-actual", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48");
            if (actualKind == CreditMovementKindV1.NonCashRepayment)
            {
                var debt = await NonCashActualApprove(run, NonCashActualClaim(account, bank, "cross-original"), "cross-original");
                actual = NonCashActualPayment(account, bank, debt.Resource!.Id, "cross-actual", "40", "41");
            }
            var legacy = NonCashCrossLegacySource(cash, kind, bank, actual.BankEffect!.SourceReference);
            var first = await NonCashActualApprove(run, legacyFirst ? legacy : actual, "cross-first");
            await using (var maker = run.OpenMovement(Maker))
            {
                var refused = await maker.Service.ProposeAsync(maker.Context, Key("cross-second-p"), legacyFirst ? actual : legacy, default);
                Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
                Assert.Contains(refused.Issues, x => x.Code == "credit_non_cash_bank_payment_already_recorded");
            }
            await using var restarted = new MovementDecisionScope(run);
            var replay = await restarted.Decide(first.Resource!.Id, "cross-first-a", true);
            Assert.True(replay.IsReplay); Assert.Equal(first.OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(JsonSerializer.Serialize(first.Resource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
            restarted.AssertClean();
            var expected = actualKind == CreditMovementKindV1.NonCashRepayment ? 3 : 2; // Native funding, optional retained debt, one accepted actual.
            Assert.Equal(expected, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements"));
            Assert.Equal(expected, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands WHERE KeyHash=@k", ("@k", FinanceCommandKeys.Hash("cross-second-p"))));
            await NonCashActualNoMoneyCopies(run);
        }
    }

    [SqlServerFact]
    public async Task Noncash_and_legacy_simultaneous_SQL_proposals_reserve_one_cross_kind_bank_identity_without_a_mutation_retry()
    {
        await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
        var cash = await NonCashCrossLegacyAccount(run);
        var actual = NonCashActualClaim(account, bank, "race-cross-actual", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48");
        var legacy = NonCashCrossLegacySource(cash, CreditMovementKindV1.Repayment, bank, actual.BankEffect!.SourceReference);
        var barrier = new NonCashCrossRangeBarrier();
        await using var a = NonCashCrossProposalScope(run, barrier); await using var b = NonCashCrossProposalScope(run, barrier);
        var results = await Task.WhenAll(
            a.Service.ProposeAsync(a.Context, Key("race-cross-legacy-p"), legacy, default),
            b.Service.ProposeAsync(b.Context, Key("race-cross-actual-p"), actual, default));
        Assert.Equal(2, barrier.Reads); Assert.Single(results, x => x.Outcome == CommandOutcome.Succeeded);
        Assert.Single(results, x => x.Outcome == CommandOutcome.Unavailable); // Real SERIALIZABLE deadlock: native Propose suppresses and never retries mutation.
        Assert.False(a.Database.ChangeTracker.HasChanges()); Assert.False(b.Database.ChangeTracker.HasChanges());
        Assert.Null(a.Database.Database.CurrentTransaction); Assert.Null(b.Database.Database.CurrentTransaction);
        var winner = results[0].Outcome == CommandOutcome.Succeeded ? 0 : 1; var loser = 1 - winner;
        var sources = new[] { legacy, actual }; var keys = new[] { "race-cross-legacy-p", "race-cross-actual-p" };
        await using (var retry = run.OpenMovement(Maker))
        {
            var refused = await retry.Service.ProposeAsync(retry.Context, Key(keys[loser]), sources[loser], default);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Contains(refused.Issues, x => x.Code == "credit_non_cash_bank_payment_already_recorded");
            var replay = await retry.Service.ProposeAsync(retry.Context, Key(keys[winner]), sources[winner], default);
            Assert.True(replay.IsReplay); Assert.Equal(results[winner].OriginalCorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(results[winner].Resource!.Id, replay.Resource!.Id);
        }
        var id = results[winner].Resource!.Id;
        await using (var checker = new MovementDecisionScope(run))
        {
            var approved = await checker.Decide(id, "race-cross-winner-a", true); Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
            Assert.True((await checker.Decide(id, "race-cross-winner-a", true)).IsReplay); checker.AssertClean();
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovements"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands WHERE KeyHash IN (@a,@b)",
            ("@a", FinanceCommandKeys.Hash(keys[0])), ("@b", FinanceCommandKeys.Hash(keys[1]))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", id)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Finance.CreditMovement' AND EntityId=@id", ("@id", id.ToString("D"))));
        await NonCashActualNoMoneyCopies(run);
    }

    [SqlServerFact]
    public async Task Noncash_cross_kind_bank_range_revalidates_after_actual_SQL_await_before_native_approval_mutation()
    {
        foreach (var cancellation in new[] { false, true })
        {
            await using var run = await Run.StartAsync(); var (account, bank) = await NonCashActualSetup(run);
            var id = await NonCashActualPropose(run,
                NonCashActualClaim(account, bank, "cross-late", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48"), "cross-late-p");
            var probe = new NonCashCrossRangeBoundary(); var save = new MovementDecisionSave(id);
            await using var scope = new MovementDecisionScope(run, save: save, extra: probe); using var token = new CancellationTokenSource();
            probe.AfterRead = () => { if (cancellation) token.Cancel(); else scope.Permission.Check = () => PermissionDecision.Denied; };
            if (cancellation)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.DecideAsync(new(CompanyA, Checker, scope.OriginalCorrelation, null), Key("cross-late-a"), new(id, "1", true, null), token.Token));
            else Assert.Equal(CommandOutcome.Denied, (await scope.Decide(id, "cross-late-a", true)).Outcome);
            Assert.Equal(1, probe.Reads); Assert.Equal(0, save.Attempts); scope.AssertClean();
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditMovements WHERE Id=@id", ("@id", id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditMovementCommands WHERE KeyHash=@k", ("@k", FinanceCommandKeys.Hash("cross-late-a"))));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", id)));
            probe.AfterRead = null; scope.Permission.Check = null;
            var success = await scope.Decide(id, "cross-late-a", true); Assert.Equal(CommandOutcome.Succeeded, success.Outcome); Assert.False(success.IsReplay);
            Assert.True((await scope.Decide(id, "cross-late-a", true)).IsReplay); Assert.Equal(1, save.Attempts); scope.AssertClean();
        }
    }

    private static async Task<CreditAccountView> NonCashCrossLegacyAccount(Run run)
    {
        await using var reader = run.Open(CompanyA, Checker);
        var page = await reader.Credits.ListAsync(reader.Context, default); Assert.Equal(ReadOutcome.Found, page.Outcome);
        return Assert.Single(page.Resource!.Items, x => x.Group == CreditAccountGroup.Cash);
    }
    private static CreditMovementProposeV1 NonCashCrossLegacySource(CreditAccountView cash, CreditMovementKindV1 kind, Guid bank, string reference) =>
        ActualInput(cash) with { Kind = kind, SourceDocument = new("SENTETIK cross legacy source", new(2026, 11, 16), "1"),
            BankEffect = new(bank, "48", reference) };
    private static ActualScope NonCashCrossProposalScope(Run run, NonCashCrossRangeBarrier barrier)
    {
        // Reuse the existing ActualScope and its native proposal composition, adding only a real query barrier.
        var company = new CompanyContext(); company.Set(CompanyA); var audit = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company), barrier);
        var db = new FinanceDbContext(options.Options, company); var periods = new ActualPeriods();
        var service = new FinanceCreditMovementServiceV1(db, company, new FixedCurrentUser(Maker, CompanyA), new SyntheticPermissions(),
            new SyntheticCreditSources(CompanyA), periods, periods, new InternalLedgerTreasuryBalanceGuard(db, company), audit,
            new(new(ErpPermissions.FinanceCreditsPropose, ["SENTETIK"], "Web"), new(ErpPermissions.FinanceCreditsApprove, ["SENTETIK"], "Web")),
            TimeProvider.System, groupGate: FinanceCreditGroupGateV1.ApprovedFieldListsV12, bankEvidence: new SyntheticFinanceBankEvidence());
        return new(db, service, company, new(CompanyA, Maker, run.Correlation, null));
    }
    private sealed class NonCashCrossRangeBarrier : DbCommandInterceptor
    {
        public int Reads; private readonly TaskCompletionSource<bool> both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken token = default)
        {
            if (command.CommandText.Contains("finance.credit.cross-kind-bank-source.v1", StringComparison.Ordinal))
            { if (Interlocked.Increment(ref Reads) == 2) both.TrySetResult(true); await both.Task.WaitAsync(TimeSpan.FromSeconds(20), token); }
            return result;
        }
    }
    private sealed class NonCashCrossRangeBoundary : DbCommandInterceptor
    {
        public int Reads; public Action? AfterRead;
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken token = default)
        {
            if (command.CommandText.Contains("finance.credit.cross-kind-bank-source.v1", StringComparison.Ordinal)) { Reads++; AfterRead?.Invoke(); }
            return ValueTask.FromResult(result);
        }
    }

    private static async Task<(CreditAccountView Account, Guid Bank)> NonCashActualSetup(Run run)
    {
        var account = await ApprovedGroupMovementAccount(run, CreditAccountGroup.NonCash); var cash = await ApprovedMovementAccount(run); var bank = Guid.NewGuid();
        await using (var seed = run.OpenMovement(Maker))
        {
            seed.Database.BankAccounts.Add(new BankAccountRow { Id = bank, CompanyId = CompanyA, CurrencyId = Currency,
                DisplayName = "SENTETIK actual bank", Version = 2, Status = 2, ProposedBy = Maker, ProposedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = Checker, ApprovedAtUtc = DateTimeOffset.UtcNow, MoneyMovementEligible = true, Iban = "TR330006100519786457841326" });
            await seed.Database.SaveChangesAsync();
        }
        // Fund through an actual existing cash-credit source, not a fabricated MoneyEvent or artificial NonCash drawdown.
        await NonCashActualApprove(run, ActualInput(cash) with { SourceDocument = new("SENTETIK bank funding", new(2026, 11, 16), "1"),
            Components = [new("principal", "1000", null)], BankEffect = new(bank, "1000", "SENTETIK funding") }, "fund-bank");
        return (account, bank);
    }
    private static async Task<CreditAccountView> NonCashActualSecondAccount(Run run)
    {
        Guid id;
        await using (var maker = run.Open(CompanyA, Maker))
        {
            var result = await maker.Credits.ProposeAsync(maker.Context, Key("second-account-p"), GroupFieldsSqlRequest(CreditAccountGroup.NonCash) with { ContractReference = "SENTETIK-second-noncash" }, default);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome); id = result.Resource!.Id;
        }
        await using var checker = run.Open(CompanyA, Checker);
        var approved = await checker.Credits.ApproveAsync(checker.Context, Key("second-account-a"), new(id, "1"), default);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome); return approved.Resource!;
    }
    private static CreditMovementProposeV1 NonCashActualClaim(CreditAccountView account, Guid bank, string occurrence,
        CreditNonCashFundingV1 funding = CreditNonCashFundingV1.BankOwnFunds, string? settled = null, string? bankAmount = null) =>
        ActualInput(account) with { Kind = CreditMovementKindV1.NonCashCompensation,
            SourceDocument = new("SENTETIK actual compensation", new(2026, 11, 16), "1"),
            Components = [new("principal", "100.00", null), new("interest", "5.00", null), new("commission", "2.00", null), new("fee", "1.00", null)],
            BankEffect = bankAmount is null ? null : new(bank, bankAmount, "SENTETIK-bank-" + occurrence),
            NonCashActual = new(occurrence, funding, null, settled) };
    private static CreditMovementProposeV1 NonCashActualPayment(CreditAccountView account, Guid bank, Guid original, string occurrence, string principal, string bankAmount) =>
        NonCashActualClaim(account, bank, occurrence) with { Kind = CreditMovementKindV1.NonCashRepayment,
            Components = [new("principal", principal, null), new("interest", "1.00", null)], BankEffect = new(bank, bankAmount, "SENTETIK-bank-" + occurrence),
            NonCashActual = new(occurrence, null, new(original, "2"), null) };
    private static async Task<Guid> NonCashActualPropose(Run run, CreditMovementProposeV1 source, string key)
    {
        await using var maker = run.OpenMovement(Maker);
        var proposed = await maker.Service.ProposeAsync(maker.Context, Key(key), source, default);
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome); return proposed.Resource!.Id;
    }
    private static async Task<CreditMovementResultV1> NonCashActualApprove(Run run, CreditMovementProposeV1 source, string key)
    {
        var id = await NonCashActualPropose(run, source, key + "-p"); await using var checker = new MovementDecisionScope(run);
        var approved = await checker.Decide(id, key + "-a", true); Assert.Equal(CommandOutcome.Succeeded, approved.Outcome); checker.AssertClean(); return approved;
    }
    private static async Task NonCashActualBalance(Run run, Guid bank, string exact, string above)
    {
        await using var reader = run.OpenMovement(Checker);
        var balance = (await new FinanceTreasuryLedger(reader.Database, reader.Company).ReadAsync(CompanyA, ExpensePaymentSourceKind.Bank, bank, Currency, default))!;
        Assert.True(FinanceExactDecimalText.TryParseNonNegative(exact, out var amount)); Assert.True(FinanceExactDecimalText.TryParseNonNegative(above, out var excess));
        Assert.True(balance.Covers(amount)); Assert.False(balance.Covers(excess));
    }
    private static async Task NonCashActualNoMoneyCopies(Run run)
    {
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }
    private static bool NonCashActualRange(DbCommand command) => command.CommandText.Contains("CreditMovements", StringComparison.Ordinal)
        && command.CommandText.Contains("CreditAccounts", StringComparison.Ordinal) && command.CommandText.Contains("INNER JOIN", StringComparison.OrdinalIgnoreCase)
        && command.CommandText.Contains("LenderName", StringComparison.Ordinal) && command.CommandText.Contains("SourceJson", StringComparison.Ordinal)
        && !command.CommandText.Contains("finance.credit.cross-kind-bank-source.v1", StringComparison.Ordinal); // Preserve the original NonCash debt-range boundary.
    private sealed class NonCashActualRangeBoundary : DbCommandInterceptor
    {
        public int Reads; public Action? AfterRead;
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken token = default)
        { if (NonCashActualRange(command)) { Reads++; AfterRead?.Invoke(); } return ValueTask.FromResult(result); }
    }
    private sealed class NonCashActualRangeBarrier : DbCommandInterceptor
    {
        public int Reads; private readonly TaskCompletionSource<bool> both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data, DbDataReader result, CancellationToken token = default)
        {
            if (NonCashActualRange(command))
            { if (Interlocked.Increment(ref Reads) == 2) both.TrySetResult(true); await both.Task.WaitAsync(TimeSpan.FromSeconds(20), token); }
            return result;
        }
    }
    private sealed class NonCashActualCommitBoundary : DbTransactionInterceptor
    {
        public Action? BeforeCommit, AfterCommit;
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction tx, TransactionEventData data, InterceptionResult result, CancellationToken token = default)
        { BeforeCommit?.Invoke(); return ValueTask.FromResult(result); }
        public override Task TransactionCommittedAsync(DbTransaction tx, TransactionEndEventData data, CancellationToken token = default)
        { AfterCommit?.Invoke(); return Task.CompletedTask; }
    }
}
