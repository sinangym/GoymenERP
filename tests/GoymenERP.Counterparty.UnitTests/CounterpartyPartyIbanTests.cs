using GoymenERP.BuildingBlocks.Banking;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>
/// FNS-D121 SENTETIK / NOT_ENV service evidence (in-memory provider): the filtered unique index, checks and audit
/// atomicity are proven by the real SQL facts. KIM-D64 / CARI-DEC-004 (AG-034): an add or a deactivation is a request that
/// another person decides; <see cref="Run.AddApprovedAsync"/> walks both steps with two actors.
/// </summary>
public sealed partial class CounterpartyPartyIbanTests
{
    private const string Iban = "TR130006200000000000000002";
    private const string OtherIban = "TR550011100000000000000003";

    [Theory]
    [InlineData("TR13 0006 2000 0000 0000 0000 02", IbanCheckV1.Valid)]
    [InlineData("tr130006200000000000000002", IbanCheckV1.Valid)]
    [InlineData("DE89 3704 0044 0532 0130 00", IbanCheckV1.Valid)]
    [InlineData("GB82 WEST 1234 5698 7654 32", IbanCheckV1.Valid)]
    [InlineData("NL91ABNA0417164300", IbanCheckV1.Valid)]
    [InlineData("TR130006200000000000000003", IbanCheckV1.CheckDigits)]
    [InlineData("DE88370400440532013000", IbanCheckV1.CheckDigits)]
    [InlineData("GB82WEST12345698765433", IbanCheckV1.CheckDigits)]
    [InlineData("TR13000620000000000000000", IbanCheckV1.WrongLength)]
    [InlineData("DE8937040044053201300", IbanCheckV1.WrongLength)]
    [InlineData("NL91ABNA04171643001", IbanCheckV1.WrongLength)]
    [InlineData("XX89370400440532013000", IbanCheckV1.UnknownCountry)]
    [InlineData("ZZ00", IbanCheckV1.UnknownCountry)]
    [InlineData("TR1300062000000000000000A2", IbanCheckV1.Malformed)]
    [InlineData("12", IbanCheckV1.Malformed)]
    [InlineData("", IbanCheckV1.Malformed)]
    public void Fns_d122_any_registered_country_iban_with_its_length_and_mod_97_is_accepted_and_tr_keeps_its_rule(
        string text, IbanCheckV1 expected)
    {
        var normalized = CounterpartyIbanV1.Normalize(text);
        Assert.Equal(expected, IbanRegistryV1.Check(normalized));
        Assert.Equal(expected == IbanCheckV1.Valid, CounterpartyIbanV1.IsValid(normalized));
    }

    [Fact]
    public void Fns_d122_every_registry_length_is_within_iso_13616_bounds_and_turkey_is_26() =>
        Assert.All(IbanRegistryV1.Lengths, entry =>
        {
            Assert.Matches("^[A-Z]{2}$", entry.Key);
            Assert.InRange(entry.Value, IbanRegistryV1.MinimumLength, IbanRegistryV1.MaximumLength);
            if (entry.Key == IbanRegistryV1.TurkeyCountryCode) Assert.Equal(26, entry.Value);
        });

    [Fact]
    public async Task Fns_d122_a_foreign_iban_is_listed_and_found_and_each_refusal_has_its_own_code()
    {
        await using var run = new Run();
        var added = await run.AddApprovedAsync("SENTETIK-a",
            new AddCounterpartyPartyIbanV1(Guid.NewGuid(), "de89 3704 0044 0532 0130 00", "SENTETIK Bank", null));
        Assert.Equal((CounterpartyPartyIbanOutcomeV1.Succeeded, "DE89370400440532013000"), (added.Outcome, added.Resource!.Iban));
        Assert.Equal(CounterpartyPartyIbanCodesV1.IbanCountryUnknown,
            (await run.AddAsync("SENTETIK-b", new(Guid.NewGuid(), "XX89370400440532013000", "SENTETIK", null))).Code);
        Assert.Equal(CounterpartyPartyIbanCodesV1.IbanLengthInvalid,
            (await run.AddAsync("SENTETIK-c", new(Guid.NewGuid(), "DE8937040044053201300", "SENTETIK", null))).Code);
        Assert.Equal(CounterpartyPartyIbanCodesV1.IbanCheckDigitsInvalid,
            (await run.AddAsync("SENTETIK-d", new(Guid.NewGuid(), "DE88370400440532013000", "SENTETIK", null))).Code);
        Assert.Equal(CounterpartyPartyIbanCodesV1.IbanInvalid,
            (await run.AddAsync("SENTETIK-e", new(Guid.NewGuid(), "TR1300062000000000000000A2", "SENTETIK", null))).Code);
        run.Db.ChangeTracker.Clear();
        var source = new CounterpartyPartyIbanSourceV1(run.Db, run.Company);
        var found = (await source.FindPartiesAsync(["DE89370400440532013000"], default))!;
        Assert.Equal([run.Party], found["DE89370400440532013000"]);
    }

    [Fact]
    public async Task Add_lists_replays_and_refuses_another_payload_a_second_active_copy_and_an_invalid_iban()
    {
        await using var run = new Run();
        var request = new AddCounterpartyPartyIbanV1(Guid.NewGuid(), "TR13 0006 2000 0000 0000 0000 02", " SENTETIK Banka ", "Ana hesap");
        var asked = await run.AddAsync("SENTETIK-a", request);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, asked.Outcome);
        Assert.Null(asked.Resource);
        Assert.Equal((CounterpartyPartyIbanChangeActionV1.Add, CounterpartyPartyIbanChangeStatusV1.Pending, Iban, "SENTETIK Banka",
                "Ana hesap", "1", request.IbanId),
            (asked.Request!.Action, asked.Request.Status, asked.Request.Iban, asked.Request.BankName, asked.Request.Description,
                asked.Request.Version, asked.Request.IbanId));
        Assert.True((await run.AddAsync("SENTETIK-a", request)).Replayed);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.IdempotencyConflict,
            (await run.AddAsync("SENTETIK-a", request with { BankName = "Baska" })).Outcome);
        // KIM-D64: a second request for the same IBAN cannot wait beside the first.
        var pending = await run.AddAsync("SENTETIK-p", request with { IbanId = Guid.NewGuid() });
        Assert.Equal((CounterpartyPartyIbanOutcomeV1.VersionConflict, CounterpartyPartyIbanCodesV1.RequestPending),
            (pending.Outcome, pending.Code));
        Assert.Empty((await run.Service.ListAsync(run.Party, default)).List!.Ibans);
        var added = await run.DecideAsync("SENTETIK-ok", asked.Request.Id, new("1", true, null));
        Assert.Equal((Iban, "SENTETIK Banka", "Ana hesap", true, "1", Run.Requester),
            (added.Resource!.Iban, added.Resource.BankName, added.Resource.Description, added.Resource.IsActive, added.Resource.Version,
                added.Resource.AddedBy));
        Assert.Equal((CounterpartyPartyIbanChangeStatusV1.Approved, "2", Run.Approver),
            (added.Request!.Status, added.Request.Version, added.Request.DecidedBy));
        var copy = await run.AddAsync("SENTETIK-b", request with { IbanId = Guid.NewGuid() });
        Assert.Equal((CounterpartyPartyIbanOutcomeV1.VersionConflict, CounterpartyPartyIbanCodesV1.AlreadyListed), (copy.Outcome, copy.Code));
        Assert.Equal(CounterpartyPartyIbanCodesV1.IbanCheckDigitsInvalid,
            (await run.AddAsync("SENTETIK-c", request with { IbanId = Guid.NewGuid(), Iban = "TR130006200000000000000003" })).Code);
        Assert.Equal(CounterpartyPartyIbanCodesV1.BankNameRequired,
            (await run.AddAsync("SENTETIK-d", request with { IbanId = Guid.NewGuid(), Iban = OtherIban, BankName = " " })).Code);

        var list = (await run.Service.ListAsync(run.Party, default)).List!;
        Assert.Equal([Iban], list.Ibans.Select(x => x.Iban).ToArray());
        Assert.Equal([CounterpartyPartyIbanChangeStatusV1.Approved], list.Requests.Select(x => x.Status).ToArray());
        Assert.Equal(
            [
                ("counterparty.party-iban.add-requested.v1", CounterpartyPartyIbanPermissionsV1.Manage, Run.Requester),
                ("counterparty.party-iban.change-approved.v1", CounterpartyPartyIbanPermissionsV1.Approve, Run.Approver),
                ("counterparty.party-iban.added.v1", CounterpartyPartyIbanPermissionsV1.Approve, Run.Approver),
            ],
            run.Audit.Events.Select(x => (x.EventType, x.PermissionCode, x.ActorId)).ToArray());
    }

    [Fact]
    public async Task Deactivate_needs_the_version_and_a_reason_keeps_the_row_and_frees_the_iban_for_a_new_row()
    {
        await using var run = new Run();
        var added = (await run.AddApprovedAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null))).Resource!;
        Assert.Equal(CounterpartyPartyIbanCodesV1.ReasonRequired,
            (await run.DeactivateAsync("SENTETIK-x", added.Id, new("1", " "))).Code);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.VersionConflict,
            (await run.DeactivateAsync("SENTETIK-y", added.Id, new("2", "SENTETIK yanlis"))).Outcome);
        var asked = await run.DeactivateAsync("SENTETIK-z", added.Id, new("1", "SENTETIK hesap kapandi"));
        Assert.Equal((CounterpartyPartyIbanChangeActionV1.Deactivate, "SENTETIK hesap kapandi", added.Id),
            (asked.Request!.Action, asked.Request.Reason, asked.Request.IbanId));
        // KIM-D64: until another person approves, the IBAN stays active and a second deactivation cannot wait beside it.
        Assert.True((await run.Service.ListAsync(run.Party, default)).List!.Ibans.Single().IsActive);
        Assert.Equal(CounterpartyPartyIbanCodesV1.RequestPending,
            (await run.DeactivateAsync("SENTETIK-v", added.Id, new("1", "SENTETIK tekrar"))).Code);
        var deactivated = await run.DecideAsync("SENTETIK-ok", asked.Request.Id, new("1", true, null));
        Assert.Equal((false, "2", "SENTETIK hesap kapandi", Run.Approver),
            (deactivated.Resource!.IsActive, deactivated.Resource.Version, deactivated.Resource.DeactivationReason,
                deactivated.Resource.DeactivatedBy));
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.VersionConflict,
            (await run.DeactivateAsync("SENTETIK-w", added.Id, new("2", "SENTETIK tekrar"))).Outcome);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded,
            (await run.AddApprovedAsync("SENTETIK-b", new(Guid.NewGuid(), Iban, "Yeni", null))).Outcome);
        Assert.Equal(2, (await run.Service.ListAsync(run.Party, default)).List!.Ibans.Count);
        Assert.Contains(run.Audit.Events, x => x.EventType == "counterparty.party-iban.deactivated.v1" && x.ActorId == Run.Approver);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.NotFound,
            (await run.DeactivateAsync("SENTETIK-n", Guid.NewGuid(), new("1", "SENTETIK"))).Outcome);
    }

    [Theory]
    [InlineData(false, "permission")]
    [InlineData(false, "actor")]
    [InlineData(false, "company")]
    [InlineData(true, "permission")]
    [InlineData(true, "actor")]
    [InlineData(true, "company")]
    [InlineData(false, "authentication-after-authority")]
    [InlineData(true, "authentication-after-authority")]
    [InlineData(false, "membership-after-authority")]
    [InlineData(true, "membership-after-authority")]
    [InlineData(false, "resolution-after-authority")]
    [InlineData(true, "resolution-after-authority")]
    public async Task A_saved_iban_is_withheld_after_late_authority_loss_and_the_original_receipt_replays_once_authorized(
        bool deactivate, string loss)
    {
        await using var run = new Run();
        var id = Guid.NewGuid();
        var add = new AddCounterpartyPartyIbanV1(id, Iban, "SENTETIK Banka", "SENTETIK private IBAN");
        if (deactivate) await run.AddApprovedAsync("SENTETIK-seed", add);
        var seededEvents = run.Audit.Events.Count;
        var originalActor = run.Actor.UserId;
        run.AfterSave = () =>
        {
            switch (loss)
            {
                case "permission": run.Authority.Denied.Add(CounterpartyPartyIbanPermissionsV1.Manage); break;
                case "actor": run.Actor.UserId = "SENTETIK-other-actor"; break;
                case "company": run.Company.Set(Guid.NewGuid()); break;
                case "authentication-after-authority":
                case "membership-after-authority":
                case "resolution-after-authority":
                    run.Authority.BeforeAnswerAsync = async _ =>
                    {
                        await Task.Yield();
                        // UserId and CompanyId stay identical: only the live state is lost
                        // inside the final authority await, after its captured-state entry check.
                        if (loss == "authentication-after-authority") run.Actor.Authenticated = false;
                        else if (loss == "membership-after-authority") run.Actor.AccessAllowed = false;
                        else run.Company.LoseResolution();
                    };
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(loss));
            }
        };
        var deactivation = new DeactivateCounterpartyPartyIbanV1("1", "SENTETIK closed");
        var withheld = deactivate
            ? await run.DeactivateAsync("SENTETIK-late", id, deactivation)
            : await run.AddAsync("SENTETIK-late", add);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Denied, withheld.Outcome);
        Assert.Null(withheld.Resource);
        Assert.False(withheld.Replayed);
        run.AfterSave = null;
        run.Authority.BeforeAnswerAsync = null;
        run.Actor.Authenticated = true; run.Actor.AccessAllowed = true;
        run.Authority.Denied.Clear(); run.Actor.UserId = originalActor; run.Company.Set(run.CompanyId);
        run.Db.ChangeTracker.Clear();
        // The InMemory save completed before the fault. This proves service disclosure
        // and retained replay behavior, not native SQL atomicity or rollback.
        // KIM-D64: the saved command is a request; the IBAN row is unchanged until another person decides it.
        Assert.Equal(deactivate ? 1 : 0, await run.Db.PartyIbans.AsNoTracking().CountAsync(x => x.IsActive));
        var pending = Assert.Single(await run.Db.PartyIbanChangeRequests.AsNoTracking()
            .Where(x => x.Status == CounterpartyPartyIbanChangeRequestRow.PendingStatus).ToArrayAsync());
        Assert.Equal((id, Iban, originalActor), (pending.IbanId, pending.Iban, pending.RequestedBy));
        var command = Assert.Single(await run.Db.PartyIbanCommands.AsNoTracking()
            .Where(x => x.CommandName == (deactivate ? CounterpartyPartyIbanService.DeactivateCommand : CounterpartyPartyIbanService.AddCommand))
            .ToArrayAsync());
        var retained = System.Text.Json.JsonSerializer.Deserialize<CounterpartyPartyIbanCommandResultV1>(command.ResultJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, retained.Outcome);
        Assert.Equal(Iban, retained.Request!.Iban);
        Assert.Equal(originalActor, retained.Request.RequestedBy);
        var replay = deactivate
            ? await run.DeactivateAsync("SENTETIK-late", id, deactivation)
            : await run.AddAsync("SENTETIK-late", add);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, replay.Outcome);
        Assert.True(replay.Replayed);
        Assert.Equal(retained.Request, replay.Request);
        Assert.Equal(deactivate ? 2 : 1, await run.Db.PartyIbanChangeRequests.CountAsync());
        Assert.Equal(seededEvents + 1, run.Audit.Events.Count);
    }

    [Fact]
    public async Task A_row_is_never_deleted_or_edited_in_place()
    {
        await using var run = new Run();
        var added = (await run.AddApprovedAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null))).Resource!;
        var row = await run.Db.PartyIbans.SingleAsync(x => x.Id == added.Id);
        row.BankName = "Degisti";
        Assert.Throws<InvalidOperationException>(() => run.Db.SaveChanges());
        run.Db.ChangeTracker.Clear();
        run.Db.PartyIbans.Remove(await run.Db.PartyIbans.SingleAsync(x => x.Id == added.Id));
        Assert.Throws<InvalidOperationException>(() => run.Db.SaveChanges());
    }

    [Fact]
    public async Task A_party_without_an_account_in_the_company_is_not_found_and_permissions_fence_both_sides()
    {
        await using var run = new Run();
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.NotFound,
            (await run.Service.AddAsync(Guid.NewGuid(), new(Guid.NewGuid(), Iban, "SENTETIK", null), "SENTETIK-k", "SENTETIK-c",
                null, "Web", null, null, default)).Outcome);
        run.Authority.Denied.Add(CounterpartyPartyIbanPermissionsV1.Manage);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Denied, (await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK", null))).Outcome);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded, (await run.Service.ListAsync(run.Party, default)).Outcome);
        run.Authority.Denied.Add(CounterpartyPartyIbanPermissionsV1.Read);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Denied, (await run.Service.ListAsync(run.Party, default)).Outcome);
        Assert.Empty(await run.Db.PartyIbans.ToListAsync());
    }

    [Fact]
    public async Task The_owner_source_answers_only_active_rows_of_the_context_company()
    {
        await using var run = new Run();
        var first = (await run.AddApprovedAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK", null))).Resource!;
        await run.AddApprovedAsync("SENTETIK-b", new(Guid.NewGuid(), OtherIban, "SENTETIK", null));
        var deactivation = await run.DeactivateAsync("SENTETIK-c", first.Id, new("1", "SENTETIK kapandi"));
        await run.DecideAsync("SENTETIK-c-ok", deactivation.Request!.Id, new("1", true, null));
        var source = new CounterpartyPartyIbanSourceV1(run.Db, run.Company);
        var found = (await source.FindPartiesAsync([Iban, OtherIban, "TR130006200000000000000003"], default))!;
        Assert.Equal([OtherIban], found.Keys.ToArray());
        Assert.Equal([run.Party], found[OtherIban]);
        run.Company.Set(Guid.NewGuid());
        Assert.Empty((await source.FindPartiesAsync([OtherIban], default))!);
    }

    [Fact]
    public void The_list_is_company_bound_one_active_copy_per_party_and_its_down_refuses_while_rows_exist()
    {
        using var db = new CounterpartyDbContext(new DbContextOptionsBuilder<CounterpartyDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options,
            new MutableCompany(Guid.NewGuid()));
        var model = db.GetService<IDesignTimeModel>().Model;
        var iban = model.FindEntityType(typeof(CounterpartyPartyIbanRow))!;
        Assert.Equal(("counterparty", "PartyIbans"), (iban.GetSchema(), iban.GetTableName()));
        Assert.NotEmpty(iban.GetDeclaredQueryFilters());
        Assert.Equal(CounterpartyDbContext.PartyIbanContentCheck,
            Assert.Single(iban.GetCheckConstraints(), x => x.Name == "CK_PartyIbans_Content").Sql);
        Assert.Equal(CounterpartyDbContext.PartyIbanStateCheck,
            Assert.Single(iban.GetCheckConstraints(), x => x.Name == "CK_PartyIbans_State").Sql);
        Assert.Contains("[DeactivatedBy] IS NOT NULL", CounterpartyDbContext.PartyIbanStateCheck);
        Assert.Contains("[DeactivationReason] IS NOT NULL", CounterpartyDbContext.PartyIbanStateCheck);
        var evidenceMigration = new RequireInactivePartyIbanEvidence();
        var evidenceUp = Assert.IsType<SqlOperation>(evidenceMigration.UpOperations[0]).Sql;
        Assert.Contains("THROW 52495", evidenceUp);
        Assert.Contains("without backfill", evidenceUp);
        Assert.Contains("UPDLOCK, HOLDLOCK", evidenceUp);
        Assert.Single(evidenceMigration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(CounterpartyDbContext.PartyIbanStateCheck,
            Assert.Single(evidenceMigration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        Assert.Contains("THROW 52496", Assert.IsType<SqlOperation>(evidenceMigration.DownOperations[0]).Sql);
        Assert.Single(evidenceMigration.DownOperations.OfType<SqlOperation>());
        var unique = Assert.Single(iban.GetIndexes(), x => x.IsUnique);
        Assert.Equal(new[] { "CompanyId", "PartyId", "Iban" }, unique.Properties.Select(x => x.Name).ToArray());
        Assert.Equal("[IsActive] = 1", unique.GetFilter());
        Assert.True(iban.FindProperty(nameof(CounterpartyPartyIbanRow.Version))!.IsConcurrencyToken);

        var migration = new AddPartyIbans();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52252", guard);
        Assert.Contains("[counterparty].[PartyIbans]", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    private sealed class Run : IAsyncDisposable
    {
        public Guid CompanyId { get; } = Guid.NewGuid();
        public Guid Party { get; } = Guid.NewGuid();
        public MutableCompany Company { get; }
        public CounterpartyDbContext Db { get; }
        public User Actor { get; }
        public Action? AfterSave { get; set; }
        public Authority Authority { get; } = new();
        public Collector Audit { get; } = new();
        public CounterpartyPartyIbanService Service { get; }

        public Run()
        {
            Company = new MutableCompany(CompanyId);
            Db = new CounterpartyDbContext(new DbContextOptionsBuilder<CounterpartyDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(new AfterSaveInterceptor(() => AfterSave?.Invoke())).Options, Company);
            Db.CompanyPartyAccounts.Add(new CompanyPartyAccount(Guid.NewGuid(), CompanyId, Party, PartyRole.Customer));
            Db.SaveChanges();
            Db.ChangeTracker.Clear();
            Actor = new User(CompanyId);
            Service = new CounterpartyPartyIbanService(Db, Actor, Company, Authority, Audit, TimeProvider.System);
        }

        public Task<CounterpartyPartyIbanCommandResultV1> AddAsync(string key, AddCounterpartyPartyIbanV1 request) =>
            Service.AddAsync(Party, request, key, "SENTETIK-correlation", null, "Web", null, null, default);

        public Task<CounterpartyPartyIbanCommandResultV1> DeactivateAsync(string key, Guid id, DeactivateCounterpartyPartyIbanV1 request) =>
            Service.DeactivateAsync(Party, id, request, key, "SENTETIK-correlation", null, "Web", null, null, default);

        public const string Requester = "SENTETIK-actor";
        public const string Approver = "SENTETIK-approver";

        /// <summary>KIM-D64: the decision is made by <see cref="Approver"/>, then the actor returns to the requester.</summary>
        public async Task<CounterpartyPartyIbanCommandResultV1> DecideAsync(string key, Guid requestId,
            DecideCounterpartyPartyIbanChangeV1 request, string actor = Approver)
        {
            var before = Actor.UserId;
            Actor.UserId = actor;
            try
            {
                return await Service.DecideAsync(Party, requestId, request, key, "SENTETIK-correlation", null, "Web", null, null, default);
            }
            finally
            {
                Actor.UserId = before;
            }
        }

        /// <summary>A request by the requester approved by another person: the IBAN is on the list.</summary>
        public async Task<CounterpartyPartyIbanCommandResultV1> AddApprovedAsync(string key, AddCounterpartyPartyIbanV1 request)
        {
            var asked = await AddAsync(key, request);
            if (asked.Outcome != CounterpartyPartyIbanOutcomeV1.Succeeded) return asked;
            return await DecideAsync(key + "-approve", asked.Request!.Id, new("1", true, null));
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class AfterSaveInterceptor(Action afterSave) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            afterSave();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public HashSet<string> Denied { get; } = [];
        public Func<CancellationToken, Task>? BeforeAnswerAsync { get; set; }

        public async Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            var result = Denied.Contains(permission)
                ? PermissionScope.Denied
                : new PermissionScope(true, true, new HashSet<string> { "SENTETIK-IBAN" }, new HashSet<Guid>(), new HashSet<Guid>(),
                    new HashSet<Guid>());
            if (BeforeAnswerAsync is { } beforeAnswer) await beforeAnswer(cancellationToken);
            return result;
        }
    }

    private sealed class User(Guid company) : ICurrentUser
    {
        public bool Authenticated { get; set; } = true;
        public bool AccessAllowed { get; set; } = true;
        public bool IsAuthenticated => Authenticated;
        public string? UserId { get; set; } = "SENTETIK-actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AccessAllowed && companyId == company;
    }

    internal sealed class MutableCompany(Guid companyId) : ICompanyContext
    {
        public bool IsResolved { get; private set; } = true;
        public Guid CompanyId { get; private set; } = companyId;
        public void LoseResolution() => IsResolved = false;

        public void Set(Guid value)
        {
            CompanyId = value;
            IsResolved = value != Guid.Empty;
        }
    }

    private sealed class Collector : IAuditEventCollector
    {
        public List<AuditEventDraft> Events { get; } = [];
        public void Enqueue(AuditEventDraft item) => Events.Add(item);
    }
}
