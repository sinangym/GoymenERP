using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D151 / kural against a REAL SQL Server and the real host: the opening gate per stock account (one purpose per
/// Mikro code, the account from the active purchase mapping), the two-person account-root table, the removed and
/// not-in-trial-balance rows, the purpose chooser who may not approve and the stale draft. Every code, card, account,
/// amount and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OpeningStockPurposesPath = "/api/v1/accounting/opening-stock-purposes";
    private const string AccountRootsPath = "/api/v1/accounting/account-roots";

    /// <summary>The SENTETIK purpose chooser: holds the draft-preparing name, never approves the opening.</summary>
    private const string PurposeChooser = TestUsers.GroupAdmin;

    private static readonly Guid SemiFinished152 = Guid.Parse("e0420000-0000-4000-8000-000000000152");

    [SqlServerFact]
    public async Task Opening_stock_per_account_stops_on_a_moved_split_an_unchosen_code_a_stale_purpose_and_a_removed_150_its_purpose_still_names()
    {
        await using var run = await OpeningRunAsync(withProducts: true);
        var stock = await OpeningStockChain.StartAsync(run);
        await stock.CountAsync(("SYN-GK-A1", stock.ProductA.Code, "8000"), ("SYN-GK-B1", stock.ProductB.Code, "2000"));
        await DecideOpeningCostAsync(run, await SubmitOpeningCostAsync(run, stock.Location, stock.ProductA.Id));
        await DecideOpeningCostAsync(run, await SubmitOpeningCostAsync(run, stock.Location, stock.ProductB.Id));
        await MapStockAccountsAsync(run);
        await ConfigureOpeningStockMappingAsync(run);

        // Only code 1 has a purpose: the draft stops naming code 2 (409, its own code); nothing is recorded.
        var first = await ChoosePurposesAsync(run, PurposeChooser, ("MIKRO-ACF-1", AccountingOpeningStockPurposesV1.ProductionInput, "0"));
        Assert.Equal(("MIKRO-ACF-1", "1"), (Assert.Single(first.Items).MikroCode, first.Items[0].Version));
        var unchosen = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-unchosen", true, StockLines("800000.00", "200000.00"));
        var missing = await CheckOpeningAsync(run, unchosen.DraftId);
        // Code 2 lands nowhere, so 153's 200.000 is unmatched as well: both stop, the unchosen code first.
        Assert.Equal([AccountingOpeningJournalCodesV1.StockPurposeMissing, AccountingOpeningJournalCodesV1.StockAccountDifference],
            missing.Refusals);
        var named = Assert.Single(missing.StockCodes, code => code.Purpose is null);
        Assert.Equal(("MIKRO-ACF-2", "200000", AccountingOpeningStockCodeStatusesV1.PurposeMissing), (named.MikroCode, named.Amount, named.Status));
        await AssertOpeningRefusedAsync(run, unchosen.DraftId, "gk-unchosen", AccountingOpeningJournalCodesV1.StockPurposeMissing);

        // The screen's read: each code, its purpose and the account the mapping names (no figures without the read name).
        var list = await ReadPurposesAsync(run, PurposeChooser);
        Assert.Equal([("MIKRO-ACF-1", (string?)AccountingOpeningStockPurposesV1.ProductionInput, (Guid?)Inventory150,
                AccountingOpeningStockPurposeItemStatusesV1.Assigned, (string?)null),
                ("MIKRO-ACF-2", null, null, AccountingOpeningStockPurposeItemStatusesV1.PurposeMissing, null)],
            list.Items.Select(item => (item.MikroCode, item.Purpose, item.AccountId, item.Status, item.Amount)));

        // Code 2 is chosen after that draft was prepared: the draft is stale (409) and must be prepared again. The same key
        // replays; a version the caller did not see is a 409.
        var key = Key("gk-purpose-2");
        await ChoosePurposesAsync(run, PurposeChooser, key, ("MIKRO-ACF-2", AccountingOpeningStockPurposesV1.Resale, "0"));
        using (var replay = await SendPurposesAsync(run, PurposeChooser, key, ("MIKRO-ACF-2", AccountingOpeningStockPurposesV1.Resale, "0")))
        {
            Assert.Equal((HttpStatusCode.OK, "true"), (replay.StatusCode, Assert.Single(replay.Headers.GetValues("Idempotency-Replayed"))));
        }

        using (var stale = await SendPurposesAsync(run, PurposeChooser, Key("gk-stale-version"),
                   ("MIKRO-ACF-1", AccountingOpeningStockPurposesV1.Resale, "0")))
        {
            var body = await stale.Content.ReadAsStringAsync();
            Assert.True(stale.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal(AccountingApiCodes.VersionConflict, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        Assert.Equal([AccountingOpeningJournalCodesV1.StockPurposesStale], (await CheckOpeningAsync(run, unchosen.DraftId)).Refusals);
        await AssertOpeningRefusedAsync(run, unchosen.DraftId, "gk-stale", AccountingOpeningJournalCodesV1.StockPurposesStale);
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.OpeningStockPurposeChanges WHERE CompanyId = @c", ("@c", CompanyA)));

        // 150 +100.000 / 153 −100.000: the total agrees (1.000.000) and the approval still stops per account.
        var moved = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-moved", false, StockLines("900000.00", "100000.00"));
        var split = await CheckOpeningAsync(run, moved.DraftId);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockAccountDifference], split.Refusals);
        Assert.Equal([("150.01", "900000", "800000", "100000"), ("153.01", "100000", "200000", "-100000")],
            split.StockAccounts.Select(row => (row.AccountCode, row.TrialBalance, row.Expected!, row.Difference!)));
        await AssertOpeningRefusedAsync(run, moved.DraftId, "gk-moved", AccountingOpeningJournalCodesV1.StockAccountDifference);

        // 150 is taken out of the list (two people) while code 1's purpose still maps to it: a draft without 150 stops on it.
        var control150 = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SubledgerControlAccounts WHERE CompanyId = @c AND AccountId = @a", ("@c", CompanyA), ("@a", Inventory150));
        await SetControlAccountStateAsync(run, control150, false, 2, "gk-150-out");
        var without150 = await CreateOpeningDraftAsync(run, OpeningSourceTlSecond, "1000.00", "gk-without-150", false,
            new CreateNormalJournalDraftLineRequestV1(TradeGoods153, "Debit", "200000.00"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "200000.00"));
        var removed = await CheckOpeningAsync(run, without150.DraftId);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockRemovedAccountInUse, removed.Refusals);
        var row150 = Assert.Single(removed.StockAccounts, row => row.AccountId == Inventory150);
        Assert.Equal((AccountingOpeningStockAccountStatusesV1.RemovedInUse, "0", "800000"), (row150.Status, row150.TrialBalance, row150.Expected));
        Assert.NotNull(row150.RemovedByUserId);
        Assert.NotEqual(row150.RemovedByUserId, row150.RemovalApprovedByUserId);
        await AssertOpeningRefusedAsync(run, without150.DraftId, "gk-without-150", AccountingOpeningJournalCodesV1.SubledgerDifference);

        // Back in the list (two people): the equal draft is approved by the checker, who chose no purpose.
        await SetControlAccountStateAsync(run, control150, true, 4, "gk-150-in");
        var equal = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-equal", false, StockLines("800000.00", "200000.00"));
        var clear = await CheckOpeningAsync(run, equal.DraftId);
        Assert.True(clear.CanApprove, JsonSerializer.Serialize(clear, ReconciliationJson));
        Assert.Equal([await ChooserAsync(run)], clear.StockPurposeChooserIds);
        using (var approved = await ApproveOpeningAsync(run, Checker, equal.DraftId, Key("gk-equal")))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }
    }

    [SqlServerFact]
    public async Task A_counted_quantity_whose_opening_cost_is_zero_stops_the_opening_by_name_although_the_accounts_agree()
    {
        await using var run = await OpeningRunAsync(withProducts: true);
        var stock = await OpeningStockChain.StartAsync(run);
        await stock.CountAsync(("SYN-GK-A1", stock.ProductA.Code, "8000"), ("SYN-GK-B1", stock.ProductB.Code, "2000"));
        await DecideOpeningCostAsync(run, await SubmitOpeningCostAsync(run, stock.Location, stock.ProductA.Id));
        await DecideOpeningCostAsync(run, await SubmitOpeningCostAsync(run, stock.Location, stock.ProductB.Id));
        // SENTETIK: no command stores a zero cost, so the stored average is set to zero to show what the gate does with one.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE inventory.AverageCostLedger SET AverageCostPerKg = 0 WHERE CompanyId = @c AND ProductId = @p; SELECT @@ROWCOUNT",
            ("@c", CompanyA), ("@p", stock.ProductB.Id)));
        await MapStockAccountsAsync(run);
        await ConfigureOpeningStockMappingAsync(run);
        await ChoosePurposesAsync(run, PurposeChooser, ("MIKRO-ACF-1", AccountingOpeningStockPurposesV1.ProductionInput, "0"),
            ("MIKRO-ACF-2", AccountingOpeningStockPurposesV1.ProductionInput, "0"));
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-no-value", true, StockLines("800000.00", "200000.00"));

        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockValueMissing, check.Refusals);
        var code = Assert.Single(check.StockCodes, row => row.MikroCode == "MIKRO-ACF-2");
        Assert.Equal(("0", "2000", 0), (code.Amount, code.QuantityKg, code.OtherUnitPositions));
        Assert.Equal(new AccountingOpeningJournalUnvaluedStockV1(stock.Location, stock.ProductB.Id, "2000", true), Assert.Single(code.Unvalued));
        var row150 = Assert.Single(check.StockAccounts, row => row.AccountId == Inventory150);
        Assert.Equal(("800000", "0", "10000"), (row150.Expected, row150.Difference, row150.QuantityKg));
        using var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("gk-no-value"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockValueMissing, OpeningRefusal(await refused.Content.ReadAsStringAsync()).Refusals);
    }

    [SqlServerFact]
    public async Task The_person_who_chose_a_purpose_cannot_approve_the_opening_and_the_Down_guard_keeps_purposes_and_roots()
    {
        await using var run = await OpeningRunAsync();
        // P (the checker) chooses a purpose, Q (the preparer) prepares the draft, P approves: 403, nothing posted or recorded.
        await run.GrantAsync(Checker, NormalJournalPermissionNamesV1.DraftCreate);
        await ChoosePurposesAsync(run, Checker, ("SYN-GK-KOD", AccountingOpeningStockPurposesV1.Resale, "0"));
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-chooser");
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal([await ChooserAsync(run)], check.StockPurposeChooserIds);
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("gk-chooser")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));

        // The same person as the General Manager, after another manager approved: 403 as well, and the draft keeps waiting.
        await GrantOpeningApproverAsync(run, TestUsers.GroupAdmin);
        await run.GrantAsync(Checker, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using (var manager = await ApproveOpeningAsManagerAsync(run, TestUsers.GroupAdmin, draft.DraftId, Key("gk-chooser-manager")))
        {
            Assert.True(manager.StatusCode == HttpStatusCode.OK, await manager.Content.ReadAsStringAsync());
        }

        using (var chooser = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key("gk-chooser-gm"), Checker))
        {
            Assert.Equal(HttpStatusCode.Forbidden, chooser.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));

        // Down: no opening journal, but a purpose, its history and the roots exist → THROW 52698 before any table is dropped.
        var guard = Assert.IsType<SqlOperation>(new AddOpeningJournalUniqueness().DownOperations[0]).Sql;
        var down = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52698, down.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.OpeningStockPurposes"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.OpeningStockPurposeChanges"));
        Assert.Equal(7, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.AccountRoots WHERE IsActive = 1"));
    }

    [SqlServerFact]
    public async Task Whoever_chose_a_purpose_another_person_later_changed_still_cannot_approve_the_opening()
    {
        await using var run = await OpeningRunAsync();
        // inceleme: A (the checker) chooses production input, B changes the code to resale, Q prepares the draft and A
        // approves: 403. The current purpose row names only B; A is named by the append-only change history alone.
        await ChoosePurposesAsync(run, Checker, Key("gk-first-choice"),
            ("SYN-GK-KOD", AccountingOpeningStockPurposesV1.ProductionInput, "0"));
        await ChoosePurposesAsync(run, PurposeChooser, Key("gk-changed-choice"),
            ("SYN-GK-KOD", AccountingOpeningStockPurposesV1.Resale, "1"));
        var first = await run.ScalarAsync<Guid>(
            "SELECT ChosenByUserId FROM accounting.OpeningStockPurposeChanges WHERE CompanyId = @c AND Version = 1", ("@c", CompanyA));
        var changer = await run.ScalarAsync<Guid>(
            "SELECT ChosenByUserId FROM accounting.OpeningStockPurposeChanges WHERE CompanyId = @c AND Version = 2", ("@c", CompanyA));
        Assert.NotEqual(first, changer);
        Assert.Equal(changer, await run.ScalarAsync<Guid>(
            "SELECT ChosenByUserId FROM accounting.OpeningStockPurposes WHERE CompanyId = @c AND MikroCode = N'SYN-GK-KOD'",
            ("@c", CompanyA)));
        Assert.Equal(AccountingOpeningStockPurposesV1.Resale, await run.ScalarAsync<string>(
            "SELECT Purpose FROM accounting.OpeningStockPurposes WHERE CompanyId = @c AND MikroCode = N'SYN-GK-KOD'",
            ("@c", CompanyA)));

        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-changed-chooser");
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal(new[] { first, changer }.Order(), check.StockPurposeChooserIds);
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("gk-changed-chooser")))
        {
            Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, await refused.Content.ReadAsStringAsync());
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c AND Status = 1", ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task Without_an_approved_root_table_the_opening_stops_and_the_root_preparer_cannot_approve_it()
    {
        await using var run = await OpeningRunAsync(roots: false);
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-no-roots");

        Assert.Equal([AccountingOpeningJournalCodesV1.AccountRootsMissing], (await CheckOpeningAsync(run, draft.DraftId)).Refusals);
        await AssertOpeningRefusedAsync(run, draft.DraftId, "gk-no-roots", AccountingOpeningJournalCodesV1.AccountRootsMissing);

        // A prepared, unapproved stock root still stops; its preparer is refused (403) even holding the approve name.
        await run.GrantAsync(Preparer, AccountingSubledgerReconciliationPermissionNamesV1.Approve);
        var root = await CreateAccountRootAsync(run, "150", AccountingAccountRootClassesV1.Stock);
        using (var preparer = run.Client(Preparer))
        {
            var approve = Command(HttpMethod.Post, $"{AccountRootsPath}/{root:D}/approval", Key("gk-root-self"));
            approve.Content = JsonContent.Create(new { expectedVersion = 1 });
            using var self = await preparer.SendAsync(approve);
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        }

        Assert.Equal([AccountingOpeningJournalCodesV1.AccountRootsMissing], (await CheckOpeningAsync(run, draft.DraftId)).Refusals);
        using (var duplicate = run.Client(Preparer))
        {
            var create = Command(HttpMethod.Post, AccountRootsPath, Key("gk-root-duplicate"));
            create.Content = JsonContent.Create(new { rootCode = "150", rootClass = AccountingAccountRootClassesV1.Customer });
            using var conflict = await duplicate.SendAsync(create);
            var body = await conflict.Content.ReadAsStringAsync();
            Assert.True(conflict.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal(AccountingAccountRootCodesV1.AlreadyDefined, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        // The empty store rolls back freely (no opening journal, no purpose, the one root row aside it is guarded too).
        var guard = Assert.IsType<SqlOperation>(new AddOpeningJournalUniqueness().DownOperations[0]).Sql;
        Assert.Equal(52698, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        await run.ExecuteAsync("DELETE FROM accounting.AccountRoots;");
        await run.ExecuteAsync("BEGIN TRANSACTION;\n" + guard + "\nROLLBACK TRANSACTION;");
    }

    [SqlServerFact]
    public async Task A_152_balance_outside_the_list_a_kurus_on_listed_152_an_unbooked_152_and_a_removed_152_each_stop_named()
    {
        await using var run = await OpeningRunAsync();
        var kurus = new[]
        {
            new CreateNormalJournalDraftLineRequestV1(SemiFinished152, "Debit", "0.01"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "0.01"),
        };

        // 152 is under the stock root and not in the list: 0,01 stops, named (kural).
        var semi = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "gk-152", true, kurus);
        var unlisted = await CheckOpeningAsync(run, semi.DraftId);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockAccountUnlisted], unlisted.Refusals);
        var row = Assert.Single(unlisted.StockAccounts);
        Assert.Equal(("152.01", "0.01", AccountingOpeningStockAccountStatusesV1.Unlisted), (row.AccountCode, row.TrialBalance, row.Status));
        await AssertOpeningRefusedAsync(run, semi.DraftId, "gk-152", AccountingOpeningJournalCodesV1.StockAccountUnlisted);

        // Listed: no purpose maps to 152, so its 0,01 is a per-account difference.
        await MapControlAccountAsync(run, "gk-152", new { accountId = SemiFinished152, subledgerKind = AccountingSubledgerKindsV1.Stock });
        var listed = await CheckOpeningAsync(run, semi.DraftId);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockAccountDifference, listed.Refusals);
        var diff = Assert.Single(listed.StockAccounts);
        Assert.Equal(("0", "0.01", AccountingOpeningStockAccountStatusesV1.Difference), (diff.Expected, diff.Difference, diff.Status));

        // A draft without any 152 line: the listed 152 has no trial-balance row at all ("mizanda yok") and stops.
        var plain = await CreateOpeningDraftAsync(run, OpeningSourceTlSecond, "1000.00", "gk-plain", false);
        Assert.Equal([AccountingOpeningJournalCodesV1.StockAccountNotInTrialBalance], (await CheckOpeningAsync(run, plain.DraftId)).Refusals);

        // Taken out of the list (two people): the plain draft shows 152 as removed and passes; the 0,01 draft stops on it.
        var control152 = await run.ScalarAsync<Guid>(
            "SELECT Id FROM accounting.SubledgerControlAccounts WHERE CompanyId = @c AND AccountId = @a", ("@c", CompanyA), ("@a", SemiFinished152));
        await SetControlAccountStateAsync(run, control152, false, 2, "gk-152-out");
        var passes = await CheckOpeningAsync(run, plain.DraftId);
        Assert.True(passes.CanApprove, string.Join(",", passes.Refusals));
        var shown = Assert.Single(passes.StockAccounts);
        Assert.Equal(AccountingOpeningStockAccountStatusesV1.Removed, shown.Status);
        Assert.NotNull(shown.RemovedAtUtc);
        Assert.Contains(AccountingOpeningJournalCodesV1.StockRemovedAccountInUse, (await CheckOpeningAsync(run, semi.DraftId)).Refusals);
        using (var approved = await ApproveOpeningAsync(run, Checker, plain.DraftId, Key("gk-plain")))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }
    }

    /// <summary>The one person the purpose history names (SENTETIK; read from the history table itself).</summary>
    private static Task<Guid> ChooserAsync(Run run) => run.ScalarAsync<Guid>(
        "SELECT DISTINCT ChosenByUserId FROM accounting.OpeningStockPurposeChanges WHERE CompanyId = @c", ("@c", CompanyA));

    private static CreateNormalJournalDraftLineRequestV1[] StockLines(string raw, string trade) =>
    [
        new(Inventory150, "Debit", raw),
        new(TradeGoods153, "Debit", trade),
        new(Capital500, "Credit", (decimal.Parse(raw, System.Globalization.CultureInfo.InvariantCulture)
            + decimal.Parse(trade, System.Globalization.CultureInfo.InvariantCulture)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)),
    ];

    /// <summary>Production input → 150, resale → 153 in the active purchase mapping (SENTETIK; prepared and activated by two).</summary>
    private static async Task ConfigureOpeningStockMappingAsync(Run run) =>
        await run.ConfigureMappingAsync(purchase: true, fiscalResale: true, resaleAccount: TradeGoods153);

    /// <summary>The SENTETIK roots: 150/151/152/153/157 stock, 120 customer, 320 supplier; prepared and approved by two people.</summary>
    private static async Task ApproveAccountRootsAsync(Run run)
    {
        foreach (var (code, rootClass) in new[]
                 {
                     ("150", AccountingAccountRootClassesV1.Stock), ("151", AccountingAccountRootClassesV1.Stock),
                     ("152", AccountingAccountRootClassesV1.Stock), ("153", AccountingAccountRootClassesV1.Stock),
                     ("157", AccountingAccountRootClassesV1.Stock), ("120", AccountingAccountRootClassesV1.Customer),
                     ("320", AccountingAccountRootClassesV1.Supplier),
                 })
        {
            var id = await CreateAccountRootAsync(run, code, rootClass);
            using var checker = run.Client(ReconciliationReader);
            var approve = Command(HttpMethod.Post, $"{AccountRootsPath}/{id:D}/approval", Key($"root-approve-{code}"));
            approve.Content = JsonContent.Create(new { expectedVersion = 1 });
            using var approved = await checker.SendAsync(approve);
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
            var view = (await approved.Content.ReadFromJsonAsync<AccountingAccountRootViewV1>(ReconciliationJson))!;
            Assert.Equal((true, "2", rootClass), (view.IsActive, view.Version, view.RootClass));
        }
    }

    private static async Task<Guid> CreateAccountRootAsync(Run run, string code, string rootClass)
    {
        using var manager = run.Client(Preparer);
        var create = Command(HttpMethod.Post, AccountRootsPath, Key($"root-{code}"));
        create.Content = JsonContent.Create(new { rootCode = code, rootClass });
        using var created = await manager.SendAsync(create);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var view = (await created.Content.ReadFromJsonAsync<AccountingAccountRootViewV1>(ReconciliationJson))!;
        Assert.Equal((false, (bool?)true, "1"), (view.IsActive, view.PendingIsActive, view.Version));
        return view.Id;
    }

    /// <summary>The preparer requests the row active/passive at the version, another person approves it.</summary>
    private static async Task SetControlAccountStateAsync(Run run, Guid id, bool isActive, long version, string key)
    {
        using (var manager = run.Client(Preparer))
        {
            var state = Command(HttpMethod.Post, $"{ControlAccountsPath}/{id:D}/state", Key(key));
            state.Content = JsonContent.Create(new { expectedVersion = version, isActive });
            using var requested = await manager.SendAsync(state);
            Assert.True(requested.StatusCode == HttpStatusCode.OK, await requested.Content.ReadAsStringAsync());
        }

        using var checker = run.Client(ReconciliationReader);
        var approve = Command(HttpMethod.Post, $"{ControlAccountsPath}/{id:D}/approval", Key(key + "-approve"));
        approve.Content = JsonContent.Create(new { expectedVersion = version + 1 });
        using var approved = await checker.SendAsync(approve);
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
    }

    private static Task<AccountingOpeningStockPurposeSetResultV1> ChoosePurposesAsync(Run run, string user,
        params (string Code, string Purpose, string Expected)[] items) => ChoosePurposesAsync(run, user, Key("purposes"), items);

    private static async Task<AccountingOpeningStockPurposeSetResultV1> ChoosePurposesAsync(Run run, string user, string key,
        params (string Code, string Purpose, string Expected)[] items)
    {
        using var response = await SendPurposesAsync(run, user, key, items);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<AccountingOpeningStockPurposeSetResultV1>(body, ReconciliationJson)!;
    }

    private static async Task<HttpResponseMessage> SendPurposesAsync(Run run, string user, string key,
        params (string Code, string Purpose, string Expected)[] items)
    {
        await run.GrantAsync(user, NormalJournalPermissionNamesV1.DraftCreate, ErpPermissions.InventoryAverageCostRead);
        using var client = run.Client(user);
        var set = Command(HttpMethod.Post, OpeningStockPurposesPath, key);
        set.Content = JsonContent.Create(new
        {
            items = items.Select(item => new { mikroCode = item.Code, purpose = item.Purpose, expectedVersion = item.Expected }).ToArray(),
        });
        return await client.SendAsync(set);
    }

    private static async Task<AccountingOpeningStockPurposeListV1> ReadPurposesAsync(Run run, string user)
    {
        using var client = run.Client(user);
        using var response = await client.GetAsync(OpeningStockPurposesPath);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<AccountingOpeningStockPurposeListV1>(body, ReconciliationJson)!;
    }

    /// <summary>The checker's approval is a 409 whose code is the given refusal; no journal and no approval command.</summary>
    private static async Task AssertOpeningRefusedAsync(Run run, Guid draftId, string key, string code)
    {
        using (var refused = await ApproveOpeningAsync(run, Checker, draftId, Key(key)))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal(code, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));
    }
}
