using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Idempotency.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Idempotency.UnitTests;

public sealed class ProductPurposeProfileTerminalTests
{
    [Fact]
    public void The_terminal_migration_admits_both_purpose_profile_commands_and_refuses_a_lossy_Down_first()
    {
        var migration = new AddProductPurposeProfileTerminals();
        var check = Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql;
        Assert.Contains("'product.card.purpose-profile.propose.v1'", check, StringComparison.Ordinal);
        Assert.Contains("'product.card.purpose-profile.decide.v1'", check, StringComparison.Ordinal);
        Assert.Contains("THROW 52797", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.DoesNotContain("purpose-profile", Assert.Single(migration.DownOperations.OfType<AddCheckConstraintOperation>()).Sql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_two_operations_are_distinct_enum_members()
    {
        Assert.NotEqual(GroupSharedMasterOperation.ProposePurposeProfile, GroupSharedMasterOperation.DecidePurposeProfile);
    }
}
