using System.Net;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Q-19 v2.4 against a REAL SQL Server and the real host: the opening approval re-reads the
/// non-opening movements and the stock value under Inventory's stock fence and holds it until its own transaction ended. The
/// probe is the host's own fence adapter wrapped by a test decorator that runs a step right before the fence is entered or
/// while it is held; the stock movement is a real issue on another connection. No sleep decides an order: the concurrent
/// fact waits until SQL Server reports the issue blocked. Every card, code, amount and grant is SENTETIK.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_issue_committed_after_the_gate_read_stops_the_opening_approval_with_a_409_and_records_nothing()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "fence-after-gate");

        // The gate reads (no movement, 1.000.000) inside the approval; right after it, before the fence, 40 kg of A leave.
        Guid issue = Guid.Empty;
        probe.BeforeEnter = async () =>
        {
            await using var inventory = await StockValueInventory.StartAsync(run);
            issue = await inventory.IssueLabelAsync(stock.Location, await stock.LabelAsync("SYN-ACF-A1"), 40m);
        };
        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-after-gate")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal([AccountingOpeningJournalCodesV1.StockMovementExists], OpeningRefusal(body).Refusals);
        }

        Assert.NotEqual(Guid.Empty, issue);
        Assert.Equal((1, 1), (probe.Entered, await NonOpeningMovementsAsync(run)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = N'accounting.normal-journal-draft.approve.v1'",
            ("@c", CompanyA)));
    }

    [SqlServerFact]
    public async Task An_issue_after_the_committed_opening_approval_proceeds_normally_at_the_opening_cost()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "fence-approval-first");

        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-approval-first")))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        // The fence was released with the approval: the issue does not wait and is costed at 100 TL/kg.
        await using (var inventory = await StockValueInventory.StartAsync(run))
        {
            await inventory.IssueLabelAsync(stock.Location, await stock.LabelAsync("SYN-ACF-A1"), 40m);
        }

        // Each of the two decisions held the fence once.
        Assert.Equal((2, 1, 1), (probe.Entered, await NonOpeningMovementsAsync(run),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA))));
        Assert.Equal("996000", Assert.Single((await ReadReconciliationAsync(run, Checker, CompanyA)).Lines,
            line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock).Subledger);
    }

    [SqlServerFact]
    public async Task An_issue_racing_the_opening_approval_waits_for_its_fence_and_commits_after_it()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "fence-race");
        var label = await stock.LabelAsync("SYN-ACF-A1");

        // While the approval holds the fence the issue starts on another connection; it is let through only after SQL
        // Server reports it blocked, so the approval's save and commit happen while the issue waits.
        Task<Guid>? racing = null;
        var blocked = false;
        Func<Task> race = async () =>
        {
            racing = Task.Run(async () =>
            {
                await using var inventory = await StockValueInventory.StartAsync(run);
                return await inventory.IssueLabelAsync(stock.Location, label, 40m);
            });
            blocked = await BlockedRequestAsync(run, racing);
        };
        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-race"), beforePosting: () => probe.WhileHeld = race))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        Assert.True(blocked, "The racing issue was never seen waiting on the opening approval's fence.");
        var issue = await racing!;
        // Each of the two decisions held the fence once.
        Assert.Equal((2, 1, 1), (probe.Entered, await NonOpeningMovementsAsync(run),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id = @m", ("@m", issue)));
        // One order only: the opening journal carries 1.000.000, the issue left 40 × 100 after it.
        Assert.Equal(1000000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit - Credit) FROM accounting.JournalLines WHERE CompanyId = @c AND AccountId IN (@a, @b)",
            ("@c", CompanyA), ("@a", Inventory150), ("@b", TradeGoods153)));
        Assert.Equal("996000", Assert.Single((await ReadReconciliationAsync(run, Checker, CompanyA)).Lines,
            line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock).Subledger);
    }

    /// <summary>
    /// The total does not move, its split does: right after the gate the approved cost of A falls by 100 TL and that of B rises by 100 TL, without
    /// a movement. The voucher would then carry the wrong 150 and 153, so the approval stops and books nothing.
    /// </summary>
    [SqlServerFact]
    public async Task A_cost_moved_between_two_stock_accounts_with_the_same_total_stops_the_opening_approval()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "fence-split");
        probe.BeforeEnter = () => run.ExecuteAsync("UPDATE inventory.AverageCostLedger SET AverageCostPerKg = CASE ProductId "
            + $"WHEN '{stock.ProductA.Id:D}' THEN 99.9875 ELSE 100.05 END WHERE ProductId IN ('{stock.ProductA.Id:D}', '{stock.ProductB.Id:D}')");

        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-split")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal([AccountingOpeningJournalCodesV1.StockAccountDifference], OpeningRefusal(body).Refusals);
        }

        // The total is what the gate compared; only the accounts differ, and no movement exists.
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.Equal("1000000", Assert.Single(check.Lines, line => line.SubledgerKind == AccountingSubledgerKindsV1.Stock).Subledger);
        Assert.Equal((1, 0), (probe.Entered, await NonOpeningMovementsAsync(run)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>
    /// The same cost move between two Mikro codes of ONE account: every total and every account stays equal, so the gate itself is still clear.
    /// Only the comparison of the two reads sees it.
    /// </summary>
    [SqlServerFact]
    public async Task A_cost_moved_between_two_codes_of_one_account_is_seen_only_by_the_second_read_and_stops_the_approval()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "fence-one-account", oneAccount: true);
        probe.BeforeEnter = () => run.ExecuteAsync("UPDATE inventory.AverageCostLedger SET AverageCostPerKg = CASE ProductId "
            + $"WHEN '{stock.ProductA.Id:D}' THEN 99.9875 ELSE 100.05 END WHERE ProductId IN ('{stock.ProductA.Id:D}', '{stock.ProductB.Id:D}')");

        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-one-account")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerDifference], OpeningRefusal(body).Refusals);
        }

        Assert.True((await CheckOpeningAsync(run, draft.DraftId)).CanApprove);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>Finance has no fence: a receipt committed after the gate is seen by the second read, right before the save.</summary>
    [SqlServerFact]
    public async Task A_finance_receipt_committed_after_the_gate_read_stops_the_opening_approval()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (_, draft) = await OpeningStockReadyAsync(run, "fence-finance");
        probe.BeforeEnter = () => RecordReceiptAsync(run, SettingsCurrencyIdentitiesV1.TurkishLira, "0.01");

        using (var refused = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-finance")))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Equal([AccountingOpeningJournalCodesV1.SubledgerDifference], OpeningRefusal(body).Refusals);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>An approval that waits past the command timeout on another session's lock answers 503, not 500; the same key then approves.</summary>
    [SqlServerFact]
    public async Task An_opening_approval_that_times_out_on_a_lock_answers_503_and_the_same_key_approves_later()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (_, draft) = await OpeningStockReadyAsync(run, "fence-timeout");

        // The lock is taken while the decision holds the stock fence, so its own ledger read or save waits past the command timeout.
        async Task TimedOutAsync(Func<Task<HttpResponseMessage>> decide)
        {
            await using var other = new SqlConnection(run.Factory.DatabaseConnectionString);
            await other.OpenAsync();
            await using var transaction = await other.BeginTransactionAsync();
            probe.WhileHeld = async () =>
            {
                await using var command = other.CreateCommand();
                command.Transaction = (SqlTransaction)transaction;
                command.CommandText = "SELECT COUNT(*) FROM accounting.Journals WITH (TABLOCKX, HOLDLOCK)";
                await command.ExecuteScalarAsync();
            };
            using var timedOut = await decide();
            Assert.True(timedOut.StatusCode == HttpStatusCode.ServiceUnavailable, await timedOut.Content.ReadAsStringAsync());
            probe.WhileHeld = null;
        }

        var key = Key("fence-timeout");
        await TimedOutAsync(() => ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, key));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        using (var waiting = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, key))
        {
            Assert.True(waiting.StatusCode == HttpStatusCode.OK, await waiting.Content.ReadAsStringAsync());
        }

        // The General Manager's decision writes the journal: the same answer for it, and the same key then posts.
        await TimedOutAsync(() => DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, key + "-gm"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        using var approved = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, key + "-gm");
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>
    /// The General Manager's decision writes the journal, days after the manager's: its own gate read sees what changed since. Stock issued
    /// between the two decisions, or right after the second gate read, stops it with the gate's own 409; the draft keeps waiting.
    /// </summary>
    [SqlServerFact]
    public async Task The_opening_waits_for_the_General_Manager_whose_decision_judges_the_gate_again_and_posts_nothing_when_stock_moved()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "gm-gate");
        using (var manager = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, Key("gm-gate")))
        {
            Assert.True(manager.StatusCode == HttpStatusCode.OK, await manager.Content.ReadAsStringAsync());
        }

        async Task WaitingAsync() => Assert.Equal((0, 1, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c AND Status = 4 AND Version = 2",
                ("@c", CompanyA)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Commands WHERE CompanyId = @c AND CommandName = "
                + "N'accounting.normal-journal-draft.general-manager-approve.v1'", ("@c", CompanyA))));

        await WaitingAsync();
        // The opening page still lists the draft while the General Manager decides.
        var waiting = Assert.Single((await OpeningStatusAsync(run, Checker)).Currencies.SelectMany(currency => currency.PendingDrafts));
        Assert.Equal((draft.DraftId, 2L), (waiting.DraftId, waiting.Version));
        // The manager who approved first cannot be the General Manager too, whatever names they hold.
        await run.GrantAsync(Checker, AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove);
        using (var same = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key("gm-gate-same"), Checker))
        {
            var body = await same.Content.ReadAsStringAsync();
            Assert.True(same.StatusCode == HttpStatusCode.UnprocessableEntity
                && body.Contains(NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, StringComparison.Ordinal), body);
        }

        // First right after the gate read of this decision (only the fence sees it), then before the decision starts.
        var label = await stock.LabelAsync("SYN-ACF-A1");
        probe.BeforeEnter = async () =>
        {
            await using var inventory = await StockValueInventory.StartAsync(run);
            await inventory.IssueLabelAsync(stock.Location, label, 40m);
        };
        foreach (var key in new[] { "gm-gate-after-read", "gm-gate-before" })
        {
            using var refused = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key(key));
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains(AccountingOpeningJournalCodesV1.StockMovementExists, OpeningRefusal(body).Refusals);
            await WaitingAsync();
            probe.BeforeEnter = null;
        }

        Assert.Equal(1, await NonOpeningMovementsAsync(run));
    }

    /// <summary>
    /// The order of the release: at the moment before the fence lets go, the opening journal is already committed (another connection reads it)
    /// and the issue still waits, on the fence's own session.
    /// </summary>
    [SqlServerFact]
    public async Task The_opening_journal_is_committed_while_the_issue_still_waits_on_the_fences_own_session()
    {
        var probe = new OpeningFenceProbe();
        await using var run = await OpeningRunAsync(withProducts: true, services: probe.Register);
        var (stock, draft) = await OpeningStockReadyAsync(run, "fence-release");
        var label = await stock.LabelAsync("SYN-ACF-A1");
        Task<Guid>? racing = null;
        (int Journals, int WaitingOnFence, bool Finished) atRelease = default;
        Func<Task> race = async () =>
        {
            racing = Task.Run(async () =>
            {
                await using var inventory = await StockValueInventory.StartAsync(run);
                return await inventory.IssueLabelAsync(stock.Location, label, 40m);
            });
            Assert.True(await BlockedRequestAsync(run, racing));
        };
        Func<Task> release = async () => atRelease = (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id = @s",
                ("@s", probe.FenceSession)),
            racing!.IsCompleted);

        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("fence-release"),
            beforePosting: () => (probe.WhileHeld, probe.BeforeRelease) = (race, release)))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        Assert.True(probe.FenceSession > 0);
        Assert.Equal((1, 1, false), atRelease);
        await racing!;
        Assert.Equal(1, await NonOpeningMovementsAsync(run));
    }

    /// <summary>
    /// Product A 8000 kg and B 2000 kg counted through the real batch, both costs (100 TL/kg) approved by another person, the
    /// stock accounts mapped and a 1.000.000 opening draft that the gate lets through.
    /// </summary>
    private static async Task<(OpeningStockChain Stock, NormalJournalDraftViewV1 Draft)> OpeningStockReadyAsync(Run run, string key,
        bool oneAccount = false, string? stop = null)
    {
        var stock = await OpeningStockChain.StartAsync(run);
        await stock.CountAsync(("SYN-ACF-A1", stock.ProductA.Code, "8000"), ("SYN-ACF-B1", stock.ProductB.Code, "2000"));
        await DecideOpeningCostAsync(run, await SubmitOpeningCostAsync(run, stock.Location, stock.ProductA.Id));
        await DecideOpeningCostAsync(run, await SubmitOpeningCostAsync(run, stock.Location, stock.ProductB.Id));
        // A mapped stock account that the trial balance does not hold stops the gate, so 153 stays unmapped when 150 carries everything.
        if (oneAccount) await MapControlAccountAsync(run, "opening-150", new { accountId = Inventory150, subledgerKind = AccountingSubledgerKindsV1.Stock });
        else await MapStockAccountsAsync(run);
        await ConfigureOpeningStockMappingAsync(run);
        await ChoosePurposesAsync(run, PurposeChooser, ("MIKRO-ACF-1", AccountingOpeningStockPurposesV1.ProductionInput, "0"),
            ("MIKRO-ACF-2", oneAccount ? AccountingOpeningStockPurposesV1.ProductionInput : AccountingOpeningStockPurposesV1.Resale, "0"));
        CreateNormalJournalDraftLineRequestV1[] debits = oneAccount
            ? [new(Inventory150, "Debit", "1000000.00")]
            : [new(Inventory150, "Debit", "800000.00"), new(TradeGoods153, "Debit", "200000.00")];
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", key, true,
            [.. debits, new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1000000.00")]);
        var ready = await CheckOpeningAsync(run, draft.DraftId);
        // "stop" names the only refusal a test expects at this point; everything else is ready.
        Assert.True(stop is null ? ready.CanApprove : ready.Refusals.SequenceEqual([stop]), System.Text.Json.JsonSerializer.Serialize(ready));
        return (stock, draft);
    }

    /// <summary>
    /// A deterministic probe, not a timed order: polls SQL Server until a request in this database is blocked by another
    /// session (the racing issue waiting on the fence's locks) or the racing task ended (it was not blocked). Bounded.
    /// </summary>
    private static async Task<bool> BlockedRequestAsync(Run run, Task racing)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline && !racing.IsCompleted)
        {
            if (await run.ScalarAsync<int>(
                    "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0") > 0)
            {
                return !racing.IsCompleted;
            }

            await Task.Delay(25);
        }

        return false;
    }

    /// <summary>
    /// Wraps the host's own <see cref="InventoryAccountingOpeningStockFencePortV1"/>: <see cref="BeforeEnter"/> runs after the
    /// gate and before the fence is entered, <see cref="WhileHeld"/> while it is held (before the approval's save).
    /// </summary>
    private sealed class OpeningFenceProbe
    {
        public Func<Task>? BeforeEnter { get; set; }

        public Func<Task>? WhileHeld { get; set; }

        /// <summary>Runs when the approval lets the fence go, before its locks are released.</summary>
        public Func<Task>? BeforeRelease { get; set; }

        public int Entered { get; private set; }

        /// <summary>The SQL Server session that holds the fence's transaction.</summary>
        public int FenceSession { get; private set; }

        public void Register(IServiceCollection services)
        {
            services.RemoveAll<IAccountingOpeningStockFencePortV1>();
            services.AddScoped<IAccountingOpeningStockFencePortV1>(provider => new Probed(this,
                new InventoryAccountingOpeningStockFencePortV1(provider.GetRequiredService<IInventoryOpeningApprovalStockFencePortV1>(),
                    provider.GetRequiredService<AccountingAmountScaleVerifier>()), provider.GetRequiredService<InventoryDbContext>()));
        }

        private sealed class Released(OpeningFenceProbe probe, IAccountingOpeningStockFenceV1 inner) : IAccountingOpeningStockFenceV1
        {
            public AccountingOpeningStockFenceAnswerV1 Answer => inner.Answer;

            public async ValueTask DisposeAsync()
            {
                try
                {
                    if (probe.BeforeRelease is { } release) await release();
                }
                finally
                {
                    await inner.DisposeAsync();
                }
            }
        }

        private sealed class Probed(OpeningFenceProbe probe, IAccountingOpeningStockFencePortV1 inner,
            InventoryDbContext inventory) : IAccountingOpeningStockFencePortV1
        {
            public async Task<IAccountingOpeningStockFenceV1> EnterAsync(Guid companyId, CancellationToken cancellationToken = default)
            {
                if (probe.BeforeEnter is { } before)
                {
                    await before();
                }

                var fence = await inner.EnterAsync(companyId, cancellationToken);
                probe.Entered++;
                if (inventory.Database.CurrentTransaction is { } locked)
                {
                    await using var command = inventory.Database.GetDbConnection().CreateCommand();
                    command.Transaction = locked.GetDbTransaction();
                    command.CommandText = "SELECT CAST(@@SPID AS int)";
                    probe.FenceSession = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
                }

                if (probe.WhileHeld is { } held)
                {
                    await held();
                }

                return new Released(probe, fence);
            }
        }
    }
}
