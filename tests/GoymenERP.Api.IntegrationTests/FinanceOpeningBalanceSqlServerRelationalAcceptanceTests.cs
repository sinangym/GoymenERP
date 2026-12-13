using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FIN-S9 (FNS-D23) against a REAL SQL Server: the Finance opening balance store on Finance's own migrations over the
/// host's migrated and seeded database, with Audit's real save interceptor.
/// <para>
/// Permission, the Settings opening period, the Settings currency candidates and Counterparty's party account answer are
/// ISOLATED SYNTHETIC ports: no opening balance grant exists and Settings has no opening period adapter yet (the
/// registered default answers Unavailable), so these tests prove the store, its constraints and its rules, not a user
/// outcome. Every identity, amount and currency below is SENTETIK / NOT_ENV test data. An opening balance moves no money.
/// </para>
/// </summary>
public sealed partial class FinanceOpeningBalanceSqlServerRelationalAcceptanceTests
{
    private const string Specialist = "SENTETIK-specialist";
    private const string Manager = "SENTETIK-manager";
    private const string PeriodVersion = "SENTETIK-period-1";
    private const int DownGuardNumber = 51809;
    private const int ReversalDownGuardNumber = 51841;
    private const int CheckViolation = 547;
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Currency = Guid.Parse("9b3f4e5d-6c7b-4809-9b2c-3d4e5f6a7c01");
    private static readonly Guid Party = Guid.Parse("9b3f4e5d-6c7b-4809-9b2c-3d4e5f6a7c02");
    private static readonly Guid Account = Guid.Parse("9b3f4e5d-6c7b-4809-9b2c-3d4e5f6a7c03");
    private static readonly DateOnly AsOf = new(2026, 10, 31);

    [SqlServerFact]
    public async Task A_party_opening_proposed_before_the_closing_is_approved_by_another_manager_in_one_save_with_its_attempt_and_audit()
    {
        await using var run = await Run.StartAsync();

        // SINAN-CEVAP 7560779188: a party opening is no longer proposed; one proposed before the decision is seeded as the
        // row the propose path wrote, and its decision keeps the same rules.
        OpeningBalanceView proposed;
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            proposed = await ExistingPartyProposalAsync(run, specialist, "125000.40");
            Assert.Equal((OpeningBalanceStatus.Proposed, "1", "125000.40", PeriodVersion),
                (proposed.Status, proposed.Version, proposed.Amount, proposed.OpeningPeriodVersion));

            var own = await specialist.Openings.ApproveAsync(specialist.Context, Key("a-own"),
                new OpeningBalanceApproveRequest(proposed.Id, "1"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, own.Outcome);
        }

        await using (var manager = run.Open(CompanyA, Manager))
        {
            var approved = await manager.Openings.ApproveAsync(manager.Context, Key("a-1"),
                new OpeningBalanceApproveRequest(proposed.Id, "1"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, OpeningBalanceStatus.Approved, "2"),
                (approved.Outcome, approved.Resource!.Status, approved.Resource.Version));
        }

        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalances WHERE Id = @id", ("@id", proposed.Id)));
        Assert.Equal(Manager, await run.ScalarAsync<string>(
            "SELECT [DecidedBy] FROM finance.OpeningBalances WHERE Id = @id", ("@id", proposed.Id)));
        // The approval is one save: its attempt and its audit (the proposer's own refused decision records neither).
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceCommands WHERE OpeningBalanceId = @id", ("@id", proposed.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.OpeningBalance' AND EntityId = @id",
            ("@id", proposed.Id.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements WHERE OpeningBalanceId = @id AND Kind = 1",
            ("@id", proposed.Id)));
    }

    [SqlServerFact]
    public async Task The_database_refuses_a_proposers_own_decision_a_second_live_opening_and_a_zero_amount()
    {
        await using var run = await Run.StartAsync();
        OpeningBalanceView proposed;
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            proposed = await ExistingPartyProposalAsync(run, specialist, "10");
        }

        // The service's save guard is bypassed on purpose: the database checks are the authority.
        // CK_OpeningBalances_Decision: maker≠approver at person level.
        var own = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpeningBalances SET [Status] = 2, DecidedBy = ProposedBy, DecidedAtUtc = SYSDATETIMEOFFSET(), "
            + "Version = Version + 1 WHERE Id = @id", ("@id", proposed.Id)));
        Assert.Equal(CheckViolation, own.Number);

        // UX_OpeningBalances_Live: one proposed or approved opening per target and currency.
        var live = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.OpeningBalances (Id, CompanyId, TargetKind, TargetId, PartyId, CurrencyId, Direction, "
            + "AmountText, AsOfDate, [Status], OpeningPeriodVersion, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, "
            + "RejectionReason, Version, UpdatedAtUtc) SELECT NEWID(), CompanyId, TargetKind, TargetId, PartyId, CurrencyId, "
            + "Direction, AmountText, AsOfDate, 1, OpeningPeriodVersion, ProposedBy, ProposedAtUtc, NULL, NULL, NULL, 1, "
            + "UpdatedAtUtc FROM finance.OpeningBalances WHERE Id = @id", ("@id", proposed.Id)));
        Assert.Contains(live.Number, new[] { 2601, 2627 });

        var amount = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpeningBalances SET AmountText = '0.00' WHERE Id = @id", ("@id", proposed.Id)));
        Assert.Equal(CheckViolation, amount.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalances WHERE Id = @id", ("@id", proposed.Id)));
    }

    [SqlServerFact]
    public async Task The_list_names_each_listed_cash_target_once_and_another_company_sees_neither_rows_nor_names()
    {
        await using var run = await Run.StartAsync();
        var cash = Guid.Parse("9b3f4e5d-6c7b-4809-9b2c-3d4e5f6a7c11");
        var unlisted = Guid.Parse("9b3f4e5d-6c7b-4809-9b2c-3d4e5f6a7c12");
        foreach (var (id, name) in new[] { (cash, "SENTETIK merkez kasa"), (unlisted, "SENTETIK yedek kasa") })
            await run.ExecuteAsync("""
                INSERT INTO finance.CashAccounts (Id, CompanyId, CurrencyId, DisplayName, Status, Version, ProposedBy, ProposedAtUtc,
                    DecidedBy, DecidedAtUtc, UpdatedAtUtc)
                VALUES (@id, @company, @currency, @name, 2, 2, N'SENTETIK-kasa-hazirlayan', SYSDATETIMEOFFSET(),
                    N'SENTETIK-kasa-onaylayan', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
                """, ("@id", id), ("@company", CompanyA), ("@currency", Currency), ("@name", name));
        foreach (var amount in new[] { "10", "20" })
            await run.ExecuteAsync("""
                INSERT INTO finance.OpeningBalances (Id, CompanyId, TargetKind, TargetId, PartyId, CurrencyId, Direction, AmountText,
                    AsOfDate, Status, OpeningPeriodVersion, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, RejectionReason,
                    Version, UpdatedAtUtc)
                VALUES (NEWID(), @company, 1, @cash, NULL, @currency, NULL, @amount, '2026-10-31', 3, @period, N'SENTETIK-uzman',
                    SYSDATETIMEOFFSET(), N'SENTETIK-mudur', SYSDATETIMEOFFSET(), N'SENTETIK ret', 2, SYSDATETIMEOFFSET());
                """, ("@company", CompanyA), ("@cash", cash), ("@currency", Currency), ("@amount", amount), ("@period", PeriodVersion));
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            await ExistingPartyProposalAsync(run, specialist, "30");
            var page = (await specialist.Openings.ListAsync(specialist.Context, CancellationToken.None)).Resource!;
            Assert.Equal(3, page.Items.Count);
            // UX-04: one name per listed cash target (two rows, one entry); the unlisted cash account and the party target
            // carry none. Party names are added by the API host from Cari, not by the Finance service.
            Assert.Equal([(OpeningBalanceTargetKind.CashAccount, cash, "SENTETIK merkez kasa")],
                page.TargetDisplays.Select(display => (display.TargetKind, display.TargetId, display.DisplayName)));
            Assert.Empty(page.PartyDisplays);
        }

        await using var other = run.Open(CompanyB, Manager);
        var foreign = (await other.Openings.ListAsync(other.Context, CancellationToken.None)).Resource!;
        Assert.Equal((0, 0), (foreign.Items.Count, foreign.TargetDisplays.Count));
    }

    [SqlServerFact]
    public async Task Another_companys_opening_is_never_listed_or_decided()
    {
        await using var run = await Run.StartAsync();
        OpeningBalanceView proposed;
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            proposed = await ExistingPartyProposalAsync(run, specialist, "10");
        }

        await using (var other = run.Open(CompanyB, Manager))
        {
            var list = await other.Openings.ListAsync(other.Context, CancellationToken.None);
            Assert.Empty(list.Resource!.Items);
            var decided = await other.Openings.ApproveAsync(other.Context, Key("a-b"),
                new OpeningBalanceApproveRequest(proposed.Id, "1"), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, decided.Outcome);
            Assert.Equal("opening_balance_not_found", Assert.Single(decided.Issues).Code);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalances WHERE Id = @id", ("@id", proposed.Id)));
    }

    [SqlServerFact]
    public async Task The_opening_balance_migrations_Down_passes_on_an_empty_store_and_refuses_while_an_opening_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOpeningBalances().DownOperations[0]).Sql;

        await run.ExecuteAsync(guard);

        OpeningBalanceView proposed;
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            proposed = await ExistingPartyProposalAsync(run, specialist, "10");
        }

        // Forward fix: the rollback stops while an opening balance would be lost and deletes nothing.
        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(DownGuardNumber, error.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalances WHERE Id = @id", ("@id", proposed.Id)));
    }

    private static OpeningBalanceProposeRequest Request(string amount) =>
        new(OpeningBalanceTargetKind.PartyAccount, Account, Party, Currency, OpeningBalanceDirection.Debit, amount, AsOf);

    private static CommandMetadata Key(string key) => new CommandMetadata(key);

    /// <summary>
    /// SINAN-CEVAP 7560779188 (YOL-D52): a party opening is no longer proposed through the service. A party proposal made
    /// before the decision is seeded here as the row the propose path wrote for <see cref="Request"/> (Debit, the open
    /// period's version, the specialist as proposer), so its approval, rejection, reversal and checks keep their proof.
    /// </summary>
    private static async Task<Guid> SeedPartyProposalAsync(Run run, string amount, Guid? targetId = null)
    {
        var id = Guid.NewGuid();
        await run.ExecuteAsync("""
            INSERT INTO finance.OpeningBalances (Id, CompanyId, TargetKind, TargetId, PartyId, CurrencyId, Direction, AmountText,
                AsOfDate, Status, OpeningPeriodVersion, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, RejectionReason,
                Version, UpdatedAtUtc)
            VALUES (@id, @company, 3, @account, @party, @currency, 1, @amount, '2026-10-31', 1, @period, @specialist,
                SYSDATETIMEOFFSET(), NULL, NULL, NULL, 1, SYSDATETIMEOFFSET());
            """, ("@id", id), ("@company", CompanyA), ("@account", targetId ?? Account), ("@party", Party), ("@currency", Currency),
            ("@amount", amount), ("@period", PeriodVersion), ("@specialist", Specialist));
        return id;
    }

    private static async Task<OpeningBalanceView> ExistingPartyProposalAsync(Run run, Scope specialist, string amount)
    {
        var id = await SeedPartyProposalAsync(run, amount);
        var page = (await specialist.Openings.ListAsync(specialist.Context, CancellationToken.None)).Resource!;
        return Assert.Single(page.Items, item => item.Id == id);
    }

    [SqlServerFact]
    public async Task A_new_party_opening_proposal_is_refused_as_closed_and_writes_nothing_while_a_cash_proposal_is_one_save()
    {
        await using var run = await Run.StartAsync();
        var cash = Guid.Parse("9b3f4e5d-6c7b-4809-9b2c-3d4e5f6a7c21");
        await run.ExecuteAsync("""
            INSERT INTO finance.CashAccounts (Id, CompanyId, CurrencyId, DisplayName, Status, Version, ProposedBy, ProposedAtUtc,
                DecidedBy, DecidedAtUtc, UpdatedAtUtc)
            VALUES (@id, @company, @currency, N'SENTETIK açılış kasası', 2, 2, N'SENTETIK-kasa-hazirlayan', SYSDATETIMEOFFSET(),
                N'SENTETIK-kasa-onaylayan', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            """, ("@id", cash), ("@company", CompanyA), ("@currency", Currency));

        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            // SINAN-CEVAP 7560779188 (YOL-D52, P2-e): the single-amount party opening is closed for new proposals.
            var party = await specialist.Openings.ProposeAsync(specialist.Context, Key("p-party"), Request("10"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, false), (party.Outcome, party.IsReplay));
            Assert.Null(party.Resource);
            var issue = Assert.Single(party.Issues);
            Assert.Equal(("targetKind", "opening_balance_party_target_closed"), (issue.Field, issue.Code));

            // Not recorded: the same key is refused afresh, never replayed.
            var again = await specialist.Openings.ProposeAsync(specialist.Context, Key("p-party"), Request("10"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, false), (again.Outcome, again.IsReplay));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceCommands"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.OpeningBalance'"));

        // A cash opening is unchanged: one save with its row, its attempt and its audit.
        OpeningBalanceView proposed;
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            var result = await specialist.Openings.ProposeAsync(specialist.Context, Key("p-cash"),
                new OpeningBalanceProposeRequest(OpeningBalanceTargetKind.CashAccount, cash, null, Currency, null, "10", AsOf),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            proposed = result.Resource!;
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceCommands WHERE OpeningBalanceId = @id", ("@id", proposed.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.OpeningBalance' AND EntityId = @id",
            ("@id", proposed.Id.ToString("D"))));
    }

    [SqlServerFact]
    public async Task An_approved_opening_writes_one_movement_and_its_approved_reversal_writes_the_reverse_and_frees_the_slot()
    {
        await using var run = await Run.StartAsync();
        var opening = await ApprovedAsync(run);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements WHERE OpeningBalanceId = @id AND Kind = 1",
            ("@id", opening.Id)));

        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            var proposed = await specialist.Openings.ProposeReversalAsync(specialist.Context, Key("r-1"),
                new OpeningBalanceReversalProposeRequest(opening.Id, "2", "SENTETIK düzeltme"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, OpeningBalanceReversalStatus.Proposed),
                (proposed.Outcome, proposed.Resource!.Reversal!.Status));

            var own = await specialist.Openings.ApproveReversalAsync(specialist.Context, Key("ra-own"),
                new OpeningBalanceReversalApproveRequest(opening.Id, "1"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, own.Outcome);
        }

        await using (var manager = run.Open(CompanyA, Manager))
        {
            var approved = await manager.Openings.ApproveReversalAsync(manager.Context, Key("ra-1"),
                new OpeningBalanceReversalApproveRequest(opening.Id, "1"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, OpeningBalanceStatus.Reversed, OpeningBalanceReversalStatus.Approved),
                (approved.Outcome, approved.Resource!.Status, approved.Resource.Reversal!.Status));

            // FNS-D84: a replay of the same key answers the first result and writes nothing again.
            var replay = await manager.Openings.ApproveReversalAsync(manager.Context, Key("ra-1"),
                new OpeningBalanceReversalApproveRequest(opening.Id, "1"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, replay.Outcome);
        }

        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalances WHERE Id = @id", ("@id", opening.Id)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements WHERE OpeningBalanceId = @id", ("@id", opening.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements WHERE OpeningBalanceId = @id AND Kind = 2 "
            + "AND RecordedBy = @actor AND AmountText = (SELECT AmountText FROM finance.OpeningBalances WHERE Id = @id)",
            ("@id", opening.Id), ("@actor", Manager)));
        Assert.Equal(Manager, await run.ScalarAsync<string>(
            "SELECT [DecidedBy] FROM finance.OpeningBalanceReversals WHERE OpeningBalanceId = @id", ("@id", opening.Id)));

        // FNS-D85: the reversed opening no longer holds the live slot. SINAN-CEVAP 7560779188: a party correction is no
        // longer a new single-amount proposal (it is refused as closed and stores nothing; parties open with open items),
        // so the freed slot is proven by the database's live index accepting a new proposed row for the same target.
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            var corrected = await specialist.Openings.ProposeAsync(specialist.Context, Key("p-2"), Request("12"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, corrected.Outcome);
            var issue = Assert.Single(corrected.Issues);
            Assert.Equal(("targetKind", FinanceOpeningBalanceService.PartyTargetClosed), (issue.Field, issue.Code));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
        await SeedPartyProposalAsync(run, "12");
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
    }

    [SqlServerFact]
    public async Task The_database_refuses_a_second_movement_of_a_kind_a_second_live_reversal_and_a_proposers_own_reversal_decision()
    {
        await using var run = await Run.StartAsync();
        var opening = await ApprovedAsync(run);
        await using (var specialist = run.Open(CompanyA, Specialist))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await specialist.Openings.ProposeReversalAsync(specialist.Context,
                Key("r-1"), new OpeningBalanceReversalProposeRequest(opening.Id, "2", "SENTETIK düzeltme"),
                CancellationToken.None)).Outcome);
        }

        // The service's save guard is bypassed on purpose: the database checks are the authority.
        // UX_OpeningBalanceMovements_Kind: the opening movement is never written twice.
        var movement = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.OpeningBalanceMovements (Id, CompanyId, OpeningBalanceId, Kind, TargetKind, TargetId, "
            + "PartyId, CurrencyId, Direction, AmountText, OccurredOn, RecordedBy, RecordedAtUtc) SELECT NEWID(), CompanyId, "
            + "OpeningBalanceId, Kind, TargetKind, TargetId, PartyId, CurrencyId, Direction, AmountText, OccurredOn, "
            + "RecordedBy, RecordedAtUtc FROM finance.OpeningBalanceMovements WHERE OpeningBalanceId = @id",
            ("@id", opening.Id)));
        Assert.Contains(movement.Number, new[] { 2601, 2627 });

        // UX_OpeningBalanceReversals_Live: one proposed or approved reversal per opening.
        var live = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "INSERT INTO finance.OpeningBalanceReversals (Id, CompanyId, OpeningBalanceId, [Status], Reason, "
            + "OpeningPeriodVersion, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, RejectionReason, Version, "
            + "UpdatedAtUtc) SELECT NEWID(), CompanyId, OpeningBalanceId, 1, Reason, OpeningPeriodVersion, ProposedBy, "
            + "ProposedAtUtc, NULL, NULL, NULL, 1, UpdatedAtUtc FROM finance.OpeningBalanceReversals "
            + "WHERE OpeningBalanceId = @id", ("@id", opening.Id)));
        Assert.Contains(live.Number, new[] { 2601, 2627 });

        // CK_OpeningBalanceReversals_Decision: maker≠approver at person level.
        var own = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.OpeningBalanceReversals SET [Status] = 2, DecidedBy = ProposedBy, "
            + "DecidedAtUtc = SYSDATETIMEOFFSET(), Version = Version + 1 WHERE OpeningBalanceId = @id",
            ("@id", opening.Id)));
        Assert.Equal(CheckViolation, own.Number);

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceMovements"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalanceReversals WHERE OpeningBalanceId = @id", ("@id", opening.Id)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT [Status] FROM finance.OpeningBalances WHERE Id = @id", ("@id", opening.Id)));
    }

    [SqlServerFact]
    public async Task The_reversal_and_movement_migrations_Down_passes_without_movements_and_refuses_once_one_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOpeningBalanceReversalsAndMovements().DownOperations[0]).Sql;

        await run.ExecuteAsync(guard);
        await SeedPartyProposalAsync(run, "10");

        // A pending opening has no movement yet: this migration's tables hold nothing to lose.
        await run.ExecuteAsync(guard);

        var opening = await ApproveOnlyAsync(run);

        // Forward fix: the rollback stops while an opening movement would be lost and deletes nothing.
        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(ReversalDownGuardNumber, error.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements WHERE OpeningBalanceId = @id", ("@id", opening)));
    }

    private static async Task<OpeningBalanceView> ApprovedAsync(Run run)
    {
        await SeedPartyProposalAsync(run, "10");
        await ApproveOnlyAsync(run);
        await using var reader = run.Open(CompanyA, Specialist);
        var list = await reader.Openings.ListAsync(reader.Context, CancellationToken.None);
        var approved = Assert.Single(list.Resource!.Items);
        Assert.Equal((OpeningBalanceStatus.Approved, "2"), (approved.Status, approved.Version));
        return approved;
    }

    private static async Task<Guid> ApproveOnlyAsync(Run run)
    {
        var id = await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpeningBalances WHERE [Status] = 1");
        await using var manager = run.Open(CompanyA, Manager);
        var approved = await manager.Openings.ApproveAsync(manager.Context, Key("a-1"),
            new OpeningBalanceApproveRequest(id, "1"), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        return id;
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public string Correlation { get; } = $"fins9-{Guid.NewGuid():N}";

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString);
            var run = new Run(baseConnectionString, factory);
            // The host migrates and seeds Organization, Audit and the rest; Finance's own migrations run after it.
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            await using var context = new FinanceDbContext(Options(factory), companyContext);
            await context.Database.MigrateAsync();
            return run;
        }

        public Scope Open(Guid company, string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext))
                .Options;
            var dbContext = new FinanceDbContext(options, companyContext);
            var openings = new FinanceOpeningBalanceService(dbContext, companyContext, new FixedCurrentUser(actor, company),
                new SyntheticPermissions(), new SyntheticCandidates(), new SyntheticParty(), new SyntheticOpenPeriod(),
                collector,
                new FinanceOpeningBalanceEnvelopes(
                    new FinanceAuditEnvelope(ErpPermissions.FinanceOpeningBalancesPropose, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(ErpPermissions.FinanceOpeningBalancesApprove, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(dbContext, companyContext));
            return new Scope(dbContext, openings, new FinanceContext(company, actor, Correlation, null));
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        private static DbContextOptions<FinanceDbContext> Options(SqlServerRelationalApiFactory factory) =>
            new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .Options;
    }

    private sealed class Scope(FinanceDbContext dbContext, FinanceOpeningBalanceService openings, FinanceContext context)
        : IAsyncDisposable
    {
        public FinanceOpeningBalanceService Openings => openings;
        public FinanceContext Context => context;

        public ValueTask DisposeAsync() => dbContext.DisposeAsync();
    }

    /// <summary>SENTETIK: allows every Finance action. Not a grant; no opening balance grant exists.</summary>
    private sealed class SyntheticPermissions : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>SENTETIK: an open period. Not a Settings source; the registered default answers Unavailable.</summary>
    private sealed class SyntheticOpenPeriod : IFinanceOpeningPeriodReader
    {
        public Task<FinanceOpeningPeriodAnswer> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceOpeningPeriodAnswer(OpeningPeriodState.Open, PeriodVersion));
    }

    /// <summary>SENTETIK: one currency candidate. Not a Settings source.</summary>
    private sealed class SyntheticCandidates : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new MoneyCurrencyCandidateV1(Currency, "SENTETIK", "SENTETIK para")]);
    }

    /// <summary>SENTETIK: one active (party, company account) pair. Not a Counterparty source.</summary>
    private sealed class SyntheticParty : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == Account
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(Party, Account, context.CompanyId, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    private sealed class FixedCurrentUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
