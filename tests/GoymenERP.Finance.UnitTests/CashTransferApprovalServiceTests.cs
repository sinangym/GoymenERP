using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215 (Sinan, 14 December 2026): a same-currency virman is recorded first (balances
/// change at once) and then approved or rejected by a different person; a rejection writes the virman's own reversal on the
/// server's business day, under the treasury balance guard of that day. SENTETIK / NOT_ENV; in memory, so no SQL lock or
/// transaction property is proven here (the real-SQL facts are
/// <c>FinanceRecordSqlServerRelationalAcceptanceTests.CashTransferApproval</c>).
/// </summary>
public sealed class CashTransferApprovalServiceTests
{
    private const string Maker = "treasurer";
    private const string Checker = "checker";
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Lira = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Euro = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Bank = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid CashLira = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid CashEuro = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Profile = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly DateOnly OccurredOn = new(2026, 11, 10);

    // 09:00 UTC on 1 December 2026 is 12:00 the same day in Europe/Istanbul.
    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 1);

    [Fact]
    public async Task A_recorded_virman_waits_for_approval_publishes_its_recorded_event_at_once_and_a_legacy_transfer_never_waits()
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");

        Assert.Equal(("1", CashTransferApprovalStatusV1.Pending, (string?)null), (virman.Version, virman.Approval!.Status,
            virman.Approval.DecidedBy));
        await using (var db = run.Context())
        {
            Assert.True((await db.CashTransfers.SingleAsync()).RequiresApproval);
            // FNS-D220: the recorded event is published when the virman is recorded, at the recorded version.
            var recorded = Assert.Single(await db.OutboxMessages.ToListAsync());
            Assert.Equal((virman.Id, FinanceFinancialMovementEventsV1.CashTransferRecorded, 1L),
                (recorded.AggregateId, recorded.EventType, recorded.AggregateVersion));
            Assert.Empty(await db.CashTransferDecisions.ToListAsync());
        }

        await using (var reader = run.Transfers(Checker))
        {
            var detail = await reader.Service.DetailAuthorizedAsync(reader.Context, virman.Id, CancellationToken.None);
            Assert.Equal(CashTransferApprovalStatusV1.Pending, detail.Resource!.Approval!.Status);
            var list = await reader.Service.ListAuthorizedAsync(reader.Context, null, CancellationToken.None);
            Assert.Equal(CashTransferApprovalStatusV1.Pending, Assert.Single(list.Resource!.Items).Approval!.Status);
        }

        // A transfer recorded before the rule (RequiresApproval = 0) is treated as already approved: no approval, no decision.
        var legacy = await run.InsertLegacyAsync();
        await using var approvals = run.Approvals(Checker);
        var approve = await approvals.Service.ApproveAsync(approvals.Context, Key("legacy"), new(legacy, "1"),
            CancellationToken.None);
        Assert.Equal((CommandOutcome.ValidationFailed, CashTransferApprovalService.NotPendingCode),
            (approve.Outcome, Assert.Single(approve.Issues).Code));
        await using var reader2 = run.Transfers(Checker);
        var legacyView = await reader2.Service.DetailAuthorizedAsync(reader2.Context, legacy, CancellationToken.None);
        Assert.Null(legacyView.Resource!.Approval);
    }

    [Fact]
    public async Task Another_person_approves_once_with_one_decision_and_one_audit_publishes_nothing_new_and_the_key_replays()
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");
        var request = new ApproveCashTransferRequest(virman.Id, virman.Version);

        CashTransferCommandResult approved;
        await using (var approvals = run.Approvals(Checker))
            approved = await approvals.Service.ApproveAsync(approvals.Context, Key("approve"), request, CancellationToken.None);

        // The decision keeps the recorded version (the recorded event and the journal binding name it).
        Assert.Equal((CommandOutcome.Succeeded, false, "1"), (approved.Outcome, approved.IsReplay, approved.Resource!.Version));
        Assert.Equal((CashTransferApprovalStatusV1.Approved, Checker, (string?)null, (DateOnly?)null),
            (approved.Resource.Approval!.Status, approved.Resource.Approval.DecidedBy, approved.Resource.Approval.RejectionReason,
                approved.Resource.Approval.ReversalOccurredOn));
        Assert.Equal(Noon, approved.Resource.Approval.DecidedAtUtc);

        await using (var again = run.Approvals(Checker))
        {
            var replay = await again.Service.ApproveAsync(again.Context, Key("approve"), request, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, approved.OriginalCorrelationId, "1"),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId, replay.Resource!.Version));
            // A new key on the decided virman is refused: it no longer waits (one decision only).
            var again2 = await again.Service.ApproveAsync(again.Context, Key("approve-again"), request, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CashTransferApprovalService.NotPendingCode),
                (again2.Outcome, Assert.Single(again2.Issues).Code));
            var stale = await again.Service.ApproveAsync(again.Context, Key("approve-stale"), request with { ExpectedVersion = "2" },
                CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, "version_conflict"), (stale.Outcome, Assert.Single(stale.Issues).Code));
            var staleReplay = await again.Service.ApproveAsync(again.Context, Key("approve-stale"),
                request with { ExpectedVersion = "2" }, CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, true), (staleReplay.Outcome, staleReplay.IsReplay));
        }

        await using var db = run.Context();
        var decision = await db.CashTransferDecisions.SingleAsync();
        Assert.Equal((CashTransferDecisions.Approved, Maker, Checker, (DateOnly?)null, (string?)null),
            (decision.Decision, decision.RecordedBy, decision.DecidedBy, decision.ReversalOccurredOn, decision.Reason));
        // FNS-D220: only the recorded event (published at record); the approval adds none.
        var sourceEvent = await db.OutboxMessages.SingleAsync();
        Assert.Equal((virman.Id, FinanceFinancialMovementEventsV1.CashTransferRecorded, 1L),
            (sourceEvent.AggregateId, sourceEvent.EventType, sourceEvent.AggregateVersion));
        var audit = await db.Set<AuditEvent>().SingleAsync(row => row.EventType == "finance.cash-transfer.approved.v1");
        Assert.Equal(Checker, audit.ActorId);
        Assert.Contains($"\"recordedBy\":\"{Maker}\"", audit.ApprovalContextJson, StringComparison.Ordinal);
        Assert.Contains($"\"decidedBy\":\"{Checker}\"", audit.ApprovalContextJson, StringComparison.Ordinal);
        Assert.Equal(3, await db.CashTransferCommands.CountAsync());
    }

    [Fact]
    public async Task The_recorder_can_neither_approve_nor_reject_the_virman_and_nothing_is_written()
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");

        await using (var recorder = run.Approvals(Maker))
        {
            var approve = await recorder.Service.ApproveAsync(recorder.Context, Key("self-approve"),
                new(virman.Id, virman.Version), CancellationToken.None);
            var reject = await recorder.Service.RejectAsync(recorder.Context, Key("self-reject"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            foreach (var refused in new[] { approve, reject })
                Assert.Equal((CommandOutcome.Denied, CashTransferApprovalService.DeciderIsRecorderCode),
                    (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await AssertUndecidedAsync(run);
    }

    [Fact]
    public async Task A_rejection_writes_its_reversal_on_the_Istanbul_business_day_of_the_server_clock_and_publishes_its_counter_event()
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");
        // 22:30 UTC on 1 December is 01:30 on 2 December in Europe/Istanbul: the rejection day is 2 December.
        run.Clock.Now = new DateTimeOffset(2026, 12, 1, 22, 30, 0, TimeSpan.Zero);
        var istanbulDay = new DateOnly(2026, 12, 2);

        CashTransferCommandResult rejected;
        await using (var approvals = run.Approvals(Checker))
            rejected = await approvals.Service.RejectAsync(approvals.Context, Key("reject"),
                new(virman.Id, virman.Version, "  SENTETIK yanlis kasa  "), CancellationToken.None);

        Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        Assert.Equal((CashTransferApprovalStatusV1.Rejected, "SENTETIK yanlis kasa", (DateOnly?)istanbulDay, "1"),
            (rejected.Resource!.Approval!.Status, rejected.Resource.Approval.RejectionReason,
                rejected.Resource.Approval.ReversalOccurredOn, rejected.Resource.Version));
        // FNS-D215 + FNS-D11: the target account pays the reversal; its balance is checked on the rejection day.
        Assert.Equal([(ExpensePaymentSourceKind.Cash, CashLira, "1000.00", istanbulDay)], run.Balance.Checks);

        await using var db = run.Context();
        var decision = await db.CashTransferDecisions.SingleAsync();
        Assert.Equal((CashTransferDecisions.Rejected, (DateOnly?)istanbulDay, "SENTETIK yanlis kasa", Maker, Checker),
            (decision.Decision, decision.ReversalOccurredOn, decision.Reason, decision.RecordedBy, decision.DecidedBy));
        // The transfer itself is untouched: its own day keeps its money (past days do not change).
        Assert.Equal(OccurredOn, (await db.CashTransfers.SingleAsync()).OccurredOn);
        // FNS-D220: the recorded event stays; the counter event is the aggregate's second fact, at the decision instant, and
        // carries the recorded legs with the rejection.
        var events = await db.OutboxMessages.OrderBy(row => row.AggregateVersion).ToListAsync();
        Assert.Equal([(FinanceFinancialMovementEventsV1.CashTransferRecorded, 1L),
                (FinanceFinancialMovementEventsV1.CashTransferRejectionReversed, 2L)],
            events.Select(row => (row.EventType, row.AggregateVersion)));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 22, 30, 0, TimeSpan.Zero), events[1].OccurredAtUtc);
        var counter = System.Text.Json.JsonSerializer.Deserialize<FinanceCashTransferRejectionReversedV1>(events[1].PayloadJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal((virman.Id, virman.Preparation.SourceMoney, virman.Preparation.TargetMoney, (DateOnly?)istanbulDay, Checker),
            (counter.Source.Id, counter.Source.Preparation.SourceMoney, counter.Source.Preparation.TargetMoney,
                counter.Source.Approval!.ReversalOccurredOn, counter.Source.Approval.DecidedBy));
        var audit = await db.Set<AuditEvent>().SingleAsync(row => row.EventType == "finance.cash-transfer.rejected.v1");
        Assert.Contains("\"reversalOccurredOn\":\"2026-12-02\"", audit.ApprovalContextJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TreasuryBalanceOutcome.Insufficient, CommandOutcome.ValidationFailed, "targetMoney.amount")]
    [InlineData(TreasuryBalanceOutcome.Unavailable, CommandOutcome.Unavailable, "targetAccountId")]
    public async Task A_rejection_whose_reversal_the_target_account_cannot_cover_on_the_rejection_day_is_refused(
        TreasuryBalanceOutcome balance, CommandOutcome expected, string field)
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");
        run.Balance.Outcome = balance;

        await using (var approvals = run.Approvals(Checker))
        {
            var refused = await approvals.Service.RejectAsync(approvals.Context, Key("reject"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((expected, field), (refused.Outcome, Assert.Single(refused.Issues).Field));
        }

        Assert.Equal([(ExpensePaymentSourceKind.Cash, CashLira, "1000.00", Today)], run.Balance.Checks);
        await AssertUndecidedAsync(run);
    }

    [Fact]
    public async Task A_rejection_before_the_virman_day_a_closed_period_or_a_target_cash_awaiting_passivation_is_refused()
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");

        run.Clock.Now = new DateTimeOffset(2026, 11, 9, 9, 0, 0, TimeSpan.Zero);
        await using (var approvals = run.Approvals(Checker))
        {
            var early = await approvals.Service.RejectAsync(approvals.Context, Key("early"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CashTransferApprovalService.RejectionBeforeTransferCode),
                (early.Outcome, Assert.Single(early.Issues).Code));
        }

        run.Clock.Now = Noon;
        await using (var approvals = run.Approvals(Checker, period: RecordPeriodOutcome.NotOpen))
        {
            var closed = await approvals.Service.RejectAsync(approvals.Context, Key("closed"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn"), (closed.Outcome, Assert.Single(closed.Issues).Field));
        }

        await run.SetCashPassivationPendingAsync();
        await using (var approvals = run.Approvals(Checker))
        {
            var passivation = await approvals.Service.RejectAsync(approvals.Context, Key("passivation"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CashTransferApprovalService.TargetPassivationPendingCode),
                (passivation.Outcome, Assert.Single(passivation.Issues).Code));
            // Approving moves no money, so the pending passivation does not block it.
            var approve = await approvals.Service.ApproveAsync(approvals.Context, Key("approve"),
                new(virman.Id, virman.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, approve.Outcome);
        }

        Assert.Empty(run.Balance.Checks);
    }

    [Fact]
    public async Task Refused_shapes_unknown_transfers_and_reused_keys_write_no_decision()
    {
        await using var run = await Run.StartAsync();
        var first = await run.RecordAsync("record-1");
        var second = await run.RecordAsync("record-2");

        await using var approvals = run.Approvals(Checker);
        var blank = await approvals.Service.RejectAsync(approvals.Context, Key("blank"), new(first.Id, "1", "   "),
            CancellationToken.None);
        var tooLong = await approvals.Service.RejectAsync(approvals.Context, Key("long"),
            new(first.Id, "1", new string('x', CashTransferApprovalService.ReasonMaximumLength + 1)), CancellationToken.None);
        var key = await approvals.Service.ApproveAsync(approvals.Context, Key(" padded"), new(first.Id, "1"),
            CancellationToken.None);
        var missing = await approvals.Service.ApproveAsync(approvals.Context, Key("missing"), new(Guid.NewGuid(), "1"),
            CancellationToken.None);
        Assert.Equal(CashTransferApprovalService.ReasonInvalidCode, Assert.Single(blank.Issues).Code);
        Assert.Equal(CashTransferApprovalService.ReasonInvalidCode, Assert.Single(tooLong.Issues).Code);
        Assert.Equal("idempotency_key_invalid", Assert.Single(key.Issues).Code);
        Assert.Equal(CashTransferApprovalService.NotFoundCode, Assert.Single(missing.Issues).Code);

        var approved = await approvals.Service.ApproveAsync(approvals.Context, Key("shared"), new(first.Id, "1"),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        var otherPayload = await approvals.Service.ApproveAsync(approvals.Context, Key("shared"), new(second.Id, "1"),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.IdempotencyConflict, otherPayload.Outcome);
        await using (var another = run.Approvals("second-checker"))
        {
            var otherActor = await another.Service.ApproveAsync(another.Context, Key("shared"), new(first.Id, "1"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.IdempotencyConflict, otherActor.Outcome);
        }

        await using var db = run.Context();
        Assert.Equal(first.Id, (await db.CashTransferDecisions.SingleAsync()).TransferId);
    }

    [Theory]
    [InlineData(PermissionDecision.Denied, CommandOutcome.Denied)]
    [InlineData(PermissionDecision.Unavailable, CommandOutcome.Unavailable)]
    public async Task A_caller_without_the_approval_permission_or_with_an_unregistered_one_is_refused_before_any_read(
        PermissionDecision permission, CommandOutcome expected)
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");
        run.Permissions.Decision = permission;

        await using (var approvals = run.Approvals(Checker))
        {
            var approve = await approvals.Service.ApproveAsync(approvals.Context, Key("approve"),
                new(virman.Id, virman.Version), CancellationToken.None);
            var reject = await approvals.Service.RejectAsync(approvals.Context, Key("reject"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((expected, expected), (approve.Outcome, reject.Outcome));
        }

        Assert.All(run.Permissions.Actions, action => Assert.Equal(FinanceAction.ApproveRecordedCashTransfer, action));
        await AssertUndecidedAsync(run);
    }

    [Fact]
    public async Task A_permission_lost_right_before_the_save_refuses_approve_and_reject_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");

        await using (var approvals = run.Approvals(Checker))
        {
            // Withdrawn once the decision is staged (Added), i.e. at the last fence before the save.
            run.Permissions.DenyWhen = () => approvals.Db.ChangeTracker.Entries<CashTransferDecisionRow>()
                .Any(entry => entry.State == EntityState.Added);
            var approve = await approvals.Service.ApproveAsync(approvals.Context, Key("approve"),
                new(virman.Id, virman.Version), CancellationToken.None);
            var reject = await approvals.Service.RejectAsync(approvals.Context, Key("reject"),
                new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, CommandOutcome.Denied), (approve.Outcome, reject.Outcome));
        }

        await AssertUndecidedAsync(run);
    }

    [Fact]
    public async Task A_permission_lost_during_the_rejection_save_is_answered_as_denied_never_as_succeeded()
    {
        // The fence before the save passes; the one before the commit (canCommit) fails. The in-memory provider has no
        // transaction, so only the answer is proven here; the real-SQL fact proves the rollback.
        await using var run = await Run.StartAsync();
        var virman = await run.RecordAsync("record");

        await using var approvals = run.Approvals(Checker);
        run.Permissions.DenyWhen = () => approvals.Db.ChangeTracker.Entries<CashTransferDecisionRow>()
            .Any(entry => entry.State == EntityState.Unchanged);
        var reject = await approvals.Service.RejectAsync(approvals.Context, Key("reject"),
            new(virman.Id, virman.Version, "SENTETIK"), CancellationToken.None);
        Assert.Equal(CommandOutcome.Denied, reject.Outcome);
        Assert.Null(reject.Resource);
    }

    [Fact]
    public async Task The_decision_table_is_unique_per_transfer_checked_and_its_migration_refuses_Down_first_while_data_exists()
    {
        await using var run = await Run.StartAsync();
        await using var context = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=SENTETIK;Database=SENTETIK;Trusted_Connection=True;TrustServerCertificate=True").Options,
            Resolved());
        var model = context.GetService<IDesignTimeModel>().Model;
        var transfer = model.FindEntityType(typeof(CashTransferRow))!;
        Assert.False(transfer.FindProperty(nameof(CashTransferRow.RequiresApproval))!.IsNullable);
        // The former CK_CashTransfers_RequiresApproval allowed every kind (both kinds wait, FNS-D221), so it is gone.
        Assert.DoesNotContain(transfer.GetCheckConstraints(), check => check.Name == "CK_CashTransfers_RequiresApproval");
        var decision = model.FindEntityType(typeof(CashTransferDecisionRow))!;
        Assert.Equal(("finance", "CashTransferDecisions"), (decision.GetSchema(), decision.GetTableName()));
        Assert.Equal(FinanceDbContext.CashTransferDecisionCheck,
            Assert.Single(decision.GetCheckConstraints(), check => check.Name == "CK_CashTransferDecisions_Shape").Sql);
        Assert.Contains("[DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2",
            FinanceDbContext.CashTransferDecisionCheck, StringComparison.Ordinal);
        Assert.True(Assert.Single(decision.GetIndexes(), index => index.GetDatabaseName() == "UX_CashTransferDecisions_Transfer")
            .IsUnique);
        Assert.Equal(FinanceDbContext.IdentityCollation, decision.FindProperty(nameof(CashTransferDecisionRow.DecidedBy))!
            .GetCollation());
        // #1441 review: the decision's recorder copy and the approval rule are the transfer's own (composite key).
        Assert.Equal(["CompanyId", "TransferId", "RecordedBy", "TransferRequiresApproval"],
            Assert.Single(decision.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(CashTransferRow))
                .Properties.Select(property => property.Name));
        Assert.Contains("[TransferRequiresApproval] = 1", FinanceDbContext.CashTransferDecisionCheck, StringComparison.Ordinal);
        // FNS-D223: the book value counter record, one per approved book value and one per transfer and rejection.
        var reversal = model.FindEntityType(typeof(CashExchangeBookValueReversalRow))!;
        Assert.Equal(("finance", "CashExchangeBookValueReversals"), (reversal.GetSchema(), reversal.GetTableName()));
        Assert.Equal(FinanceDbContext.CashExchangeBookValueReversalCheck,
            Assert.Single(reversal.GetCheckConstraints(), check => check.Name == "CK_CashExchangeBookValueReversals_Shape").Sql);
        Assert.Equal([nameof(CashExchangeBookValueReversalRow.CompanyId), nameof(CashExchangeBookValueReversalRow.ProposalId)],
            reversal.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.All(new[] { "UX_CashExchangeBookValueReversals_Transfer", "UX_CashExchangeBookValueReversals_TransferDecision" },
            name => Assert.True(Assert.Single(reversal.GetIndexes(), index => index.GetDatabaseName() == name).IsUnique));
        Assert.Equal(["CompanyId", "ProposalId", "TransferId", "BookValueApproved", "CompanyId", "TransferId", "TransferDecisionId",
                "TransferDecision"],
            reversal.GetForeignKeys().OrderBy(key => key.PrincipalEntityType.ClrType.Name)
                .SelectMany(key => key.Properties.Select(property => property.Name)));
        Assert.Contains("[TransferDecision] = 3", FinanceDbContext.CashExchangeBookValueReversalCheck, StringComparison.Ordinal);
        // FNS-D226: the closure of a pending proposal is the one decision its preparer may carry.
        var bookValueDecision = model.FindEntityType(typeof(CashExchangeBookValueDecisionRow))!;
        Assert.Equal(FinanceDbContext.CashExchangeBookValueDecisionCheck,
            Assert.Single(bookValueDecision.GetCheckConstraints(), check => check.Name == "CK_CashExchangeBookValueDecisions_Checker").Sql);
        Assert.Contains("[PreparedBy] <> [DecidedBy] OR ([Approved] = 0 AND [Reason] COLLATE Latin1_General_100_BIN2 = N'işlem reddedildi' "
            + "AND DATALENGTH([Reason]) = DATALENGTH(N'işlem reddedildi'))", FinanceDbContext.CashExchangeBookValueDecisionCheck,
            StringComparison.Ordinal);
        Assert.Equal(["CompanyId", "TransferDecisionId"], Assert.Single(reversal.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CashExchangeBookValueReversals_TransferDecision").Properties.Select(p => p.Name));

        var migration = new AddCashTransferApprovals();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal((false, (object?)false), (migration.UpOperations.OfType<AddColumnOperation>().Single().IsNullable,
            migration.UpOperations.OfType<AddColumnOperation>().Single().DefaultValue));
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52590", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[CashTransferDecisions]", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[RequiresApproval] = 1", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[CashExchangeBookValueReversals]", guard.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rejected_exchange_mirrors_its_legs_counters_its_approved_book_value_and_publishes_one_counter_event()
    {
        // FNS-D221/D223: the exchange waits; its rejection turns the recorded legs around (no new rate), is not blocked by an
        // approved book value, keeps that book value and writes its counter record, and names it in the counter event.
        await using var run = await Run.StartAsync();
        var exchange = await run.InsertExchangeAsync();
        var bookValue = await run.InsertBookValueAsync(exchange, "book-maker", approve: true);

        CashTransferCommandResult rejected;
        await using (var approvals = run.Approvals(Checker))
            rejected = await approvals.Service.RejectAsync(approvals.Context, Key("reject-exchange"),
                new(exchange.Id, exchange.Version, "SENTETIK yanlis kur"), CancellationToken.None);

        Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        Assert.Equal((CashTransferApprovalStatusV1.Rejected, "1", exchange.Exchange, exchange.Preparation),
            (rejected.Resource!.Approval!.Status, rejected.Resource.Version, rejected.Resource.Exchange, rejected.Resource.Preparation));
        // FNS-D11 on the leg the money leaves: the target account, in the target currency.
        Assert.Equal([(ExpensePaymentSourceKind.Cash, CashLira, "1000.00", Today)], run.Balance.Checks);
        await using var db = run.Context();
        var decision = await db.CashTransferDecisions.SingleAsync();
        var counter = await db.CashExchangeBookValueReversals.SingleAsync();
        Assert.Equal((bookValue, exchange.Id, decision.Id, true, Today, Checker),
            (counter.ProposalId, counter.TransferId, counter.TransferDecisionId, counter.BookValueApproved,
                counter.ReversalOccurredOn, counter.ReversedBy));
        Assert.True(Assert.Single(await db.CashExchangeBookValueDecisions.ToListAsync()).Approved);
        var audit = await db.Set<AuditEvent>().SingleAsync(row => row.EventType == "finance.cash-transfer.rejected.v1");
        Assert.Contains($"\"bookValueOutcome\":\"Countered\",\"bookValueProposalId\":\"{bookValue:D}\"", audit.ApprovalContextJson,
            StringComparison.Ordinal);
        var published = Assert.Single(await db.OutboxMessages.ToListAsync());
        Assert.Equal((FinanceFinancialMovementEventsV1.CashExchangeRejectionReversed, 2L),
            (published.EventType, published.AggregateVersion));
        var payload = System.Text.Json.JsonSerializer.Deserialize<FinanceCashExchangeRejectionReversedV1>(published.PayloadJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal((bookValue, CashExchangeBookValueStatusV1.Approved), (payload.ReversedBookValue!.Id, payload.ReversedBookValue.Status));
        Assert.Equal(exchange.Exchange, payload.Source.Exchange);
    }

    [Fact]
    public async Task A_rejected_exchange_closes_its_pending_book_value_proposal_even_when_the_rejecter_prepared_it()
    {
        // FNS-D226: the pending proposal is closed in the same save with "islem reddedildi" and can no longer be approved.
        await using var run = await Run.StartAsync();
        var exchange = await run.InsertExchangeAsync();
        var proposal = await run.InsertBookValueAsync(exchange, Checker, approve: false);

        await using (var approvals = run.Approvals(Checker))
            Assert.Equal(CommandOutcome.Succeeded, (await approvals.Service.RejectAsync(approvals.Context, Key("reject-closes"),
                new(exchange.Id, exchange.Version, "SENTETIK yanlis kur"), CancellationToken.None)).Outcome);

        await using var db = run.Context();
        var closure = await db.CashExchangeBookValueDecisions.SingleAsync();
        Assert.Equal((proposal, false, FinanceDbContext.TransferRejectedClosureReason, Checker, Checker),
            (closure.ProposalId, closure.Approved, closure.Reason, closure.DecidedBy, closure.PreparedBy));
        Assert.False((await db.CashExchangeBookValueReversals.SingleAsync()).BookValueApproved);
        var audit = await db.Set<AuditEvent>().SingleAsync(row => row.EventType == "finance.cash-transfer.rejected.v1");
        Assert.Contains($"\"bookValueOutcome\":\"Closed\",\"bookValueProposalId\":\"{proposal:D}\"", audit.ApprovalContextJson,
            StringComparison.Ordinal);
        var view = CashExchangeBookValueServiceV1.View(await db.CashExchangeBookValueProposals.SingleAsync(), closure);
        Assert.Equal((CashExchangeBookValueStatusV1.Rejected, "işlem reddedildi"), (view.Status, view.DecisionReason));
        var payload = System.Text.Json.JsonSerializer.Deserialize<FinanceCashExchangeRejectionReversedV1>(
            (await db.OutboxMessages.SingleAsync()).PayloadJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Null(payload.ReversedBookValue);
    }

    [Fact]
    public async Task An_approved_exchange_settles_nothing_on_its_book_value_and_publishes_nothing()
    {
        await using var run = await Run.StartAsync();
        var exchange = await run.InsertExchangeAsync();
        await run.InsertBookValueAsync(exchange, "book-maker", approve: false);

        await using (var approvals = run.Approvals(Checker))
            Assert.Equal(CommandOutcome.Succeeded, (await approvals.Service.ApproveAsync(approvals.Context, Key("approve-exchange"),
                new(exchange.Id, exchange.Version), CancellationToken.None)).Outcome);

        await using var db = run.Context();
        Assert.Empty(await db.CashExchangeBookValueDecisions.ToListAsync());
        Assert.Empty(await db.CashExchangeBookValueReversals.ToListAsync());
        Assert.Empty(await db.OutboxMessages.ToListAsync());
    }

    [Fact]
    public async Task A_virman_of_another_company_is_not_found_and_never_decided()
    {
        await using var run = await Run.StartAsync();
        var foreign = await run.InsertLegacyAsync(Guid.Parse("99999999-9999-4999-8999-999999999999"), requiresApproval: true);

        await using (var approvals = run.Approvals(Checker))
        {
            var approve = await approvals.Service.ApproveAsync(approvals.Context, Key("foreign-approve"),
                new(foreign, "1"), CancellationToken.None);
            var reject = await approvals.Service.RejectAsync(approvals.Context, Key("foreign-reject"),
                new(foreign, "1", "SENTETIK"), CancellationToken.None);
            Assert.All(new[] { approve, reject }, result =>
            {
                Assert.Equal(CommandOutcome.ValidationFailed, result.Outcome);
                Assert.Null(result.Resource);
            });
        }

        await using var db = run.Context();
        Assert.Empty(await db.CashTransferDecisions.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(run.Balance.Checks);
    }

    private static async Task AssertUndecidedAsync(Run run)
    {
        await using var db = run.Context();
        Assert.Empty(await db.CashTransferDecisions.ToListAsync());
        // Only the event published when the virman was recorded (FNS-D220); no counter event.
        Assert.All(await db.OutboxMessages.ToListAsync(),
            row => Assert.Equal(FinanceFinancialMovementEventsV1.CashTransferRecorded, row.EventType));
        Assert.Empty(await db.CashTransferCommands.Where(row => row.CommandName != CashTransferService.CommitCommand)
            .ToListAsync());
        Assert.DoesNotContain(await db.Set<AuditEvent>().Select(row => row.EventType).ToListAsync(),
            type => type.StartsWith("finance.cash-transfer.approved", StringComparison.Ordinal)
                || type.StartsWith("finance.cash-transfer.rejected", StringComparison.Ordinal));
    }

    private static CommandMetadata Key(string value) => new(value);

    private static CompanyContext Resolved(Guid? companyId = null)
    {
        var company = new CompanyContext();
        company.Set(companyId ?? Company);
        return company;
    }

    private static ProfileReference ProfileRef() => new(Profile.ToString("D"), "1");

    private static CashTransferPreparation Virman() => new(
        CashTransferKind.SameCurrency,
        CashTransferAccountKind.Bank, Bank, new MoneyText("1000.00", Lira), ProfileRef(),
        CashTransferAccountKind.Cash, CashLira, new MoneyText("1000.00", Lira), ProfileRef(),
        null, OccurredOn, null, null, "SENTETIK kasaya cekis");

    private sealed class Run(string databaseName) : IAsyncDisposable
    {
        public SettableClock Clock { get; } = new(Noon);
        public RecordingBalance Balance { get; } = new();
        public SwitchablePermissions Permissions { get; } = new();

        public static async Task<Run> StartAsync()
        {
            var run = new Run($"finance-fns-d208-{Guid.NewGuid():N}");
            await using var context = run.Context();
            var at = DateTimeOffset.UtcNow;
            context.BankAccounts.Add(new BankAccountRow
            {
                Id = Bank, CompanyId = Company, CurrencyId = Lira, DisplayName = "SENTETIK banka", BankName = "SENTETIK",
                AccountType = "Vadesiz", Iban = "TR330006100519786457841326", MoneyMovementEligible = true, Status = 2,
                Version = 2, ProposedBy = "bank-maker", ProposedAtUtc = at, ApprovedBy = "bank-checker", ApprovedAtUtc = at,
                UpdatedAtUtc = at,
            });
            context.CashAccounts.AddRange(Cash(CashLira, Lira, at), Cash(CashEuro, Euro, at));
            await context.SaveChangesAsync();
            return run;
        }

        public FinanceDbContext Context() => new(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(databaseName).Options, Resolved());

        public async Task<CashTransferView> RecordAsync(string key)
        {
            await using var scope = Transfers(Maker);
            var committed = await scope.Service.CommitAsync(scope.Context, Key(key),
                new CommitCashTransferRequest(Virman(), TransferConfirmed: true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, committed.Outcome);
            return committed.Resource!;
        }

        /// <summary>A transfer as the migration leaves one recorded before the rule: RequiresApproval = 0.</summary>
        public async Task<Guid> InsertLegacyAsync(Guid? companyId = null, bool requiresApproval = false)
        {
            await using var context = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, Resolved(companyId));
            var row = new CashTransferRow
            {
                Id = Guid.NewGuid(), CompanyId = companyId ?? Company, Version = 1, Kind = CashTransferKinds.SameCurrency,
                RequiresApproval = requiresApproval,
                SourceKind = CashTransferAccountKinds.Bank, SourceAccountId = Bank, SourceCurrencyId = Lira,
                SourceAmountText = "5.00", SourceProfileId = Profile.ToString("D"), SourceProfileVersion = "1",
                TargetKind = CashTransferAccountKinds.Cash, TargetAccountId = CashLira, TargetCurrencyId = Lira,
                TargetAmountText = "5.00", TargetProfileId = Profile.ToString("D"), TargetProfileVersion = "1",
                OccurredOn = OccurredOn, TransferConfirmed = true, RecordedBy = Maker, RecordedAtUtc = Noon,
            };
            context.CashTransfers.Add(row);
            await context.SaveChangesAsync();
            return row.Id;
        }

        /// <summary>
        /// FNS-D221: a currency exchange recorded under the rule (25 EUR from the euro cash into 1000 TRY of the lira cash),
        /// with its recorded rate and TL references, as the commit stores it.
        /// </summary>
        public async Task<CashTransferView> InsertExchangeAsync()
        {
            MoneyText source = new("25.00", Euro), target = new("1000.00", Lira);
            var profile = new ProfileReference(Profile.ToString("D"), "1");
            var snapshot = CashTransferExchangeCalculatorV1.Calculate(Company, OccurredOn, source, target, profile, profile,
                new CashTransferComparisonSourceV1(Euro, "40", OccurredOn, "Tcmb",
                    Guid.Parse("88888888-8888-4888-8888-888888888888"), "1", OccurredOn, "SENTETIK-tcmb"),
                new CashTransferComparisonSourceV1(Lira, "1", OccurredOn, "FunctionalCurrency", null, null, null, null));
            var row = new CashTransferRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, Version = 1, Kind = CashTransferKinds.CurrencyExchange,
                SourceKind = CashTransferAccountKinds.Cash, SourceAccountId = CashEuro, SourceCurrencyId = Euro,
                SourceAmountText = "25.00", SourceProfileId = profile.ProfileId, SourceProfileVersion = profile.Version,
                TargetKind = CashTransferAccountKinds.Cash, TargetAccountId = CashLira, TargetCurrencyId = Lira,
                TargetAmountText = "1000.00", TargetProfileId = profile.ProfileId, TargetProfileVersion = profile.Version,
                RateText = snapshot.TransactionRate,
                ExchangeSnapshotJson = System.Text.Json.JsonSerializer.Serialize(snapshot, FinanceJson.CreateOptions()),
                OccurredOn = OccurredOn, TransferConfirmed = true, RecordedBy = Maker, RecordedAtUtc = Noon,
                RequiresApproval = true,
            };
            await using var context = Context();
            context.CashTransfers.Add(row);
            await context.SaveChangesAsync();
            return CashTransferService.View(row);
        }

        /// <summary>A prepared book value of the exchange (FNS-D63), approved by another person when asked.</summary>
        public async Task<Guid> InsertBookValueAsync(CashTransferView exchange, string preparedBy, bool approve)
        {
            var json = FinanceJson.CreateOptions();
            var sourceJson = System.Text.Json.JsonSerializer.Serialize(exchange, json);
            var proposal = new CashExchangeBookValueProposalRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, TransferId = exchange.Id, TransferSourceJson = sourceJson,
                TransferSourceHash = CashExchangeBookValueServiceV1.Hash(sourceJson),
                PreparationJson = System.Text.Json.JsonSerializer.Serialize(new ProposeCashExchangeBookValueV1(exchange.Id, "1",
                    "990.00", new CashExchangeBookValueEvidenceV1(Guid.NewGuid(), 1, new string('a', 64)), "SENTETIK defter",
                    "1000.00"), json),
                PreparedBy = preparedBy, PreparedAtUtc = Noon,
            };
            await using var context = Context();
            context.CashExchangeBookValueProposals.Add(proposal);
            if (approve)
                context.CashExchangeBookValueDecisions.Add(new CashExchangeBookValueDecisionRow
                {
                    CompanyId = Company, ProposalId = proposal.Id, TransferId = exchange.Id, Approved = true,
                    PreparedBy = preparedBy, DecidedBy = "book-checker", DecidedAtUtc = Noon,
                });
            await context.SaveChangesAsync();
            return proposal.Id;
        }

        public async Task SetCashPassivationPendingAsync()
        {
            await using var context = Context();
            var cash = await context.CashAccounts.SingleAsync(candidate => candidate.Id == CashLira);
            cash.ChangeKind = 1;
            cash.ChangeStatus = 1;
            cash.ChangeProposedBy = "cash-maker";
            cash.ChangeProposedAtUtc = DateTimeOffset.UtcNow;
            cash.Version = checked(cash.Version + 1);
            cash.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await context.SaveChangesAsync();
        }

        public Scope<ICashTransferService> Transfers(string actor)
        {
            var (context, collector) = Audited();
            var service = new CashTransferService(context, Resolved(), new User(actor), new AllowAll(),
                new RecordingBalance(), new UnavailableCurrencyExchangeRateRule(), new SettingsPort(),
                new FixedPeriod(RecordPeriodOutcome.Open), collector, new CashTransferBinding(FinanceMoneyOperations.ManualBankPaymentV1),
                new CashTransferAuditEnvelopes(Envelope(FinancePermissionNames.CashTransferCommit)), TimeProvider.System,
                documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence());
            return new(context, service, new FinanceContext(Company, actor, $"fns-d208-{Guid.NewGuid():N}", null));
        }

        public Scope<ICashTransferApprovalService> Approvals(
            string actor, RecordPeriodOutcome period = RecordPeriodOutcome.Open)
        {
            var (context, collector) = Audited();
            var service = new CashTransferApprovalService(context, Resolved(), new User(actor), Permissions, Balance,
                new FixedPeriod(period), collector, Envelope(FinancePermissionNames.CashTransferApprove), Clock);
            return new(context, service, new FinanceContext(Company, actor, $"fns-d208-{Guid.NewGuid():N}", null));
        }

        public async ValueTask DisposeAsync()
        {
            await using var context = Context();
            await context.Database.EnsureDeletedAsync();
        }

        private (FinanceDbContext Context, AuditEventCollector Collector) Audited()
        {
            var company = Resolved();
            var collector = new AuditEventCollector();
            return (new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company), collector);
        }

        private static CashAccountRow Cash(Guid id, Guid currency, DateTimeOffset at) => new()
        {
            Id = id, CompanyId = Company, CurrencyId = currency, DisplayName = "SENTETIK kasa", Status = 2, Version = 2,
            ProposedBy = "cash-maker", ProposedAtUtc = at, DecidedBy = "cash-checker", DecidedAtUtc = at, UpdatedAtUtc = at,
        };

        private static FinanceAuditEnvelope Envelope(string permission) => new(permission, ["SENTETIK-FINANCE"], "Web");
    }

    private sealed class Scope<TService>(FinanceDbContext db, TService service, FinanceContext context) : IAsyncDisposable
    {
        public TService Service => service;
        public FinanceContext Context => context;
        public FinanceDbContext Db => db;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    /// <summary>A settable server clock (a test input, not a time-zone policy).</summary>
    private sealed class SettableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The dated balance guard as a test input; it records what the rejection asked.</summary>
    private sealed class RecordingBalance : IFinanceTreasuryBalanceGuard
    {
        public TreasuryBalanceOutcome Outcome { get; set; } = TreasuryBalanceOutcome.Sufficient;
        public List<(ExpensePaymentSourceKind Kind, Guid Account, string Amount, DateOnly Day)> Checks { get; } = [];

        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) => Task.FromResult(Answer());

        public Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, DateOnly day, CancellationToken cancellationToken)
        {
            Checks.Add((sourceKind, treasuryAccountId, money.Amount, day));
            return Task.FromResult(Answer());
        }

        private TreasuryBalanceAnswer Answer() => new(Outcome, Outcome switch
        {
            TreasuryBalanceOutcome.Insufficient => TreasuryBalanceAnswer.InsufficientCode,
            TreasuryBalanceOutcome.Unavailable => TreasuryBalanceAnswer.UnavailableCode,
            _ => null,
        });
    }

    /// <summary>The approval permission as a test input: a fixed decision, or one withdrawn while a condition holds.</summary>
    private sealed class SwitchablePermissions : IFinancePermissionPort
    {
        public PermissionDecision Decision { get; set; } = PermissionDecision.Allowed;
        public Func<bool>? DenyWhen { get; set; }
        public List<FinanceAction> Actions { get; } = [];

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken)
        {
            Actions.Add(action);
            return Task.FromResult(DenyWhen?.Invoke() == true ? PermissionDecision.Denied : Decision);
        }
    }

    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class SettingsPort : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(new MoneyProfileV1(
            Company, currencyId, currencyId == Euro ? "EUR" : "TRY", FinanceMoneyOperations.ManualBankPaymentV1,
            new ProfileVersionV1(Profile, 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn,
            DateOnly? valueOn, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FixedPeriod(RecordPeriodOutcome outcome) : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(outcome, null));
    }

    private sealed class User(string actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
