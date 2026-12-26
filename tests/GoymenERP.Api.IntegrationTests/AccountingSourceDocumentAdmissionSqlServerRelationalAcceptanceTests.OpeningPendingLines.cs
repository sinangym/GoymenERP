using System.Net;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>S7 in real SQL: the unfinished lines are a SENTETIK Finance stand-in; the drafts, both approvals and the journal are the real ones.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_half_applied_opening_batch_stops_both_approvals_and_the_opening_posts_once_when_the_batch_is_finished()
    {
        var finance = new OpeningPendingLines();
        await using var run = await OpeningRunAsync(services: services => services.AddSingleton<IAccountingOpeningPendingLinesReadPortV1>(finance));
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-half-batch");

        // Every compared scope is equal; only the batch says that 20.000 TL is still missing.
        finance.Lines = [new("openItems", Guid.NewGuid(), 2, "SENTETIK-2", "20000.00", SettingsCurrencyIdentitiesV1.TurkishLira, "opening_line_not_applied")];
        using (var refused = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, Key("opening-half-1")))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.BatchLinesPending, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        finance.Lines = null;
        using (var silent = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, Key("opening-half-2")))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, silent.StatusCode);
        }

        // A new batch is entered between the two approvals: the General Manager's decision posts nothing.
        finance.Lines = [];
        using (var late = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-half-3"), beforePosting: () =>
                   finance.Lines = [new("instruments", Guid.NewGuid(), 1, "SENTETIK-3", "5000.00", SettingsCurrencyIdentitiesV1.TurkishLira, "opening_line_not_applied")]))
        {
            Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        finance.Lines = [];
        using var decided = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key("opening-half-4"));
        Assert.True(decided.StatusCode == HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>SENTETIK Finance answer; null lines = it cannot tell.</summary>
    private sealed class OpeningPendingLines : IAccountingOpeningPendingLinesReadPortV1
    {
        public IReadOnlyList<AccountingOpeningPendingLineV1>? Lines { get; set; } = [];

        public Task<AccountingOpeningPendingLinesAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Lines is null ? AccountingOpeningPendingLinesAnswerV1.Unavailable()
                : new AccountingOpeningPendingLinesAnswerV1(AccountingOpeningPendingLinesStatusV1.Read, Lines));
    }
}
