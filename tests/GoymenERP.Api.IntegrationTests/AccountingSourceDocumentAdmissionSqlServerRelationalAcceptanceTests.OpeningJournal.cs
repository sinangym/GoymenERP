using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-19 Şekil B against a REAL SQL Server and the real host: the opening journal is a normal draft of
/// the approved package's <c>accounting.opening-journal.v1</c> row; the person enters the lines; the approval compares the
/// trial balance through the accounting date + the draft with the Finance bank balance (a real recorded receipt) at 0,00
/// tolerance and asks Inventory for non-opening movements. Every account, amount, source, bank and grant is SENTETIK; the
/// counter account "500.SENTETIK" is a test input, not a chosen counter account (ACL-1 müşavir bekliyor).
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OpeningPath = "/api/v1/accounting/opening-journal";
    private static readonly Guid ChequeGiven103 = Guid.Parse("e0420000-0000-4000-8000-000000000103");
    private static readonly Guid Capital500 = Guid.Parse("e0420000-0000-4000-8000-000000000500");
    private static readonly Guid OpeningSourceTl = Guid.Parse("e0420000-0000-4000-8000-0000000019a1");
    private static readonly Guid OpeningSourceTlSecond = Guid.Parse("e0420000-0000-4000-8000-0000000019a2");
    private static readonly DateOnly OpeningDate = new(2026, 11, 30);
    private static readonly Guid TradeGoods153 = Guid.Parse("e0420000-0000-4000-8000-000000000153");
    private static readonly Guid Cash100 = Guid.Parse("e0420000-0000-4000-8000-000000000100");
    private static readonly Guid FinanceCash = Guid.Parse("e0420000-0000-4000-8000-0000000000c1");
    private const string OpeningBankName = "SENTETIK mutabakat bankası";

    [SqlServerFact]
    public async Task The_opening_journal_is_created_checked_approved_by_another_person_replayed_and_shows_in_the_trial_balance()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-equal");

        // The difference report writes nothing and is Equal: 102 = 1000 (draft) against the Finance bank balance 1000.
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        var line = Assert.Single(check.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Bank);
        Assert.Equal((AccountingSubledgerKindsV1.Bank, "1000", "1000", "0"), (line.SubledgerKind, line.TrialBalance, line.Subledger,
            line.Difference));
        // v2: the party (120, the receipt's credit) is mapped and Equal too; no kind or scope is left without a control account.
        Assert.All(check.Lines, compared => Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Equal, compared.Status));
        Assert.Contains(check.Lines, compared => compared.SubledgerKind == AccountingSubledgerKindsV1.Party);
        Assert.Empty(check.Gaps);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));

        // ROL-D14: the preparer holds the approve name too and is still refused (403); nothing is posted or recorded.
        await run.GrantAsync(Preparer, NormalJournalPermissionNamesV1.DraftApprove);
        using (var self = await ApproveOpeningAsync(run, Preparer, draft.DraftId, Key("opening-self")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        }

        var key = Key("opening-approve");
        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, key))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        // A lost answer: the same key again returns the same journal as a replay; nothing more is posted.
        using (var replay = await ApproveOpeningAsync(run, Checker, draft.DraftId, key))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
            Assert.Equal(draft.DraftId, JsonDocument.Parse(await replay.Content.ReadAsStringAsync()).RootElement
                .GetProperty("draft").GetProperty("postedJournalId").GetGuid());
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c AND Kind = 1 AND PostingPurpose = N'accounting.opening-balance'",
            ("@c", CompanyA)));
        Assert.Equal(1000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId = @a",
            ("@c", CompanyA), ("@a", Bank102)));
        using (var reader = run.Client(Checker))
        using (var trial = await reader.GetAsync("/api/v1/accounting/trial-balance?fromAccountingDate=2026-11-01&throughAccountingDate=2026-11-30"))
        {
            var body = await trial.Content.ReadAsStringAsync();
            Assert.True(trial.StatusCode == HttpStatusCode.OK, body);
            Assert.Contains(Bank102.ToString("D"), body, StringComparison.OrdinalIgnoreCase);
        }

        // The state shows the posted journal; a second opening in TL is refused (409) and the database holds it as well.
        var status = await OpeningStatusAsync(run, Checker);
        Assert.Equal(AccountingOpeningJournalStatesV1.Open, status.State);
        var tl = Assert.Single(status.Currencies);
        Assert.Equal((AccountingOpeningJournalStatesV1.Posted, draft.DraftId), (tl.State, tl.Posted!.JournalId));
        var second = await CreateOpeningDraftAsync(run, OpeningSourceTlSecond, "1.00", "opening-second", grant: false);
        using (var refused = await ApproveOpeningAsync(run, Checker, second.DraftId, Key("opening-second-approve")))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.AlreadyPosted, await refused.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO accounting.Journals (Id, CompanyId, Kind, SourceId, PostingPurpose, PostingRuleVersion, CurrencyId, "
            + "TransactionDate, AccountingDate, ValueDate, RecordedAtUtc, LinkedJournalId, CorrectionId, PeriodId, StoredAtUtc, StoredBy, CorrelationId) "
            + $"SELECT NEWID(), CompanyId, Kind, '{OpeningSourceTlSecond:D}', PostingPurpose, PostingRuleVersion, CurrencyId, TransactionDate, "
            + "AccountingDate, ValueDate, RecordedAtUtc, LinkedJournalId, CorrectionId, PeriodId, StoredAtUtc, StoredBy, CorrelationId "
            + $"FROM accounting.Journals WHERE Id = '{draft.DraftId:D}'"));
        Assert.Contains("UX_Journals_Opening", duplicate.Message, StringComparison.Ordinal);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));

        // P2-1 (OPEN-ACF-1): the general reversal route refuses the opening journal with its typed 422; nothing is staged.
        await run.GrantAsync(Checker, AccountingJournalReversalPermissionNamesV1.Propose);
        var openingPeriod = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.Periods WHERE CompanyId = @c AND StartsOn <= @d AND EndsOn >= @d",
            ("@c", CompanyA), ("@d", OpeningDate.ToDateTime(TimeOnly.MinValue)));
        using (var reverser = run.Client(Checker))
        {
            using var propose = Command(HttpMethod.Post, "/api/v1/accounting/journal-reversal-proposals", Key("opening-reversal"));
            propose.Content = JsonContent.Create(new ProposeAccountingJournalReversalRequestV1(Guid.NewGuid(), draft.DraftId,
                openingPeriod, "2026-11-30", "2026-11-30", null, "SENTETIK açılış ters kaydı"));
            using var refusedReversal = await reverser.SendAsync(propose);
            var body = await refusedReversal.Content.ReadAsStringAsync();
            Assert.True(refusedReversal.StatusCode == HttpStatusCode.UnprocessableEntity, body);
            Assert.Equal(AccountingJournalReversalStoreCodesV1.OpeningJournalReversalClosed,
                JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalReversalProposals WHERE CompanyId = @c", ("@c", CompanyA)));

        // P3-3: a proposal of the opening journal staged before the propose-time refusal existed (SENTETIK row written
        // straight to the table) is refused at approval with the same typed 422; it stays Pending and nothing is posted.
        var staged = Guid.NewGuid();
        await run.ExecuteAsync("INSERT INTO accounting.JournalReversalProposals (Id, CompanyId, SourceJournalId, ReversalJournalId, "
            + "PeriodId, TransactionDate, AccountingDate, ValueDate, Reason, ProposedByUserId, ProposedAtUtc, Status, DecidedByUserId, "
            + $"DecidedAtUtc, DecisionReason, Version) VALUES ('{staged:D}', '{CompanyA:D}', '{draft.DraftId:D}', NULL, '{openingPeriod:D}', "
            + $"'2026-11-30', '2026-11-30', NULL, N'SENTETIK eski teklif', '{Guid.NewGuid():D}', SYSUTCDATETIME(), 1, NULL, NULL, NULL, 1);");
        await run.GrantAsync(Checker, AccountingJournalReversalPermissionNamesV1.Approve);
        using (var approver = run.Client(Checker))
        {
            using var approve = Command(HttpMethod.Post, $"/api/v1/accounting/journal-reversal-proposals/{staged:D}/approval",
                Key("opening-reversal-approve"));
            approve.Content = JsonContent.Create(new ApproveAccountingJournalReversalRequestV1(1));
            using var refusedApproval = await approver.SendAsync(approve);
            var body = await refusedApproval.Content.ReadAsStringAsync();
            Assert.True(refusedApproval.StatusCode == HttpStatusCode.UnprocessableEntity, body);
            Assert.Equal(AccountingJournalReversalStoreCodesV1.OpeningJournalReversalClosed,
                JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT Status FROM accounting.JournalReversalProposals WHERE Id = @p",
            ("@p", staged)), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA))));

        // Down refuses while an opening journal exists (forward fix): THROW 52661 before the index is dropped.
        var guard = Assert.IsType<SqlOperation>(new AddOpeningJournalUniqueness().DownOperations[0]).Sql;
        var down = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52661, down.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.indexes WHERE name = N'UX_Journals_Opening' AND has_filter = 1 AND is_unique = 1"));
    }

    [SqlServerFact]
    public async Task One_kurus_difference_stops_the_opening_approval_with_a_409_and_records_no_journal_and_no_command()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "999.99", "opening-kurus");

        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerDifference], check.Refusals);
        var bank = Assert.Single(check.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Bank);
        Assert.Equal(("999.99", "1000", "-0.01"), (bank.TrialBalance, bank.Subledger, bank.Difference));

        var key = Key("opening-kurus-approve");
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, key))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.SubledgerDifference, body, StringComparison.Ordinal);
            // v2 item 5: the approver sees the difference on the 409 itself (with the reconciliation read name: figures).
            var opening = OpeningRefusal(body);
            Assert.True(opening.FiguresVisible);
            Assert.Contains(opening.Items, item => (item.SubledgerKind, item.Status, item.TrialBalance, item.Subledger, item.Difference)
                == (AccountingSubledgerKindsV1.Bank, AccountingSubledgerReconciliationStatusesV1.Difference, "999.99", "1000", "-0.01"));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM accounting.NormalJournalDrafts WHERE Id = @d",
            ("@d", draft.DraftId)));

        // No opening journal exists, so the 52661 part passes; the approved root table (YOL-D151) is kept by 52698.
        var guard = Assert.IsType<SqlOperation>(new AddOpeningJournalUniqueness().DownOperations[0]).Sql;
        Assert.Equal(52698, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    /// <summary>The opening always needs the General Manager, so its preparer always writes why; spaces are no reason, on either side of the decision.</summary>
    [SqlServerFact]
    public async Task An_opening_without_a_written_reason_is_refused_and_a_General_Manager_cannot_reject_it_without_one()
    {
        await using var run = await OpeningRunAsync();
        foreach (var (reason, key) in new[] { ((string?)null, "opening-no-reason"), ("   ", "opening-blank-reason") })
        {
            using var refused = await SendOpeningDraftAsync(run, OpeningSourceTl, "1000.00", key, true, reason);
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest && body.Contains(NormalJournalDraftReasonRulesV1.Field, StringComparison.Ordinal), body);
        }

        Assert.Equal((0, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName LIKE N'accounting.normal-journal-draft.%'", ("@c", CompanyA))));

        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-with-reason");
        using (var manager = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, Key("opening-reason-manager")))
        {
            Assert.True(manager.StatusCode == HttpStatusCode.OK, await manager.Content.ReadAsStringAsync());
        }

        using var client = run.Client(OpeningGeneralManager);
        using var reject = Command(HttpMethod.Post, $"/api/v1/accounting/normal-journal-drafts/{draft.DraftId:D}/general-manager-rejection", Key("opening-blank-rejection"));
        reject.Content = JsonContent.Create(new RejectNormalJournalDraftAsGeneralManagerRequestV1(2, "   "));
        using var answer = await client.SendAsync(reject);
        Assert.True(answer.StatusCode == HttpStatusCode.BadRequest, await answer.Content.ReadAsStringAsync());
        Assert.Equal((1, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c AND Status = 4 AND Version = 2", ("@c", CompanyA)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA))));
    }

    [SqlServerFact]
    public async Task Without_the_opening_row_the_flow_is_closed_with_its_reason_and_a_non_opening_stock_movement_stops_the_approval()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-closed");

        // Inventory records a goods receipt (not an opening count): the approval is refused and the report says why.
        await using (var inventory = await StockValueInventory.StartAsync(run))
        {
            var location = await run.ScalarAsync<Guid>(
                "SELECT TOP (1) Id FROM organization.Locations WHERE CompanyId = @c ORDER BY Id", ("@c", CompanyA));
            await inventory.ReceiveAsync(location, 1m, 1m, 1m);
        }

        // The received goods are also an unmapped stock value (v2 item 1): both are named, the movement first.
        var stockedCheck = await CheckOpeningAsync(run, draft.DraftId);
        Assert.Equal(AccountingOpeningJournalCodesV1.StockMovementExists, stockedCheck.Refusals[0]);
        using (var stocked = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-stock")))
        {
            Assert.Equal(HttpStatusCode.Conflict, stocked.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.StockMovementExists, await stocked.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        // A newer approved package without the opening row closes the flow: the state and the report name the reason.
        await ActivateOpeningCatalogAsync(run, withOpening: false, expectedActiveCatalogVersion: 2);
        var status = await OpeningStatusAsync(run, Preparer);
        Assert.Equal((AccountingOpeningJournalStatesV1.Closed, AccountingOpeningJournalCodesV1.MappingMissing),
            (status.State, status.ClosedReason));
        var pending = Assert.Single(status.Currencies);
        Assert.Equal((AccountingOpeningJournalStatesV1.Closed, draft.DraftId), (pending.State, Assert.Single(pending.PendingDrafts).DraftId));
        Assert.Contains(AccountingOpeningJournalCodesV1.MappingMissing, (await CheckOpeningAsync(run, draft.DraftId)).Refusals);
        using (var closed = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-closed")))
        {
            Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.MappingMissing, await closed.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        using (var preparer = run.Client(Preparer))
        using (var source = await preparer.GetAsync($"/api/v1/accounting/normal-journal-draft-sources/{OpeningSourceTl:D}"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, source.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Two_concurrent_opening_approvals_in_one_currency_post_one_journal_and_the_loser_gets_a_typed_409()
    {
        await using var run = await OpeningRunAsync();
        var first = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-race-a");
        var second = await CreateOpeningDraftAsync(run, OpeningSourceTlSecond, "1000.00", "opening-race-b", grant: false);
        await GrantOpeningApproverAsync(run, TestUsers.GroupAdmin);

        using var start = new SemaphoreSlim(0, 2);
        async Task<(HttpStatusCode Status, string Body)> Approve(string user, Guid draftId)
        {
            await start.WaitAsync();
            using var response = await ApproveOpeningAsync(run, user, draftId, Key("opening-race"));
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        var a = Task.Run(() => Approve(Checker, first.DraftId));
        var b = Task.Run(() => Approve(TestUsers.GroupAdmin, second.DraftId));
        start.Release(2);
        var answers = await Task.WhenAll(a, b);

        Assert.Single(answers, answer => answer.Status == HttpStatusCode.OK);
        var loser = Assert.Single(answers, answer => answer.Status != HttpStatusCode.OK);
        Assert.True(loser.Status == HttpStatusCode.Conflict, loser.Body);
        Assert.True(loser.Body.Contains(AccountingOpeningJournalCodesV1.AlreadyPosted, StringComparison.Ordinal)
            || loser.Body.Contains(AccountingStoreCodes.ConcurrentChange, StringComparison.Ordinal), loser.Body);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c AND PostingPurpose = N'accounting.opening-balance'",
            ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c AND Status = 2", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task An_opening_draft_dated_in_a_closed_accounting_period_is_not_posted()
    {
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-closed-period");
        var period = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.Periods WHERE CompanyId = @c AND StartsOn <= @d AND EndsOn >= @d",
            ("@c", CompanyA), ("@d", OpeningDate.ToDateTime(TimeOnly.MinValue)));
        // The real close with carry (both owners) through the shared SQL fixture; it opens the next period first.
        var version = await run.ScalarAsync<long>("SELECT Version FROM accounting.Periods WHERE Id = @p", ("@p", period));
        var closer = Request(CompanyA).SourceActorId;
        await AccountingPeriodCarrySqlFixture.CloseAsync(run.Factory, CompanyA, period, version, closer, VoucherMetadata(closer));
        Assert.Equal((int)GoymenERP.Modules.Accounting.Domain.Periods.AccountingPeriodStatus.Closed,
            await run.ScalarAsync<int>("SELECT Status FROM accounting.Periods WHERE Id = @p", ("@p", period)));

        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-closed-period"), period))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity, body);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        // The manager's approval writes no journal; the General Manager's, which would, is refused and the draft keeps waiting for it.
        Assert.Equal((int)NormalJournalDraftStatusV1.AwaitingGeneralManager,
            await run.ScalarAsync<int>("SELECT Status FROM accounting.NormalJournalDrafts WHERE Id = @d", ("@d", draft.DraftId)));
    }

    [SqlServerFact]
    public async Task Only_the_cash_is_mapped_while_the_bank_holds_a_balance_and_the_approval_is_refused_naming_the_bank()
    {
        // v2 item 1: cash (zero) and party are mapped and Equal; the bank Finance lists holds 1000 and has no control account.
        await using var run = await OpeningRunAsync(mapBank: false);
        await AddFinanceCashAccountAsync(run);
        await MapControlAccountAsync(run, "opening-cash",
            new { accountId = Cash100, subledgerKind = AccountingSubledgerKindsV1.Cash, scopeId = FinanceCash });
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-cash-only");

        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.Equal([AccountingOpeningJournalCodesV1.ControlAccountMissing], check.Refusals);
        Assert.All(check.Lines, line => Assert.Equal(AccountingSubledgerReconciliationStatusesV1.Equal, line.Status));
        Assert.Contains(check.Lines, line => (line.SubledgerKind, line.ScopeId) == (AccountingSubledgerKindsV1.Cash, FinanceCash));
        Assert.Equal(new AccountingOpeningJournalGapV1(AccountingSubledgerKindsV1.Bank, FinanceBank, OpeningBankName,
            SettingsCurrencyIdentitiesV1.TurkishLira, "1000", AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, null, null, null),
            Assert.Single(check.Gaps));

        // The approver with the reconciliation read name: 409, the bank named with its balance on the answer itself.
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-cash-only")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal(AccountingOpeningJournalCodesV1.ControlAccountMissing,
                JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
            var opening = OpeningRefusal(body);
            Assert.True(opening.FiguresVisible);
            Assert.Equal(new AccountingOpeningJournalRefusalItemV1(AccountingSubledgerKindsV1.Bank,
                AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, FinanceBank, OpeningBankName,
                SettingsCurrencyIdentitiesV1.TurkishLira, null, "1000", null, null, null), Assert.Single(opening.Items));
        }

        // v2 item 5: an approver WITHOUT accounting.subledger-reconciliation.read gets the same 409 with only the kind and
        // the status: no bank, currency or amount.
        await GrantOpeningApproverAsync(run, TestUsers.GroupAdmin, figures: false);
        using (var blind = await ApproveOpeningAsync(run, TestUsers.GroupAdmin, draft.DraftId, Key("opening-cash-only-blind")))
        {
            var body = await blind.Content.ReadAsStringAsync();
            Assert.True(blind.StatusCode == HttpStatusCode.Conflict, body);
            var opening = OpeningRefusal(body);
            Assert.False(opening.FiguresVisible);
            Assert.Equal([AccountingOpeningJournalRefusalItemV1.KindAndStatus(AccountingSubledgerKindsV1.Bank,
                AccountingOpeningJournalGapStatusesV1.ControlAccountMissing)], opening.Items);
            Assert.DoesNotContain(OpeningBankName, body, StringComparison.Ordinal);
            Assert.DoesNotContain(FinanceBank.ToString("D"), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("1000", body, StringComparison.Ordinal);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task A_draft_prepared_under_an_older_rule_version_than_the_active_opening_row_is_refused_with_a_typed_409()
    {
        // v2 item 3: a newer approved package keeps the opening row under another posting rule version.
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-rule-old");
        await ActivateOpeningCatalogAsync(run, withOpening: true, expectedActiveCatalogVersion: 2, ruleVersion: "opening-rule-v2");

        Assert.Equal([AccountingOpeningJournalCodesV1.RuleVersionMismatch], (await CheckOpeningAsync(run, draft.DraftId)).Refusals);
        using var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-rule-old"));
        var body = await refused.Content.ReadAsStringAsync();
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
        Assert.Equal(AccountingOpeningJournalCodesV1.RuleVersionMismatch,
            JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task A_failing_inventory_read_answers_the_approval_with_503_and_the_report_shows_unavailable()
    {
        // v2 item 4: Inventory's movement table is gone (a missing or broken schema): never a 500, never "no movement".
        await using var run = await OpeningRunAsync();
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-inventory-down");
        await run.ExecuteAsync("EXEC sp_rename N'inventory.Movements', N'Movements_SENTETIK_kapali';");

        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.Equal(AccountingOpeningStockMovementStatusesV1.Unavailable, check.StockMovement.Status);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockMovementUnavailable, check.Refusals);
        using (var unavailable = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-inventory-down")))
        {
            var body = await unavailable.Content.ReadAsStringAsync();
            Assert.True(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable, body);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));
    }

    private static async Task<Guid> SubmitOpeningCostAsync(Run run, Guid location, Guid product)
    {
        var id = Guid.NewGuid();
        using var client = run.Client(Preparer);
        using var submit = Command(HttpMethod.Post, InventoryOpeningCostApiV1.Path, Key("opening-cost"));
        submit.Content = JsonContent.Create(new SubmitInventoryOpeningCostV1(id, location, product, "100", "SENTETIK açılış maliyeti"));
        using var submitted = await client.SendAsync(submit);
        Assert.True(submitted.StatusCode == HttpStatusCode.Created, await submitted.Content.ReadAsStringAsync());
        return id;
    }

    /// <summary>Another person (the checker holds the approve name; SENTETIK) approves the pending opening cost.</summary>
    private static async Task DecideOpeningCostAsync(Run run, Guid id)
    {
        using var client = run.Client(Checker);
        using var decide = Command(HttpMethod.Post, $"{InventoryOpeningCostApiV1.Path}/{id:D}/decision", Key("opening-cost-decision"));
        decide.Content = JsonContent.Create(new DecideInventoryOpeningCostV1(InventoryOpeningCostDecisionKindV1.Approve,
            "SENTETIK onay"));
        using var decided = await client.SendAsync(decide);
        var body = await decided.Content.ReadAsStringAsync();
        Assert.True(decided.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created, body);
        Assert.Equal(InventoryOpeningCostStatusesV1.Approved, JsonDocument.Parse(body).RootElement.GetProperty("status").GetString());
    }

    private static async Task MapStockAccountsAsync(Run run)
    {
        await MapControlAccountAsync(run, "opening-150", new { accountId = Inventory150, subledgerKind = AccountingSubledgerKindsV1.Stock });
        await MapControlAccountAsync(run, "opening-153", new { accountId = TradeGoods153, subledgerKind = AccountingSubledgerKindsV1.Stock });
    }

    private static Task<int> NonOpeningMovementsAsync(Run run) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId = @c AND SourceKind <> N'inventory.opening-count'", ("@c", CompanyA));

    /// <summary>
    /// Master data only: an approved (row status 2, decided by another person) SENTETIK TL cash account with no movement (its
    /// ledger balance is zero).
    /// </summary>
    private static async Task AddFinanceCashAccountAsync(Run run)
    {
        var (dbContext, _, _) = Finance(run);
        await using (dbContext)
        {
            dbContext.CashAccounts.Add(new CashAccountRow
            {
                Id = FinanceCash, CompanyId = CompanyA, CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
                DisplayName = "SENTETIK açılış kasası", Status = 2, Version = 2,
                ProposedBy = "SENTETIK-cash-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "SENTETIK-cash-checker", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        }
    }

    /// <summary>
    /// The shared setup: Finance migrated with a bank whose recorded TL receipt (1000.00, 20 Nov) is its balance and the
    /// party's credit; the November period open; Inventory migrated without movements; an approved package with two TL
    /// opening rows; the bank (optional) and party control rows prepared and approved by another person; the preparer and
    /// the checker granted.
    /// </summary>
    private static async Task<Run> OpeningRunAsync(bool mapBank = true, bool withProducts = false, bool roots = true,
        Action<IServiceCollection>? services = null, bool cutoff = true, bool payableRow = false, bool chequeRows = false)
    {
        var run = await Run.StartAsync(withMapping: false, (collection, connection) =>
        {
            if (withProducts || services is not null) ProductRuntime(collection, connection);
            // The bank control total of these facts is a receipt dated before the opening day, which the real Finance answer
            // counts against that day (YOL-D259); the change rule has its own facts over both real sides.
            collection.RemoveAll<IAccountingOpeningCutoffDependencePortV1>();
            collection.AddSingleton<IAccountingOpeningCutoffDependencePortV1>(new CutoffDependence());
            // Finance's unfinished opening lines and foreign open items are read through the module's adapter and Finance's own port;
            // a fact that needs another answer replaces them itself.
            services?.Invoke(collection);
        });
        try
        {
            var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
            await MigrateFinanceAsync(run, lira);
            await OpenVoucherPeriod(run);
            await RecordReceiptAsync(run, lira, "1000.00");
            await using (await StockValueInventory.StartAsync(run))
            {
            }

            await ActivateOpeningCatalogAsync(run, withOpening: true, expectedActiveCatalogVersion: 1,
                payableRow: payableRow, chequeRows: chequeRows);
            await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Manage);
            await run.GrantAsync(ReconciliationReader, AccountingSubledgerReconciliationPermissionNamesV1.Approve);
            if (mapBank)
            {
                await MapControlAccountAsync(run, "opening-bank",
                    new { accountId = Bank102, subledgerKind = AccountingSubledgerKindsV1.Bank, scopeId = FinanceBank });
            }

            await MapControlAccountAsync(run, "opening-party",
                new { accountId = Receivable120, subledgerKind = AccountingSubledgerKindsV1.Party });
            await GrantOpeningApproverAsync(run, Checker);
            // The General Manager's decision writes the journal and judges the same gate, so it needs the same reads.
            await GrantOpeningApproverAsync(run, OpeningGeneralManager);
            await run.GrantAsync(OpeningGeneralManager, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
            if (roots)
            {
                // YOL-D151 / kural: the SENTETIK root table, prepared and approved by two people (the gate stops without it).
                await ApproveAccountRootsAsync(run);
            }

            if (cutoff)
            {
                // Q-19 küçük paket (a): the opening journal is dated by the approved cutoff date (SENTETIK: the draft date).
                await ApproveCutoffDateAsync(run, OpeningDate);
            }

            return run;
        }
        catch
        {
            await run.DisposeAsync();
            throw;
        }
    }

    private static async Task MapControlAccountAsync(Run run, string key, object body) =>
        await ApproveControlAccountAsync(run, await CreateControlAccountAsync(run, key, body), key);

    /// <summary>
    /// The approver's grants: the approve name, the reconciliation read (figures; optional) and every owner read the gate
    /// needs (the bank/cash lists and balances, the party ledger, Inventory's stock value). SENTETIK grants.
    /// </summary>
    /// <summary>The SENTETIK General Manager of the opening facts; not its preparer, approver or purpose chooser.</summary>
    private const string OpeningGeneralManager = TestUsers.SiteAuditReader;

    private static Task GrantOpeningApproverAsync(Run run, string user, bool figures = true) => run.GrantAsync(user,
        [
            NormalJournalPermissionNamesV1.DraftApprove, AccountingPermissionManifestV1.JournalsRead,
            ErpPermissions.FinanceTreasuryBalanceRead, ErpPermissions.FinanceBankAccountRead, ErpPermissions.FinanceCashAccountRead,
            ErpPermissions.FinancePartyLedgerRead, ErpPermissions.FinancePartyLedgerAmountRead, ErpPermissions.InventoryAverageCostRead,
            .. figures ? new[] { AccountingSubledgerReconciliationPermissionNamesV1.Read } : [],
        ]);

    private static AccountingOpeningJournalRefusalV1 OpeningRefusal(string problem) =>
        JsonSerializer.Deserialize<AccountingOpeningJournalRefusalV1>(
            JsonDocument.Parse(problem).RootElement.GetProperty("openingJournal").GetRawText(), ReconciliationJson)!;

    /// <summary>SENTETIK package: the plan plus 102 and a counter account 500, and (optionally) two TL opening rows.</summary>
    private static async Task ActivateOpeningCatalogAsync(Run run, bool withOpening, long expectedActiveCatalogVersion,
        string ruleVersion = "opening-rule-v1", bool payableRow = false, bool chequeRows = false)
    {
        const string planUser = TestUsers.GroupAdmin;
        await run.GrantAsync(planUser, ApprovedAccountingSourceCatalogPermissionNamesV1.Prepare,
            ApprovedAccountingSourceCatalogPermissionNamesV1.Activate);
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        var accounts = Encoding.UTF8.GetBytes(ApprovedAccountingSourcePackageTemplateV1.AccountsHeader + "\n"
            + $"{Receivable120:D},120.01,SENTETIK alicilar\n"
            + $"{Revenue600:D},600.01,SENTETIK yurt ici satislar\n"
            + $"{Bank102:D},102.01,SENTETIK bankalar\n"
            + $"{Capital500:D},500.01,SENTETIK karsi hesap\n"
            + $"{Inventory150:D},150.01,SENTETIK ilk madde\n"
            + $"{TradeGoods153:D},153.01,SENTETIK ticari mal\n"
            + $"{Cash100:D},100.01,SENTETIK kasa\n"
            + $"{SemiFinished152:D},152.01,SENTETIK yari mamul\n"
            + $"{Payable320:D},320.01,SENTETIK saticilar\n"
            + $"{Expense770:D},770.01,SENTETIK hizmet\n"
            + $"{VatInput191:D},191.01,SENTETIK indirilecek kdv\n"
            + $"{Withholding360:D},360.01,SENTETIK tevkifat\n"
            + (chequeRows ? $"{Cheque101:D},101.01,SENTETIK alinan cekler\n{ChequeGiven103:D},103.01,SENTETIK verilen cekler\n" : ""));
        string Row(Guid source, string key, string side, Guid account) =>
            $"{source:D},{AccountingOpeningJournalV1.SourceKind},mizan-2026-11-30,opening-batch,1,{lira:D},"
            + $"{AccountingOpeningJournalV1.PostingPurpose},{ruleVersion},{key},{side},{account:D}\n";
        string Rows(Guid source) => Row(source, "bank", "Debit", Bank102) + Row(source, "party", "Credit", Receivable120)
            + Row(source, "capital", "Credit", Capital500) + Row(source, "raw", "Debit", Inventory150)
            + Row(source, "trade", "Debit", TradeGoods153) + Row(source, "cash", "Debit", Cash100)
            // The party DEBIT row carries the opening receivables (S4 kesim günü and the foreign open items).
            + Row(source, "semi", "Debit", SemiFinished152) + Row(source, "customers", "Debit", Receivable120)
            // S4 (a): a SENTETIK 320 credit row for the payable control account.
            + (payableRow ? Row(source, "payable", "Credit", Payable320) : "")
            // SENTETIK rows for the cheques held and given.
            + (chequeRows ? Row(source, "cheques", "Debit", Cheque101) + Row(source, "given", "Credit", ChequeGiven103) : "");
        var other = $"30000000-0000-4000-8000-000000000001,{NormalJournalSourceKindsV1.RecordedManualReceipt},v1,profile,profile-v1,"
            + $"{lira:D},receipt,rule-v1,debit,Debit,{Receivable120:D}\n"
            + $"30000000-0000-4000-8000-000000000001,{NormalJournalSourceKindsV1.RecordedManualReceipt},v1,profile,profile-v1,"
            + $"{lira:D},receipt,rule-v1,credit,Credit,{Revenue600:D}\n";
        var mappings = Encoding.UTF8.GetBytes(ApprovedAccountingSourcePackageTemplateV1.MappingsHeader + "\n"
            + (withOpening ? Rows(OpeningSourceTl) + Rows(OpeningSourceTlSecond) : other));
        var packageId = Guid.NewGuid();
        using var client = run.Client(planUser);
        var form = new MultipartFormDataContent
        {
            { new StringContent(packageId.ToString("D")), "packageId" },
            { new StringContent("mikro-synthetic-acilis"), "accountPlanSourceVersion" },
            { new StringContent(Convert.ToHexString(SHA256.HashData(accounts))), "expectedAccountsSourceSha256" },
            { new StringContent(Convert.ToHexString(SHA256.HashData(mappings))), "expectedPostingMappingsSourceSha256" },
            { ReconciliationCsv(accounts), "accountsCsv", "accounts.csv" },
            { ReconciliationCsv(mappings), "postingMappingsCsv", "posting-mappings.csv" },
        };
        using var prepare = Command(HttpMethod.Post, PackagesPath, Key("opening-plan-prepare"));
        prepare.Content = form;
        using (var prepared = await client.SendAsync(prepare))
        {
            Assert.True(prepared.StatusCode == HttpStatusCode.Created, await prepared.Content.ReadAsStringAsync());
        }

        using var activate = Command(HttpMethod.Post, $"{PackagesPath}/{packageId:D}/activation", Key("opening-plan-activate"));
        activate.Content = JsonContent.Create(new { expectedPackageVersion = 1, expectedActiveCatalogVersion });
        using var activated = await client.SendAsync(activate);
        Assert.True(activated.StatusCode == HttpStatusCode.OK, await activated.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// The preparer reads the opening source, enters 102 debit / 120 credit of the amount (the bank and the receipt's party
    /// credit) plus any further lines, and saves the draft.
    /// </summary>
    private static async Task<NormalJournalDraftViewV1> CreateOpeningDraftAsync(Run run, Guid source, string amount, string key,
        bool grant = true, params CreateNormalJournalDraftLineRequestV1[] more)
    {
        using var created = await SendOpeningDraftAsync(run, source, amount, key, grant, "SENTETIK opening", more);
        var text = await created.Content.ReadAsStringAsync();
        Assert.True(created.StatusCode == HttpStatusCode.Created, text);
        return JsonSerializer.Deserialize<NormalJournalDraftViewV1>(text, ReconciliationJson)!;
    }

    private static async Task<HttpResponseMessage> SendOpeningDraftAsync(Run run, Guid source, string amount, string key, bool grant, string? reason,
        params CreateNormalJournalDraftLineRequestV1[] more)
    {
        if (grant)
        {
            await run.GrantAsync(Preparer, NormalJournalPermissionNamesV1.DraftCreate,
                AccountingSubledgerReconciliationPermissionNamesV1.Read);
        }

        string preparation;
        using (var preparer = run.Client(Preparer))
        using (var read = await preparer.GetAsync($"/api/v1/accounting/normal-journal-draft-sources/{source:D}"))
        {
            var body = await read.Content.ReadAsStringAsync();
            Assert.True(read.StatusCode == HttpStatusCode.OK, body);
            var root = JsonDocument.Parse(body).RootElement;
            Assert.Equal(AccountingOpeningJournalV1.PostingPurpose, root.GetProperty("postingPurpose").GetString());
            preparation = root.GetProperty("preparationVersion").GetString()!;
        }

        using var client = run.Client(Preparer);
        var create = Command(HttpMethod.Post, "/api/v1/accounting/normal-journal-drafts", Key(key));
        create.Content = JsonContent.Create(new CreateNormalJournalDraftRequestV1(Guid.NewGuid(), source, OpeningDate, OpeningDate,
            null, preparation,
            [
                new CreateNormalJournalDraftLineRequestV1(Bank102, "Debit", amount),
                new CreateNormalJournalDraftLineRequestV1(Receivable120, "Credit", amount),
                .. more,
            ], Reason: reason));
        return await client.SendAsync(create);
    }

    private static async Task<AccountingOpeningJournalCheckV1> CheckOpeningAsync(Run run, Guid draftId)
    {
        using var client = run.Client(Checker);
        using var response = await client.GetAsync($"{OpeningPath}/drafts/{draftId:D}/check");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<AccountingOpeningJournalCheckV1>(body, ReconciliationJson)!;
    }

    private static async Task<AccountingOpeningJournalStatusV1> OpeningStatusAsync(Run run, string user)
    {
        using var client = run.Client(user);
        using var response = await client.GetAsync(OpeningPath);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<AccountingOpeningJournalStatusV1>(body, ReconciliationJson)!;
    }

    /// <summary>
    /// Both decisions of an opening: the Accounting Manager's approval, which writes no journal, and the General Manager's, which does.
    /// The first answer that is not a success is returned as it is. <paramref name="beforePosting"/> runs between the two decisions.
    /// </summary>
    private static async Task<HttpResponseMessage> ApproveOpeningAsync(Run run, string user, Guid draftId, string key,
        Guid? periodId = null, Action? beforePosting = null)
    {
        var manager = await ApproveOpeningAsManagerAsync(run, user, draftId, key, periodId);
        if (manager.StatusCode != HttpStatusCode.OK) return manager;
        using (manager)
        {
            var view = JsonSerializer.Deserialize<NormalJournalDraftViewV1>(await manager.Content.ReadAsStringAsync(), ReconciliationJson)!;
            Assert.Equal((nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager), null), (view.Status, view.PostedJournalId));
        }

        beforePosting?.Invoke();
        return await DecideOpeningAsGeneralManagerAsync(run, draftId, key + "-gm");
    }

    private static async Task<HttpResponseMessage> DecideOpeningAsGeneralManagerAsync(Run run, Guid draftId, string key,
        string user = OpeningGeneralManager)
    {
        using var client = run.Client(user);
        var decide = Command(HttpMethod.Post, $"/api/v1/accounting/normal-journal-drafts/{draftId:D}/general-manager-approval", key);
        decide.Content = JsonContent.Create(new ApproveNormalJournalDraftAsGeneralManagerRequestV1(2));
        return await client.SendAsync(decide);
    }

    private static async Task<HttpResponseMessage> ApproveOpeningAsManagerAsync(Run run, string user, Guid draftId, string key,
        Guid? periodId = null)
    {
        var period = periodId ?? await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.Periods WHERE CompanyId = @c AND StartsOn <= @d AND EndsOn >= @d",
            ("@c", CompanyA), ("@d", OpeningDate.ToDateTime(TimeOnly.MinValue)));
        using var client = run.Client(user);
        var approve = Command(HttpMethod.Post, $"/api/v1/accounting/normal-journal-drafts/{draftId:D}/approval", key);
        approve.Content = JsonContent.Create(new ApproveNormalJournalDraftRequestV1(1, period));
        return await client.SendAsync(approve);
    }
}
