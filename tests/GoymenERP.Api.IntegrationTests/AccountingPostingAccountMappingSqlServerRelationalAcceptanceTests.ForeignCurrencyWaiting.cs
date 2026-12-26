using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingPostingAccountMappingSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// FNS-D259: a USD expense payment whose accounts are all mapped still waits in the received Finance source list with
    /// <c>finance_tl_pending</c> (the list the waiting and "manually in Mikro" screens read); preparing its draft answers the existing
    /// 503 and nothing is drafted or posted. Finance's own record is SENTETIK; the mapping, the received source and HTTP are real.
    /// </summary>
    [SqlServerFact]
    public async Task FNS_D259_a_USD_expense_payment_with_its_accounts_mapped_waits_for_its_TL_amount_and_gets_no_draft()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Preparer, AccountingPostingAccountMappingPermissionNamesV1.Prepare, ErpPermissions.AccountingJournalsRead,
            NormalJournalPermissionNamesV1.DraftCreate, ErpPermissions.FinanceExpensePaymentDraftRead);
        await run.GrantAsync(Checker, AccountingPostingAccountMappingPermissionNamesV1.Activate);
        var at = new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);
        var payment = new ExpensePaymentView(Guid.NewGuid(), CompanyA, ExpensePaymentStatus.Recorded,
            new(ExpensePaymentSourceKind.Cash, FirstCash, ExpenseItem, new("1000", SettingsCurrencyIdentitiesV1.UnitedStatesDollar),
                new("SENTETIK-profile", "1"), new(2026, 11, 17), null, null, "SENTETIK USD expense"), "SENTETIK-maker", at.AddHours(-2),
            "SENTETIK-checker", at.AddHours(-1), "SENTETIK-recorder", at, true, "3");
        await using var host = run.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var finance = DispatchProxy.Create<IExpensePaymentService, RecordedExpense>();
            ((RecordedExpense)(object)finance).Payment = payment;
            services.AddScoped(_ => finance);
        }));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var id = Guid.NewGuid();
            await scope.ServiceProvider.GetRequiredService<IFinanceJournalSourceStoreV1>().AcceptAsync(new(FinanceJournalSourceInboxV1.SourceName, id, CompanyA,
                NormalJournalSourceKindsV1.RecordedExpensePayment, 1,
                JsonSerializer.Serialize(new FinanceExpensePaymentRecordedV1(id, payment), FinanceJson.CreateOptions()), at, "SENTETIK-finance", null), default);
        }

        using (var preparer = run.Client(Preparer))
        using (var prepared = await PrepareRowsAsync(preparer, 0,
            new { purpose = "treasury", mappingKey = "cash", accountId = Receivable120, treasuryAccountId = FirstCash },
            new { purpose = "expense-item", mappingKey = "expense", accountId = Revenue600, expenseItemId = ExpenseItem }))
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        using (var checker = run.Client(Checker))
        using (var activated = await ActivateAsync(checker, 1, 1, 0, Key("usd-waiting")))
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);

        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", Preparer);
        client.DefaultRequestHeaders.Add("X-Company-Id", CompanyA.ToString());
        var waiting = await SourceAsync(client);
        Assert.Equal(("BindingUnavailable", FinanceNormalJournalWaitingReasonsV1.TlAmountPending),
            (waiting.GetProperty("mappingStatus").GetString(), waiting.GetProperty("waitingReason").GetString()));
        Assert.Equal(SettingsCurrencyIdentitiesV1.UnitedStatesDollar, waiting.GetProperty("currencyId").GetGuid());

        using var request = Command(HttpMethod.Post, "/api/v1/accounting/normal-journal-drafts", Key("usd-draft"));
        request.Content = JsonContent.Create(new
        {
            draftId = Guid.NewGuid(), sourceId = payment.Id, transactionDate = "2026-11-17", accountingDate = "2026-11-17", valueDate = (string?)null,
            expectedPreparationVersion = new string('a', 64),
            lines = new[] { new { accountId = Revenue600, side = "Debit", amount = "1000" }, new { accountId = Receivable120, side = "Credit", amount = "1000" } },
        });
        using (var response = await client.SendAsync(request))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE SourceId = @s", ("@s", payment.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
    }

    public class RecordedExpense : DispatchProxy
    {
        public ExpensePaymentView? Payment { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IExpensePaymentService.DetailAuthorizedAsync) && (Guid)args![1]! == Payment!.Id
                ? Task.FromResult(new ReadResult<ExpensePaymentView>(ReadOutcome.Found, Payment)) : throw new NotSupportedException(method?.Name);
    }
}
