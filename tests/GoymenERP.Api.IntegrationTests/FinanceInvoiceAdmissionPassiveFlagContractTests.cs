namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D99 (3): only an in-process producer adapter may state that an invoice closes an earlier document. The admission is not an
/// HTTP surface, so the published contract has no field a caller could send it with.
/// </summary>
public sealed class FinanceInvoiceAdmissionPassiveFlagContractTests
{
    [Fact]
    public void No_published_HTTP_contract_carries_the_earlier_document_statement()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "contracts", "openapi", "goymen-erp-v1.json")))
            root = root.Parent;
        Assert.NotNull(root);
        var contract = File.ReadAllText(Path.Combine(root.FullName, "contracts", "openapi", "goymen-erp-v1.json"));
        Assert.DoesNotContain("closesEarlierDocument", contract, StringComparison.OrdinalIgnoreCase);
        var built = Path.Combine(root.FullName, "artifacts", "openapi.json");
        if (File.Exists(built))
            Assert.DoesNotContain("closesEarlierDocument", File.ReadAllText(built), StringComparison.OrdinalIgnoreCase);
    }
}
