using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// Para iadesi iptal / ret dilimi (S10 treni): the closure columns and the two checks are the DbContext constants; the
/// migration is pure DDL up and its Down refuses first with THROW 52729 while a cancelled or rejected request exists.
/// </summary>
public sealed class ManualBankPaymentClosurePersistenceModelTests
{
    [Fact]
    public void The_closure_columns_and_checks_are_the_reviewed_constants_and_the_down_guard_refuses_with_52729()
    {
        var company = new CompanyContext();
        company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=SENTETIK;Database=SENTETIK;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ManualBankPaymentRow))!;
        var modelChecks = entity.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);
        Assert.Equal(FinanceDbContext.ManualBankPaymentStatusWithClosureCheck, modelChecks["CK_ManualBankPayments_Status"]);
        Assert.Equal(FinanceDbContext.ManualBankPaymentClosureCheck, modelChecks["CK_ManualBankPayments_Closure"]);
        Assert.Equal((128, true), (entity.FindProperty(nameof(ManualBankPaymentRow.ClosedBy))!.GetMaxLength(),
            entity.FindProperty(nameof(ManualBankPaymentRow.ClosedBy))!.IsNullable));
        Assert.Equal(500, entity.FindProperty(nameof(ManualBankPaymentRow.ClosedReason))!.GetMaxLength());
        Assert.True(entity.FindProperty(nameof(ManualBankPaymentRow.ClosedAtUtc))!.IsNullable);
        Assert.Contains("20261223170855_AddManualBankPaymentClosure", db.Database.GetMigrations());
        Assert.False(db.Database.HasPendingModelChanges());

        var migration = new AddManualBankPaymentClosure();
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
        // The widened text is the model's own constant; AddManualBankPayments keeps reading the original one (a widened text
        // there would be applied before the closure columns exist: the real-SQL run found it).
        var added = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToDictionary(operation => operation.Name, operation => operation.Sql);
        Assert.Equal(FinanceDbContext.ManualBankPaymentStatusWithClosureCheck, added["CK_ManualBankPayments_Status"]);
        Assert.Equal(FinanceDbContext.ManualBankPaymentClosureCheck, added["CK_ManualBankPayments_Closure"]);
        Assert.StartsWith(FinanceDbContext.ManualBankPaymentStatusCheck + " OR ", FinanceDbContext.ManualBankPaymentStatusWithClosureCheck,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Closed", FinanceDbContext.ManualBankPaymentStatusCheck, StringComparison.Ordinal);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
        Assert.Contains("THROW 52729", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[ManualBankPayments]", guard.Sql, StringComparison.Ordinal);
    }
}
