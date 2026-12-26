using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

// Reuse the native ExpensePaymentServiceTests Run and policy ports. InMemory cases do not prove a SQL transaction.
public sealed partial class ExpensePaymentServiceTests
{
    [Fact]
    public async Task Finance_module_resolves_the_actual_settings_catalog_without_a_synchronous_or_seeded_fallback()
    {
        var services = new ServiceCollection(); var reader = CatalogWith(Guid.NewGuid());
        services.AddSingleton<ICompanyContext>(new CatalogCompany()); services.AddSingleton<ICurrentUser>(new CatalogUser());
        services.AddSingleton<ISettingsReferenceListReaderV1>(reader); services.AddFinanceServices();
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        var catalog = Assert.IsType<SettingsFinanceExpenseItemCatalog>(scope.ServiceProvider.GetRequiredService<IFinanceExpenseItemCatalog>());
        var answer = await catalog.ReadAsync(CatalogContext(), default);
        Assert.Equal(ReadOutcome.Found, answer.Outcome); Assert.Equal("SENTETIK masraf", Assert.Single(answer.Resource!.Items).DisplayName);
        Assert.Equal(1, reader.Calls); Assert.Throws<InvalidOperationException>(() => catalog.Items);
    }

    [Fact]
    public async Task Settings_expense_catalog_is_empty_without_seed_and_returns_only_latest_active_actual_codes_and_names()
    {
        var company = new CatalogCompany(); var user = new CatalogUser(); var reader = new CatalogReader();
        IFinanceExpenseItemCatalog catalog = new SettingsFinanceExpenseItemCatalog(company, user, reader);
        var context = CatalogContext(); var empty = await catalog.ReadAsync(context, default);
        Assert.Equal(ReadOutcome.Found, empty.Outcome); Assert.Empty(empty.Resource!.Items);
        var id = Guid.NewGuid(); var inactive = Guid.NewGuid();
        reader.Snapshot = new(Company, SettingsReferenceListKindV1.ExpenseType, true,
            [new(id, "NAKLIYE_1.A", "SENTETIK taşıma masrafı", true, long.MaxValue), new(inactive, "PASIF", "SENTETIK pasif", false, 2)]);
        var first = Assert.Single((await catalog.ReadAsync(context, default)).Resource!.Items);
        Assert.Equal((id, "NAKLIYE_1.A", "SENTETIK taşıma masrafı"), (first.Id, first.Code, first.DisplayName));
        reader.Snapshot = reader.Snapshot with { Entries = [new(id, "NAKLIYE_1.A", "SENTETIK güncel ad", true, long.MaxValue)] };
        Assert.Equal("SENTETIK güncel ad", Assert.Single((await catalog.ReadAsync(context, default)).Resource!.Items).DisplayName);
        Assert.All(reader.Kinds, kind => Assert.Equal(SettingsReferenceListKindV1.ExpenseType, kind));
        Assert.Throws<InvalidOperationException>(() => catalog.Items);
    }

    [Fact]
    public async Task The_settings_marked_card_statement_payment_expense_type_is_flagged_and_no_other()
    {
        var marked = new SettingsReferenceListEntryV1(Guid.NewGuid(), "KART_EKSTRE", "SENTETIK kart ekstresi ödemesi", true, 1)
        {
            Purpose = SettingsReferenceListPurposesV1.CardStatementPayment,
        };
        var plain = new SettingsReferenceListEntryV1(Guid.NewGuid(), "KIRA", "SENTETIK kira", true, 1);
        var reader = new CatalogReader { Snapshot = new(Company, SettingsReferenceListKindV1.ExpenseType, true, [marked, plain]) };
        var items = (await new SettingsFinanceExpenseItemCatalog(new CatalogCompany(), new CatalogUser(), reader)
            .ReadAsync(CatalogContext(), default)).Resource!.Items;
        Assert.True(Assert.Single(items, x => x.Id == marked.Id).IsCardStatementPayment);
        Assert.False(Assert.Single(items, x => x.Id == plain.Id).IsCardStatementPayment);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("kind")]
    [InlineData("disabled")]
    [InlineData("null-answer")]
    [InlineData("null-entries")]
    [InlineData("empty-id")]
    [InlineData("version")]
    [InlineData("code")]
    [InlineData("name")]
    [InlineData("duplicate-id")]
    [InlineData("duplicate-code")]
    [InlineData("unknown-purpose")]
    [InlineData("two-statement-items")]
    public async Task Settings_expense_catalog_malformed_owner_answer_is_unavailable_without_a_general_expense_fallback(string fault)
    {
        var row = new SettingsReferenceListEntryV1(Guid.NewGuid(), "TYPE_1", "SENTETIK kayıt", true, 1);
        var reader = new CatalogReader { Snapshot = new(Company, SettingsReferenceListKindV1.ExpenseType, true, [row]) };
        reader.Snapshot = fault switch
        {
            "company" => reader.Snapshot with { CompanyId = Guid.NewGuid() },
            "kind" => reader.Snapshot with { Kind = SettingsReferenceListKindV1.ServiceType },
            "disabled" => reader.Snapshot with { Enabled = false },
            "null-answer" => null!,
            "null-entries" => reader.Snapshot with { Entries = null! },
            "empty-id" => reader.Snapshot with { Entries = [row with { Id = Guid.Empty }] },
            "version" => reader.Snapshot with { Entries = [row with { Version = 0 }] },
            "code" => reader.Snapshot with { Entries = [row with { Code = "lowercase" }] },
            "name" => reader.Snapshot with { Entries = [row with { Name = "bad\nname" }] },
            "duplicate-id" => reader.Snapshot with { Entries = [row, row with { Code = "SECOND" }] },
            "duplicate-code" => reader.Snapshot with { Entries = [row, row with { Id = Guid.NewGuid() }] },
            "unknown-purpose" => reader.Snapshot with { Entries = [row with { Purpose = "Other" }] },
            "two-statement-items" => reader.Snapshot with { Entries = [row with { Purpose = SettingsReferenceListPurposesV1.CardStatementPayment },
                row with { Id = Guid.NewGuid(), Code = "SECOND", Purpose = SettingsReferenceListPurposesV1.CardStatementPayment }] },
            _ => throw new InvalidOperationException()
        };
        var answer = await new SettingsFinanceExpenseItemCatalog(new CatalogCompany(), new CatalogUser(), reader).ReadAsync(CatalogContext(), default);
        Assert.Equal(ReadOutcome.Unavailable, answer.Outcome); Assert.Null(answer.Resource); Assert.Equal(1, reader.Calls);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("actor")]
    [InlineData("membership")]
    [InlineData("cancellation")]
    public async Task Settings_expense_catalog_completed_owner_callback_cannot_release_facts_after_scope_or_token_changes(string fault)
    {
        var company = new CatalogCompany(); var user = new CatalogUser(); using var token = new CancellationTokenSource();
        var reader = new CatalogReader(); reader.OnList = (_, _) =>
        {
            if (fault == "company") company.Set(Guid.NewGuid()); if (fault == "actor") user.Actor = "another";
            if (fault == "membership") user.Member = false; if (fault == "cancellation") token.Cancel();
            return Task.FromResult(new SettingsReferenceListV1(Company, SettingsReferenceListKindV1.ExpenseType, true,
                [new(Guid.NewGuid(), "PRIVATE", "SENTETIK özel ad", true, 1)]));
        };
        var catalog = new SettingsFinanceExpenseItemCatalog(company, user, reader);
        if (fault == "cancellation") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => catalog.ReadAsync(CatalogContext(), token.Token));
        else { var answer = await catalog.ReadAsync(CatalogContext(), token.Token); Assert.Equal(ReadOutcome.Denied, answer.Outcome); Assert.Null(answer.Resource); }
        Assert.Equal(1, reader.Calls);
    }

    [Fact]
    public async Task Missing_settings_owner_and_unresolved_or_cancelled_entry_fail_closed_before_owner_IO()
    {
        var company = new CatalogCompany(); var user = new CatalogUser(); var reader = new CatalogReader();
        Assert.Equal(ReadOutcome.Unavailable, (await new SettingsFinanceExpenseItemCatalog(company, user).ReadAsync(CatalogContext(), default)).Outcome);
        company.Set(Guid.Empty);
        Assert.Equal(ReadOutcome.Denied, (await new SettingsFinanceExpenseItemCatalog(company, user, reader).ReadAsync(CatalogContext(), default)).Outcome);
        using var token = new CancellationTokenSource(); token.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SettingsFinanceExpenseItemCatalog(company, user, reader).ReadAsync(CatalogContext(), token.Token));
        Assert.Equal(0, reader.Calls);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("provider-null")]
    [InlineData("provider-throws")]
    [InlineData("authority")]
    [InlineData("cancellation")]
    public async Task Expense_draft_final_catalog_recheck_refuses_before_staging_row_command_or_audit(string fault)
    {
        await using var run = await Run.StartAsync(); var id = Guid.NewGuid(); var reader = CatalogWith(id);
        await using var scope = OpenCatalogExpense(run, reader); using var token = new CancellationTokenSource();
        reader.OnList = (call, _) =>
        {
            if (call != 2) return Task.FromResult(reader.Snapshot);
            if (fault == "inactive") return Task.FromResult(reader.Snapshot with { Entries = [reader.Snapshot.Entries[0] with { Active = false, Version = 2 }] });
            if (fault == "provider-null") return Task.FromResult<SettingsReferenceListV1>(null!);
            if (fault == "provider-throws") throw new InvalidOperationException("SENTETIK provider unavailable");
            if (fault == "authority") scope.Permission.Allowed = false;
            if (fault == "cancellation") token.Cancel();
            return Task.FromResult(reader.Snapshot);
        };
        if (fault == "cancellation") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.DraftSaveAsync(scope.Context, Key("catalog-final"), Draft(expenseItemId: id), token.Token));
        else
        {
            var answer = await scope.Service.DraftSaveAsync(scope.Context, Key("catalog-final"), Draft(expenseItemId: id), default);
            Assert.Equal(fault == "inactive" ? CommandOutcome.ValidationFailed : fault == "authority" ? CommandOutcome.Denied : CommandOutcome.Unavailable, answer.Outcome);
            if (fault == "inactive") Assert.Contains(answer.Issues, x => x.Code == "expense_item_unknown");
        }
        Assert.Equal(2, reader.Calls); Assert.False(scope.Database.ChangeTracker.HasChanges()); Assert.Empty(scope.Audits.Events);
        Assert.Empty(await scope.Database.ExpensePayments.ToArrayAsync()); Assert.Empty(await scope.Database.ExpensePaymentCommands.ToArrayAsync());
        Assert.All(scope.Permission.Actions, action => Assert.Equal(FinanceAction.SaveExpensePaymentDraft, action));
    }

    [Fact]
    public async Task Native_catalog_snapshot_survives_later_external_list_mutation_and_completed_final_authority_cancellation()
    {
        await using var run = await Run.StartAsync(); var id = Guid.NewGuid();
        var entries = new List<SettingsReferenceListEntryV1> { new(id, "TYPE_A", "SENTETIK doğrulanan ad", true, 1) };
        var reader = new CatalogReader { Snapshot = new(Company, SettingsReferenceListKindV1.ExpenseType, true, entries) };
        await using var scope = OpenCatalogExpense(run, reader);
        scope.Permission.AfterRead = () => { if (reader.Calls > 0) entries[0] = entries[0] with { Name = "bad\nname" }; };
        var answer = await scope.Service.ExpenseItemsAuthorizedAsync(scope.Context, default);
        Assert.Equal(ReadOutcome.Found, answer.Outcome); Assert.Equal("SENTETIK doğrulanan ad", Assert.Single(answer.Resource!.Items).DisplayName);
        entries[0] = entries[0] with { Name = "SENTETIK doğrulanan ad" };
        using var token = new CancellationTokenSource();
        scope.Permission.AfterRead = () => { if (reader.Calls > 1) token.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.ExpenseItemsAuthorizedAsync(scope.Context, token.Token));
        Assert.Equal(2, reader.Calls); Assert.False(scope.Database.ChangeTracker.HasChanges()); Assert.Empty(scope.Audits.Events);
    }

    [Fact]
    public async Task Record_refuses_dirty_caller_entry_before_catalog_IO_without_clearing_the_callers_row()
    {
        await using var run = await Run.StartAsync(); var reader = CatalogWith(Guid.NewGuid()); await using var scope = OpenCatalogExpense(run, reader);
        var caller = new ExpensePaymentRow { Id = Guid.NewGuid(), CompanyId = Company };
        scope.Database.ExpensePayments.Add(caller);
        var answer = await scope.Service.RecordAsync(scope.Context, Key("catalog-caller-work"), new(Guid.NewGuid(), "2", true), default);
        Assert.Equal(CommandOutcome.Unavailable, answer.Outcome); Assert.Equal(0, reader.Calls);
        Assert.Equal(EntityState.Added, scope.Database.Entry(caller).State); Assert.Empty(scope.Audits.Events);
        scope.Database.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Legacy_item_wire_constructor_deconstruction_and_historical_read_and_record_replay_do_not_need_the_current_catalog()
    {
        var item = new ExpenseItemView(SingleExpenseItemCatalog.GeneralExpenseId, SingleExpenseItemCatalog.GeneralExpenseCode); var (id, code) = item;
        Assert.Equal((SingleExpenseItemCatalog.GeneralExpenseId, SingleExpenseItemCatalog.GeneralExpenseCode), (id, code));
        Assert.Equal(JsonSerializer.Serialize(new { item.Id, item.Code }, FinanceJson.CreateOptions()), JsonSerializer.Serialize(item, FinanceJson.CreateOptions()));
        IFinanceExpenseItemCatalog legacy = new SingleExpenseItemCatalog(); Assert.Equal(item, Assert.Single((await legacy.ReadAsync(CatalogContext(), default)).Resource!.Items));
        await using var run = await Run.StartAsync(); var approved = await DraftAndApproveAsync(run); ExpensePaymentCommandResult recorded;
        await using (var native = run.Scope("recorder", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
            recorded = await native.Service.RecordAsync(native.Context, Key("legacy-catalog-record"), new(approved.Id, approved.Version, true), default);
        Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
        var reader = new CatalogReader { OnList = (_, _) => throw new InvalidOperationException("A historical read/replay must not ask the current catalog.") };
        await using var scope = OpenCatalogExpense(run, reader, "recorder");
        var view = await scope.Service.DetailAuthorizedAsync(scope.Context, approved.Id, default);
        Assert.Equal(ReadOutcome.Found, view.Outcome); Assert.Equal(SingleExpenseItemCatalog.GeneralExpenseId, view.Resource!.Preparation.ExpenseItemId);
        var replay = await scope.Service.RecordAsync(scope.Context, Key("legacy-catalog-record"), new(approved.Id, approved.Version, true), default);
        Assert.True(replay.IsReplay); Assert.Equal(recorded.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(JsonSerializer.Serialize(recorded.Resource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
        Assert.Equal(0, reader.Calls);
    }

    private static CatalogReader CatalogWith(Guid id) => new() { Snapshot = new(Company, SettingsReferenceListKindV1.ExpenseType, true, [new(id, "EXPENSE_1", "SENTETIK masraf", true, 1)]) };
    private static FinanceContext CatalogContext(string actor = "maker") => new(Company, actor, "SENTETIK-expense-catalog", null);
    private static CatalogExpenseScope OpenCatalogExpense(Run run, CatalogReader reader, string actor = "maker")
    {
        var company = new CatalogCompany(); var user = new CatalogUser { Actor = actor }; var permission = new CatalogPermission();
        var db = run.Context(); var audits = new CatalogAudits();
        var service = new ExpensePaymentService(db, company, user, permission, new SettingsFinanceExpenseItemCatalog(company, user, reader),
            new FixedBalance(TreasuryBalanceOutcome.Sufficient), new SettingsPort(), new OpenPeriod(), audits,
            new(FinanceMoneyOperations.ExpensePaymentV1), new(new(FinancePermissionNames.ExpensePaymentDraftSave, [], "Web"),
                new(FinancePermissionNames.ExpensePaymentApprove, [], "Web"), new(FinancePermissionNames.ExpensePaymentRecord, [], "Web")),
            TimeProvider.System, documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence(),
            payeeParties: new SyntheticPayees(), payeeEmployees: new SyntheticPayees());
        return new(db, service, CatalogContext(actor), permission, audits);
    }
    private sealed record CatalogExpenseScope(FinanceDbContext Database, ExpensePaymentService Service, FinanceContext Context,
        CatalogPermission Permission, CatalogAudits Audits) : IAsyncDisposable
    { public ValueTask DisposeAsync() => Database.DisposeAsync(); }
    private sealed class CatalogAudits : IAuditEventCollector
    { public List<AuditEventDraft> Events { get; } = []; public void Enqueue(AuditEventDraft value) => Events.Add(value); }
    private sealed class CatalogCompany : ICompanyContext
    { public Guid CompanyId { get; private set; } = Company; public bool IsResolved => CompanyId != Guid.Empty; public void Set(Guid id) => CompanyId = id; }
    private sealed class CatalogUser : ICurrentUser
    {
        public string Actor = "maker"; public bool Member = true; public bool IsAuthenticated => true; public string? UserId => Actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company }; public bool CanAccessCompany(Guid id) => Member && AllowedCompanyIds.Contains(id);
    }
    private sealed class CatalogPermission : IFinancePermissionPort
    {
        public bool Allowed = true; public Action? AfterRead; public List<FinanceAction> Actions { get; } = [];
        public Task<PermissionDecision> CheckAsync(FinanceContext c, FinanceAction a, Guid? id, CancellationToken t)
        { Actions.Add(a); var answer = Allowed ? PermissionDecision.Allowed : PermissionDecision.Denied; AfterRead?.Invoke(); return Task.FromResult(answer); }
    }
    private sealed class CatalogReader : ISettingsReferenceListReaderV1
    {
        public int Calls; public SettingsReferenceListV1 Snapshot = new(Company, SettingsReferenceListKindV1.ExpenseType, true, []);
        public Func<int, CancellationToken, Task<SettingsReferenceListV1>>? OnList; public List<SettingsReferenceListKindV1> Kinds { get; } = [];
        public Task<SettingsReferenceListV1> ListAsync(Guid c, SettingsReferenceListKindV1 kind, CancellationToken token = default)
        { Assert.Equal(Company, c); Kinds.Add(kind); Calls++; return OnList is null ? Task.FromResult(Snapshot) : OnList(Calls, token); }
        public Task<SettingsReferenceListLookupV1> GetAsync(Guid c, SettingsReferenceListKindV1 kind, Guid id, CancellationToken token = default) => throw new NotSupportedException();
    }
}
