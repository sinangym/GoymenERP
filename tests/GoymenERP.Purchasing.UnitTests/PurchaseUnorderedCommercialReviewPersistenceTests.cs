using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GoymenERP.Purchasing.UnitTests;

public sealed class PurchaseUnorderedCommercialReviewPersistenceTests
{
    [Fact]
    public void Review_identity_command_and_true_revision_receipt_bindings_are_unique_and_company_scoped()
    {
        using var db = Database(); var model = db.GetService<IDesignTimeModel>().Model;
        var review = model.FindEntityType(typeof(PurchaseUnorderedCommercialReviewRow))!;
        Assert.Equal(new[] { "CompanyId", "ReviewId" }, review.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.Contains(review.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "KeyHash"]));
        Assert.Contains(review.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(
            ["CompanyId", "InvoiceId", "InvoiceLineId", "InvoiceVersion", "AcceptanceId", "AcceptanceLineId", "AcceptanceVersion"]));
        Assert.Contains(review.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseIncomingInvoiceRevisionRow)
            && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "InvoiceId", "InvoiceVersion"]));
        Assert.Contains(review.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PurchaseUnorderedPhysicalReceiptRow)
            && x.Properties.Select(p => p.Name).SequenceEqual(["CompanyId", "AcceptanceId", "AcceptanceLineId"]));
        Assert.Single(review.GetDeclaredQueryFilters());
        Assert.DoesNotContain(review.GetProperties(), x => x.Name.Contains("Order", StringComparison.Ordinal));
        Assert.All(review.GetForeignKeys(), x => Assert.Equal(DeleteBehavior.Restrict, x.DeleteBehavior));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Native_review_history_cannot_be_updated_or_deleted(bool delete)
    {
        using var db = Database();
        var row = new PurchaseUnorderedCommercialReviewRow { CompanyId = Company, ReviewId = Guid.NewGuid() };
        db.Attach(row);
        if (delete) db.Remove(row); else row.CorrelationId = "rewritten";
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Invalid_retained_review_is_refused_before_any_database_write()
    {
        using var db = Database();
        db.Add(new PurchaseUnorderedCommercialReviewRow { CompanyId = Company, ReviewId = Guid.NewGuid(), RecordJson = "{}", RecordHash = new string('0', 64) });
        Assert.Throws<PurchasingServiceException>(() => db.SaveChanges());
    }
    private static readonly Guid Company = Guid.Parse("39e44a13-1111-4111-8111-000000000001");
    private static PurchasingDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }
}
