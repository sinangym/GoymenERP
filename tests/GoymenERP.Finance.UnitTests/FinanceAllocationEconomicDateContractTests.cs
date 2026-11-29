using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Finance.UnitTests;

public sealed class FinanceAllocationEconomicDateContractTests
{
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

    [Fact]
    public void Both_native_allocation_rows_use_nullable_date_columns_and_keep_unknown_history_without_backfill()
    {
        var company = new CompanyContext(); company.Set(Guid.NewGuid());
        using var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer("Server=invalid;Database=NOT_ENV;").Options, company);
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
