using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSqlServerRelationalAcceptanceTests
{
    /// <summary>KIM-D153: a proposed mark stops nothing; an approved one refuses a new voucher and still lets an older one be undone.</summary>
    [SqlServerFact]
    public async Task A_closed_account_takes_no_new_voucher_but_an_older_one_can_be_reversed()
    {
        await using var run = await Run.StartAsync();
        var period = await run.OpenSeptemberAsync(CompanyA);
        var accounts = Accounts(CompanyA);
        Journal original;
        await run.ScalarAsync<int>("""
            INSERT accounting.AccountPostingMarks (Id, CompanyId, AccountId, AccountCode, IsClosed, Reason, Status, Version, ProposedByUserId, ProposedAtUtc)
            VALUES (NEWID(), @c, @a, N'150.01', 1, N'SENTETIK kapanis', 1, 1, NEWID(), SYSDATETIMEOFFSET()); SELECT 1;
            """, ("@c", CompanyA), ("@a", accounts.Debit.AccountId));
        await using (var a = run.Store(CompanyA))
            original = (await a.Postings.ReceiveAsync(Request(CompanyA, "m-open", Guid.NewGuid(), accounts), period, Metadata(run))).Journal!;

        await run.ScalarAsync<int>("UPDATE accounting.AccountPostingMarks SET Status = 2, Version = 2, DecidedByUserId = NEWID(), DecidedAtUtc = SYSDATETIMEOFFSET() WHERE AccountId = @a; SELECT 1;",
            ("@a", accounts.Debit.AccountId));
        await using (var a = run.Store(CompanyA))
            Assert.Equal(AccountingStoreCodes.AccountClosed, (await Assert.ThrowsAsync<AccountingStoreException>(() =>
                a.Postings.ReceiveAsync(Request(CompanyA, "m-closed", Guid.NewGuid(), accounts), period, Metadata(run)))).Code);
        await using (var a = run.Store(CompanyA))
            Assert.Equal(PostingOutcomeKind.Posted, (await a.Postings.ReverseAsync(Consumer, "r-closed", original.Id, Guid.NewGuid(), InSeptember, period, Metadata(run))).Kind);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }
}
