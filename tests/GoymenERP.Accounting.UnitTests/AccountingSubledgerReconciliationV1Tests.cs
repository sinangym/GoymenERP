using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// İP-08 / M1: the ledger ↔ sub-ledger reconciliation and its control-account rows. Every account, amount, currency and
/// grant here is SENTETIK; no real mapping value is chosen (NEEDS-SINAN).
/// </summary>
public sealed partial class AccountingSubledgerReconciliationV1Tests
{
    private static readonly Guid Company = Guid.Parse("5e0c1a8f-1111-4c2b-9a10-000000000001");
    private static readonly Guid OtherCompany = Guid.Parse("5e0c1a8f-2222-4c2b-9a10-000000000002");
    private static readonly Guid Lira = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-0000000000a1");
    private static readonly Guid Dollar = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-0000000000a2");
    private static readonly Guid Receivable = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000120");
    private static readonly Guid ReceivableUsd = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000121");
    private static readonly Guid Payable = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000320");
    private static readonly Guid Bank = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000102");
    private static readonly Guid Cash = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000100");
    private static readonly Guid CashAccount = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-0000000000c1");
    private static readonly Guid Stock = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000150");
    private static readonly Guid Unmapped = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-000000000600");
    private static readonly Guid BankAccount = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-0000000000b1");
    private static readonly Guid Actor = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-0000000000ac");
    private static readonly Guid Checker = Guid.Parse("5e0c1a8f-0000-4c2b-9a10-0000000000ad");
    private static readonly DateOnly AsOf = new(2026, 12, 31);
    private static readonly DateTimeOffset At = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Equal_difference_and_unavailable_lines_follow_the_exact_trial_balance_and_owner_figures()
    {
        // kural 1: every party control account is ONE group (120 and 320 together).
        var store = new FakeStore(
            Row(Receivable, "120.SENTETIK", AccountingSubledgerKindsV1.Party),
            Row(Payable, "320.SENTETIK", AccountingSubledgerKindsV1.Party),
            Row(Bank, "102.SENTETIK", AccountingSubledgerKindsV1.Bank, BankAccount),
            Row(Cash, "100.SENTETIK", AccountingSubledgerKindsV1.Cash, CashAccount),
            Row(Stock, "150.SENTETIK", AccountingSubledgerKindsV1.Stock));
        var ledger = new FakeLedger(
            new TrialBalanceReadRowV1(Receivable, Lira, 100m, 0m),
            new TrialBalanceReadRowV1(Payable, Lira, 30m, 100m),
            new TrialBalanceReadRowV1(Bank, Lira, 500m, 125.5m),
            new TrialBalanceReadRowV1(Cash, Lira, 10m, 0m),
            new TrialBalanceReadRowV1(Stock, Lira, 900m, 0m));
        var port = new FakePort(new()
        {
            // The party balance is the ledger's debit-minus-credit: the parties owe 60, the group's ledger says 30.
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 60m)]),
            [AccountingSubledgerKindsV1.Bank] = AccountingSubledgerReadAnswerV1.Denied(),
            [AccountingSubledgerKindsV1.Cash] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 10m)]),
            [AccountingSubledgerKindsV1.Stock] =
                AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.StockValueReadMissing),
        });
        var authority = new Authority();

        var result = await Reconciliation(store, ledger, port, authority).ReadAsync(AsOf);

        Assert.Equal(AccountingApiStatus.Ok, result.Status);
        var report = Assert.IsType<AccountingSubledgerReconciliationReportV1>(result.Resource);
        Assert.Equal(AsOf, report.AsOf);
        Assert.Equal([AccountingSubledgerKindsV1.Party, AccountingSubledgerKindsV1.Bank, AccountingSubledgerKindsV1.Cash,
            AccountingSubledgerKindsV1.Stock], report.Lines.Select(line => line.SubledgerKind));
        // 100 debit on 120 and 70 credit on 320 net to 30 against the parties' 60: 30 is unexplained, never tolerated.
        var party = report.Lines[0];
        Assert.Equal((Lira, "30", "60", "-30", AccountingSubledgerReconciliationStatusesV1.Difference),
            (party.CurrencyId!.Value, party.TrialBalance, party.Subledger, party.Difference, party.Status));
        Assert.Equal(["120.SENTETIK", "320.SENTETIK"], party.AccountCodes);
        var bank = report.Lines[1];
        Assert.Equal((BankAccount, "374.5", (string?)null, (string?)null, AccountingSubledgerReconciliationStatusesV1.Unavailable,
                AccountingSubledgerUnavailableReasonsV1.Denied),
            (bank.ScopeId!.Value, bank.TrialBalance, bank.Subledger, bank.Difference, bank.Status, bank.UnavailableReason));
        var cash = report.Lines[2];
        Assert.Equal((CashAccount, "10", "10", "0", AccountingSubledgerReconciliationStatusesV1.Equal),
            (cash.ScopeId!.Value, cash.TrialBalance, cash.Subledger, cash.Difference, cash.Status));
        var stock = report.Lines[3];
        Assert.Equal((AccountingSubledgerReconciliationStatusesV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.StockValueReadMissing,
            (string?)null), (stock.Status, stock.UnavailableReason, stock.Subledger));
        Assert.Equal(new AccountingSubledgerReconciliationSummaryV1(1, 1, 2), report.Summary);
        Assert.Equal((DateOnly.MinValue, AsOf, (Guid?)null), (ledger.From, ledger.Through, ledger.Currency));
        Assert.All(port.Calls, call => Assert.Equal((Company, AsOf), (call.Company, call.AsOf)));
        Assert.Single(port.Calls, call => call.Kind == AccountingSubledgerKindsV1.Party);
        Assert.Contains(port.Calls, call => call.Kind == AccountingSubledgerKindsV1.Bank && call.Scope == BankAccount);
        Assert.Equal(AccountingSubledgerReconciliationServiceV1.SourceId, report.Receipt.SourceId);
        Assert.Matches("^sha256:[0-9A-F]{64}$", report.Receipt.SourceVersion);
        Assert.Equal((Company, Actor.ToString("D"), At), (report.Receipt.CompanyId, report.Receipt.ActorId, report.Receipt.ServerAsOfUtc));
        Assert.Equal(3, authority.Calls);
        Assert.All(authority.Permissions, permission => Assert.Equal(AccountingSubledgerReconciliationPermissionNamesV1.Read, permission));
    }

    [Fact]
    public async Task Currencies_are_compared_apart_and_a_balance_outside_an_accounts_currency_filter_is_never_dropped()
    {
        var store = new FakeStore(
            Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party, currency: Lira),
            Row(ReceivableUsd, "120.02", AccountingSubledgerKindsV1.Party, currency: Dollar));
        var ledger = new FakeLedger(
            new TrialBalanceReadRowV1(Receivable, Lira, 1000m, 0m),
            // #1476 inceleme: a Dollar posting on the Lira account is still a balance of the group: it joins the
            // Dollar figure with the account listed, so the unexplained 7 is a difference, never a silent Equal.
            new TrialBalanceReadRowV1(Receivable, Dollar, 7m, 0m),
            new TrialBalanceReadRowV1(ReceivableUsd, Dollar, 25.5m, 0m));
        var port = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1000m), new(Dollar, 25.5m)]),
        });

        var report = (await Reconciliation(store, ledger, port).ReadAsync(AsOf)).Resource!;

        Assert.Equal(2, report.Lines.Count);
        var lira = Assert.Single(report.Lines, line => line.CurrencyId == Lira);
        var dollar = Assert.Single(report.Lines, line => line.CurrencyId == Dollar);
        Assert.Equal(("1000", "1000", AccountingSubledgerReconciliationStatusesV1.Equal),
            (lira.TrialBalance, lira.Subledger, lira.Status));
        Assert.Equal([Receivable], lira.AccountIds);
        Assert.Equal(("32.5", "25.5", "7", AccountingSubledgerReconciliationStatusesV1.Difference),
            (dollar.TrialBalance, dollar.Subledger, dollar.Difference, dollar.Status));
        Assert.Equal([Receivable, ReceivableUsd], dollar.AccountIds);
        Assert.Equal(["120.01", "120.02"], dollar.AccountCodes);
        Assert.Single(port.Calls);

        // The same off-filter balance stays visible when the owner cannot answer.
        var unavailable = (await Reconciliation(store, ledger, new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Denied(),
        })).ReadAsync(AsOf)).Resource!;
        var hidden = Assert.Single(unavailable.Lines, line => line.CurrencyId == Dollar);
        Assert.Equal(("32.5", AccountingSubledgerReconciliationStatusesV1.Unavailable), (hidden.TrialBalance, hidden.Status));
        Assert.Equal([Receivable, ReceivableUsd], hidden.AccountIds);
    }

    /// <summary>The TL opening of 1,000 USD at 40: Finance holds 1,000 USD, the journal 40,000 TL with 1,000 USD behind it. The daily report is equal.</summary>
    [Fact]
    public async Task A_TL_line_with_a_foreign_amount_is_compared_in_that_currency()
    {
        var store = new FakeStore(Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Receivable, Lira, 40_500m, 0m))
        {
            InLineCurrency = [new(Receivable, Lira, 500m, 0m), new(Receivable, Dollar, 1_000m, 0m)],
        };
        var port = new FakePort(new() { [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 500m), new(Dollar, 1_000m)]) });

        var report = (await Reconciliation(store, ledger, port).ReadAsync(AsOf)).Resource!;

        Assert.Equal(2, report.Lines.Count);
        Assert.All(report.Lines, line => Assert.Equal((AccountingSubledgerReconciliationStatusesV1.Equal, "0"), (line.Status, line.Difference)));
    }

    [Fact]
    public async Task An_unmapped_or_passive_account_is_not_reported_and_an_owner_currency_without_an_account_is_a_difference()
    {
        var store = new FakeStore(
            Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party, currency: Lira),
            Row(Payable, "320.01", AccountingSubledgerKindsV1.Party, active: false),
            // A prepared row that nobody approved yet (FNS-D140) is not compared either.
            Row(Bank, "102.01", AccountingSubledgerKindsV1.Bank, BankAccount, active: false) with
            {
                PendingIsActive = true, RequestedByUserId = Actor, RequestedAtUtc = At,
            });
        var ledger = new FakeLedger(
            new TrialBalanceReadRowV1(Receivable, Lira, 50m, 0m),
            new TrialBalanceReadRowV1(Payable, Lira, 0m, 80m),
            new TrialBalanceReadRowV1(Unmapped, Lira, 0m, 50m));
        var port = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 50m), new(Dollar, 4m)]),
        });

        var report = (await Reconciliation(store, ledger, port).ReadAsync(AsOf)).Resource!;

        Assert.All(report.Lines, line => Assert.Equal(AccountingSubledgerKindsV1.Party, line.SubledgerKind));
        Assert.DoesNotContain(report.Lines, line => line.AccountIds.Contains(Unmapped) || line.AccountIds.Contains(Payable)
            || line.AccountIds.Contains(Bank));
        Assert.Equal(AccountingSubledgerKindsV1.Party, Assert.Single(port.Calls).Kind);
        var dollar = Assert.Single(report.Lines, line => line.CurrencyId == Dollar);
        Assert.Equal(("0", "4", "-4", AccountingSubledgerReconciliationStatusesV1.Difference),
            (dollar.TrialBalance, dollar.Subledger, dollar.Difference, dollar.Status));
        Assert.Empty(dollar.AccountIds);
    }

    [Fact]
    public async Task Without_the_grant_nothing_is_read_and_a_company_switch_during_the_read_releases_nothing()
    {
        var store = new FakeStore(Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party));
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Receivable, Lira, 1m, 0m));
        var port = new FakePort(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, 1m)]),
        });

        var denied = await Reconciliation(store, ledger, port, new Authority(grant: false)).ReadAsync(AsOf);
        Assert.Equal((AccountingApiStatus.Denied, AccountingApiCodes.AuthorityDenied), (denied.Status, denied.Code));
        Assert.Equal((0, 0, 0), (store.ListCalls, ledger.Calls, port.Calls.Count));

        var company = new SwitchableCompany { CompanyId = Company };
        port.OnRead = () => company.CompanyId = OtherCompany;
        var switched = await Reconciliation(store, ledger, port, new Authority(), company).ReadAsync(AsOf);
        Assert.Equal(AccountingApiStatus.Denied, switched.Status);
        Assert.Null(switched.Resource);
        Assert.Equal(Company, Assert.Single(port.Calls).Company);

        var invalid = await Reconciliation(store, ledger, port).ReadAsync(default);
        Assert.Equal((AccountingApiStatus.Invalid, "asOf"), (invalid.Status, invalid.Field));
    }

    [Fact]
    public async Task The_receipt_is_deterministic_and_moves_with_any_figure()
    {
        var row = Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party);
        FakeStore Store() => new(row);
        FakePort Port(decimal amount) => new(new()
        {
            [AccountingSubledgerKindsV1.Party] = AccountingSubledgerReadAnswerV1.Found([new(Lira, amount)]),
        });
        var ledger = new FakeLedger(new TrialBalanceReadRowV1(Receivable, Lira, 100m, 0m));

        var first = (await Reconciliation(Store(), ledger, Port(100m)).ReadAsync(AsOf)).Resource!.Receipt.SourceVersion;
        var again = (await Reconciliation(Store(), ledger, Port(100m)).ReadAsync(AsOf)).Resource!.Receipt.SourceVersion;
        var moved = (await Reconciliation(Store(), ledger, Port(70m)).ReadAsync(AsOf)).Resource!.Receipt.SourceVersion;
        var otherDay = (await Reconciliation(Store(), ledger, Port(100m)).ReadAsync(AsOf.AddDays(-1))).Resource!.Receipt.SourceVersion;

        Assert.Equal(first, again);
        Assert.NotEqual(first, moved);
        Assert.NotEqual(first, otherDay);
    }

    [Fact]
    public async Task A_control_account_write_is_recorded_once_and_the_same_key_replays_with_the_original_correlation()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        var request = new CreateAccountingSubledgerControlAccountRequestV1(Bank, AccountingSubledgerKindsV1.Bank, BankAccount, Lira);

        var created = await ControlAccounts(store, commands, correlationId: "SENTETIK-first").CreateAsync(request, "key-1");
        var replay = await ControlAccounts(store, commands, correlationId: "SENTETIK-second").CreateAsync(request, "key-1");
        var otherPayload = await ControlAccounts(store, commands).CreateAsync(request with { CurrencyId = Dollar }, "key-1");

        Assert.Equal(AccountingApiStatus.Created, created.Status);
        var view = Assert.IsType<AccountingSubledgerControlAccountViewV1>(created.Resource);
        // FNS-D140: a new row is a prepared change; it is not active until another person approves it.
        Assert.Equal((Bank, AccountingSubledgerKindsV1.Bank, BankAccount, Lira, false, (bool?)true, (Guid?)Actor, "1"),
            (view.AccountId, view.SubledgerKind, view.ScopeId!.Value, view.CurrencyId!.Value, view.IsActive, view.PendingIsActive,
                view.RequestedByUserId, view.Version));
        Assert.Null(view.ApprovedByUserId);
        Assert.True(replay.IsReplay);
        Assert.Equal("SENTETIK-first", replay.OriginalCorrelationId);
        Assert.Equal(view, replay.Resource);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.IdempotencyConflict), (otherPayload.Status, otherPayload.Code));
        Assert.Equal(1, store.CreateCalls);
        Assert.Single(commands.Records);
        Assert.Equal(AccountingSubledgerControlAccountCommandNamesV1.Create, commands.Records.Single().CommandName);
        Assert.Equal(AccountingSubledgerReconciliationPermissionNamesV1.Manage, store.LastMetadata!.PermissionCode);
    }

    [Fact]
    public async Task A_stale_version_is_a_recorded_conflict_that_the_same_key_replays()
    {
        var store = new FakeStore(Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party));
        var commands = new FakeCommands();
        var id = store.Rows.Single().Id;
        var stale = new SetAccountingSubledgerControlAccountStateRequestV1(5, false);

        var conflict = await ControlAccounts(store, commands).SetStateAsync(id, stale, "state-key");
        var replay = await ControlAccounts(store, commands).SetStateAsync(id, stale, "state-key");
        var deactivated = await ControlAccounts(store, commands).SetStateAsync(id, stale with { ExpectedVersion = 1 }, "state-key-2");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict, 5L, 1L),
            (conflict.Status, conflict.Code, conflict.ExpectedVersion!.Value, conflict.CurrentVersion!.Value));
        Assert.True(replay.IsReplay);
        Assert.Equal(conflict.Code, replay.Code);
        Assert.Equal(2, store.SetStateCalls);
        // The passivation is requested: the row stays active (approved) until another person approves the change.
        Assert.Equal((AccountingApiStatus.Ok, true, (bool?)false, "2"),
            (deactivated.Status, deactivated.Resource!.IsActive, deactivated.Resource.PendingIsActive, deactivated.Resource.Version));
        Assert.Equal(2, commands.Records.Count);
    }

    [Fact]
    public async Task A_prepared_change_is_effective_only_after_another_persons_approval_and_its_preparer_is_refused()
    {
        var store = new FakeStore();
        var commands = new FakeCommands();
        var created = await ControlAccounts(store, commands).CreateAsync(
            new CreateAccountingSubledgerControlAccountRequestV1(Receivable, AccountingSubledgerKindsV1.Party), "create");
        var id = created.Resource!.Id;

        var self = await ControlAccounts(store, commands, new Authority(), actor: Actor)
            .ApproveAsync(id, new ApproveAccountingSubledgerControlAccountRequestV1(1), "self");
        Assert.Equal((AccountingApiStatus.Denied, AccountingApiCodes.AuthorityDenied), (self.Status, self.Code));
        Assert.Single(commands.Records); // the 403 stores nothing under its key

        var withoutName = await ControlAccounts(store, commands, new Authority(grant: false), actor: Checker)
            .ApproveAsync(id, new ApproveAccountingSubledgerControlAccountRequestV1(1), "no-name");
        Assert.Equal(AccountingApiStatus.Denied, withoutName.Status);

        var approval = ControlAccounts(store, commands, new Authority(), actor: Checker);
        var approved = await approval.ApproveAsync(id, new ApproveAccountingSubledgerControlAccountRequestV1(1), "approve");
        Assert.Equal((AccountingApiStatus.Ok, true, (bool?)null, (Guid?)Checker, (Guid?)Actor, "2"),
            (approved.Status, approved.Resource!.IsActive, approved.Resource.PendingIsActive, approved.Resource.ApprovedByUserId,
                approved.Resource.ApprovedRequestedByUserId, approved.Resource.Version));
        Assert.Equal(AccountingSubledgerReconciliationPermissionNamesV1.Approve, store.LastMetadata!.PermissionCode);
        Assert.True((await approval.ApproveAsync(id, new ApproveAccountingSubledgerControlAccountRequestV1(1), "approve")).IsReplay);

        var nothing = await ControlAccounts(store, commands, new Authority(), actor: Checker)
            .ApproveAsync(id, new ApproveAccountingSubledgerControlAccountRequestV1(2), "again");
        Assert.Equal((AccountingApiStatus.Conflict, AccountingSubledgerControlAccountCodesV1.NoPendingChange),
            (nothing.Status, nothing.Code));

        // Requesting the approved state again withdraws a waiting change; nothing became effective in between.
        var requested = await ControlAccounts(store, commands).SetStateAsync(id,
            new SetAccountingSubledgerControlAccountStateRequestV1(2, false), "request-passive");
        Assert.Equal((true, (bool?)false), (requested.Resource!.IsActive, requested.Resource.PendingIsActive));
        var withdrawn = await ControlAccounts(store, commands).SetStateAsync(id,
            new SetAccountingSubledgerControlAccountStateRequestV1(3, true), "withdraw");
        Assert.Equal((true, (bool?)null, "4"), (withdrawn.Resource!.IsActive, withdrawn.Resource.PendingIsActive, withdrawn.Resource.Version));
        Assert.Equal([AccountingSubledgerControlAccountCommandNamesV1.Create, AccountingSubledgerControlAccountCommandNamesV1.Approve,
                AccountingSubledgerControlAccountCommandNamesV1.Approve, AccountingSubledgerControlAccountCommandNamesV1.SetState,
                AccountingSubledgerControlAccountCommandNamesV1.SetState],
            commands.Records.Select(record => record.CommandName));
    }

    [Fact]
    public async Task A_scope_rule_or_unknown_account_is_422_and_not_recorded_and_no_grant_writes_nothing()
    {
        var store = new FakeStore { UnknownAccounts = { Unmapped } };
        var commands = new FakeCommands();

        var scopeless = await ControlAccounts(store, commands).CreateAsync(
            new CreateAccountingSubledgerControlAccountRequestV1(Bank, AccountingSubledgerKindsV1.Bank), "k1");
        var scoped = await ControlAccounts(store, commands).CreateAsync(
            new CreateAccountingSubledgerControlAccountRequestV1(Receivable, AccountingSubledgerKindsV1.Party, BankAccount), "k2");
        var unknown = await ControlAccounts(store, commands).CreateAsync(
            new CreateAccountingSubledgerControlAccountRequestV1(Unmapped, AccountingSubledgerKindsV1.Party), "k3");
        var badKind = await ControlAccounts(store, commands).CreateAsync(
            new CreateAccountingSubledgerControlAccountRequestV1(Receivable, "receivable"), "k4");
        var denied = await ControlAccounts(store, commands, new Authority(grant: false)).CreateAsync(
            new CreateAccountingSubledgerControlAccountRequestV1(Receivable, AccountingSubledgerKindsV1.Party), "k5");

        Assert.Equal((AccountingApiStatus.Unprocessable, AccountingSubledgerControlAccountCodesV1.ScopeInvalid), (scopeless.Status, scopeless.Code));
        Assert.Equal((AccountingApiStatus.Unprocessable, AccountingSubledgerControlAccountCodesV1.ScopeInvalid), (scoped.Status, scoped.Code));
        Assert.Equal((AccountingApiStatus.Unprocessable, AccountingSubledgerControlAccountCodesV1.AccountUnknown), (unknown.Status, unknown.Code));
        Assert.Equal((AccountingApiStatus.Invalid, "subledgerKind"), (badKind.Status, badKind.Field));
        Assert.Equal(AccountingApiStatus.Denied, denied.Status);
        Assert.Empty(commands.Records);
        Assert.Empty(store.Rows);
        Assert.Equal(1, store.CreateCalls);
    }

    [Fact]
    public async Task Control_account_rows_of_another_company_are_never_released()
    {
        var store = new FakeStore(Row(Receivable, "120.01", AccountingSubledgerKindsV1.Party));
        var list = await ControlAccounts(store, new FakeCommands()).ListAsync();
        Assert.Equal(Receivable, Assert.Single(list.Resource!.Items).AccountId);

        store.Rows.Add(Row(Payable, "320.01", AccountingSubledgerKindsV1.Party) with { CompanyId = OtherCompany });
        var leaked = await ControlAccounts(store, new FakeCommands()).ListAsync();
        Assert.Equal(AccountingApiStatus.Denied, leaked.Status);
        Assert.Null(leaked.Resource);
    }

    [Fact]
    public async Task The_finance_port_takes_the_dated_party_and_treasury_balances_as_stated_and_fails_closed()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var user = new User(company);
        var correlation = Correlation("SENTETIK-port");
        var parties = new FakeParties
        {
            Currencies =
            [
                new(Lira, Balance(PartyLedgerBalanceSide.Debit, "60.25", Lira)),
                new(Dollar, Balance(PartyLedgerBalanceSide.Credit, "5", Dollar)),
            ],
        };
        var treasury = new FakeTreasury("-12.5");
        var port = new FinanceAccountingSubledgerBalanceReadPortV1(company, user, correlation, parties, treasury);

        var party = await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf);
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Found, party.Outcome);
        // A debit balance (the parties owe) is +, a credit balance -: the trial balance's debit minus credit.
        Assert.Equal([new AccountingSubledgerBalanceV1(Lira, 60.25m), new AccountingSubledgerBalanceV1(Dollar, -5m)], party.Balances);
        Assert.Equal([AsOf], parties.Calls);

        var bank = await port.ReadAsync(Company, AccountingSubledgerKindsV1.Bank, BankAccount, AsOf);
        Assert.Equal(new AccountingSubledgerBalanceV1(Lira, -12.5m), Assert.Single(bank.Balances));
        Assert.Equal((FinanceTreasuryAccountKindV1.Bank, BankAccount, (DateOnly?)AsOf), treasury.LastCall);

        var stock = await port.ReadAsync(Company, AccountingSubledgerKindsV1.Stock, null, AsOf);
        Assert.Equal((AccountingSubledgerReadOutcomeV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.StockValueReadMissing),
            (stock.Outcome, stock.Reason));

        parties.Currencies = [new(Lira, new PartyLedgerBalanceView(null, new AmountView(AmountDisclosure.Redacted, null)))];
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied,
            (await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)).Outcome);

        // A side that does not match its amount, a malformed amount or a foreign date is never a guessed figure.
        foreach (var broken in new[]
                 {
                     Balance(PartyLedgerBalanceSide.Zero, "1", Lira), Balance(PartyLedgerBalanceSide.Debit, "0", Lira),
                     Balance(PartyLedgerBalanceSide.Debit, "1,5", Lira), Balance(PartyLedgerBalanceSide.Debit, "1", Dollar),
                 })
        {
            parties.Currencies = [new(Lira, broken)];
            Assert.Equal((AccountingSubledgerReadOutcomeV1.Unavailable, AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
                ((await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)) is var answer ? answer.Outcome : default,
                    answer.Reason));
        }

        parties.Currencies = [new(Lira, Balance(PartyLedgerBalanceSide.Zero, "0", Lira))];
        parties.ThroughDate = AsOf.AddDays(-1);
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Unavailable,
            (await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)).Outcome);
        parties.ThroughDate = null;
        Assert.Equal(new AccountingSubledgerBalanceV1(Lira, 0m),
            Assert.Single((await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)).Balances));
        parties.Outcome = ReadOutcome.Denied;
        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied,
            (await port.ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf)).Outcome);

        Assert.Equal(AccountingSubledgerReadOutcomeV1.Denied,
            (await port.ReadAsync(OtherCompany, AccountingSubledgerKindsV1.Party, null, AsOf)).Outcome);
        var unconnected = await new FinanceAccountingSubledgerBalanceReadPortV1(company, user, correlation)
            .ReadAsync(Company, AccountingSubledgerKindsV1.Party, null, AsOf);
        Assert.Equal(AccountingSubledgerUnavailableReasonsV1.NotConnected, unconnected.Reason);
    }

    private static PartyLedgerBalanceView Balance(PartyLedgerBalanceSide side, string amount, Guid currency) =>
        new(side, new AmountView(AmountDisclosure.Visible, new MoneyText(amount, currency)));

    /// <summary>An active row is an approved one (FNS-D140): prepared by <see cref="Actor"/>, approved by <see cref="Checker"/>.</summary>
    private static AccountingSubledgerControlAccountRecordV1 Row(Guid account, string code, string kind, Guid? scope = null,
        Guid? currency = null, bool active = true) =>
        new(Guid.NewGuid(), Company, account, code, kind, scope, currency, active, 1, Actor, At, Actor, At,
            ApprovedByUserId: active ? Checker : null, ApprovedAtUtc: active ? At : null,
            ApprovedRequestedByUserId: active ? Actor : null);

    private static AccountingSubledgerReconciliationServiceV1 Reconciliation(FakeStore store, FakeLedger ledger, FakePort port,
        Authority? authority = null, ICompanyContext? company = null)
    {
        company ??= new SwitchableCompany { CompanyId = Company };
        return new(store, ledger, port, authority ?? new Authority(), company, new User(company), new FixedTime());
    }

    private static AccountingSubledgerControlAccountServiceV1 ControlAccounts(FakeStore store, FakeCommands commands,
        Authority? authority = null, string correlationId = "SENTETIK-control", Guid? actor = null)
    {
        var company = new CompanyContext();
        company.Set(Company);
        store.Sink = commands.Records.Add;
        return new(store, commands, authority ?? new Authority(), company, new User(company, actor ?? Actor),
            Correlation(correlationId), new FixedTime());
    }

    private static CorrelationContext Correlation(string id)
    {
        var correlation = new CorrelationContext();
        correlation.Set(id, null, SourceChannels.Web, null, null);
        return correlation;
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => At;
    }

    /// <summary>A test-only context whose company can move mid-request, to prove the fences notice it.</summary>
    private sealed class SwitchableCompany : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId { get; set; }
        public void Set(Guid companyId) => CompanyId = companyId;
    }

    private sealed class User(ICompanyContext company, Guid? actor = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => (actor ?? Actor).ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company, OtherCompany };
        public bool CanAccessCompany(Guid companyId) => company.IsResolved && AllowedCompanyIds.Contains(companyId);
    }

    /// <summary>SENTETIK authority: grants the narrow names company-wide, or nothing. Not a grant of a real role.</summary>
    private sealed class Authority(bool grant = true) : IErpAuthorityRevalidationService
    {
        public int Calls { get; private set; }
        public List<string> Permissions { get; } = [];

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Permissions.Add(permission);
            return Task.FromResult(grant
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-ROLE" }, new HashSet<Guid>(),
                    new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
        }
    }

    private sealed class FakeLedger(params TrialBalanceReadRowV1[] rows) : IAccountingTrialBalanceReadStore
    {
        public int Calls { get; private set; }
        public DateOnly From { get; private set; }
        public DateOnly Through { get; private set; }
        public Guid? Currency { get; private set; }

        public Task<IReadOnlyList<TrialBalanceReadRowV1>> ReadAsync(DateOnly fromAccountingDate, DateOnly throughAccountingDate,
            Guid? currencyId, CancellationToken cancellationToken = default)
        {
            Calls++;
            (From, Through, Currency) = (fromAccountingDate, throughAccountingDate, currencyId);
            return Task.FromResult<IReadOnlyList<TrialBalanceReadRowV1>>(rows);
        }

        /// <summary>The same lines in their own currency; as in a store without foreign lines unless a fact says otherwise.</summary>
        public TrialBalanceReadRowV1[]? InLineCurrency { get; init; }

        public Task<IReadOnlyList<TrialBalanceReadRowV1>> ReadInLineCurrencyAsync(DateOnly fromAccountingDate, DateOnly throughAccountingDate,
            CancellationToken cancellationToken = default) => InLineCurrency is null
                ? ReadAsync(fromAccountingDate, throughAccountingDate, null, cancellationToken)
                : Task.FromResult<IReadOnlyList<TrialBalanceReadRowV1>>(InLineCurrency);
    }

    private sealed class FakePort(Dictionary<string, AccountingSubledgerReadAnswerV1> answers) : IAccountingSubledgerBalanceReadPortV1
    {
        public List<(Guid Company, string Kind, Guid? Scope, DateOnly AsOf)> Calls { get; } = [];
        public Action? OnRead { get; set; }

        public Task<AccountingSubledgerReadAnswerV1> ReadAsync(Guid companyId, string subledgerKind, Guid? scopeId, DateOnly asOf,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((companyId, subledgerKind, scopeId, asOf));
            OnRead?.Invoke();
            return Task.FromResult(answers[subledgerKind]);
        }
    }

    private sealed class FakeCommands : IAccountingCommandLog
    {
        public List<AccountingCommandRecord> Records { get; } = [];

        public Task<AccountingCommandRecord?> FindCommandAsync(string commandName, string idempotencyKeyHash,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Records.SingleOrDefault(record => record.CommandName == commandName
                && record.IdempotencyKeyHash == idempotencyKeyHash));

        public Task RecordCommandAsync(AccountingCommandRecord record, CancellationToken cancellationToken = default)
        {
            Records.Add(record);
            return Task.CompletedTask;
        }
    }

    /// <summary>An in-memory store with the real store's refusals; the completion is recorded in the same "save".</summary>
    private sealed class FakeStore(params AccountingSubledgerControlAccountRecordV1[] rows) : IAccountingSubledgerControlAccountStoreV1
    {
        public List<AccountingSubledgerControlAccountRecordV1> Rows { get; } = [.. rows];
        public HashSet<Guid> UnknownAccounts { get; } = [];
        public int ListCalls { get; private set; }
        public int CreateCalls { get; private set; }
        public int SetStateCalls { get; private set; }
        public AccountingCommandMetadata? LastMetadata { get; private set; }

        public Task<IReadOnlyList<AccountingSubledgerControlAccountRecordV1>> ListAsync(CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult<IReadOnlyList<AccountingSubledgerControlAccountRecordV1>>([.. Rows]);
        }

        public async Task<AccountingSubledgerControlAccountRecordV1> CreateAsync(Guid id, Guid accountId, string subledgerKind,
            Guid? scopeId, Guid? currencyId, Guid actor, DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence,
            AccountingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            CreateCalls++;
            LastMetadata = metadata;
            if (UnknownAccounts.Contains(accountId))
            {
                throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.AccountUnknown, "accountId");
            }

            await freshAuthorityFence(cancellationToken);
            var record = new AccountingSubledgerControlAccountRecordV1(id, Company, accountId, "SENTETIK", subledgerKind, scopeId,
                currencyId, false, 1, actor, now, actor, now, PendingIsActive: true, RequestedByUserId: actor, RequestedAtUtc: now);
            Rows.Add(record);
            Complete(metadata, record);
            return record;
        }

        public async Task<AccountingSubledgerControlAccountRecordV1> SetStateAsync(Guid id, long expectedVersion, bool isActive,
            Guid actor, DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            SetStateCalls++;
            var index = Rows.FindIndex(row => row.Id == id);
            if (index < 0)
            {
                throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.NotFound);
            }

            if (Rows[index].Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, Rows[index].Version);
            }

            await freshAuthorityFence(cancellationToken);
            var withdraw = Rows[index].PendingIsActive is not null;
            var record = Rows[index] with
            {
                PendingIsActive = withdraw ? null : isActive, RequestedByUserId = withdraw ? null : actor,
                RequestedAtUtc = withdraw ? null : now, Version = Rows[index].Version + 1, UpdatedByUserId = actor, UpdatedAtUtc = now,
            };
            Rows[index] = record;
            Complete(metadata, record);
            return record;
        }

        public async Task<AccountingSubledgerControlAccountRecordV1> ApproveAsync(Guid id, long expectedVersion, Guid actor,
            DateTimeOffset now, Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
            CancellationToken cancellationToken = default)
        {
            LastMetadata = metadata;
            var index = Rows.FindIndex(row => row.Id == id);
            if (index < 0)
            {
                throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.NotFound);
            }

            if (Rows[index].Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, Rows[index].Version);
            }

            if (Rows[index].PendingIsActive is not { } pending || Rows[index].RequestedByUserId is not { } preparer)
            {
                throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.NoPendingChange);
            }

            if (preparer == actor)
            {
                throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.SelfApproval);
            }

            await freshAuthorityFence(cancellationToken);
            var record = Rows[index] with
            {
                IsActive = pending, PendingIsActive = null, RequestedByUserId = null, RequestedAtUtc = null, ApprovedByUserId = actor,
                ApprovedAtUtc = now, ApprovedRequestedByUserId = preparer, Version = Rows[index].Version + 1, UpdatedByUserId = actor,
                UpdatedAtUtc = now,
            };
            Rows[index] = record;
            Complete(metadata, record);
            return record;
        }

        public Action<AccountingCommandRecord>? Sink { get; set; }

        private void Complete(AccountingCommandMetadata metadata, AccountingSubledgerControlAccountRecordV1 record) =>
            Sink?.Invoke(metadata.Completion!(record));
    }

    private sealed class FakeParties : IFinancePartyBalanceAsOfReadV1
    {
        public IReadOnlyList<FinancePartyBalanceAsOfCurrencyV1> Currencies { get; set; } = [];
        public IReadOnlyList<FinancePartyLateAcceptanceV1> LateAcceptances { get; set; } = [];
        public DateOnly? ThroughDate { get; set; }
        public ReadOutcome Outcome { get; set; } = ReadOutcome.Found;
        public List<DateOnly> Calls { get; } = [];

        public Task<ReadResult<FinancePartyBalanceAsOfViewV1>> ReadAuthorizedAsync(FinanceContext context, DateOnly throughDate,
            CancellationToken cancellationToken)
        {
            Calls.Add(throughDate);
            Assert.Equal((Company, Actor.ToString("D")), (context.CompanyId, context.ActorId));
            return Task.FromResult(Outcome == ReadOutcome.Found
                ? new ReadResult<FinancePartyBalanceAsOfViewV1>(ReadOutcome.Found,
                    new FinancePartyBalanceAsOfViewV1(context.CompanyId, ThroughDate ?? throughDate, 2, Currencies, LateAcceptances))
                : new ReadResult<FinancePartyBalanceAsOfViewV1>(Outcome, null));
        }
    }

    private sealed class FakeTreasury(string balance) : IFinanceTreasuryBalanceReadV1
    {
        public (FinanceTreasuryAccountKindV1 Kind, Guid Account, DateOnly? Through) LastCall { get; private set; }

        public Task<ReadResult<FinanceTreasuryBalanceViewV1>> ReadAuthorizedAsync(FinanceContext context,
            FinanceTreasuryAccountKindV1 kind, Guid accountId, DateOnly? throughDate, CancellationToken cancellationToken)
        {
            LastCall = (kind, accountId, throughDate);
            return Task.FromResult(new ReadResult<FinanceTreasuryBalanceViewV1>(ReadOutcome.Found,
                new FinanceTreasuryBalanceViewV1(context.CompanyId, kind, accountId, Lira, throughDate, balance)));
        }
    }
}
