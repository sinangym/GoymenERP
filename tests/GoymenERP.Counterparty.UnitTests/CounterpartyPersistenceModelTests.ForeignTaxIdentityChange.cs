using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

public sealed partial class CounterpartyPersistenceModelTests
{
    [Fact]
    public void Foreign_tax_identity_change_request_is_company_scoped_with_one_pending_slot_and_the_maker_checker_checks()
    {
        using var dbContext = CreateContext(ResolvedCompanyContext(Guid.NewGuid()));
        var request = dbContext.GetService<IDesignTimeModel>().Model
            .FindEntityType(typeof(PartyForeignTaxIdentityChangeRequest))!;
        Assert.Equal("counterparty", request.GetSchema());
        Assert.Equal("PartyForeignTaxIdentityChangeRequests", request.GetTableName());
        Assert.NotNull(request.GetDeclaredQueryFilters().SingleOrDefault());
        var pending = Assert.Single(request.GetIndexes(),
            index => index.GetDatabaseName() == "UX_PartyForeignTaxIdentityChangeRequests_Pending");
        Assert.True(pending.IsUnique);
        Assert.Equal("[Status] = N'Pending'", pending.GetFilter());
        Assert.Equal(
            new[] { nameof(PartyForeignTaxIdentityChangeRequest.CompanyId), nameof(PartyForeignTaxIdentityChangeRequest.PartyId) },
            pending.Properties.Select(property => property.Name));
        var checks = request.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql, StringComparer.Ordinal);
        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CK_PartyForeignTaxIdentityChangeRequests_Current"] = CounterpartyDbContext.PartyForeignTaxIdentityChangeCurrentCheck,
                ["CK_PartyForeignTaxIdentityChangeRequests_Decision"] = CounterpartyDbContext.PartyForeignTaxIdentityChangeDecisionCheck,
                ["CK_PartyForeignTaxIdentityChangeRequests_Differs"] = CounterpartyDbContext.PartyForeignTaxIdentityChangeDiffersCheck,
                ["CK_PartyForeignTaxIdentityChangeRequests_Proposed"] = CounterpartyDbContext.PartyForeignTaxIdentityChangeProposedCheck,
                ["CK_PartyForeignTaxIdentityChangeRequests_Status"] = CounterpartyDbContext.PartyForeignTaxIdentityChangeStatusCheck,
                ["CK_PartyForeignTaxIdentityChangeRequests_Text"] = CounterpartyDbContext.PartyForeignTaxIdentityChangeTextCheck,
            },
            checks);
        Assert.Contains("COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2",
            CounterpartyDbContext.PartyForeignTaxIdentityChangeDecisionCheck, StringComparison.Ordinal);
        Assert.False(request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.CurrentCountryCode))!.IsNullable);
        Assert.True(request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.CurrentTaxNumber))!.IsNullable);
        Assert.True(request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.ProposedCountryCode))!.IsNullable);
        Assert.True(request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.ProposedTaxNumber))!.IsNullable);
        Assert.Equal(Party.ForeignTaxNumberMaximumLength,
            request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.ProposedTaxNumber))!.GetMaxLength());
        Assert.Null(request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.IsRemoval)));
        Assert.True(request.FindProperty(nameof(PartyForeignTaxIdentityChangeRequest.Version))!.IsConcurrencyToken);
    }

    [Fact]
    public void SaveChanges_refuses_a_foreign_change_request_of_another_company_and_never_deletes_or_rewrites_one()
    {
        var companyId = Guid.NewGuid();
        using var dbContext = CreateContext(ResolvedCompanyContext(companyId));
        dbContext.PartyForeignTaxIdentityChangeRequests.Add(new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "DE", "DE123456789", "FR", null, 1, "Yanlış ülke",
            "unit-maker", DateTimeOffset.UtcNow));
        var foreignCompany = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("aktif şirket", foreignCompany.Message, StringComparison.Ordinal);

        dbContext.ChangeTracker.Clear();
        var request = new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), companyId, Guid.NewGuid(), "DE", "DE123456789", "FR", null, 1, "Yanlış ülke",
            "unit-maker", DateTimeOffset.UtcNow);
        dbContext.PartyForeignTaxIdentityChangeRequests.Attach(request);
        dbContext.Entry(request).Property(x => x.ProposedCountryCode).CurrentValue = "GB";
        var rewritten = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("değiştirilemez", rewritten.Message, StringComparison.Ordinal);

        dbContext.ChangeTracker.Clear();
        dbContext.PartyForeignTaxIdentityChangeRequests.Attach(request);
        dbContext.Entry(request).State = EntityState.Deleted;
        var deleted = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("silinemez", deleted.Message, StringComparison.Ordinal);

        // KIM-D80: a request is born pending, and a decided one is never decided again (nor rewritten back to pending).
        dbContext.ChangeTracker.Clear();
        var bornDecided = new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), companyId, Guid.NewGuid(), "DE", "DE123456789", "FR", null, 1, "Yanlış ülke",
            "unit-maker", DateTimeOffset.UtcNow);
        bornDecided.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        dbContext.PartyForeignTaxIdentityChangeRequests.Add(bornDecided);
        var born = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("bekleyen olarak açılır", born.Message, StringComparison.Ordinal);

        foreach (var status in new[] { PartyForeignTaxIdentityChangeStatus.Rejected, PartyForeignTaxIdentityChangeStatus.Pending })
        {
            dbContext.ChangeTracker.Clear();
            dbContext.PartyForeignTaxIdentityChangeRequests.Attach(bornDecided);
            dbContext.Entry(bornDecided).Property(x => x.Status).CurrentValue = status;
            var redecided = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
            Assert.Contains("bir kez karara bağlanır", redecided.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SaveChanges_admits_a_stored_foreign_identity_change_only_with_the_approval_of_the_matching_request_in_the_same_save()
    {
        var companyId = Guid.NewGuid();
        using var dbContext = CreateContext(ResolvedCompanyContext(companyId));

        // Approved together with its matching request: the guard lets it through (the absent database fails next).
        var party = StoredForeignParty(dbContext, 63);
        var request = AttachedForeignRequest(dbContext, companyId, party.Id, "FR", null);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "FR", null, DateTimeOffset.UtcNow);
        request.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        var approved = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
        Assert.DoesNotContain("doğrudan değiştirilemez", approved.Message, StringComparison.Ordinal);

        // KIM-D80 removal with its approved request passes the same way.
        dbContext.ChangeTracker.Clear();
        party = StoredForeignParty(dbContext, 64);
        request = AttachedForeignRequest(dbContext, companyId, party.Id, null, null);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", null, null, DateTimeOffset.UtcNow);
        request.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        var removed = Assert.ThrowsAny<Exception>(() => dbContext.SaveChanges());
        Assert.DoesNotContain("doğrudan değiştirilemez", removed.Message, StringComparison.Ordinal);

        // A rejected request does not carry a change.
        dbContext.ChangeTracker.Clear();
        party = StoredForeignParty(dbContext, 65);
        request = AttachedForeignRequest(dbContext, companyId, party.Id, "FR", null);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "FR", null, DateTimeOffset.UtcNow);
        request.Reject("unit-checker", null, DateTimeOffset.UtcNow);
        var rejected = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", rejected.Message, StringComparison.Ordinal);

        // An approval proposing other values does not carry this change.
        dbContext.ChangeTracker.Clear();
        party = StoredForeignParty(dbContext, 66);
        request = AttachedForeignRequest(dbContext, companyId, party.Id, "GB", null);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "FR", null, DateTimeOffset.UtcNow);
        request.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        var mismatched = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", mismatched.Message, StringComparison.Ordinal);

        // An approval made against another stored identity does not carry this change.
        dbContext.ChangeTracker.Clear();
        party = StoredForeignParty(dbContext, 69);
        request = new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), companyId, party.Id, "DE", "DE000000000", "FR", null, 1, "Yanlış ülke girilmiş",
            "unit-maker", DateTimeOffset.UtcNow);
        dbContext.PartyForeignTaxIdentityChangeRequests.Attach(request);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "FR", null, DateTimeOffset.UtcNow);
        request.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        var otherCurrent = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", otherCurrent.Message, StringComparison.Ordinal);

        // An approval of another party's request does not carry it either.
        dbContext.ChangeTracker.Clear();
        party = StoredForeignParty(dbContext, 67);
        request = AttachedForeignRequest(dbContext, companyId, Guid.NewGuid(), "FR", null);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "FR", null, DateTimeOffset.UtcNow);
        request.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        var otherParty = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", otherParty.Message, StringComparison.Ordinal);

        // No other party column rides along with an approved change.
        dbContext.ChangeTracker.Clear();
        party = StoredForeignParty(dbContext, 68);
        request = AttachedForeignRequest(dbContext, companyId, party.Id, "FR", null);
        party.ApplyApprovedForeignTaxIdentityChange("DE", "DE123456789", "FR", null, DateTimeOffset.UtcNow);
        request.Approve("unit-checker", null, DateTimeOffset.UtcNow);
        dbContext.Entry(party).Property(value => value.LegalName).CurrentValue = "SENTETIK Gizli Unvan";
        var riding = Assert.Throws<InvalidOperationException>(() => dbContext.SaveChanges());
        Assert.Contains("doğrudan değiştirilemez", riding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Foreign_change_migration_Up_is_pure_DDL_and_its_Down_first_refuses_with_THROW_52544_while_requests_exist()
    {
        var migration = new AddForeignTaxIdentityChangeRequests();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52544", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[counterparty].[PartyForeignTaxIdentityChangeRequests]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Contains(
            migration.DownOperations,
            operation => operation is DropTableOperation { Name: "PartyForeignTaxIdentityChangeRequests", Schema: "counterparty" });
    }

    private static Party StoredForeignParty(CounterpartyDbContext dbContext, int sequence)
    {
        var party = new Party(Guid.NewGuid(), PartyCode.FromSequence(sequence), PartyKind.LegalEntity,
            "SENTETIK Onayli Degisim Cari", foreignTaxCountryCode: "DE", foreignTaxNumber: "DE123456789");
        dbContext.Parties.Attach(party);
        return party;
    }

    private static PartyForeignTaxIdentityChangeRequest AttachedForeignRequest(
        CounterpartyDbContext dbContext, Guid companyId, Guid partyId, string? proposedCountry, string? proposedNumber)
    {
        var request = new PartyForeignTaxIdentityChangeRequest(
            Guid.NewGuid(), companyId, partyId, "DE", "DE123456789", proposedCountry, proposedNumber, 1,
            "Yanlış ülke girilmiş", "unit-maker", DateTimeOffset.UtcNow);
        dbContext.PartyForeignTaxIdentityChangeRequests.Attach(request);
        return request;
    }
}
