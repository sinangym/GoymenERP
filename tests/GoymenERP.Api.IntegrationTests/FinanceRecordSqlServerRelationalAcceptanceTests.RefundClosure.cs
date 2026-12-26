using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Para iadesi iptal / ret dilimi (S10 treni) over real SQL and the REAL manual payment commands: cancel and record of the
/// same approved refund request are serialized on the payment's own application lock — deterministically both ways (a holder
/// keeps the lock while the other command provably waits on it) and at once — exactly one wins, the other answers 409 (record
/// after cancel: closed; cancel after record: not cancellable). The migration's Down refuses (52729) once a cancelled row
/// exists. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceRecordSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_refund_cancel_and_record_of_the_same_request_are_serialized_on_its_lock_and_exactly_one_wins_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var receipt = await run.SaveDraftAsync(owners, "900.00");
        await using (var recording = run.Service(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recording.Service.RecordAsync(recording.Context, Key("closure-receipt"),
                new RecordRequest(receipt.Id, receipt.Version), CancellationToken.None)).Outcome);
        }

        // Cancel first: the record waits on the lock, then sees a cancelled request (409 closed).
        var first = await ApprovedRefundAsync(run, owners, "closure-1");
        await using (var holder = await HoldPaymentLockAsync(run, first.Id))
        {
            var cancel = CancelAsync(run, owners, first, "closure-1-cancel");
            await WaitBlockedAsync(run, holder.Session, cancel);
            await holder.ReleaseAsync();
            Assert.Equal(CommandOutcome.Succeeded, (await cancel).Outcome);
        }

        var late = await RecordRefundAsync(run, owners, first.Id, "3", "closure-1-record");
        Assert.Equal((CommandOutcome.VersionConflict, ManualBankPaymentClosureProblemCodesV1.Closed), (late.Outcome, Assert.Single(late.Issues).Code));

        // Record first: the cancel waits on the lock, then sees recorded money (409 not cancellable).
        var second = await ApprovedRefundAsync(run, owners, "closure-2");
        await using (var holder = await HoldPaymentLockAsync(run, second.Id))
        {
            var record = RecordRefundAsync(run, owners, second.Id, second.Version, "closure-2-record");
            await WaitBlockedAsync(run, holder.Session, record);
            await holder.ReleaseAsync();
            Assert.Equal(CommandOutcome.Succeeded, (await record).Outcome);
        }

        var tooLate = await CancelAsync(run, owners, second with { Version = "3" }, "closure-2-cancel");
        Assert.Equal((CommandOutcome.VersionConflict, ManualBankPaymentClosureProblemCodesV1.NotCancellable),
            (tooLate.Outcome, Assert.Single(tooLate.Issues).Code));

        // Both at once: exactly one of them wins.
        var third = await ApprovedRefundAsync(run, owners, "closure-3");
        var results = await Task.WhenAll(CancelAsync(run, owners, third, "closure-3-cancel"),
            RecordRefundAsync(run, owners, third.Id, third.Version, "closure-3-record"));
        Assert.Single(results, result => result.Outcome == CommandOutcome.Succeeded);
        // Each request ends either paid (one money event) or cancelled — never both, never neither.
        var paid = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId IN (@a, @b, @c)",
            ("@a", first.Id), ("@b", second.Id), ("@c", third.Id));
        var cancelled = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id IN (@a, @b, @c) AND Status = 3",
            ("@a", first.Id), ("@b", second.Id), ("@c", third.Id));
        Assert.Equal((3, 1, 1), (paid + cancelled, Math.Min(paid, 1), Math.Min(cancelled, 1)));
    }

    [SqlServerFact]
    public async Task The_manual_payment_closure_migrations_Down_passes_without_closed_requests_and_refuses_while_one_exists_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddManualBankPaymentClosure().DownOperations[0]).Sql;
        await run.ScalarAsync<object>(guard + " SELECT 1");
        var owners = Owners.For(CompanyA);
        await run.SeedApprovedBankAccountAsync(owners);
        var receipt = await run.SaveDraftAsync(owners, "100.00");
        await using (var recording = run.Service(CompanyA, owners))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recording.Service.RecordAsync(recording.Context, Key("down-receipt"),
                new RecordRequest(receipt.Id, receipt.Version), CancellationToken.None)).Outcome);
        }

        var request = await ApprovedRefundAsync(run, owners, "down");
        Assert.Equal(CommandOutcome.Succeeded, (await CancelAsync(run, owners, request, "down-cancel")).Outcome);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<object>(guard + " SELECT 1"));
        Assert.Equal(52729, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Status = 3"));
    }

    private sealed record RefundRequest(Guid Id, string Version);

    private static async Task<RefundRequest> ApprovedRefundAsync(Run run, Owners owners, string key)
    {
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-maker"))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key(key + "-draft"), new ManualBankPaymentDraftSaveRequest(null, null,
                new ManualBankPaymentPreparation(owners.Party, owners.Account, owners.Bank, new MoneyText("100.00", Currency),
                    new ProfileReference(ProfileId.ToString("D"), "1"), OccurredOn, null, null, "SENTETIK avans iadesi",
                    ManualBankPaymentPurpose.CustomerAdvanceRefund), null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        }

        await using var checker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-checker");
        var approved = await checker.Service.ApproveAsync(checker.Context, Key(key + "-approve"),
            new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        return new RefundRequest(approved.Resource!.Id, approved.Resource.Version);
    }

    private static async Task<ManualBankPaymentCommandResult> CancelAsync(Run run, Owners owners, RefundRequest request, string key)
    {
        await using var maker = run.PaymentService(CompanyA, owners, "SENTETIK-payment-maker");
        return await maker.Closure.CancelAsync(maker.Context, Key(key), new CancelManualBankPaymentRequest(request.Id, request.Version,
            "SENTETIK banka talimatı verilmedi"), CancellationToken.None);
    }

    private static async Task<ManualBankPaymentCommandResult> RecordRefundAsync(Run run, Owners owners, Guid id, string version,
        string key)
    {
        await using var recorder = run.PaymentService(CompanyA, owners, "SENTETIK-payment-checker");
        return await recorder.Service.RecordAsync(recorder.Context, Key(key),
            new RecordManualBankPaymentRequest(id, version, BankResultConfirmed: true), CancellationToken.None);
    }

    /// <summary>Holds the payment's own application lock (the one cancel and record take first) in an open transaction.</summary>
    private static async Task<LockHolder> HoldPaymentLockAsync(Run run, Guid paymentId)
    {
        var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var command = new SqlCommand("DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, "
            + "@LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000; SELECT @r;", connection, transaction))
        {
            command.Parameters.AddWithValue("@resource", $"goymen:finance-manual-payment:{CompanyA:N}:{paymentId:N}");
            Assert.True((int)(await command.ExecuteScalarAsync())! >= 0);
        }

        await using var spid = new SqlCommand("SELECT @@SPID", connection, transaction);
        return new LockHolder(connection, transaction, Convert.ToInt16(await spid.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class LockHolder(SqlConnection connection, SqlTransaction transaction, short session) : IAsyncDisposable
    {
        private bool released;
        public short Session => session;

        public async Task ReleaseAsync()
        {
            await transaction.RollbackAsync();
            released = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!released) await transaction.RollbackAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    private static async Task WaitBlockedAsync(Run run, short holder, Task waiter)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (waiter.IsCompleted)
            {
                await waiter;
                Assert.Fail("The waiting command finished before the lock holder released: it was not serialized.");
            }

            if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @holder",
                    ("@holder", holder)) > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("No command waited on the payment lock within 30 seconds.");
    }
}
