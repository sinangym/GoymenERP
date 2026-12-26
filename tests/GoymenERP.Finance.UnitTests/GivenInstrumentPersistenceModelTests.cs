using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1b persistence without a database: the three tables are company-filtered in the finance schema, the face value
/// is text, the movement state machine and the live serial are database facts, the migration is the last one with a
/// pure-DDL Up and a forward-fix Down whose first operation refuses with THROW 52571, and the write guard admits only a
/// decided status step (facts frozen, movements and commands append-only). What SQL Server enforces is proven by
/// <c>FinanceGivenInstrumentSqlServerRelationalAcceptanceTests</c>. SENTETIK.
/// </summary>
public sealed class GivenInstrumentPersistenceModelTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset At = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_register_tables_are_company_filtered_text_money_with_their_checks_and_live_serial()
    {
        using var context = SqlModelContext();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(GivenInstrumentRow), typeof(GivenInstrumentMovementRow), typeof(GivenInstrumentCommandRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.DoesNotContain(design.FindEntityType(type)!.GetProperties(), property => property.ClrType == typeof(decimal));
        }

        var instruments = design.FindEntityType(typeof(GivenInstrumentRow))!;
        Assert.True(instruments.FindProperty(nameof(GivenInstrumentRow.Version))!.IsConcurrencyToken);
        var serial = Assert.Single(instruments.GetIndexes(), index => index.GetDatabaseName() == "UX_GivenInstruments_LiveSerial");
        Assert.True(serial.IsUnique);
        Assert.Equal(["CompanyId", "BankAccountId", "Kind", "SerialNumber"], serial.Properties.Select(property => property.Name));
        Assert.Equal(FinanceDbContext.GivenInstrumentLiveSerialFilter, serial.GetFilter());
        Assert.Contains(instruments.GetCheckConstraints(), check => check.Name == "CK_GivenInstruments_State"
            && check.Sql == FinanceDbContext.GivenInstrumentStateCheck);
        Assert.Contains(instruments.GetCheckConstraints(), check => check.Name == "CK_GivenInstruments_Amount"
            && check.Sql == FinanceDbContext.GivenInstrumentAmountCheck);
        Assert.Contains(instruments.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(BankAccountRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "BankAccountId"]));

        var movements = design.FindEntityType(typeof(GivenInstrumentMovementRow))!;
        Assert.Contains(movements.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstrumentId", "Version"]));
        Assert.Contains(movements.GetCheckConstraints(), check => check.Name == "CK_GivenInstrumentMovements_Step"
            && check.Sql == FinanceDbContext.GivenInstrumentMovementStepCheck);

        var commands = design.FindEntityType(typeof(GivenInstrumentCommandRow))!;
        Assert.Contains(commands.GetIndexes(), index => index.IsUnique && index.Properties.Select(property => property.Name)
            .SequenceEqual(["CompanyId", "CommandName", "IdempotencyKeyHash"]));
        Assert.Contains(commands.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(GivenInstrumentRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstrumentId"]));

        Assert.Contains(design.FindEntityType(typeof(FinanceBankTransactionClaimRow))!.GetCheckConstraints(),
            check => check.Name == "CK_BankTransactionClaims_Facts" && check.Sql == FinanceDbContext.BankTransactionClaimFactsCheck
                && check.Sql.Contains("[SourceKind] IN (1,2,3,4,5,6,7,8)", StringComparison.Ordinal));
        Assert.Equal(7, (int)FinanceBankSourceV1.GivenInstrumentPayment);
    }

    [Fact]
    public void The_migration_follows_the_payment_purpose_one_is_pure_ddl_with_a_forward_fix_Down_that_refuses_with_52571()
    {
        using var context = SqlModelContext();
        var migrations = context.Database.GetMigrations().ToList();
        var index = migrations.IndexOf("20261209154235_AddGivenInstruments");
        Assert.True(index > 0);
        Assert.Equal("20261209144804_AddManualBankPaymentPurpose", migrations[index - 1]);
        Assert.False(context.Database.HasPendingModelChanges());

        var migration = new AddGivenInstruments();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52571", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[GivenInstruments]", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[GivenInstrumentCommands]", guard, StringComparison.Ordinal);
        Assert.Contains("[SourceKind] = 7", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Equal(["GivenInstrumentCommands", "GivenInstrumentMovements", "GivenInstruments"],
            migration.DownOperations.OfType<DropTableOperation>().Select(operation => operation.Name));
    }

    [Theory]
    [InlineData(GivenInstrumentStatus.Paid)]
    [InlineData(GivenInstrumentStatus.Returned)]
    [InlineData(GivenInstrumentStatus.Cancelled)]
    public void A_decided_step_with_its_version_passes_the_write_guard(GivenInstrumentStatus target)
    {
        using var context = MemoryContext();
        var row = Instrument();
        context.GivenInstruments.Add(row);
        context.SaveChanges();

        row.Status = (int)target;
        row.Version = 2;
        row.StatusChangedOn = row.StatusChangedOn.AddDays(30);
        row.UpdatedAtUtc = At.AddMinutes(1);
        context.SaveChanges();
        Assert.Equal((int)target, context.GivenInstruments.AsNoTracking().Single().Status);
    }

    [Theory]
    [InlineData("final-step-again")]
    [InlineData("skip-version")]
    [InlineData("edit-amount")]
    [InlineData("edit-serial")]
    [InlineData("edit-movement")]
    [InlineData("delete")]
    public void Anything_else_is_refused_by_the_write_guard(string change)
    {
        using var context = MemoryContext();
        var row = Instrument();
        var movement = Movement(row);
        context.GivenInstruments.Add(row);
        context.GivenInstrumentMovements.Add(movement);
        context.SaveChanges();
        switch (change)
        {
            case "final-step-again":
                row.Status = (int)GivenInstrumentStatus.Returned;
                row.Version = 2;
                context.SaveChanges();
                row.Status = (int)GivenInstrumentStatus.Paid;
                row.Version = 3;
                break;
            case "skip-version":
                row.Status = (int)GivenInstrumentStatus.Paid;
                row.Version = 3;
                break;
            case "edit-amount":
                row.AmountText = "2000.00";
                row.Version = 2;
                break;
            case "edit-serial":
                row.SerialNumber = "SENTETIK-VCEK-9";
                row.Version = 2;
                break;
            case "edit-movement":
                movement.AmountText = "1.00";
                break;
            case "delete":
                // A recorded fact never disappears (the instrument itself cannot lose its movements either: Restrict).
                context.GivenInstrumentMovements.Remove(movement);
                break;
        }

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    private static GivenInstrumentRow Instrument() => new()
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, Version = 1, Kind = (int)GivenInstrumentKind.Cheque,
        Status = (int)GivenInstrumentStatus.Issued, PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
        BankAccountId = Guid.NewGuid(), SerialNumber = "SENTETIK-VCEK-1", DueOn = new DateOnly(2026, 11, 30),
        IssuedOn = new DateOnly(2026, 10, 1), CurrencyId = Guid.NewGuid(), AmountText = "1500.00",
        ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1", StatusChangedOn = new DateOnly(2026, 10, 1),
        IssuedBy = "synthetic-actor", IssuedAtUtc = At, UpdatedBy = "synthetic-actor", UpdatedAtUtc = At,
    };

    private static GivenInstrumentMovementRow Movement(GivenInstrumentRow row) => new()
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = row.Id, Version = 1, FromStatus = null,
        ToStatus = (int)GivenInstrumentStatus.Issued, PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId,
        BankAccountId = row.BankAccountId, CurrencyId = row.CurrencyId, AmountText = row.AmountText,
        OccurredOn = row.IssuedOn, RecordedBy = "synthetic-actor", RecordedAtUtc = At, CorrelationId = "synthetic",
    };

    private static FinanceDbContext MemoryContext()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"given-instrument-model-{Guid.NewGuid():N}").Options, company);
    }

    private static FinanceDbContext SqlModelContext()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
