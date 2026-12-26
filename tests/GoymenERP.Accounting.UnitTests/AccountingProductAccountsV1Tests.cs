using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Codes = GoymenERP.Modules.Accounting.Application.AccountingProductAccountCodesV1;
using Effect = GoymenERP.Modules.Accounting.Application.AccountingProductAccountEffectV1;
using Status = GoymenERP.Modules.Accounting.Application.AccountingRuleDecisionStatusV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>KIM-D152/D153. Every product, place and account is SENTETIK.</summary>
public sealed class AccountingProductAccountsV1Tests
{
    private static readonly Guid Company = Guid.NewGuid(), Product = Guid.NewGuid(), Warehouse = Guid.NewGuid(), Branch = Guid.NewGuid();

    [Theory]
    [InlineData("150.01", "150", null)]
    [InlineData("150-02", "150", null)]
    [InlineData("150", "150", Codes.HasSubAccounts)]
    [InlineData("152", "152", null)]
    [InlineData("1501", "150", Codes.WrongClass)]
    [InlineData("150.01", "152", Codes.WrongClass)]
    [InlineData("none", "150", Codes.AccountUnknown)]
    public void An_account_carries_a_role_only_when_it_is_of_that_class_and_has_nothing_under_it(string code, string role, string? issue)
    {
        var rows = new[] { "150", "150.01", "150-02", "1501", "152", "1520" }.ToDictionary(item => item, _ => Guid.NewGuid());
        var plan = new AccountPlanMirrorV1(Company, "SENTETIK", new string('A', 64), Guid.NewGuid(), DateTimeOffset.UtcNow,
            rows.Select(row => new AccountPlanMirrorRowV1(new AccountRef(Company, row.Value), row.Key, "SENTETIK " + row.Key)));
        Assert.Equal(issue, AccountingProductAccountRulesV1.Issue(plan, rows.GetValueOrDefault(code, Guid.NewGuid()), role, out var found));
        Assert.Equal(issue == Codes.AccountUnknown ? null : code, found);
    }

    /// <summary>The order is fixed: warehouse, branch, general; in each the latest first day that has come.</summary>
    [Fact]
    public void The_nearest_rule_in_force_answers_and_an_ended_one_hands_over_to_the_next_wider()
    {
        var general = Rule(new(2027, 1, 1));
        var later = Rule(new(2027, 6, 1), Effect.NotApplicable);
        var branch = Rule(new(2027, 2, 1), branch: Branch);
        var warehouse = Rule(new(2027, 3, 1), warehouse: Warehouse);
        var ended = Rule(new(2027, 4, 1), Effect.Ended, warehouse: Warehouse);
        var proposed = Rule(new(2027, 1, 15), status: Status.Proposed);
        AccountingProductAccountRuleV1[] all = [later, ended, proposed, general, warehouse, branch];

        Assert.Null(At(new(2026, 12, 31), Warehouse, Branch));
        Assert.Same(general, At(new(2027, 1, 20), Warehouse, Branch));
        Assert.Same(branch, At(new(2027, 2, 1), Warehouse, Branch));
        Assert.Same(warehouse, At(new(2027, 3, 31), Warehouse, Branch));
        Assert.Same(branch, At(new(2027, 4, 1), Warehouse, Branch));
        Assert.Same(general, At(new(2027, 5, 31), Warehouse, null));
        Assert.Same(later, At(new(2027, 6, 1), null, null));
        Assert.Same(general, At(new(2027, 5, 31), Guid.NewGuid(), Guid.NewGuid()));

        AccountingProductAccountRuleV1? At(DateOnly day, Guid? place, Guid? office) => AccountingProductAccountRulesV1.InForce(all, day, place, office);
    }

    [Fact]
    public void A_product_group_belongs_to_a_stock_row_only_and_the_scrap_accounts_are_two_rows()
    {
        var (account, family) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Null(Check(new("product-stock", "150", null, null, null, account), new("product-stock", "150", null, null, null, account, ProductFamilyId: family),
            new("production-cost", "scrap-value", null, null, null, account), new("production-cost", "scrap-expense", null, null, null, account)));
        Assert.Equal("rows[0].productFamilyId", Check(new AccountingPostingAccountMappingRowRequestV1("production-cost", "reflection", null, null, null, account, ProductFamilyId: family)));
        Assert.Equal("rows[0].productFamilyId", Check(new AccountingPostingAccountMappingRowRequestV1("product-stock", "150", null, null, null, account, ProductFamilyId: Guid.Empty)));
        Assert.Equal("rows[0].mappingKey", Check(new AccountingPostingAccountMappingRowRequestV1("product-stock", "157", null, null, null, account)));

        static string? Check(params AccountingPostingAccountMappingRowRequestV1[] rows) => AccountingPostingAccountMappingPayloadV1.Validate(rows, out _)?.Field;
    }

    /// <summary>One reader: a voucher path that opens the rule tables or the group rows itself is caught here.</summary>
    [Fact]
    public void Only_the_product_account_reader_opens_the_rule_tables()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var files = Directory.EnumerateFiles(Path.Combine(root!.FullName, "src", "backend"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin" or "Migrations")).Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path))).ToArray();

        Assert.Equal(["AccountingDbContext.ProductAccounts.cs", "AccountingProductAccountStoreV1.cs"], Naming("ProductAccountRules"));
        Assert.Equal(["AccountingDbContext.ProductAccounts.cs", "AccountingPostingAccountMappingStoreV1.ProductAccounts.cs", "AccountingProductAccountStoreV1.cs"],
            Naming("AccountPostingMarks"));
        Assert.Equal(["AccountingPostingAccountMappingStoreV1.ProductAccounts.cs", "AccountingProductAccountStoreV1.cs"], Naming("ReadProductStockTemplateAsync"));
        Assert.Equal(["AccountingDbContext.cs", "AccountingPostingAccountMappingStoreV1.DecisionRead.cs", "AccountingPostingAccountMappingStoreV1.FinanceAccounts.cs",
            "AccountingPostingAccountMappingStoreV1.ProductAccounts.cs", "AccountingPostingAccountMappingStoreV1.cs"], Naming("PostingAccountMappingRows"));

        string[] Naming(string table) => [.. files.Where(file => System.Text.RegularExpressions.Regex.IsMatch(file.Text, $@"(\.|\[|\s){table}\b(?!V1)"))
            .Select(file => file.Name).Order(StringComparer.Ordinal)];
    }

    private static AccountingProductAccountRuleV1 Rule(DateOnly from, Effect effect = Effect.Account, Guid? warehouse = null, Guid? branch = null,
        Status status = Status.Approved) => new(Guid.NewGuid(), Product, "150", warehouse, branch, effect, null, null, from, "SENTETIK", status, 2, Guid.NewGuid(),
            DateTimeOffset.UtcNow, null, null, null);
}
