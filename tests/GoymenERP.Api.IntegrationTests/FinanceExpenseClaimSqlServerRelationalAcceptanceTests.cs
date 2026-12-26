using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 expense claim on real SQL. Permissions, employees, receipts, cost centers and the money
/// profile are SENTETIK test inputs (no grant, no real person).
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly Guid OtherCompany = TestCompanyIds.CompanyB;
    // The claim and advance tests pay in TL: the Settings TRY identity (FNS-D258).
    private static readonly Guid Currency = GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid NoProfileCurrency = Guid.Parse("f3850000-0000-4000-8000-000000000002");
    /// <summary>FNS-D258: a second currency with its own money profile (a foreign-currency advance). SENTETIK.</summary>
    private static readonly Guid Dollar = Guid.Parse("f3850000-0000-4000-8000-000000000006");
    private static readonly Guid Item = Guid.Parse("f3850000-0000-4000-8000-000000000003");
    private static readonly Guid Line = Guid.Parse("f3850000-0000-4000-8000-000000000004");
    private static readonly Guid Department = Guid.Parse("f3850000-0000-4000-8000-000000000005");
    private static readonly Guid ClerkUser = Guid.Parse("f3850000-0000-4000-8000-000000000011");
    private static readonly Guid OtherUser = Guid.Parse("f3850000-0000-4000-8000-000000000012");
    private static readonly Guid FinanceUser = Guid.Parse("f3850000-0000-4000-8000-000000000013");
    private static readonly Guid Clerk = Guid.Parse("f3850000-0000-4000-8000-000000000021");
    private static readonly Guid Colleague = Guid.Parse("f3850000-0000-4000-8000-000000000022");
    private static readonly Guid Driver = Guid.Parse("f3850000-0000-4000-8000-000000000023");
    private static readonly string Own = FinanceExpenseClaimPermissionsV1.SubmitOwn;
    private static readonly string Manage = FinanceExpenseClaimPermissionsV1.Manage;
    private static readonly string Hash = new('a', 64);

    [SqlServerFact]
    public async Task Own_claim_is_saved_revised_submitted_replayed_and_withdrawn_once_and_survives_reopen()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddExpenseClaims().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard); // an empty store rolls back freely
        var claimId = Guid.NewGuid();
        await using (var scope = run.Open(ClerkUser, Own))
        {
            var created = await scope.Service.SaveDraftAsync(scope.Context, new("SENTETIK-claim-1"), Draft(claimId, null), default);
            Assert.Equal(CommandOutcome.Succeeded, created.Outcome);
            Assert.Equal(("1", "12.5", Clerk), (created.Resource!.Version, created.Resource.Total, created.Resource.EmployeeId));
            var stale = await scope.Service.SaveDraftAsync(scope.Context, new("SENTETIK-claim-stale"), Draft(claimId, null), default);
            Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
            var submitWithout = await scope.Service.SubmitAsync(scope.Context, new("SENTETIK-submit-0"), new(claimId, "1", "SENTETIK"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptRequired), (submitWithout.Outcome, submitWithout.Code));
            var revised = await scope.Service.SaveDraftAsync(scope.Context, new("SENTETIK-claim-2"),
                Draft(claimId, "1", receipt: true, amounts: ["12.50", "7.25"]), default);
            Assert.Equal(CommandOutcome.Succeeded, revised.Outcome);
            Assert.Equal(("2", "19.75", 2), (revised.Resource!.Version, revised.Resource.Total, revised.Resource.Lines.Count));
        }
        await using (var reopened = run.Open(ClerkUser, Own))
        {
            var submitted = await reopened.Service.SubmitAsync(reopened.Context, new("SENTETIK-submit"), new(claimId, "2", "SENTETIK gönder"), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Submitted), (submitted.Outcome, submitted.Resource!.Status));
            var replay = await reopened.Service.SubmitAsync(reopened.Context with { CorrelationId = "SENTETIK-retry" },
                new("SENTETIK-submit"), new(claimId, "2", "SENTETIK gönder"), default);
            Assert.True(replay.Replayed);
            Assert.Equal("SENTETIK-expense-claim", replay.OriginalCorrelationId);
            var edit = await reopened.Service.SaveDraftAsync(reopened.Context, new("SENTETIK-claim-3"), Draft(claimId, "3"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.StatusInvalid), (edit.Outcome, edit.Code));
            var noReason = await reopened.Service.WithdrawAsync(reopened.Context, new("SENTETIK-withdraw-0"), new(claimId, "3", " "), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid), (noReason.Outcome, noReason.Code));
            var withdrawn = await reopened.Service.WithdrawAsync(reopened.Context, new("SENTETIK-withdraw"), new(claimId, "3", "SENTETIK geri çek"), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Withdrawn, "4"),
                (withdrawn.Outcome, withdrawn.Resource!.Status, withdrawn.Resource.Version));
            var read = await reopened.Service.GetAsync(reopened.Context, claimId, default);
            Assert.Equal((ReadOutcome.Found, "19.75", 2), (read.Outcome, read.Value!.Total, read.Value.Lines.Count));
        }
        await using (var foreign = run.Open(ClerkUser, Own, OtherCompany))
        {
            Assert.Equal(ReadOutcome.NotFound, (await foreign.Service.GetAsync(foreign.Context, claimId, default)).Outcome);
            Assert.Empty(await foreign.Db.ExpenseClaims.ToListAsync());
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimLines"));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType = N'Finance.ExpenseClaim'"));
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            $"INSERT INTO finance.ExpenseClaimLines (CompanyId, ClaimId, Revision, [LineNo], ExpenseItemId, CostCenterId, SpentOn, AmountText, Description, ProfileId, ProfileVersion, ReceiptDocumentId) " +
            $"SELECT CompanyId, Id, 4, 1, '{Item}', '{Line}', '2026-12-01', '1', N'SENTETIK', N'p', N'1', NEWID() FROM finance.ExpenseClaims"))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.ExpenseClaims SET WithdrawReason = NULL"))).Number);
        Assert.Equal(52614, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
    }

    [SqlServerFact]
    public async Task Without_manage_only_the_own_employee_is_reachable_and_finance_enters_for_any_active_employee()
    {
        await using var run = await Run.StartAsync();
        var colleagueClaim = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            var missing = await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-f0"), Draft(Guid.NewGuid(), null), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.EmployeeInvalid), (missing.Outcome, missing.Code));
            var created = await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-f1"),
                Draft(colleagueClaim, null) with { EmployeeId = Colleague }, default);
            Assert.Equal((CommandOutcome.Succeeded, Colleague), (created.Outcome, created.Resource!.EmployeeId));
            Assert.Equal(OtherUser, await run.ScalarAsync<Guid>("SELECT EmployeeUserId FROM finance.ExpenseClaims"));
            var choices = await finance.Service.ChoicesAsync(finance.Context, default);
            Assert.Equal((ReadOutcome.Found, true, 3, 1), (choices.Outcome, choices.Value!.CanManage, choices.Value.Employees.Count, choices.Value.CostCenters.Count));
        }
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(ReadOutcome.NotFound, (await clerk.Service.GetAsync(clerk.Context, colleagueClaim, default)).Outcome);
            Assert.Empty((await clerk.Service.ListAsync(clerk.Context, default)).Value!.Claims);
            var named = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-c1"), Draft(Guid.NewGuid(), null) with { EmployeeId = Colleague }, default);
            Assert.Equal(CommandOutcome.Denied, named.Outcome);
            var foreignRevise = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-c2"), Draft(colleagueClaim, "1"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.NotFound), (foreignRevise.Outcome, foreignRevise.Code));
            var withdraw = await clerk.Service.WithdrawAsync(clerk.Context, new("SENTETIK-c3"), new(colleagueClaim, "1", "SENTETIK"), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.NotFound), (withdraw.Outcome, withdraw.Code));
            var choices = await clerk.Service.ChoicesAsync(clerk.Context, default);
            Assert.Equal((false, Clerk), (choices.Value!.CanManage, Assert.Single(choices.Value.Employees).Id));
        }
        await using (var stranger = run.Open(Guid.Parse("f3850000-0000-4000-8000-000000000019"), Own))
        {
            var noEmployee = await stranger.Service.SaveDraftAsync(stranger.Context, new("SENTETIK-s1"), Draft(Guid.NewGuid(), null), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.OwnEmployeeMissing), (noEmployee.Outcome, noEmployee.Code));
        }
        await using (var nobody = run.Open(ClerkUser))
        {
            Assert.Equal(ReadOutcome.Denied, (await nobody.Service.ListAsync(nobody.Context, default)).Outcome);
            Assert.Equal(CommandOutcome.Denied, (await nobody.Service.SaveDraftAsync(nobody.Context, new("SENTETIK-n1"), Draft(Guid.NewGuid(), null), default)).Outcome);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }

    [SqlServerFact]
    public async Task Department_cost_center_unknown_item_unauthored_profile_scale_and_foreign_receipt_are_refused_and_not_stored()
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Open(ClerkUser, Own);
        var cases = new (SaveFinanceExpenseClaimDraftV1 Request, string Code)[]
        {
            (Draft(Guid.NewGuid(), null, costCenter: Department), FinanceExpenseClaimCodesV1.CostCenterInvalid),
            (Draft(Guid.NewGuid(), null, item: Guid.NewGuid()), FinanceExpenseClaimCodesV1.ExpenseItemInvalid),
            (Draft(Guid.NewGuid(), null) with { CurrencyId = NoProfileCurrency }, FinanceExpenseClaimCodesV1.MoneyProfileUnavailable),
            (Draft(Guid.NewGuid(), null, amounts: ["1.125"]), FinanceExpenseClaimCodesV1.AmountScaleInvalid),
            (Draft(Guid.NewGuid(), null, receipt: true, receiptOutcome: ReadOutcome.NotFound), FinanceExpenseClaimCodesV1.ReceiptInvalid),
            (Draft(Guid.NewGuid(), null, amounts: ["1e3"]), FinanceExpenseClaimCodesV1.RequestInvalid),
            (Draft(Guid.NewGuid(), null, amounts: ["0"]), FinanceExpenseClaimCodesV1.RequestInvalid),
        };
        foreach (var (request, code) in cases)
        {
            run.ReceiptOutcome = request.Lines[0].Receipt?.Sha256 == new string('b', 64) ? ReadOutcome.NotFound : ReadOutcome.Found;
            var result = await scope.Service.SaveDraftAsync(scope.Context, new("SENTETIK-" + Guid.NewGuid().ToString("N")), request, default);
            Assert.Equal((CommandOutcome.ValidationFailed, code), (result.Outcome, result.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }

    [SqlServerFact]
    public async Task A_reused_key_with_another_body_or_by_another_actor_is_an_idempotency_conflict()
    {
        await using var run = await Run.StartAsync();
        var claimId = Guid.NewGuid();
        await using (var scope = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.Service.SaveDraftAsync(scope.Context, new("SENTETIK-key"), Draft(claimId, null), default)).Outcome);
            var other = await scope.Service.SaveDraftAsync(scope.Context, new("SENTETIK-key"), Draft(claimId, null, amounts: ["3"]), default);
            Assert.Equal(CommandOutcome.IdempotencyConflict, other.Outcome);
        }
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            var foreignActor = await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-key"), Draft(claimId, null), default);
            Assert.Equal(CommandOutcome.IdempotencyConflict, foreignActor.Outcome);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }

    [SqlServerFact]
    public async Task A_receipt_content_backs_one_claim_line_only_even_re_uploaded_under_another_document()
    {
        await using var run = await Run.StartAsync();
        var first = Guid.NewGuid();
        SaveFinanceExpenseClaimDraftV1 With(Guid claimId, string? expected, params string[] hashes) =>
            Draft(claimId, expected) with
            {
                Lines = hashes.Select(hash => new FinanceExpenseClaimLineInputV1(Item, Line, new DateOnly(2026, 12, 1), "1",
                    "SENTETIK satır", new FinanceExpenseClaimReceiptV1(Guid.NewGuid(), 1, hash))).ToArray(),
            };
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-r1"), With(first, null, Hash), default)).Outcome);
            // The same claim keeps its receipt across a revision (lower-case hash, another document id: same content).
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-r2"), With(first, "1", Hash.ToLowerInvariant()), default)).Outcome);
            var twice = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-r3"), With(Guid.NewGuid(), null, Fresh(), Hash), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptReused), (twice.Outcome, twice.Code));
            var sameLine = Fresh();
            var inOneClaim = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-r4"), With(Guid.NewGuid(), null, sameLine, sameLine), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptReused), (inOneClaim.Outcome, inOneClaim.Code));
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.WithdrawAsync(clerk.Context, new("SENTETIK-r5"), new(first, "2", "SENTETIK"), default)).Outcome);
        }
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            // A withdrawn claim keeps its receipt: another claim (another employee too) cannot use the content again.
            var reused = await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-r6"), With(Guid.NewGuid(), null, Hash) with { EmployeeId = Colleague }, default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.ReceiptReused), (reused.Outcome, reused.Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }

    [SqlServerFact]
    public async Task Losing_manage_after_the_first_measurement_refuses_the_save_and_the_read_and_stores_nothing()
    {
        await using var run = await Run.StartAsync();
        var colleagueClaim = Guid.NewGuid();
        await using (var finance = run.Open(FinanceUser, Manage))
            Assert.Equal(CommandOutcome.Succeeded, (await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-m1"),
                Draft(colleagueClaim, null) with { EmployeeId = Colleague }, default)).Outcome);
        // Two checks (own, manage) answer with both names; from the late fence on only SubmitOwn is left.
        await using (var revoked = run.Open(ClerkUser, [Own, Manage], [Own], 2))
        {
            var save = await revoked.Service.SaveDraftAsync(revoked.Context, new("SENTETIK-m2"), Draft(Guid.NewGuid(), null) with { EmployeeId = Colleague }, default);
            Assert.Equal(CommandOutcome.Denied, save.Outcome);
        }
        await using (var revoked = run.Open(ClerkUser, [Own, Manage], [Own], 2))
            Assert.Equal(ReadOutcome.Denied, (await revoked.Service.GetAsync(revoked.Context, colleagueClaim, default)).Outcome);
        await using (var revoked = run.Open(ClerkUser, [Own, Manage], [Own], 2))
            Assert.Equal(ReadOutcome.Denied, (await revoked.Service.ListAsync(revoked.Context, default)).Outcome);
        await using (var revoked = run.Open(ClerkUser, [Own, Manage], [Own], 2))
            Assert.Equal(CommandOutcome.Denied, (await revoked.Service.WithdrawAsync(revoked.Context, new("SENTETIK-m3"), new(colleagueClaim, "1", "SENTETIK"), default)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }

    [SqlServerFact]
    public async Task Stale_submit_and_withdraw_and_an_overflowing_total_are_refused_and_not_stored()
    {
        await using var run = await Run.StartAsync();
        var claimId = Guid.NewGuid();
        await using var clerk = run.Open(ClerkUser, Own);
        Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-s1"), Draft(claimId, null, receipt: true), default)).Outcome);
        Assert.Equal(CommandOutcome.VersionConflict, (await clerk.Service.SubmitAsync(clerk.Context, new("SENTETIK-s2"), new(claimId, "2", "SENTETIK"), default)).Outcome);
        Assert.Equal(CommandOutcome.VersionConflict, (await clerk.Service.WithdrawAsync(clerk.Context, new("SENTETIK-s3"), new(claimId, "2", "SENTETIK"), default)).Outcome);
        var huge = "50000000000000000000000000000";
        var overflow = await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-s4"), Draft(Guid.NewGuid(), null, amounts: [huge, huge]), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid), (overflow.Outcome, overflow.Code));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaims"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands"));
    }

    private static SaveFinanceExpenseClaimDraftV1 Draft(Guid claimId, string? expected, Guid? costCenter = null, Guid? item = null,
        bool receipt = false, string[]? amounts = null, ReadOutcome receiptOutcome = ReadOutcome.Found) =>
        new(claimId, expected, null, Currency, "SENTETIK masraf", (amounts ?? ["12.5"]).Select(amount =>
            new FinanceExpenseClaimLineInputV1(item ?? Item, costCenter ?? Line, new DateOnly(2026, 12, 1), amount, "SENTETIK satır",
                receipt ? new FinanceExpenseClaimReceiptV1(Guid.NewGuid(), 1, receiptOutcome == ReadOutcome.Found ? Fresh() : new string('b', 64)) : null))
            .ToArray());

    /// <summary>A receipt hash never used before (one receipt content backs at most one claim line in the company).</summary>
    private static string Fresh() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()));

    private sealed class Run(string baseConnection, SqlServerRelationalApiFactory factory) : IAsyncDisposable
    {
        public ReadOutcome ReceiptOutcome { get; set; } = ReadOutcome.Found;

        public static async Task<Run> StartAsync()
        {
            var connection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(connection);
            var run = new Run(connection, factory);
            using var client = factory.CreateClient(); using var health = await client.GetAsync("/health/live"); health.EnsureSuccessStatusCode();
            await using var scope = run.Open(ClerkUser); await scope.Db.Database.MigrateAsync(); return run;
        }

        /// <summary>The Settings approval matrix answer the decision reads (default: not configured, one step).</summary>
        public SettingsFinanceApprovalPolicyReadV1 Matrix { get; set; } = NotConfigured;
        public List<DateOnly> AskedDays { get; } = [];
        /// <summary>The server clock the service reads (null: the system clock).</summary>
        public DateTimeOffset? Now { get; set; }
        /// <summary>YOL-D259: the approved opening cut-off the guard and the claim service read (default: long before every record).</summary>
        public DateOnly Cutoff { get; set; } = SyntheticFinanceOpeningCutoffDate.DefaultCutoff;
        /// <summary>False: the claim service has no cut-off port, so only the guard judges a line.</summary>
        public bool ServiceReadsCutoff { get; set; } = true;
        /// <summary>The Organization user link of the SENTETIK driver employee now (null: not linked).</summary>
        public Guid? DriverUser { get; set; }
        /// <summary>False: the Organization owner cannot answer an employee read.</summary>
        public bool EmployeesAnswer { get; set; } = true;
        /// <summary>İP-15 3b-2: the Settings employee advance policy answer (default: nothing recorded).</summary>
        /// <summary>İP-15 3b-2 c: false — no document number series is defined (the record fails closed).</summary>
        public bool SeriesDefined { get; set; } = true;
        public int NumbersReserved;
        /// <summary>S49: the Settings cost center owner cannot answer (the event lines then carry no department).</summary>
        public bool CostCentersDown { get; set; }
        /// <summary>inceleme: the day whose period is closed (null: every period is open); the days asked are kept.</summary>
        public DateOnly? ClosedDay { get; set; }
        public List<DateOnly> PeriodDays { get; } = [];

        public SettingsEmployeeAdvancePolicyReadV1 AdvancePolicy { get; set; } =
            new(SettingsEmployeeAdvancePolicyOutcomeV1.Missing, null, null, null, 0);

        public Scope Open(Guid actor, string? permission = null, Guid? companyId = null) =>
            Open(actor, permission is null ? [] : [permission], ["SENTETIK"], null, 0, companyId);

        public Scope Open(Guid actor, string[] granted, string[] roles, Guid? companyId = null) =>
            Open(actor, granted, roles, null, 0, companyId);

        /// <summary><paramref name="afterRoles"/>: the roles the grant carries once <paramref name="afterChecks"/> checks were answered.</summary>
        public Scope OpenWithRolesLater(Guid actor, string[] granted, string[] roles, string[] afterRoles, int afterChecks) =>
            Open(actor, granted, roles, null, afterChecks, null, afterRoles);

        /// <summary><paramref name="after"/>: the names still granted once <paramref name="afterChecks"/> checks were answered.</summary>
        public Scope Open(Guid actor, string[] granted, string[]? after, int afterChecks, Guid? companyId = null) =>
            Open(actor, granted, ["SENTETIK"], after, afterChecks, companyId);

        private Scope Open(Guid actor, string[] granted, string[] roles, string[]? after, int afterChecks, Guid? companyId,
            string[]? afterRoles = null)
        {
            var company = new CompanyContext(); company.Set(companyId ?? Company);
            var collector = new AuditEventCollector(); var user = new User(actor.ToString("D"), company.CompanyId);
            var options = new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(SyntheticFinanceOpeningCutoffGuard.On(company, Cutoff), new AuditSaveChangesInterceptor(collector, company)).Options;
            var db = new FinanceDbContext(options, company);
            var authority = new Authority(granted, roles, after, afterChecks, afterRoles);
            var permissions = new FinancePermissionPort(authority, company, user);
            var context = new FinanceContext(company.CompanyId, user.UserId, "SENTETIK-expense-claim", null);
            var service = new FinanceExpenseClaimServiceV1(db, company, user, permissions, new Employees(this), new Receipts(this),
                new Catalog(), new CostCenters(), new Profiles(company.CompanyId), new Policies(this), new CurrencyList(), collector,
                Correlation(), new RunClock(this),
                openingCutoff: ServiceReadsCutoff ? SyntheticFinanceOpeningCutoffDate.Found(Cutoff) : null);
            var advances = new FinanceEmployeeAdvanceServiceV1(db, company, user, permissions, new Employees(this), new CurrencyList(),
                new AdvancePolicies(this), new Profiles(company.CompanyId), new InternalLedgerTreasuryBalanceGuard(db, company), new OpenPeriod(this),
                collector, Correlation(), new RunClock(this), null, new Numbers(this), new CostCenters(this),
                new FinanceBankTransactionEvidenceIssuerV1(db));
            // FNS-D258: the same scope's bank number service (S02), for an advance paid from or refunded into a bank account.
            var confirmations = new FinanceBankConfirmationServiceV1(db, company, user, permissions, collector, Correlation(), new RunClock(this));
            return new(db, context, service,
                new FinanceExpenseClaimWorkInboxSourceV1(db, new FinanceWorkInboxFence(company, user, authority), new Employees(this),
                    new Policies(this), authority), advances, confirmations);
        }

        public async Task<T> ScalarAsync<T>(string sql)
        { await using var connection = new SqlConnection(factory.DatabaseConnectionString); await connection.OpenAsync();
          await using var command = new SqlCommand(sql, connection); return (T)(await command.ExecuteScalarAsync())!; }

        public async Task ExecuteAsync(string sql)
        { await using var connection = new SqlConnection(factory.DatabaseConnectionString); await connection.OpenAsync();
          await using var command = new SqlCommand(sql, connection); await command.ExecuteNonQueryAsync(); }

        public async ValueTask DisposeAsync()
        {
            await factory.DisposeAsync(); SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnection); await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL BEGIN ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{factory.DatabaseName}]; END;";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static CorrelationContext Correlation()
    {
        var correlation = new CorrelationContext();
        correlation.Set("SENTETIK-expense-claim", null, "Web", null, null);
        return correlation;
    }

    private sealed record Scope(FinanceDbContext Db, FinanceContext Context, FinanceExpenseClaimServiceV1 Service,
        FinanceExpenseClaimWorkInboxSourceV1 Inbox, FinanceEmployeeAdvanceServiceV1 Advances,
        FinanceBankConfirmationServiceV1 Confirmations) : IAsyncDisposable
    { public ValueTask DisposeAsync() => Db.DisposeAsync(); }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true; public string UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid value) => value == company;
    }

    private static readonly SettingsFinanceApprovalPolicyReadV1 NotConfigured =
        new(SettingsFinancePolicyReadOutcomeV1.Unavailable, null, [], SettingsFinancePolicyCodesV1.NotConfigured);

    private sealed class RunClock(Run run) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => run.Now ?? System.GetUtcNow();
    }

    private sealed class Policies(Run run) : ISettingsFinanceApprovalPolicyProviderV1
    {
        public Task<SettingsFinanceApprovalPolicyReadV1> GetAsync(Guid companyId, string operationPermission, Guid currencyId,
            DateOnly businessDate, CancellationToken token = default)
        {
            Assert.Equal((FinanceExpenseClaimPermissionsV1.Approve, Currency), (operationPermission, currencyId));
            run.AskedDays.Add(businessDate);
            return Task.FromResult(run.Matrix);
        }
    }

    private sealed class OpenPeriod(Run run) : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn, DateTimeOffset recordedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (run.PeriodDays) run.PeriodDays.Add(occurredOn);
            return Task.FromResult(occurredOn == run.ClosedDay
                ? new RecordPeriodAnswer(RecordPeriodOutcome.NotOpen, RecordPeriodAnswer.PeriodNotOpenCode)
                : new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
        }
    }

    /// <summary>The SENTETIK cash series of the Settings owner: one number per movement, or "format missing" when undefined.</summary>
    private sealed class Numbers(Run run) : IFinanceDocumentNumberReservationV1
    {
        public Task<SettingsDocumentNumberReservationV1> ReserveAsync(FinanceContext context, CommandMetadata metadata,
            FinanceAuditEnvelope envelope, SettingsFinanceDocumentPurposeV1 purpose, Guid sourceId, DateOnly businessDate,
            CancellationToken cancellationToken)
        {
            if (!run.SeriesDefined) throw new SettingsPrerequisiteException(SettingsDocumentNumberSeriesProblemCodesV1.FormatMissing);
            var sequence = Interlocked.Increment(ref run.NumbersReserved);
            var series = purpose switch
            {
                SettingsFinanceDocumentPurposeV1.EmployeeAdvanceCashRefundRecord => SettingsDocumentSeriesV1.FinanceCashReceipt,
                // FNS-D258: a bank advance takes the bank voucher / receipt series.
                SettingsFinanceDocumentPurposeV1.EmployeeAdvanceBankPaymentRecord => SettingsDocumentSeriesV1.FinanceVoucher,
                SettingsFinanceDocumentPurposeV1.EmployeeAdvanceBankRefundRecord => SettingsDocumentSeriesV1.FinanceReceipt,
                _ => SettingsDocumentSeriesV1.FinanceCashVoucher,
            };
            return Task.FromResult(new SettingsDocumentNumberReservationV1(context.CompanyId, series, sourceId, businessDate,
                $"SNT-{sequence:D6}", "1", sequence, false));
        }
    }

    private sealed class AdvancePolicies(Run run) : ISettingsEmployeeAdvancePolicyProviderV1
    {
        public Task<SettingsEmployeeAdvancePolicyReadV1> GetEmployeeAdvancePolicyAsync(Guid companyId, CancellationToken token = default) =>
            Task.FromResult(companyId == Company ? run.AdvancePolicy : new SettingsEmployeeAdvancePolicyReadV1(
                SettingsEmployeeAdvancePolicyOutcomeV1.Missing, null, null, null, 0));
    }

    private sealed class Authority(string[] granted, string[] roles, string[]? after, int afterChecks, string[]? afterRoles = null)
        : IErpAuthorityRevalidationService
    {
        private int checks;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            var late = (after is not null || afterRoles is not null) && checks++ >= afterChecks;
            var names = late && after is not null ? after : granted;
            var held = late && afterRoles is not null ? afterRoles : roles;
            return Task.FromResult(names.Contains(permission)
                ? new PermissionScope(true, true, new HashSet<string>(held), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
        }
    }

    private sealed class Employees(Run run) : IFinanceExpenseClaimEmployeePortV1
    {
        private FinanceExpenseClaimEmployeeV1[] All =>
        [
            new(Clerk, "SENTETIK-1", "SENTETIK Çalışan", ClerkUser, true), new(Colleague, "SENTETIK-2", "SENTETIK İkinci", OtherUser, true),
            new(Driver, "SENTETIK-3", "SENTETIK Şoför", run.DriverUser, true),
        ];

        public Task<FinanceExpenseClaimEmployeeAnswerV1> GetAsync(Guid companyId, Guid employeeId, CancellationToken token) =>
            Task.FromResult(!run.EmployeesAnswer ? new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.Unavailable, null)
                : companyId == Company && All.SingleOrDefault(x => x.Id == employeeId) is { } found
                ? new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.Found, found)
                : new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.NotFound, null));

        public Task<FinanceExpenseClaimEmployeeAnswerV1> FindByUserAsync(Guid companyId, Guid userId, CancellationToken token) =>
            Task.FromResult(companyId == Company && All.SingleOrDefault(x => x.UserId == userId) is { } found
                ? new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.Found, found)
                : new FinanceExpenseClaimEmployeeAnswerV1(FinanceExpenseClaimEmployeeOutcomeV1.NotFound, null));

        public Task<IReadOnlyList<FinanceExpenseClaimEmployeeV1>?> ListActiveAsync(Guid companyId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<FinanceExpenseClaimEmployeeV1>?>(companyId == Company ? All : []);
    }

    private sealed class CurrencyList : IFinanceExpenseClaimCurrencyPortV1
    {
        public IReadOnlyList<FinanceExpenseClaimChoiceV1> Currencies { get; } = [new(Currency, "TRY", "SENTETIK"), new(Dollar, "USD", "SENTETIK")];
    }

    private sealed class Receipts(Run run) : IFinanceExpenseClaimReceiptPortV1
    {
        public Task<ReadOutcome> CheckAsync(FinanceContext context, Guid claimId, FinanceExpenseClaimReceiptV1 receipt, CancellationToken token) =>
            Task.FromResult(run.ReceiptOutcome);
    }

    private sealed class Catalog : IFinanceExpenseItemCatalog
    {
        public IReadOnlyList<ExpenseItemView> Items { get; } = [new(Item, "SENTETIK-ITEM")];

        public Task<ReadResult<ExpenseItemCatalogView>> ReadAsync(FinanceContext context, CancellationToken token) =>
            Task.FromResult(new ReadResult<ExpenseItemCatalogView>(ReadOutcome.Found, new(context.CompanyId, Items)));
    }

    private sealed class CostCenters(Run? run = null) : ISettingsCostCenterReaderV1
    {
        private static readonly SettingsCostCenterV1 LineCenter = new(Line, SettingsCostCenterLevelV1.Line, Department, "L1", "SENTETIK hat",
            true, 1, SettingsCostCenterDepartmentKindV1.Production);

        public Task<SettingsCostCenterLookupV1> GetAsync(Guid companyId, Guid costCenterId, CancellationToken token = default) =>
            run?.CostCentersDown == true ? Task.FromResult(new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.Unavailable, null))
            : Task.FromResult(costCenterId == Line ? new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.Found, LineCenter)
                : costCenterId == Department ? new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.Found,
                    new(Department, SettingsCostCenterLevelV1.Department, null, "D1", "SENTETIK bölüm", true, 1, SettingsCostCenterDepartmentKindV1.Production))
                : new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.NotFound, null));

        public Task<IReadOnlyList<SettingsCostCenterV1>?> ListActiveLinesAsync(Guid companyId, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<SettingsCostCenterV1>?>([LineCenter]);

        public Task<IReadOnlyList<SettingsCostCenterV1>?> ListDepartmentsAsync(Guid companyId, CancellationToken token = default) =>
            throw new NotSupportedException("The expense claim never lists departments.");
    }

    private sealed class Profiles(Guid company) : ISettingsPrerequisiteProvider
    {
        private static readonly Guid ProfileId = Guid.Parse("f3850000-0000-4000-8000-000000000031");

        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn, CancellationToken token = default) =>
            (currencyId == Currency || currencyId == Dollar) && operation == FinanceExpenseClaimMoneyV1.Operation
                ? Task.FromResult(new MoneyProfileV1(company, currencyId, currencyId == Dollar ? "USD" : "TRY", operation, new(ProfileId, 1), 2, true,
                    new(2026, 1, 1), null))
                : throw new SettingsPrerequisiteException("settings_provider_unavailable");

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken token = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn, CancellationToken token = default) => throw new NotSupportedException();
    }
}
