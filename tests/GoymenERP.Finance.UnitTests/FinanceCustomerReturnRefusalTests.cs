using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>KT-16: the stored refusal of a customer return.</summary>
public sealed class FinanceCustomerReturnRefusalTests
{
    [Fact]
    public void Only_a_cancelled_original_invoice_is_a_permanent_reason()
    {
        // Every code the acceptance can answer; a code added later is temporary until somebody decides otherwise.
        var codes = typeof(FinanceInvoiceAcceptanceService)
            .GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(field => field.IsLiteral && field.Name.EndsWith("Code", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!).Append("finance_a_code_of_tomorrow").ToArray();
        Assert.Contains(FinanceInvoiceAcceptanceService.InvoiceCancelledCode, codes);
        Assert.Equal([FinanceInvoiceAcceptanceService.InvoiceCancelledCode], codes.Where(code =>
            FinanceCustomerReturnRefusalRow.PermanenceOf(code) == FinanceCustomerReturnRefusalPermanenceV1.Permanent));
    }

    [Fact]
    public void The_model_keeps_one_order_of_refusals_per_return_and_the_Down_stops_while_one_is_stored()
    {
        var company = new CompanyContext();
        company.Set(Guid.NewGuid());
        using var database = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer("Server=unused;Database=unused").Options, company);
        var model = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<IDesignTimeModel>(database).Model;
        var refusal = model.FindEntityType(typeof(FinanceCustomerReturnRefusalRow))!;
        Assert.Equal([FinanceDbContext.CustomerReturnRefusalPermanenceCheck, FinanceDbContext.CustomerReturnRefusalTextCheck],
            refusal.GetCheckConstraints().OrderBy(check => check.Name, StringComparer.Ordinal).Select(check => check.Sql));
        Assert.Equal(["CompanyId", "DocumentId", "Sequence"],
            Assert.Single(refusal.GetIndexes(), index => index.IsUnique).Properties.Select(property => property.Name));
        Assert.NotEmpty(refusal.GetDeclaredQueryFilters());

        var migration = new AddCustomerReturnRefusals();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Contains("THROW 52702", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }
}
