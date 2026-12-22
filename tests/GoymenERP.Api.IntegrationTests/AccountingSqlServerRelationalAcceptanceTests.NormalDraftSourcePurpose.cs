using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSqlServerRelationalAcceptanceTests
{
    /// <summary>AG-078 (S1): a package purpose and the mapping's fixed purpose must never book one source twice.</summary>
    [SqlServerFact]
    public async Task One_source_gets_no_draft_under_a_second_purpose_even_when_both_are_prepared_at_once()
    {
        await using var run = await Run.StartAsync();
        var first = SourceDraft(run, Guid.NewGuid(), "finance.bank-receipt");
        Assert.Null(await PrepareAsync(first));
        Assert.Equal(NormalJournalDraftStoreCodesV1.PostingConflict,
            await PrepareAsync(SourceDraft(run, first.Request.Source.SourceId, "SENTETIK-package-purpose")));
        // The same purpose may be prepared again (a draft cannot be withdrawn); the original journal index posts only one of them.
        Assert.Null(await PrepareAsync(SourceDraft(run, first.Request.Source.SourceId, "finance.bank-receipt")));
        Assert.Null(await PrepareAsync(SourceDraft(run, Guid.NewGuid(), "SENTETIK-package-purpose")));

        for (var round = 0; round < 5; round++)
        {
            var source = Guid.NewGuid();
            var answers = await Task.WhenAll(
                Task.Run(() => PrepareAsync(SourceDraft(run, source, "finance.bank-receipt"))),
                Task.Run(() => PrepareAsync(SourceDraft(run, source, "SENTETIK-package-purpose"))));
            Assert.Single(answers, code => code is null);
            Assert.Single(answers, code => code == NormalJournalDraftStoreCodesV1.PostingConflict);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE SourceId = @s", ("@s", source)));
        }

        async Task<string?> PrepareAsync(NormalJournalDraftV1 draft)
        {
            await using var scope = run.Store(CompanyA);
            try
            {
                await scope.GuardedDrafts.CreateNormalDraftAsync(draft, static _ => Task.CompletedTask, Metadata(run));
                return null;
            }
            catch (AccountingStoreException refused)
            {
                return refused.Code;
            }
        }
    }

    private static NormalJournalDraftV1 SourceDraft(Run run, Guid sourceId, string purpose)
    {
        var accounts = Accounts(CompanyA);
        var mirror = new AccountPlanMirrorV1(CompanyA, "synthetic-mikro-plan-v1", new string('a', 64), run.Actor, RecordedAt,
            [new(accounts.Debit, "100", "Synthetic debit"), new(accounts.Credit, "200", "Synthetic credit")]);
        var rule = new NormalJournalPostingRuleV1(mirror, purpose, "synthetic-rule-1", run.Actor, RecordedAt,
            [new("debit", PostingSide.Debit, accounts.Debit), new("credit", PostingSide.Credit, accounts.Credit)]);
        var id = Guid.NewGuid();
        return NormalJournalDraftV1.Prepare(JournalKind.Original,
            new PostingRequest(Consumer, id.ToString("D"), id, new SourceReference(CompanyA, sourceId, purpose), rule.Version, Currency, InSeptember,
                [new("debit", accounts.Debit, PostingSide.Debit, 100m), new("credit", accounts.Credit, PostingSide.Credit, 100m)]),
            1, run.Actor, mirror, rule).Draft!;
    }
}
