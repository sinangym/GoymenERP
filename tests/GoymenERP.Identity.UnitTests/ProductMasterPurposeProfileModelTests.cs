using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Identity.UnitTests;

public sealed class ProductMasterPurposeProfileModelTests
{
    [Fact]
    public void Proposal_and_decision_are_separate_explicit_operations_eight_and_nine()
    {
        Assert.Equal(8, (int)ProductMasterOperation.ProposePurposeProfile);
        Assert.Equal(9, (int)ProductMasterOperation.DecidePurposeProfile);
        Assert.Equal(8, (int)GoymenERP.BuildingBlocks.Security.GroupSharedMasterOperation.ProposePurposeProfile);
        Assert.Equal(9, (int)GoymenERP.BuildingBlocks.Security.GroupSharedMasterOperation.DecidePurposeProfile);
    }

    [Fact]
    public void The_authority_migration_only_widens_the_check_and_refuses_a_lossy_Down_first()
    {
        var migration = new AddProductPurposeProfileAuthority();
        Assert.Contains(migration.UpOperations, x => x is AddCheckConstraintOperation add && add.Sql == "[Operation] IN (1, 2, 3, 4, 5, 6, 7, 8, 9)");
        Assert.DoesNotContain(migration.UpOperations, x => x is SqlOperation or InsertDataOperation);
        Assert.Contains("THROW 52796", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
    }
}
