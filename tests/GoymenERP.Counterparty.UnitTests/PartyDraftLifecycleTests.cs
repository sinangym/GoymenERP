using GoymenERP.Modules.Counterparty.Domain.Parties;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class PartyDraftLifecycleTests
{
    private static Party NewParty() => new(Guid.NewGuid(), PartyCode.FromSequence(11), PartyKind.LegalEntity, "SENTETIK taslak cari");

    [Fact]
    public void Only_a_new_party_may_start_as_a_draft_and_activation_happens_once_with_one_version()
    {
        var party = NewParty();
        Assert.False(party.IsDraft);
        party.MarkAsNewDraft();
        Assert.True(party.IsDraft);
        Assert.Throws<InvalidOperationException>(party.MarkAsNewDraft);
        var version = party.Version;
        Assert.True(party.ActivateDraft(DateTimeOffset.UtcNow));
        Assert.Equal((false, version + 1), (party.IsDraft, party.Version));
        Assert.False(party.ActivateDraft(DateTimeOffset.UtcNow));
        Assert.Equal(version + 1, party.Version);
    }

    [Fact]
    public void The_migration_only_adds_a_non_draft_default_and_refuses_a_lossy_Down_first()
    {
        var migration = new AddPartyDraftLifecycle();
        var add = Assert.IsType<AddColumnOperation>(Assert.Single(migration.UpOperations));
        Assert.Equal(("Parties", "IsDraft", false), (add.Table, add.Name, add.DefaultValue));
        Assert.Contains("THROW 52799", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
    }
}

public sealed class CounterpartyActivatePermissionTests
{
    [Fact]
    public void The_draft_activation_permission_is_registered_company_wide_and_distinct_from_create()
    {
        Assert.Equal("counterparty.parties.activate", GoymenERP.BuildingBlocks.Security.ErpPermissions.CounterpartyPartiesActivate);
        Assert.True(GoymenERP.BuildingBlocks.Security.ErpPermissions.IsKnown(GoymenERP.BuildingBlocks.Security.ErpPermissions.CounterpartyPartiesActivate));
        Assert.Contains(GoymenERP.BuildingBlocks.Security.ErpPermissions.CounterpartyPartiesActivate,
            GoymenERP.BuildingBlocks.Security.ErpPermissions.CompanyWideOnly);
        Assert.NotEqual(GoymenERP.BuildingBlocks.Security.ErpPermissions.CounterpartyPartiesCreate,
            GoymenERP.BuildingBlocks.Security.ErpPermissions.CounterpartyPartiesActivate);
    }
}
