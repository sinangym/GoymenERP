using System.Net;
using System.Net.Http.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingPostingAccountMappingSqlServerRelationalAcceptanceTests
{
    private static readonly Guid FirstCash = Guid.Parse("a7800000-0000-4000-8000-0000000000c1");
    private static readonly Guid SecondCash = Guid.Parse("a7800000-0000-4000-8000-0000000000c2");
    private static readonly Guid ExpenseItem = Guid.Parse("a7800000-0000-4000-8000-0000000000e1");
    private static readonly Guid Department = Guid.Parse("a7800000-0000-4000-8000-0000000000d1");

    /// <summary>AG-078: the first cash account is mapped, the second one is not and gets no other account; the database refuses a general row.</summary>
    [SqlServerFact]
    public async Task Each_cash_account_and_expense_item_answers_only_for_itself_and_the_database_refuses_a_general_row()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Preparer, AccountingPostingAccountMappingPermissionNamesV1.Prepare);
        await run.GrantAsync(Checker, AccountingPostingAccountMappingPermissionNamesV1.Activate);
        using var preparer = run.Client(Preparer);
        using (var general = await PrepareRowsAsync(preparer, 0, new { purpose = "treasury", mappingKey = "cash", accountId = Receivable120 }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, general.StatusCode);
        }

        using (var prepared = await PrepareRowsAsync(preparer, 0,
            new { purpose = "treasury", mappingKey = "cash", accountId = Receivable120, treasuryAccountId = FirstCash },
            new { purpose = "expense-item", mappingKey = "expense", accountId = Revenue600, expenseItemId = ExpenseItem },
            new { purpose = "expense-item", mappingKey = "expense", accountId = Export601, expenseItemId = ExpenseItem, costCenterDepartmentId = Department }))
        {
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
            var stored = (await Json(prepared)).GetProperty("rows");
            Assert.Equal(FirstCash, stored[0].GetProperty("treasuryAccountId").GetGuid());
            Assert.False(stored[0].TryGetProperty("expenseItemId", out _));
        }

        FinanceNormalJournalAccountQuestionV1[] questions =
        [
            new("a", PostingSide.Debit, "treasury", "cash", FirstCash),
            new("b", PostingSide.Debit, "treasury", "cash", SecondCash),
            new("c", PostingSide.Debit, "expense-item", "expense", ExpenseItemId: ExpenseItem),
            new("d", PostingSide.Debit, "expense-item", "expense", ExpenseItemId: ExpenseItem, CostCenterDepartmentId: Department),
            new("e", PostingSide.Debit, "expense-item", "expense", ExpenseItemId: ExpenseItem, CostCenterDepartmentId: SecondCash),
        ];
        Assert.Null(await ReadAsync(run, new DateOnly(2026, 11, 2), questions));
        using (var client = run.Client(Checker))
        using (var activated = await ActivateAsync(client, 1, 1, 0, Key("finance-activate")))
        {
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        }

        var answer = (await ReadAsync(run, new DateOnly(2026, 11, 2), questions))!;
        Assert.Equal(1, answer.MappingVersion);
        Assert.Equal([Receivable120, null, Revenue600, Export601, null], answer.Accounts.Select(account => account?.AccountId));
        Assert.Null(await ReadAsync(run, new DateOnly(2026, 10, 31), questions));

        foreach (var refused in new[]
        {
            "UPDATE accounting.PostingAccountMappingRows SET TreasuryAccountId = NULL WHERE Purpose = N'treasury'",
            "UPDATE accounting.PostingAccountMappingRows SET TreasuryAccountId = '00000000-0000-0000-0000-000000000000' WHERE Purpose = N'treasury'",
            "UPDATE accounting.PostingAccountMappingRows SET ExpenseItemId = NULL WHERE Purpose = N'expense-item'",
            "UPDATE accounting.PostingAccountMappingRows SET ItemType = N'Steel' WHERE Purpose = N'treasury'",
            "UPDATE accounting.PostingAccountMappingRows SET Purpose = N'sales-invoice', MappingKey = N'receivable' WHERE Purpose = N'treasury'",
        })
        {
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(refused))).Number);
        }

        Assert.Equal(2601, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE accounting.PostingAccountMappingRows SET CostCenterDepartmentId = NULL WHERE Purpose = N'expense-item'"))).Number);
    }

    /// <summary>Rolls the empty store back and forward for real, then refuses while a cash account is mapped.</summary>
    [SqlServerFact]
    public async Task The_finance_source_voucher_migration_Down_passes_with_an_invoice_mapping_and_refuses_while_a_cash_account_is_mapped()
    {
        await using var run = await Run.StartAsync();
        await run.GrantAsync(Preparer, AccountingPostingAccountMappingPermissionNamesV1.Prepare);
        using var client = run.Client(Preparer);
        using (var prepared = await PrepareAsync(client, 0, Key("invoice")))
        {
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        }

        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var database = scope.ServiceProvider.GetRequiredService<AccountingDbContext>().Database;
            var migrator = database.GetService<IMigrator>();
            await migrator.MigrateAsync("AddAccountingFiscalCorrections");
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE name IN (N'TreasuryAccountId', N'RequestJson') "
                + "AND object_id IN (OBJECT_ID(N'accounting.PostingAccountMappingRows'), OBJECT_ID(N'accounting.SourceDocumentAdmissions'))"));
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PostingAccountMappingRows"));
            await migrator.MigrateAsync();
        }

        using (var prepared = await PrepareRowsAsync(client, 1,
            new { purpose = "treasury", mappingKey = "cash", accountId = Receivable120, treasuryAccountId = FirstCash }))
        {
            Assert.Equal(HttpStatusCode.Created, prepared.StatusCode);
        }

        var guard = Assert.IsType<SqlOperation>(new AddFinanceSourceVouchers().DownOperations[0]).Sql;
        Assert.Equal(52625, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.PostingAccountMappingRows WHERE Purpose = N'treasury'"));
    }

    private static async Task<FinanceNormalJournalAccountsV1?> ReadAsync(Run run, DateOnly day, IReadOnlyList<FinanceNormalJournalAccountQuestionV1> questions)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return await scope.ServiceProvider.GetRequiredService<IFinanceNormalJournalAccountReaderV1>().ReadAsync(CompanyA, day, questions, default);
    }

    private static Task<HttpResponseMessage> PrepareRowsAsync(HttpClient client, long expectedLatest, params object[] rows)
    {
        var request = Command(HttpMethod.Post, MappingsPath, Key("finance"));
        request.Content = JsonContent.Create(new { expectedLatestMappingVersion = expectedLatest, effectiveFrom = "2026-11-01", rows });
        return client.SendAsync(request);
    }
}
