using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Posting;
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
    /// AG-078, no approved package: the user sees why the payment waits, the activated mapping makes it ready, one draft is prepared and the
    /// list says so. Finance's own record is SENTETIK; the mapping, the received source, the draft and the HTTP answers are real.
    /// </summary>
    [SqlServerFact]
    public async Task An_expense_payment_waits_with_its_reason_until_its_cash_account_is_mapped_and_then_shows_its_draft()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Preparer, AccountingPostingAccountMappingPermissionNamesV1.Prepare, ErpPermissions.AccountingJournalsRead,
            NormalJournalPermissionNamesV1.DraftCreate, ErpPermissions.FinanceExpensePaymentDraftRead);
        await run.GrantAsync(Checker, AccountingPostingAccountMappingPermissionNamesV1.Activate);
        var at = new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);
        var payment = new ExpensePaymentView(Guid.NewGuid(), CompanyA, ExpensePaymentStatus.Recorded,
            new(ExpensePaymentSourceKind.Cash, FirstCash, ExpenseItem, new("1000", SettingsCurrencyIdentitiesV1.TurkishLira), new("SENTETIK-profile", "1"),
                new(2026, 11, 17), null, null, "SENTETIK expense"), "SENTETIK-maker", at.AddHours(-2), "SENTETIK-checker", at.AddHours(-1),
            "SENTETIK-recorder", at, true, "3");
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

        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Development-User", Preparer);
        client.DefaultRequestHeaders.Add("X-Company-Id", CompanyA.ToString());
        var waiting = await SourceAsync(client);
        Assert.Equal("BindingUnavailable", waiting.GetProperty("mappingStatus").GetString());
        Assert.Equal(FinanceNormalJournalWaitingReasonsV1.MappingUnavailable, waiting.GetProperty("waitingReason").GetString());
        Assert.False(waiting.TryGetProperty("hasDraft", out _));

        // The other cash account is mapped: this one still waits and is not booked on it.
        await MapAsync(1, SecondCash);
        Assert.Equal(FinanceNormalJournalWaitingReasonsV1.MappingPending, (await SourceAsync(client)).GetProperty("waitingReason").GetString());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await DraftAsync(client, new string('a', 64)));
        await MapAsync(2, FirstCash);
        var ready = await SourceAsync(client);
        Assert.Equal("BindingAvailable", ready.GetProperty("mappingStatus").GetString());
        Assert.False(ready.TryGetProperty("waitingReason", out _));
        Assert.Equal(HttpStatusCode.Created, await DraftAsync(client, ready.GetProperty("preparationVersion").GetString()!));
        Assert.True((await SourceAsync(client)).GetProperty("hasDraft").GetBoolean());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE SourceId = @s", ("@s", payment.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));

        async Task MapAsync(long version, Guid cash)
        {
            using var preparer = run.Client(Preparer);
            using var prepared = await PrepareRowsAsync(preparer, version - 1,
                new { purpose = "treasury", mappingKey = "cash", accountId = Receivable120, treasuryAccountId = cash },
                new { purpose = "expense-item", mappingKey = "expense", accountId = Revenue600, expenseItemId = ExpenseItem });
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
            using var checker = run.Client(Checker);
            using var activated = await ActivateAsync(checker, version, 1, version - 1, Key("waiting"));
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        }

        async Task<HttpStatusCode> DraftAsync(HttpClient sender, string preparation)
        {
            using var request = Command(HttpMethod.Post, "/api/v1/accounting/normal-journal-drafts", Key("draft"));
            request.Content = JsonContent.Create(new
            {
                draftId = Guid.NewGuid(), sourceId = payment.Id, transactionDate = "2026-11-17", accountingDate = "2026-11-17", valueDate = (string?)null,
                expectedPreparationVersion = preparation,
                lines = new[] { new { accountId = Revenue600, side = "Debit", amount = "1000" }, new { accountId = Receivable120, side = "Credit", amount = "1000" } },
            });
            using var response = await sender.SendAsync(request);
            return response.StatusCode;
        }
    }

    private static async Task<JsonElement> SourceAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/accounting/finance-journal-sources");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.Single((await Json(response)).GetProperty("items").EnumerateArray());
    }

    public class RecordedExpense : DispatchProxy
    {
        public ExpensePaymentView? Payment { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IExpensePaymentService.DetailAuthorizedAsync) && (Guid)args![1]! == Payment!.Id
                ? Task.FromResult(new ReadResult<ExpensePaymentView>(ReadOutcome.Found, Payment)) : throw new NotSupportedException(method?.Name);
    }
}
