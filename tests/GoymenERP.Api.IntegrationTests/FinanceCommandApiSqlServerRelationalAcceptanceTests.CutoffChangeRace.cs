using System.Net;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 with BOTH real sides over HTTP and one real SQL Server: Accounting's approval of the opening cut-off and Finance's
/// save of a payment draft dated on the day that is becoming the cut-off. Whichever takes <c>finance.opening-cutoff</c> first
/// wins, and no payment is ever left behind the cut-off. No sleep decides an order: SQL Server's lock table does. SENTETIK.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    private const string OpeningCutoffPath = "/api/v1/accounting/opening-cutoff";

    [SqlServerFact]
    public async Task A_payment_of_the_new_cutoff_day_waits_for_the_approval_that_holds_the_lock_and_is_then_refused()
    {
        await using var run = await CutoffChangeRunAsync();
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var (payment, newDay) = await WaitingCutoffChangeAsync(run, maker, checker);

        // The definition row is held: the approval takes the lock Exclusive, asks Finance under it, and waits at its own save.
        await using var holder = new SqlConnection(run.Factory.DatabaseConnectionString);
        await holder.OpenAsync();
        await using var hold = (SqlTransaction)await holder.BeginTransactionAsync();
        await HoldAsync(holder, hold, "SELECT COUNT(*) FROM accounting.OpeningCutoffDates WITH (UPDLOCK, HOLDLOCK)");
        var approval = checker.SendAsync(Post(OpeningCutoffPath + "/approval", "SENTETIK-cutoff-race-approve",
            Guid.NewGuid().ToString("N"), new ApproveAccountingOpeningCutoffRequestV1(3)));
        await UntilAsync(run, approval, "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
            + "AND request_status = N'GRANT' AND request_mode = N'X' AND resource_database_id = DB_ID()");
        await UntilAsync(run, approval, BlockedRequests);

        var save = maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-cutoff-race-payment",
            Guid.NewGuid().ToString("N"), payment));
        await UntilAsync(run, save, WaitingForTheCutoffLock);
        await hold.RollbackAsync();

        using (var approved = await approval)
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        using (var refused = await save)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal(FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff,
                (await Json(refused)).GetProperty("code").GetString());
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));
        Assert.Equal(newDay.ToDateTime(TimeOnly.MinValue), await CutoffInForceAsync(run));
    }

    [SqlServerFact]
    public async Task An_approval_waits_for_an_open_payment_of_the_new_cutoff_day_and_is_then_refused_with_its_count_and_day()
    {
        await using var run = await CutoffChangeRunAsync();
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var (payment, newDay) = await WaitingCutoffChangeAsync(run, maker, checker);

        // Readers of the payments pass, a writer waits: the save holds the cut-off lock Shared and stops at its own insert.
        await using var holder = new SqlConnection(run.Factory.DatabaseConnectionString);
        await holder.OpenAsync();
        await using var hold = (SqlTransaction)await holder.BeginTransactionAsync();
        await HoldAsync(holder, hold, "SELECT COUNT(*) FROM finance.ManualBankPayments WITH (TABLOCK, HOLDLOCK)");
        var save = maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-cutoff-open-payment",
            Guid.NewGuid().ToString("N"), payment));
        await UntilAsync(run, save, "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
            + "AND request_status = N'GRANT' AND request_mode = N'S' AND resource_database_id = DB_ID()");
        await UntilAsync(run, save, BlockedRequests);

        var approval = checker.SendAsync(Post(OpeningCutoffPath + "/approval", "SENTETIK-cutoff-open-approve",
            Guid.NewGuid().ToString("N"), new ApproveAccountingOpeningCutoffRequestV1(3)));
        await UntilAsync(run, approval, WaitingForTheCutoffLock);
        await hold.RollbackAsync();

        using (var saved = await save)
        {
            Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        }

        using (var refused = await approval)
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal(FinanceOpeningCutoffChangeRulesV1.DatedRecordsCode, problem.GetProperty("code").GetString());
            var detail = problem.GetProperty("openingCutoffDependence");
            var day = newDay.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal((1, day, day), (detail.GetProperty("count").GetInt32(),
                detail.GetProperty("earliestDocumentDate").GetString(), detail.GetProperty("latestDocumentDate").GetString()));
        }

        // The payment stands, the cut-off did not move and the refusal is not kept under its key.
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));
        Assert.Equal(newDay.AddDays(-1).ToDateTime(TimeOnly.MinValue), await CutoffInForceAsync(run));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CommandName = "
            + "N'accounting.opening-cutoff.approve.v1'"));
    }

    private const string BlockedRequests =
        "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0";

    private const string WaitingForTheCutoffLock = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
        + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()";

    /// <summary>The host's own cut-off adapters in both directions; only the party source is SENTETIK.</summary>
    private static async Task<Run> CutoffChangeRunAsync()
    {
        var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceOpeningCutoffDateReadPortV1>();
            services.AddScoped<IFinanceOpeningCutoffDateReadPortV1, AccountingFinanceOpeningCutoffDatePortV1>();
        });
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            Assert.IsType<FinanceAccountingOpeningCutoffDependencePortV1>(
                scope.ServiceProvider.GetRequiredService<IAccountingOpeningCutoffDependencePortV1>());
            await scope.ServiceProvider.GetRequiredService<AccountingDbContext>().Database.MigrateAsync();
        }

        return run;
    }

    /// <summary>
    /// The first cut-off is approved over the real rule, then its change to the payment's day waits for approval (version 3).
    /// </summary>
    private static async Task<(ManualBankPaymentDraftSaveRequest Payment, DateOnly NewDay)> WaitingCutoffChangeAsync(Run run,
        HttpClient maker, HttpClient checker)
    {
        await run.GrantAsync(Proposer, CompanyA, [.. ManualPaymentPreparerGrants, NormalJournalPermissionNamesV1.DraftCreate]);
        await run.GrantAsync(Approver, CompanyA, NormalJournalPermissionNamesV1.DraftApprove);
        var payment = PaymentSave(Guid.Empty, linkedDocument: null);
        var newDay = payment.Preparation.OccurredOn;
        await SendAsync(maker, "/proposals", "first", new ProposeAccountingOpeningCutoffRequestV1(newDay.AddDays(-1), 0));
        await SendAsync(checker, "/approval", "first-approve", new ApproveAccountingOpeningCutoffRequestV1(1));
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await SendAsync(maker, "/proposals", "change", new ProposeAccountingOpeningCutoffRequestV1(newDay, 2));
        return (PaymentSave(bank, linkedDocument: null), newDay);

        static async Task SendAsync(HttpClient client, string path, string key, object body)
        {
            using var answer = await client.SendAsync(Post(OpeningCutoffPath + path, "SENTETIK-cutoff-" + key,
                Guid.NewGuid().ToString("N"), body));
            Assert.True(answer.StatusCode == HttpStatusCode.OK, await answer.Content.ReadAsStringAsync());
        }
    }

    private static Task<DateTime> CutoffInForceAsync(Run run) =>
        run.ScalarAsync<DateTime>("SELECT CONVERT(datetime2, CutoffDate) FROM accounting.OpeningCutoffDates WHERE CompanyId = @c", ("@c", CompanyA));

    private static async Task HoldAsync(SqlConnection connection, SqlTransaction transaction, string statement)
    {
        await using var command = new SqlCommand(statement, connection, transaction);
        await command.ExecuteScalarAsync();
    }

    /// <summary>Waits until SQL Server itself reports the state; the request must still be running then.</summary>
    private static async Task UntilAsync(Run run, Task<HttpResponseMessage> request, string count)
    {
        for (var attempt = 0; attempt < 400 && !request.IsCompleted; attempt++)
        {
            if (await run.ScalarAsync<int>(count) > 0) return;
            await Task.Delay(25);
        }

        Assert.Fail(request.IsCompleted ? "The request ended before it waited: " + await (await request).Content.ReadAsStringAsync()
            : "SQL Server never reported the awaited lock.");
    }
}
