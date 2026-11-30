using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

public sealed class FinanceAllocationEconomicDateContractTests
{
    [Theory]
    [InlineData(false, -1)][InlineData(true, -1)]
    [InlineData(false, 0)][InlineData(true, 0)]
    [InlineData(false, 1)][InlineData(true, 1)]
    [InlineData(false, null)][InlineData(true, null)]
    public void Release_cannot_predate_a_known_allocation_and_preserves_unknown_history(bool payment, int? dayOffset)
    {
        var company = Guid.NewGuid(); var currency = Guid.NewGuid(); var source = Guid.NewGuid();
        var id = Guid.NewGuid(); var originalDate = new DateOnly(2026, 11, 30);
        var item = new FinanceOpenItemRow { Id = Guid.NewGuid(), CompanyId = company, CurrencyId = currency,
            Direction = payment ? FinanceOpenItemDirectionCodes.Payable : FinanceOpenItemDirectionCodes.Receivable,
            OriginalAmountText = "100.00", OutstandingAmountText = "75.00", Status = FinanceOpenItemStatuses.Open, Version = 2 };
        var request = new ReleaseFinanceAllocationRequest(id, "1", "2", "SENTETIK",
            dayOffset.HasValue ? originalDate.AddDays(dayOffset.Value) : originalDate.AddDays(-1));
        DateOnly? economicDate = dayOffset.HasValue ? originalDate : null;
        FinanceAllocationMutation Release() => payment
            ? FinanceAllocationPolicy.ReleasePayment(new FinancePaymentAllocationRow { Id = id, CompanyId = company,
                PaymentId = source, OpenItemId = item.Id, CurrencyId = currency, AmountText = "25.00", Version = 1,
                Status = FinanceAllocationStatuses.Active, EconomicDate = economicDate }, item,
                new FinancePaymentAllocationStateRow { CompanyId = company, PaymentId = source, CurrencyId = currency,
                    OriginalAmountText = "100.00", UnallocatedAmountText = "75.00", Version = 1 }, request)
            : FinanceAllocationPolicy.Release(new FinanceAllocationRow { Id = id, CompanyId = company,
                SourceId = source, OpenItemId = item.Id, CurrencyId = currency, AmountText = "25.00", Version = 1,
                Status = FinanceAllocationStatuses.Active, EconomicDate = economicDate }, item,
                new FinanceSourceAllocationStateRow { CompanyId = company, SourceId = source, CurrencyId = currency,
                    OriginalAmountText = "100.00", UnallocatedAmountText = "75.00", Version = 1 }, request);

        if (dayOffset < 0)
        {
            var exception = Assert.Throws<FinanceAllocationPolicyException>(() => Release());
            Assert.Equal("economicDate", exception.Field);
            Assert.Equal("finance_allocation_economic_date_invalid", exception.Code);
        }
        else
        {
            var result = Release();
            Assert.Equal("100.00", result.SourceUnallocated);
            Assert.Equal("100.00", result.OpenItemOutstanding);
        }
    }

    [Fact]
    public void Migration_retains_unknown_history_and_refuses_dated_fact_loss_before_dropping_columns()
    {
        var migration = new RetainAllocationEconomicDates();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var columns = migration.UpOperations.OfType<AddColumnOperation>().ToArray();
        Assert.Equal(4, columns.Length);
        Assert.All(columns, column => {
            Assert.Equal("finance", column.Schema); Assert.Equal("date", column.ColumnType);
            Assert.True(column.IsNullable); Assert.Null(column.DefaultValue); Assert.Null(column.DefaultValueSql);
        });
        Assert.Equal(2, migration.UpOperations.OfType<AddCheckConstraintOperation>().Count());
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52453", guard, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[Allocations]", guard, StringComparison.Ordinal);
        Assert.Contains("[finance].[PaymentAllocations]", guard, StringComparison.Ordinal);
        Assert.Contains("[EconomicDate] IS NOT NULL OR [ReleaseEconomicDate] IS NOT NULL", guard, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_dates_keep_the_exact_legacy_create_and_release_JSON_hash_input_shape()
    {
        var allocation = Guid.NewGuid(); var source = Guid.NewGuid(); var item = Guid.NewGuid();
        var json = FinanceJson.CreateOptions();
        Assert.Equal(JsonSerializer.Serialize(new { allocationId = allocation, sourceId = source, expectedSourceVersion = "3",
            openItemId = item, expectedOpenItemVersion = "1", amount = "25.00", reason = "SENTETIK" }, json),
            JsonSerializer.Serialize(new CreateFinanceAllocationRequest(allocation, source, "3", item, "1", "25.00", "SENTETIK"), json));
        Assert.Equal(JsonSerializer.Serialize(new { allocationId = allocation, paymentId = source, expectedPaymentVersion = "3",
            openItemId = item, expectedOpenItemVersion = "1", amount = "25.00", reason = "SENTETIK" }, json),
            JsonSerializer.Serialize(new CreateFinancePaymentAllocationRequest(allocation, source, "3", item, "1", "25.00", "SENTETIK"), json));
        Assert.Equal(JsonSerializer.Serialize(new { allocationId = allocation, expectedAllocationVersion = "1", expectedOpenItemVersion = "2", reason = "SENTETIK" }, json),
            JsonSerializer.Serialize(new ReleaseFinanceAllocationRequest(allocation, "1", "2", "SENTETIK"), json));
    }

    [Theory]
    [InlineData(false, false)][InlineData(true, false)][InlineData(false, true)][InlineData(true, true)]
    public void DateOnly_minimum_is_not_an_economic_fact_on_either_native_create_or_release(bool payment, bool release)
    {
        var company = Guid.NewGuid(); var account = Guid.NewGuid(); var currency = Guid.NewGuid(); var sourceId = Guid.NewGuid(); var itemId = Guid.NewGuid(); var id = Guid.NewGuid();
        var item = new FinanceOpenItemRow { Id = itemId, CompanyId = company, CompanyAccountId = account, CurrencyId = currency,
            Direction = payment ? FinanceOpenItemDirectionCodes.Payable : FinanceOpenItemDirectionCodes.Receivable,
            OriginalAmountText = "100.00", OutstandingAmountText = release ? "75.00" : "100.00", Status = FinanceOpenItemStatuses.Open, Version = release ? 2 : 1 };
        var exception = Assert.Throws<FinanceAllocationPolicyException>(() =>
        {
            if (release && payment) FinanceAllocationPolicy.ReleasePayment(new FinancePaymentAllocationRow { Id = id, CompanyId = company,
                PaymentId = sourceId, OpenItemId = itemId, CurrencyId = currency, AmountText = "25.00", Version = 1, Status = FinanceAllocationStatuses.Active },
                item, new FinancePaymentAllocationStateRow { CompanyId = company, PaymentId = sourceId, CurrencyId = currency,
                    OriginalAmountText = "100.00", UnallocatedAmountText = "75.00", Version = 1 }, new(id, "1", "2", "SENTETIK", default(DateOnly)));
            else if (release) FinanceAllocationPolicy.Release(new FinanceAllocationRow { Id = id, CompanyId = company,
                SourceId = sourceId, OpenItemId = itemId, CurrencyId = currency, AmountText = "25.00", Version = 1, Status = FinanceAllocationStatuses.Active },
                item, new FinanceSourceAllocationStateRow { CompanyId = company, SourceId = sourceId, CurrencyId = currency,
                    OriginalAmountText = "100.00", UnallocatedAmountText = "75.00", Version = 1 }, new(id, "1", "2", "SENTETIK", default(DateOnly)));
            else if (payment) FinanceAllocationPolicy.CreatePayment(new ManualBankPaymentRow { Id = sourceId, CompanyId = company,
                CompanyAccountId = account, CurrencyId = currency, AmountText = "100.00", Version = 3, Status = ManualBankPaymentStatuses.Recorded },
                item, null, new(id, sourceId, "3", itemId, "1", "25.00", "SENTETIK", EconomicDate: default(DateOnly)));
            else FinanceAllocationPolicy.Create(new ReceiptDraftRow { Id = sourceId, CompanyId = company,
                CompanyAccountId = account, CurrencyId = currency, AmountText = "100.00", Version = 3, Stage = ReceiptStages.Recorded },
                item, null, new(id, sourceId, "3", itemId, "1", "25.00", "SENTETIK", EconomicDate: default(DateOnly)));
        });
        Assert.Equal("economicDate", exception.Field); Assert.Equal("finance_allocation_economic_date_invalid", exception.Code);
    }

    [Theory]
    [InlineData(false, "create-min")][InlineData(true, "create-min")]
    [InlineData(false, "release-min")][InlineData(true, "release-min")]
    [InlineData(false, "active-release")][InlineData(true, "active-release")]
    public async Task Native_EF_entry_refuses_invalid_economic_date_or_release_date_without_a_release_before_any_SQL(bool payment, string fault)
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        await using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer("Server=invalid;Database=NOT_ENV;").Options, company);
        DateOnly? date = fault == "create-min" ? default(DateOnly) : null;
        DateOnly? release = fault == "release-min" ? default(DateOnly) : fault == "active-release" ? new DateOnly(2026, 12, 5) : null;
        var status = fault == "release-min" ? FinanceAllocationStatuses.Released : FinanceAllocationStatuses.Active;
        object retained;
        if (payment)
        {
            retained = new FinancePaymentAllocationRow { Id = Guid.NewGuid(), CompanyId = company.CompanyId,
                PaymentId = Guid.NewGuid(), OpenItemId = Guid.NewGuid(), CurrencyId = Guid.NewGuid(),
                AmountText = "25.00", Reason = "SENTETIK", CreatedBy = "SENTETIK", Status = status, Version = 1,
                EconomicDate = date, ReleaseEconomicDate = release };
            db.Add(retained);
        }
        else
        {
            retained = new FinanceAllocationRow { Id = Guid.NewGuid(), CompanyId = company.CompanyId,
                SourceId = Guid.NewGuid(), OpenItemId = Guid.NewGuid(), CurrencyId = Guid.NewGuid(),
                AmountText = "25.00", Reason = "SENTETIK", CreatedBy = "SENTETIK", Status = status, Version = 1,
                EconomicDate = date, ReleaseEconomicDate = release };
            db.Add(retained);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Same(retained, Assert.Single(db.ChangeTracker.Entries()).Entity);
        Assert.Equal(EntityState.Added, db.Entry(retained).State);
    }

    [Fact]
    public void Both_native_allocation_rows_use_nullable_date_columns_and_keep_unknown_history_without_backfill()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer("Server=invalid;Database=NOT_ENV;").Options, company);
        Assert.False(db.Database.HasPendingModelChanges());
        var model = db.GetService<IDesignTimeModel>().Model;
        foreach (var type in new[] { typeof(FinanceAllocationRow), typeof(FinancePaymentAllocationRow) })
        {
            var entity = model.FindEntityType(type)!;
            foreach (var name in new[] { "EconomicDate", "ReleaseEconomicDate" })
            { var property = entity.FindProperty(name)!; Assert.True(property.IsNullable); Assert.Equal("date", property.GetColumnType()); }
            Assert.Contains(entity.GetCheckConstraints(), x => x.Sql == FinanceDbContext.AllocationEconomicDatesCheck);
        }
    }
}
