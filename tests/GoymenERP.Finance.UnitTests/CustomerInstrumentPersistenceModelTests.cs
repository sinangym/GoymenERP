using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// DEC-FIN-016 persistence without a database: the two tables are company-filtered in the finance schema, the face
/// value is text, one instrument per identity and per collection source, one movement per version, the command record
/// names the instrument, and the write guard admits only an allowed status step (facts frozen, movements append-only).
/// What SQL Server enforces is proven by <c>FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests</c>. SENTETIK.
/// </summary>
public sealed class CustomerInstrumentPersistenceModelTests
{
    private static readonly Guid CompanyA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset At = new(2026, 9, 27, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_portfolio_tables_are_company_filtered_text_money_with_their_uniqueness()
    {
        using var context = SqlModelContext();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(CustomerInstrumentRow), typeof(CustomerInstrumentMovementRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
        }

        var instruments = design.FindEntityType(typeof(CustomerInstrumentRow))!;
        Assert.Equal(typeof(string), instruments.FindProperty(nameof(CustomerInstrumentRow.AmountText))!.ClrType);
        Assert.DoesNotContain(instruments.GetProperties(), property => property.ClrType == typeof(decimal));
        Assert.True(instruments.FindProperty(nameof(CustomerInstrumentRow.Version))!.IsConcurrencyToken);
        var identity = Assert.Single(instruments.GetIndexes(), index => index.GetDatabaseName() == "UX_CustomerInstruments_Identity");
        Assert.True(identity.IsUnique);
        // Covers every row but an opening reversal (P2-f2), so a note (no bank) is covered as well: the filter is on the
        // non-nullable Status, which stops EF's legacy "[BankName] IS NOT NULL" filter in the model-less migration.
        Assert.Equal("[Status] <> 9", identity.GetFilter());
        Assert.False(instruments.FindProperty("CompanyId")!.IsNullable);
        var collection = Assert.Single(instruments.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CustomerInstruments_CollectionSource");
        Assert.True(collection.IsUnique);
        Assert.Contains(instruments.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(ReceiptDraftRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "CollectionSourceId"]));
        Assert.Contains(instruments.GetCheckConstraints(), check => check.Name == "CK_CustomerInstruments_State"
            && check.Sql == FinanceDbContext.CustomerInstrumentStateCheck);

        var movements = design.FindEntityType(typeof(CustomerInstrumentMovementRow))!;
        Assert.Contains(movements.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "InstrumentId", "Version"]));

        var commands = design.FindEntityType(typeof(FinanceCommandRow))!;
        Assert.Contains(commands.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(CustomerInstrumentRow)
            && key.Properties.Select(property => property.Name).SequenceEqual(["CompanyId", "CustomerInstrumentId"]));
        Assert.Contains("[CustomerInstrumentId] IS NOT NULL", FinanceDbContext.TargetCheck, StringComparison.Ordinal);
        Assert.Contains(design.FindEntityType(typeof(MoneyEventRow))!.GetCheckConstraints(),
            check => check.Name == "CK_MoneyEvents_Kind" && check.Sql == "[Kind] IN (1, 2, 3)");
    }

    [Theory]
    [InlineData("deposit")]
    [InlineData("collect")]
    [InlineData("bounce-from-portfolio")]
    public void An_allowed_step_with_its_version_passes_the_write_guard(string step)
    {
        using var context = MemoryContext();
        var row = Instrument();
        context.CustomerInstruments.Add(row);
        context.SaveChanges();

        row.Version = 2;
        row.UpdatedAtUtc = At.AddMinutes(1);
        switch (step)
        {
            case "deposit":
                row.Status = (int)CustomerInstrumentStatus.AtBankForCollection;
                row.TreasuryAccountId = Guid.NewGuid();
                break;
            case "collect":
                row.Status = (int)CustomerInstrumentStatus.Collected;
                row.TreasuryAccountId = Guid.NewGuid();
                row.CollectionSourceId = Guid.NewGuid();
                break;
            default:
                row.Status = (int)CustomerInstrumentStatus.Bounced;
                break;
        }

        context.SaveChanges();
    }

    [Theory]
    [InlineData("edit-amount")]
    [InlineData("edit-serial")]
    [InlineData("edit-party")]
    [InlineData("skip-version")]
    [InlineData("reopen-collected")]
    [InlineData("note-bounces")]
    [InlineData("return-from-bank")]
    [InlineData("edit-movement")]
    [InlineData("delete-instrument")]
    [InlineData("delete-movement")]
    public void The_facts_are_frozen_and_only_an_allowed_step_changes_an_instrument(string fault)
    {
        using var context = MemoryContext();
        var row = Instrument();
        if (fault == "reopen-collected")
        {
            row.Status = (int)CustomerInstrumentStatus.Collected;
            row.TreasuryAccountId = Guid.NewGuid();
            row.CollectionSourceId = Guid.NewGuid();
        }
        else if (fault == "return-from-bank")
        {
            row.Status = (int)CustomerInstrumentStatus.AtBankForCollection;
            row.TreasuryAccountId = Guid.NewGuid();
        }
        else if (fault == "note-bounces")
        {
            row.Kind = (int)CustomerInstrumentKind.PromissoryNote;
            row.BankName = null;
        }

        var movement = new CustomerInstrumentMovementRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = row.Id, Version = 1,
            ToStatus = row.Status, OccurredOn = row.ReceivedOn, RecordedBy = "synthetic-actor", RecordedAtUtc = At,
            CorrelationId = "synthetic-correlation",
        };
        context.CustomerInstruments.Add(row);
        context.CustomerInstrumentMovements.Add(movement);
        context.SaveChanges();

        switch (fault)
        {
            case "edit-amount":
                row.AmountText = "1";
                row.Version = 2;
                break;
            case "edit-serial":
                row.SerialNumber = "SENTETIK-OTHER";
                row.Version = 2;
                break;
            case "edit-party":
                row.PartyId = Guid.NewGuid();
                row.Version = 2;
                break;
            case "skip-version":
                row.Status = (int)CustomerInstrumentStatus.Bounced;
                row.Version = 3;
                break;
            case "reopen-collected":
                row.Status = (int)CustomerInstrumentStatus.InPortfolio;
                row.TreasuryAccountId = null;
                row.CollectionSourceId = null;
                row.Version = 2;
                break;
            case "note-bounces":
                row.Status = (int)CustomerInstrumentStatus.Bounced;
                row.Version = 2;
                break;
            case "return-from-bank":
                row.Status = (int)CustomerInstrumentStatus.ReturnedToCustomer;
                row.TreasuryAccountId = null;
                row.Version = 2;
                break;
            case "edit-movement":
                movement.Note = "changed";
                break;
            case "delete-movement":
                context.CustomerInstrumentMovements.Remove(movement);
                break;
            default:
                // Only the instrument tracked, so the guard (not EF's relationship fix-up) answers.
                context.ChangeTracker.Clear();
                context.CustomerInstruments.Remove(context.CustomerInstruments.Attach(row).Entity);
                break;
        }

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void The_endorsement_migration_widens_the_checks_and_its_Down_refuses_first_while_an_endorsement_exists()
    {
        using var context = SqlModelContext();
        var design = context.GetService<IDesignTimeModel>().Model;
        var instruments = design.FindEntityType(typeof(CustomerInstrumentRow))!;
        Assert.True(instruments.FindProperty(nameof(CustomerInstrumentRow.EndorseePartyId))!.IsNullable);
        Assert.True(instruments.FindProperty(nameof(CustomerInstrumentRow.EndorseeCompanyAccountId))!.IsNullable);
        Assert.Contains(instruments.GetCheckConstraints(), check => check.Name == "CK_CustomerInstruments_Endorsee"
            && check.Sql == FinanceDbContext.CustomerInstrumentEndorseeCheck);
        var movements = design.FindEntityType(typeof(CustomerInstrumentMovementRow))!;
        Assert.Contains(movements.GetCheckConstraints(), check => check.Name == "CK_CustomerInstrumentMovements_Status"
            && check.Sql == FinanceDbContext.CustomerInstrumentMovementStatusCheck);
        Assert.Contains(movements.GetCheckConstraints(), check => check.Name == "CK_CustomerInstrumentMovements_Endorsee"
            && check.Sql == FinanceDbContext.CustomerInstrumentMovementRevocationEndorseeCheck);
        var endorsement = Assert.Single(movements.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CustomerInstrumentMovements_Endorsement");
        Assert.Equal((true, "[ToStatus] = 7"), (endorsement.IsUnique, endorsement.GetFilter()));
        var dishonour = Assert.Single(movements.GetIndexes(),
            index => index.GetDatabaseName() == "UX_CustomerInstrumentMovements_EndorsedDishonour");
        Assert.Equal((true, "[FromStatus] = 7 AND [ToStatus] IN (4, 5)"), (dishonour.IsUnique, dishonour.GetFilter()));

        var migration = new AddCustomerInstrumentEndorsement();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains(migration.UpOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentEndorsementStateCheck);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52572", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstruments]", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstrumentMovements]", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        // Down restores the DEC-FIN-016 texts exactly.
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstruments_State" && add.Sql == FinanceDbContext.CustomerInstrumentLegacyStateCheck);
        Assert.Contains(migration.DownOperations.OfType<AddCheckConstraintOperation>(),
            add => add.Name == "CK_CustomerInstrumentMovements_Status"
                && add.Sql == FinanceDbContext.CustomerInstrumentMovementLegacyStatusCheck);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void An_endorsement_writes_the_endorsee_once_and_no_later_step_changes_or_drops_it()
    {
        using var context = MemoryContext();
        var row = Instrument();
        context.CustomerInstruments.Add(row);
        context.SaveChanges();

        row.Status = (int)CustomerInstrumentStatus.Endorsed;
        row.EndorseePartyId = Guid.NewGuid();
        row.EndorseeCompanyAccountId = Guid.NewGuid();
        row.Version = 2;
        context.SaveChanges();

        // A dishonour keeps the endorsee; a step that changes it is refused.
        row.Status = (int)CustomerInstrumentStatus.Bounced;
        row.EndorseeCompanyAccountId = Guid.NewGuid();
        row.Version = 3;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        row.EndorseeCompanyAccountId = context.Entry(row).Property(x => x.EndorseeCompanyAccountId).OriginalValue;
        row.EndorseePartyId = null;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        row.EndorseePartyId = context.Entry(row).Property(x => x.EndorseePartyId).OriginalValue;
        context.SaveChanges();

        // Never back to the portfolio, never endorsed from the bank.
        var atBank = Instrument();
        atBank.Status = (int)CustomerInstrumentStatus.AtBankForCollection;
        atBank.TreasuryAccountId = Guid.NewGuid();
        context.CustomerInstruments.Add(atBank);
        context.SaveChanges();
        atBank.Status = (int)CustomerInstrumentStatus.Endorsed;
        atBank.TreasuryAccountId = null;
        atBank.EndorseePartyId = Guid.NewGuid();
        atBank.EndorseeCompanyAccountId = Guid.NewGuid();
        atBank.Version = 2;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void The_endorsement_allocation_migration_creates_both_tables_and_its_Down_refuses_first_while_one_exists()
    {
        using var context = SqlModelContext();
        var design = context.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(CustomerInstrumentAllocationRow), typeof(CustomerInstrumentAllocationStateRow) })
        {
            var entity = context.Model.FindEntityType(type)!;
            Assert.Equal(FinanceDbContext.Schema, entity.GetSchema());
            Assert.Single(entity.GetDeclaredQueryFilters());
            Assert.DoesNotContain(entity.GetProperties(), property => property.ClrType == typeof(decimal));
            Assert.True(entity.FindProperty("Version")!.IsConcurrencyToken);
        }
        var bulk = context.Model.FindEntityType(typeof(CustomerInstrumentBulkSettlementRow))!;
        Assert.Equal(FinanceDbContext.Schema, bulk.GetSchema());
        Assert.Single(bulk.GetDeclaredQueryFilters());
        Assert.Equal(["CompanyId", "IdempotencyKeyHash"], bulk.FindPrimaryKey()!.Properties.Select(property => property.Name));

        var allocations = design.FindEntityType(typeof(CustomerInstrumentAllocationRow))!;
        Assert.Contains(allocations.GetCheckConstraints(), check => check.Name == "CK_CustomerInstrumentAllocations_Release"
            && check.Sql == FinanceDbContext.CustomerInstrumentAllocationReleaseCheck);
        Assert.Contains(allocations.GetCheckConstraints(), check => check.Name == "CK_CustomerInstrumentAllocations_Status"
            && check.Sql == FinanceDbContext.AllocationStatusCheck);
        Assert.False(allocations.FindProperty(nameof(CustomerInstrumentAllocationRow.EconomicDate))!.IsNullable);
        Assert.Contains(allocations.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(CustomerInstrumentRow));
        Assert.Contains(allocations.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(FinanceOpenItemRow));
        // The receipt allocation's keys keep their meaning: an endorsement never names a receipt source.
        Assert.DoesNotContain(allocations.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(ReceiptDraftRow));
        var states = design.FindEntityType(typeof(CustomerInstrumentAllocationStateRow))!;
        Assert.Equal(["CompanyId", "InstrumentId"], states.FindPrimaryKey()!.Properties.Select(property => property.Name));

        var migration = new AddCustomerInstrumentAllocations();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52573", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstrumentAllocations]", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstrumentAllocationStates]", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstrumentBulkSettlements]", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void The_endorsement_fx_and_transfer_migration_widens_the_checks_and_its_Down_refuses_first_with_52574()
    {
        // P2-f1d (SINAN-CEVAP 7578572430 items 1 and 2).
        using var context = SqlModelContext();
        var design = context.GetService<IDesignTimeModel>().Model;
        var allocations = design.FindEntityType(typeof(CustomerInstrumentAllocationRow))!;
        Assert.Contains(allocations.GetCheckConstraints(), check => check.Name == "CK_CustomerInstrumentAllocations_CrossCurrency"
            && check.Sql == FinanceDbContext.AllocationCrossCurrencyCheck);
        Assert.Contains(allocations.GetCheckConstraints(), check => check.Name == "CK_CustomerInstrumentAllocations_Beneficiary"
            && check.Sql == FinanceDbContext.AllocationBeneficiaryCheck);
        foreach (var name in new[] { nameof(CustomerInstrumentAllocationRow.ItemCurrencyId),
                     nameof(CustomerInstrumentAllocationRow.ItemAmountText), nameof(CustomerInstrumentAllocationRow.ExchangeRateText),
                     nameof(CustomerInstrumentAllocationRow.RateDay), nameof(CustomerInstrumentAllocationRow.AllocationPartyId),
                     nameof(CustomerInstrumentAllocationRow.AllocationAccountId) })
        {
            Assert.True(allocations.FindProperty(name)!.IsNullable, name);
        }

        Assert.Equal("varchar(64)", allocations.FindProperty(nameof(CustomerInstrumentAllocationRow.ItemAmountText))!.GetColumnType());
        var assignments = design.FindEntityType(typeof(FinancePartyBalanceAssignmentRow))!;
        Assert.Contains(assignments.GetCheckConstraints(), check => check.Name == "CK_PartyBalanceAssignments_Identity"
            && check.Sql == FinanceDbContext.PartyBalanceAssignmentIdentityCheck && check.Sql!.StartsWith("[Kind] IN (1,2,3,4) ", StringComparison.Ordinal));
        var facts = design.FindEntityType(typeof(FinanceRealizedExchangeDifferenceRow))!;
        Assert.Contains(facts.GetCheckConstraints(), check => check.Name == "CK_RealizedExchangeDifferences_Shape"
            && check.Sql == FinanceDbContext.RealizedExchangeDifferenceCheck
            && check.Sql!.StartsWith("[SourceKind] IN (1, 2, 3, 4, 5, 6) ", StringComparison.Ordinal));

        var migration = new AddEndorsementAllocationFxAndTransfer();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52574", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[CustomerInstrumentAllocations]", guard, StringComparison.Ordinal);
        Assert.Contains("[SourceKind] = 5", guard, StringComparison.Ordinal);
        Assert.Contains("[Kind] = 4", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData("amount")]
    [InlineData("item-side")]
    [InlineData("beneficiary")]
    [InlineData("release-twice")]
    [InlineData("release-without-kind")]
    [InlineData("release-before-date")]
    [InlineData("delete")]
    public void An_endorsement_allocation_is_released_once_with_its_facts_and_never_edited_or_deleted(string change)
    {
        using var context = MemoryContext();
        var allocation = new CustomerInstrumentAllocationRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, InstrumentId = Guid.NewGuid(), OpenItemId = Guid.NewGuid(),
            CurrencyId = Guid.NewGuid(), AmountText = "400.00", Status = 1, Version = 1, Reason = "SENTETIK dağıtım",
            EconomicDate = new DateOnly(2026, 10, 1), CreatedBy = "synthetic-actor", CreatedAtUtc = At,
        };
        context.CustomerInstrumentAllocations.Add(allocation);
        context.SaveChanges();

        void Release(int kind, DateOnly on)
        {
            allocation.Status = 2;
            allocation.Version = 2;
            allocation.ReleaseKind = kind;
            allocation.ReleasedBy = "synthetic-actor";
            allocation.ReleasedAtUtc = At;
            allocation.ReleaseReason = "SENTETIK karşılıksız";
            allocation.ReleaseEconomicDate = on;
        }

        switch (change)
        {
            case "amount":
                allocation.AmountText = "300.00";
                break;
            case "item-side":
                // P2-f1d: a release never rewrites the item side, its rate or its rate day (the receipt guard).
                Release((int)CustomerInstrumentAllocationReleaseKind.Command, new DateOnly(2026, 10, 2));
                allocation.ItemAmountText = "1";
                break;
            case "beneficiary":
                Release((int)CustomerInstrumentAllocationReleaseKind.Command, new DateOnly(2026, 10, 2));
                allocation.AllocationAccountId = Guid.NewGuid();
                break;
            case "release-twice":
                Release((int)CustomerInstrumentAllocationReleaseKind.Dishonour, new DateOnly(2026, 10, 2));
                context.SaveChanges();
                allocation.ReleaseReason = "changed";
                allocation.Version = 3;
                break;
            case "release-without-kind":
                Release((int)CustomerInstrumentAllocationReleaseKind.Command, new DateOnly(2026, 10, 2));
                allocation.ReleaseKind = null;
                break;
            case "release-before-date":
                Release((int)CustomerInstrumentAllocationReleaseKind.Command, new DateOnly(2026, 9, 30));
                break;
            default:
                context.CustomerInstrumentAllocations.Remove(allocation);
                break;
        }

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    private static CustomerInstrumentRow Instrument() => new()
    {
        Id = Guid.NewGuid(), CompanyId = CompanyA, Version = 1, Kind = (int)CustomerInstrumentKind.Cheque,
        Status = (int)CustomerInstrumentStatus.InPortfolio, PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(),
        SerialNumber = "SENTETIK-CEK-1", Drawer = "SENTETIK Keşideci", BankName = "SENTETIK Banka",
        DueOn = new DateOnly(2026, 10, 15), ReceivedOn = new DateOnly(2026, 9, 20), CurrencyId = Guid.NewGuid(),
        AmountText = "1000.00", ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1",
        StatusChangedOn = new DateOnly(2026, 9, 20), ReceivedBy = "synthetic-actor", ReceivedAtUtc = At,
        UpdatedBy = "synthetic-actor", UpdatedAtUtc = At,
    };

    private static FinanceDbContext MemoryContext()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"instrument-model-{Guid.NewGuid():N}").Options, company);
    }

    private static FinanceDbContext SqlModelContext()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
