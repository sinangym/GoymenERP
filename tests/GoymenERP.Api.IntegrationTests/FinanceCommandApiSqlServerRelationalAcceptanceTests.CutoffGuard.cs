using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 over HTTP on real SQL for a command that opens no transaction of its own (the manual bank payment draft): the
/// save takes the cut-off lock in its own short transaction, so a payment after the cut-off is saved and one dated on it is
/// refused with nothing recorded. SENTETIK Cari, account and amounts only.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_payment_draft_without_a_transaction_of_its_own_is_refused_on_the_cutoff_and_saved_the_day_after()
    {
        var cutoff = new DateOnly(2026, 9, 18);
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceOpeningCutoffDateReadPortV1>();
            services.AddScoped(_ => SyntheticFinanceOpeningCutoffDate.Found(cutoff));
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        using var maker = run.Client(Proposer, CompanyA);
        var onCutoff = PaymentSave(bank, linkedDocument: null);
        Assert.Equal(cutoff, onCutoff.Preparation.OccurredOn);

        using (var refused = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-cutoff-payment",
                   Guid.NewGuid().ToString("N"), onCutoff)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            var problem = await Json(refused);
            Assert.Equal(FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff, problem.GetProperty("code").GetString());
            Assert.Equal("occurredOn", problem.GetProperty("field").GetString());
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.Commands WHERE ManualBankPaymentId IS NOT NULL"));

        // Nothing was recorded for the refused key: the same key with a later day is a new command, and it commits.
        var dayAfter = onCutoff with { Preparation = onCutoff.Preparation with { OccurredOn = cutoff.AddDays(1) } };
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-cutoff-payment",
                   Guid.NewGuid().ToString("N"), dayAfter)))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));

        // Moving the cut-off: the saved payment (still a draft) stands in the way of its own day, not of the day before it.
        // There is no invoice, so only the dated-record count shows it. Every dated type is read on real SQL here.
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var port = scope.ServiceProvider.GetRequiredService<IFinanceOpeningCutoffDependentAcceptanceReadPortV1>();
        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 0, null, null), await port.ReadAsync(CompanyA, cutoff));
        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 0, null, null, 1, cutoff.AddDays(1), LatestRecordOn: cutoff.AddDays(1)),
            await port.ReadAsync(CompanyA, cutoff.AddDays(1)));
        Assert.False((await port.ReadAsync(CompanyB, cutoff)).Known);
        Assert.Equal(new FinanceOpeningCutoffChangeDecisionV1(FinanceOpeningCutoffChangeOutcomeV1.DatedRecords,
                FinanceOpeningCutoffChangeRulesV1.DatedRecordsCode, 1, cutoff.AddDays(1), cutoff.AddDays(1)),
            FinanceOpeningCutoffChangeRulesV1.Judge(cutoff, cutoff.AddDays(1), await port.ReadAsync(CompanyA, cutoff.AddDays(1))));
    }

    /// <summary>
    /// The race of a change with a save: under the Exclusive lock the read sees nothing and the change is allowed, while a
    /// payment of the day that is becoming the cut-off waits; once the change commits the payment is judged against the new
    /// day and refused, so no record is ever left behind the cut-off.
    /// </summary>
    [SqlServerFact]
    public async Task A_payment_saved_while_the_cutoff_moves_waits_for_the_change_and_is_judged_against_the_new_day()
    {
        var moving = new MovingCutoff { Day = new DateOnly(2026, 9, 17) };
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceOpeningCutoffDateReadPortV1>();
            services.AddSingleton<IFinanceOpeningCutoffDateReadPortV1>(moving);
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        using var maker = run.Client(Proposer, CompanyA);
        var payment = PaymentSave(bank, linkedDocument: null);
        var newCutoff = payment.Preparation.OccurredOn;
        Assert.Equal(moving.Day.AddDays(1), newCutoff);

        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var change = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var take = new SqlCommand("DECLARE @r int; EXEC @r = sys.sp_getapplock @Resource = @resource, "
                         + "@LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000; SELECT @r;", connection, change))
        {
            take.Parameters.AddWithValue("@resource", FinanceOpeningCutoffLockV1.Resource(CompanyA));
            Assert.True((int)(await take.ExecuteScalarAsync())! >= 0);
        }

        var save = maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-cutoff-race",
            Guid.NewGuid().ToString("N"), payment));
        // Wait until the save really queues on an application lock of this database.
        var waiting = 0;
        for (var attempt = 0; attempt < 150 && waiting == 0 && !save.IsCompleted; attempt++)
        {
            await Task.Delay(100);
            waiting = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
                + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()");
        }

        Assert.Equal(1, waiting);
        Assert.False(save.IsCompleted, "The save did not wait for the change of the cut-off.");

        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var read = await scope.ServiceProvider.GetRequiredService<IFinanceOpeningCutoffDependentAcceptanceReadPortV1>()
                .ReadAsync(CompanyA, newCutoff);
            Assert.Equal(FinanceOpeningCutoffChangeOutcomeV1.Allowed,
                FinanceOpeningCutoffChangeRulesV1.Judge(moving.Day, newCutoff, read).Outcome);
        }

        moving.Day = newCutoff;
        await change.CommitAsync();

        using var refused = await save;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal(FinanceOpeningCutoffGuardCodesV1.RecordBeforeOpeningCutoff,
            (await Json(refused)).GetProperty("code").GetString());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));
    }

    private sealed class MovingCutoff : IFinanceOpeningCutoffDateReadPortV1
    {
        public DateOnly Day { get; set; }

        public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.Found, Day, null));
    }

    [SqlServerFact]
    public async Task A_company_without_an_approved_cutoff_gets_503_with_its_reason_for_a_payment_draft_and_nothing_is_recorded()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
            services.RemoveAll<IFinanceOpeningCutoffDateReadPortV1>();
            services.AddScoped(_ => SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured));
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        using var maker = run.Client(Proposer, CompanyA);

        using var refused = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-no-cutoff-payment",
            Guid.NewGuid().ToString("N"), PaymentSave(bank, linkedDocument: null)));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        var problem = await Json(refused);
        Assert.Equal("Kesim tarihi henüz onaylanmadı.", problem.GetProperty("title").GetString());
        // The guard's own code stays in the log; the answer keeps the platform's 503 code.
        Assert.NotEqual(FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable, problem.GetProperty("code").GetString());
        Assert.Equal((0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.Commands WHERE ManualBankPaymentId IS NOT NULL")));
    }
}
