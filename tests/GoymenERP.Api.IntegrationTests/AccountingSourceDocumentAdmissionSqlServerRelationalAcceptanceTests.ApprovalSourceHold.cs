using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-078: the approval of a voucher made from a collection of 30 TL checks the collection itself against a REAL SQL Server, the real host
/// and Finance's real rows. Everything is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// The approver holds no Finance permission. An unreadable collection answers 503, a changed amount or version 409, and neither books
    /// anything; the unchanged collection is booked once and the answer names nothing of Finance.
    /// </summary>
    [SqlServerFact]
    public async Task An_approver_without_a_Finance_permission_posts_a_collection_only_while_it_is_readable_and_unchanged()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var (receipt, draft) = await DraftedCollectionAsync(run);
        const string journals = "SELECT COUNT(*) FROM accounting.Journals";

        await using (var other = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await other.OpenAsync();
            await using var transaction = (SqlTransaction)await other.BeginTransactionAsync();
            await using (var command = new SqlCommand($"SELECT Id FROM finance.ReceiptDrafts WITH (XLOCK, ROWLOCK) WHERE Id = '{receipt.Id:D}'", other, transaction))
                await command.ExecuteScalarAsync();
            using var unreadable = await ApproveReceiptVoucherAsync(run, draft);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unreadable.StatusCode);
        }

        foreach (var (change, restore) in new[]
                 {
                     ("AmountText = N'31.00'", "AmountText = N'30.00'"),
                     ("Version = Version + 1", "Version = Version - 1"),
                 })
        {
            await run.ExecuteAsync($"UPDATE finance.ReceiptDrafts SET {change} WHERE Id = '{receipt.Id:D}'");
            using var changed = await ApproveReceiptVoucherAsync(run, draft);
            var body = await changed.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
            Assert.Contains(NormalJournalDraftPreparationCodesV1.VersionConflict, body, StringComparison.Ordinal);
            Assert.DoesNotContain("31", body.Replace(draft.ToString("D"), "", StringComparison.OrdinalIgnoreCase)
                .Split("\"traceId\"")[0], StringComparison.Ordinal);
            await run.ExecuteAsync($"UPDATE finance.ReceiptDrafts SET {restore} WHERE Id = '{receipt.Id:D}'");
        }

        // The port itself: another company's request, the other company's own question, another amount and another currency.
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        Assert.Equal(FinanceJournalSourceHoldStateV1.Unreadable, await AskAsync(run, CompanyA, CompanyB, receipt.Id, lira, 30m));
        Assert.Equal(FinanceJournalSourceHoldStateV1.Withdrawn, await AskAsync(run, CompanyB, CompanyB, receipt.Id, lira, 30m));
        Assert.Equal(FinanceJournalSourceHoldStateV1.Changed, await AskAsync(run, CompanyA, CompanyA, receipt.Id, lira, 30.01m));
        Assert.Equal(FinanceJournalSourceHoldStateV1.Changed, await AskAsync(run, CompanyA, CompanyA, receipt.Id, SettingsCurrencyIdentitiesV1.UnitedStatesDollar, 30m));
        Assert.Equal(FinanceJournalSourceHoldStateV1.Matches, await AskAsync(run, CompanyA, CompanyA, receipt.Id, lira, 30m));
        // A card collection of 30 keeps 29 net and 1 commission: only that split is this collection's.
        Assert.Equal(FinanceJournalSourceHoldStateV1.Matches, await AskAsync(run, CompanyA, CompanyA, receipt.Id, lira, 30m, 30m, 0m));
        var split = $"UPDATE finance.ReceiptDrafts SET PosBankNetAmountText = N'29.00', PosCommissionAmountText = N'1.00', PosCommissionBearer = 1 WHERE Id = '{receipt.Id:D}'";
        await run.ExecuteAsync(split);
        Assert.Equal(FinanceJournalSourceHoldStateV1.Matches, await AskAsync(run, CompanyA, CompanyA, receipt.Id, lira, 30m, 29m, 1m));
        Assert.Equal(FinanceJournalSourceHoldStateV1.Changed, await AskAsync(run, CompanyA, CompanyA, receipt.Id, lira, 30m, 30m, 0m));
        await run.ExecuteAsync(split.Replace("29.00", "28.00", StringComparison.Ordinal));
        Assert.Equal(FinanceJournalSourceHoldStateV1.Unreadable, await AskAsync(run, CompanyA, CompanyA, receipt.Id, lira, 30m, 28m, 1m));
        await run.ExecuteAsync($"UPDATE finance.ReceiptDrafts SET PosBankNetAmountText = NULL, PosCommissionAmountText = NULL, PosCommissionBearer = NULL WHERE Id = '{receipt.Id:D}'");
        Assert.Equal(0, await run.ScalarAsync<int>(journals));

        // The draft has a reason but no document, so the manager's approval hands the draft to the General Manager, who has no Finance permission
        // either. The collection is checked again there.
        using (var approved = await ApproveReceiptVoucherAsync(run, draft)) await ReadsNothingOfFinanceAsync(approved);
        await run.ExecuteAsync($"UPDATE finance.ReceiptDrafts SET AmountText = N'31.00' WHERE Id = '{receipt.Id:D}'");
        using (var changed = await ApproveAsGeneralManagerAsync(run, draft)) Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(0, await run.ScalarAsync<int>(journals));
        await run.ExecuteAsync($"UPDATE finance.ReceiptDrafts SET AmountText = N'30.00' WHERE Id = '{receipt.Id:D}'");
        using (var posted = await ApproveAsGeneralManagerAsync(run, draft)) await ReadsNothingOfFinanceAsync(posted);
        Assert.Equal(1, await run.ScalarAsync<int>(journals));

        async Task ReadsNothingOfFinanceAsync(HttpResponseMessage response)
        {
            var answer = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, answer);
            Assert.DoesNotContain("SENTETIK-MUT-EKSTRE", answer, StringComparison.Ordinal);
            Assert.DoesNotContain(FinanceBank.ToString("D"), answer, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(receipt.ProfileId, answer, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task<HttpResponseMessage> ApproveAsGeneralManagerAsync(Run run, Guid draftId)
    {
        await run.GrantAsync(OpeningGeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using var generalManager = run.Client(OpeningGeneralManager);
        var approve = Command(HttpMethod.Post, $"/api/v1/accounting/normal-journal-drafts/{draftId:D}/general-manager-approval", Key("receipt-general-manager"));
        approve.Content = System.Net.Http.Json.JsonContent.Create(new { expectedVersion = 2 });
        return await generalManager.SendAsync(approve);
    }

    /// <summary>
    /// A reversal of the collection waits while an approval holds it and succeeds afterwards; the approval that comes after the reversal is
    /// refused with 409 and books nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_reversal_waits_for_a_running_approval_of_its_collection_and_an_approval_after_it_is_refused()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        var (receipt, draft) = await DraftedCollectionAsync(run);
        var proposal = await ReverseAsync(run, "SENTETIK-reversal-maker", (service, context) => service.ProposeAsync(context,
            new CommandMetadata(Key("hold-propose")), new ProposeReversalRequest(receipt.Id, receipt.Version, new DateOnly(2026, 11, 21), "SENTETIK geri alma"), default));
        Assert.Equal(CommandOutcome.Succeeded, proposal.Outcome);

        Task<ReversalProposalCommandResult> reversal;
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await using var held = await scope.ServiceProvider.GetRequiredService<IFinanceJournalSourceHoldPortV1>().HoldAsync(CompanyA,
                new(FinanceJournalSourceHoldKindV1.BankReceipt, receipt.Id, SettingsCurrencyIdentitiesV1.TurkishLira, 30m));
            Assert.Equal(FinanceJournalSourceHoldStateV1.Matches, held.State);
            reversal = Task.Run(() => ReverseAsync(run, "SENTETIK-reversal-checker", (service, context) => service.ApproveAsync(context,
                new CommandMetadata(Key("hold-approve")), new ApproveReversalRequest(proposal.Resource!.Id, proposal.Resource.Version), default)));
            Assert.NotSame(reversal, await Task.WhenAny(reversal, Task.Delay(TimeSpan.FromSeconds(3))));
        }

        Assert.Equal(CommandOutcome.Succeeded, (await reversal).Outcome);
        using var late = await ApproveReceiptVoucherAsync(run, draft);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains(NormalJournalDraftPreparationCodesV1.VersionConflict, await late.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
    }

    private static async Task<(RecordedReceipt Receipt, Guid Draft)> DraftedCollectionAsync(Run run)
    {
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        await MigrateFinanceAsync(run, lira);
        await OpenVoucherPeriod(run);
        var receipt = await RecordReceiptAsync(run, lira, "30.00");
        await ActivateReceiptCatalogAsync(run, lira, receipt);
        return (receipt, await DraftReceiptVoucherAsync(run, receipt, "30.00", documented: false));
    }

    private static async Task<FinanceJournalSourceHoldStateV1> AskAsync(Run run, Guid current, Guid asked, Guid source, Guid currency, decimal amount,
        decimal? net = null, decimal? commission = null)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(current);
        await using var held = await scope.ServiceProvider.GetRequiredService<IFinanceJournalSourceHoldPortV1>()
            .HoldAsync(asked, new(FinanceJournalSourceHoldKindV1.BankReceipt, source, currency, amount, net, commission));
        return held.State;
    }

    /// <summary>Finance's real two-person reversal (SENTETIK people).</summary>
    private static async Task<ReversalProposalCommandResult> ReverseAsync(Run run, string person,
        Func<IReversalProposalService, FinanceContext, Task<ReversalProposalCommandResult>> command)
    {
        var (db, company, collector) = Finance(run);
        await using (db)
        {
            var user = new ReconciliationFinanceUser(person);
            var service = new ReversalProposalService(db, company, user, new ReconciliationFinancePermissions(), new ReconciliationOpenPeriod(),
                new FinanceAllocationReversalGate(db, company, user), collector,
                new FinanceReversalEnvelopes(new FinanceAuditEnvelope(ReversalProposalService.ProposeCommand, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(ReversalProposalService.ApproveCommand, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(db, company));
            return await command(service, new FinanceContext(CompanyA, person, $"hold-reversal-{Guid.NewGuid():N}", null));
        }
    }
}
