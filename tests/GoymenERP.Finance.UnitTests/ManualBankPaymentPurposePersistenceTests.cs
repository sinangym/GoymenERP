using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// SINAN-CEVAP 7545246157 (#1189): the purpose of a manual bank payment and of its outgoing money event is a nullable int (null
/// only for a payment saved before the field) bound to the two known values; the migration's Down refuses while any row
/// carries one (forward fix).
/// </summary>
public sealed class ManualBankPaymentPurposePersistenceTests
{
    [Fact]
    public void The_payment_and_its_event_carry_a_nullable_bound_purpose_and_the_migrations_Down_refuses_while_one_is_recorded()
    {
        using var context = Context();
        var model = context.GetService<IDesignTimeModel>().Model;
        foreach (var (type, check) in new[] { (typeof(ManualBankPaymentRow), "CK_ManualBankPayments_Purpose"),
                     (typeof(OutgoingMoneyEventRow), "CK_OutgoingMoneyEvents_Purpose") })
        {
            var entity = model.FindEntityType(type)!;
            var property = entity.FindProperty("Purpose")!;
            Assert.True(property.IsNullable);
            Assert.Equal(typeof(int?), property.ClrType);
            Assert.Equal(FinanceDbContext.ManualBankPaymentPurposeCheck,
                Assert.Single(entity.GetCheckConstraints(), constraint => constraint.Name == check).Sql);
        }

        var migration = new AddManualBankPaymentPurpose();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 52570", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[ManualBankPayments] WHERE [Purpose] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[finance].[OutgoingMoneyEvents] WHERE [Purpose] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations, operation => operation is SqlOperation);
    }

    private static FinanceDbContext Context()
    {
        var company = new CompanyContext();
        company.Set(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=SENTETIK;Database=SENTETIK;Trusted_Connection=True;TrustServerCertificate=True").Options, company);
    }
}
