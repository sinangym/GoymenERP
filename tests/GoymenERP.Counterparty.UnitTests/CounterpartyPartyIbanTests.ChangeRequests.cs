using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

/// <summary>
/// KIM-D64 / CARI-DEC-004 (AG-034) SENTETIK / NOT_ENV: an IBAN add or deactivation waits for another person's decision. The
/// database maker-checker check, the pending unique indexes and the rollback guard are proven by the real SQL facts.
/// </summary>
public sealed partial class CounterpartyPartyIbanTests
{
    [Fact]
    public async Task AG034_the_requester_can_never_decide_their_own_request_and_the_context_refuses_it_too()
    {
        await using var run = new Run();
        var asked = await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null));
        var own = await run.DecideAsync("SENTETIK-own", asked.Request!.Id, new("1", true, null), Run.Requester);
        Assert.Equal((CounterpartyPartyIbanOutcomeV1.ValidationFailed, CounterpartyPartyIbanCodesV1.OwnRequest), (own.Outcome, own.Code));
        Assert.Empty(await run.Db.PartyIbans.ToListAsync());

        // Even a hand-made decision by the requester is refused before it reaches the store.
        run.Db.ChangeTracker.Clear();
        var row = await run.Db.PartyIbanChangeRequests.SingleAsync();
        (row.Status, row.Version, row.DecidedBy, row.DecidedAtUtc) =
            (CounterpartyPartyIbanChangeRequestRow.ApprovedStatus, 2, row.RequestedBy, DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => run.Db.SaveChanges());
        run.Db.ChangeTracker.Clear();
        run.Db.PartyIbanChangeRequests.Remove(await run.Db.PartyIbanChangeRequests.SingleAsync());
        Assert.Throws<InvalidOperationException>(() => run.Db.SaveChanges());
    }

    [Fact]
    public async Task AG034_deciding_needs_the_approve_permission_and_managing_never_implies_it()
    {
        await using var run = new Run();
        var asked = await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null));
        run.Authority.Denied.Add(CounterpartyPartyIbanPermissionsV1.Approve);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Denied,
            (await run.DecideAsync("SENTETIK-d", asked.Request!.Id, new("1", true, null))).Outcome);
        run.Authority.Denied.Clear();
        run.Authority.Denied.Add(CounterpartyPartyIbanPermissionsV1.Manage);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded,
            (await run.DecideAsync("SENTETIK-d2", asked.Request.Id, new("1", true, null))).Outcome);
        Assert.Single(await run.Db.PartyIbans.ToListAsync());
    }

    [Fact]
    public async Task AG034_a_pending_add_is_never_answered_to_a_payment_or_a_statement_match()
    {
        await using var run = new Run();
        var asked = await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null));
        var source = new CounterpartyPartyIbanSourceV1(run.Db, run.Company);
        Assert.Empty((await source.FindPartiesAsync([Iban], default))!);
        var list = (await run.Service.ListAsync(run.Party, default)).List!;
        Assert.Empty(list.Ibans);
        Assert.Equal(CounterpartyPartyIbanChangeStatusV1.Pending, Assert.Single(list.Requests).Status);

        await run.DecideAsync("SENTETIK-ok", asked.Request!.Id, new("1", true, null));
        Assert.Equal([run.Party], (await source.FindPartiesAsync([Iban], default))![Iban]);
    }

    [Fact]
    public async Task AG034_a_rejection_needs_a_note_and_leaves_no_iban_and_a_decided_request_is_not_decided_again()
    {
        await using var run = new Run();
        var asked = await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null));
        Assert.Equal(CounterpartyPartyIbanCodesV1.DecisionNoteRequired,
            (await run.DecideAsync("SENTETIK-n", asked.Request!.Id, new("1", false, " "))).Code);
        var rejected = await run.DecideAsync("SENTETIK-r", asked.Request.Id, new("1", false, "SENTETIK belge yok"));
        Assert.Equal((CounterpartyPartyIbanChangeStatusV1.Rejected, "SENTETIK belge yok", "2"),
            (rejected.Request!.Status, rejected.Request.DecisionNote, rejected.Request.Version));
        Assert.Null(rejected.Resource);
        Assert.Empty(await run.Db.PartyIbans.ToListAsync());
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.VersionConflict,
            (await run.DecideAsync("SENTETIK-again", asked.Request.Id, new("1", true, null))).Outcome);
        Assert.True((await run.DecideAsync("SENTETIK-r", asked.Request.Id, new("1", false, "SENTETIK belge yok"))).Replayed);
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.NotFound,
            (await run.DecideAsync("SENTETIK-x", Guid.NewGuid(), new("1", true, null))).Outcome);
        // After the rejection the same IBAN may be requested again.
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Succeeded,
            (await run.AddAsync("SENTETIK-b", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null))).Outcome);
    }

    [Fact]
    public async Task AG034_two_concurrent_proposals_for_one_iban_leave_one_request_and_a_changed_target_is_not_passivated()
    {
        await using var run = new Run();
        var first = await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null));
        var second = await run.AddAsync("SENTETIK-b", new(Guid.NewGuid(), Iban, "SENTETIK Banka 2", null));
        Assert.Equal(CounterpartyPartyIbanCodesV1.RequestPending, second.Code);
        Assert.Single(await run.Db.PartyIbanChangeRequests.ToListAsync());
        var added = await run.DecideAsync("SENTETIK-ok", first.Request!.Id, new("1", true, null));

        var deactivation = await run.DeactivateAsync("SENTETIK-d", added.Resource!.Id, new("1", "SENTETIK kapandi"));
        // The row the requester saw changes before the decision (a concurrent writer passivates it out of band).
        var row = await run.Db.PartyIbans.SingleAsync();
        (row.IsActive, row.Version, row.DeactivatedBy, row.DeactivatedAtUtc, row.DeactivationReason) =
            (false, 2, "SENTETIK-other", DateTimeOffset.UtcNow, "SENTETIK baska");
        await run.Db.SaveChangesAsync();
        run.Db.ChangeTracker.Clear();
        var changed = await run.DecideAsync("SENTETIK-d-ok", deactivation.Request!.Id, new("1", true, null));
        Assert.Equal((CounterpartyPartyIbanOutcomeV1.VersionConflict, CounterpartyPartyIbanCodesV1.TargetChanged),
            (changed.Outcome, changed.Code));
        Assert.Equal(CounterpartyPartyIbanChangeRequestRow.PendingStatus,
            (await run.Db.PartyIbanChangeRequests.AsNoTracking().SingleAsync(x => x.Id == deactivation.Request.Id)).Status);
    }

    [Fact]
    public async Task AG034_another_company_neither_sees_nor_decides_the_request()
    {
        await using var run = new Run();
        var asked = await run.AddAsync("SENTETIK-a", new(Guid.NewGuid(), Iban, "SENTETIK Banka", null));
        run.Company.Set(Guid.NewGuid());
        Assert.Equal(CounterpartyPartyIbanOutcomeV1.Denied,
            (await run.DecideAsync("SENTETIK-x", asked.Request!.Id, new("1", true, null))).Outcome);
        Assert.Empty(await run.Db.PartyIbanChangeRequests.ToListAsync());
        run.Company.Set(run.CompanyId);
        Assert.Single(await run.Db.PartyIbanChangeRequests.ToListAsync());
    }

    [Fact]
    public void AG034_the_request_table_is_company_bound_maker_checker_checked_and_its_down_refuses_while_rows_exist()
    {
        using var db = new CounterpartyDbContext(new DbContextOptionsBuilder<CounterpartyDbContext>()
            .UseSqlServer("Server=invalid;Database=Synthetic;Integrated Security=true;TrustServerCertificate=true").Options,
            new MutableCompany(Guid.NewGuid()));
        var model = db.GetService<IDesignTimeModel>().Model;
        var change = model.FindEntityType(typeof(CounterpartyPartyIbanChangeRequestRow))!;
        Assert.Equal(("counterparty", "PartyIbanChangeRequests"), (change.GetSchema(), change.GetTableName()));
        Assert.NotEmpty(change.GetDeclaredQueryFilters());
        Assert.Equal(new[] { "CompanyId", "Id" }, change.FindPrimaryKey()!.Properties.Select(x => x.Name).ToArray());
        Assert.Equal(CounterpartyDbContext.PartyIbanChangeContentCheck,
            Assert.Single(change.GetCheckConstraints(), x => x.Name == "CK_PartyIbanChangeRequests_Content").Sql);
        Assert.Equal(CounterpartyDbContext.PartyIbanChangeActionCheck,
            Assert.Single(change.GetCheckConstraints(), x => x.Name == "CK_PartyIbanChangeRequests_Action").Sql);
        Assert.Equal(CounterpartyDbContext.PartyIbanChangeDecisionCheck,
            Assert.Single(change.GetCheckConstraints(), x => x.Name == "CK_PartyIbanChangeRequests_Decision").Sql);
        Assert.Contains("[DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2",
            CounterpartyDbContext.PartyIbanChangeDecisionCheck);
        var unique = change.GetIndexes().Where(x => x.IsUnique).OrderBy(x => x.GetDatabaseName()).ToArray();
        Assert.Equal(new[] { "UX_PartyIbanChangeRequests_PendingIbanId", "UX_PartyIbanChangeRequests_PendingPartyIban" },
            unique.Select(x => x.GetDatabaseName()!).ToArray());
        Assert.All(unique, x => Assert.Equal("[Status] = 1", x.GetFilter()));
        Assert.True(change.FindProperty(nameof(CounterpartyPartyIbanChangeRequestRow.Version))!.IsConcurrencyToken);

        var migration = new AddPartyIbanChangeRequests();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52651", guard);
        Assert.Contains("[counterparty].[PartyIbanChangeRequests]", guard);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
