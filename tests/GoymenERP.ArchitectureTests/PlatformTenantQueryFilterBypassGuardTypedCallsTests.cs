using System.Text.RegularExpressions;

namespace GoymenERP.ArchitectureTests;

public sealed partial class PlatformTenantQueryFilterBypassGuardTests
{
    // Exact reviewed typed calls only: every other token still goes through the existing zero-allowlist scanners.
    private static readonly IReadOnlyDictionary<string, ReviewedTypedCallSource> ReviewedTypedCallSources =
        new Dictionary<string, ReviewedTypedCallSource>(StringComparer.Ordinal)
        {
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/GoymenERP.Api/Endpoints/AiCriticalRoleRequestPreparationEndpoints.cs"] = new("0768cd1d968eb6a0f4ef8827797125b9391bed1af4e3c16fa86c11d74521d884",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 1),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/GoymenERP.Api/Endpoints/AiRoleAssignmentFormPreparationEndpoints.cs"] = new("783217eebdb6b892b623cf3bd29fb9ac11a8d214e2e8f4c7e70312bed63e76c1",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 1),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/GoymenERP.Api/Ai/Evaluation/AiEvalRunner.cs"] = new("34b41dfdb1caa3bcac9ed101e3d111b8f36aa9e176acf1e212cbaabd2f5de26f",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 1),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/GoymenERP.Api/Ai/Evaluation/AiEvalSetV1.cs"] = new("711ee131d17dbff68d106238fedbd035cca13c47a85bc32aba5c8fe81f9441b5",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 4),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/GoymenERP.Api/Ai/Knowledge/AiDecisionIndex.cs"] = new("56117a224ee4752532b861eff5fa7cb23515f64f516c8f0c8146c897c3e7128a",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 14),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/GoymenERP.Api/Ai/Knowledge/AiReleaseKnowledge.cs"] = new("f8033767cd7a3af4fc048488785da76c8be4d6e82e45d2f5f52db24dd2ec21e1",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 9),
            ]),
            // Microsoft.EntityFrameworkCore tracked EntityEntry.OriginalValues (PropertyValues), not reflection.
            ["src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingDbContext.FiscalCorrections.cs"] = new("64eb0fa81f5957e3c9121d0dabe925d8150ba00c3b73f1448f7827249ff2a097",
            [
                new("\\b(?:(?:entry|parent)\\s*\\.\\s*OriginalValues|original)\\s*\\.\\s*(?<api>GetValue)\\s*<|\\b(?:image|before|line|x)\\s*[!?]?\\s*\\[[^\\]]+\\]\\s*[!?]?\\s*\\.\\s*(?<api>GetValue)\\s*<", 2),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/Modules/Identity/GoymenERP.Modules.Identity.Infrastructure/Services/IdentityAccessAssignmentService.DecisionReceipt.cs"] = new("d2b3abbb6a3cccae31edd4f4239491fb90958ccd0c4f18f629fb0abde13a5b44",
            [
                new("\\b(?:(?:entry|parent)\\s*\\.\\s*OriginalValues|original)\\s*\\.\\s*(?<api>GetValue)\\s*<|\\b(?:image|before|line|x)\\s*[!?]?\\s*\\[[^\\]]+\\]\\s*[!?]?\\s*\\.\\s*(?<api>GetValue)\\s*<", 3),
            ]),
            // Microsoft.EntityFrameworkCore tracked EntityEntry.OriginalValues (PropertyValues), not reflection.
            ["src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchasingDbContext.ServiceMemberships.cs"] = new("b37a5ba11818bf4876830941e393a97db4cf58fcfe5af856766e43ec2c073012",
            [
                new("\\b(?:(?:entry|parent)\\s*\\.\\s*OriginalValues|original)\\s*\\.\\s*(?<api>GetValue)\\s*<|\\b(?:image|before|line|x)\\s*[!?]?\\s*\\[[^\\]]+\\]\\s*[!?]?\\s*\\.\\s*(?<api>GetValue)\\s*<", 2),
            ]),
            // Fixed-member expression tree, exact company/order/version bounded64-child batches; semantic closedproof required
            ["src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchasingStore.MixedOrderReceipt.cs"] = new("2dd00104ccf2e725ea31ad86bf1bc618c09bc03298748fab88a2772a96574969",
            [
                new("\\busing\\s+(?<api>System\\s*\\.\\s*Linq\\s*\\.\\s*Expressions)\\s*;", 1),
            ]),
            // Fixed-member expression tree, exact company/order/version bounded64-child batches; semantic closedproof required
            ["src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchasingStore.MixedServicePriceReceipt.cs"] = new("3ecc02762665ad98cd12c30dcc1a4248462aea8590668c226a92ca21cfe1391c",
            [
                new("\\busing\\s+(?<api>System\\s*\\.\\s*Linq\\s*\\.\\s*Expressions)\\s*;", 1),
                new("\\b(?:(?:entry|parent)\\s*\\.\\s*OriginalValues|original)\\s*\\.\\s*(?<api>GetValue)\\s*<|\\b(?:image|before|line|x)\\s*[!?]?\\s*\\[[^\\]]+\\]\\s*[!?]?\\s*\\.\\s*(?<api>GetValue)\\s*<", 3),
            ]),
            // Fixed-member expression tree, exact company/order/version bounded64-child batches; semantic closedproof required
            ["src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchasingStore.MixedSupplierReceipt.cs"] = new("6c7d37a35a6383a6be1c55e42a750e1aea934ae2418eb85dbf747e95b4c6552c",
            [
                new("\\busing\\s+(?<api>System\\s*\\.\\s*Linq\\s*\\.\\s*Expressions)\\s*;", 1),
                new("\\b(?:(?:entry|parent)\\s*\\.\\s*OriginalValues|original)\\s*\\.\\s*(?<api>GetValue)\\s*<|\\b(?:image|before|line|x)\\s*[!?]?\\s*\\[[^\\]]+\\]\\s*[!?]?\\s*\\.\\s*(?<api>GetValue)\\s*<", 7),
            ]),
            // System.Text.Json JsonElement/JsonNode scalar access; exact source pins its parse and receiver declarations.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/Persistence/SalesStore.RemainderDecisionReceipt.cs"] = new("c490b81486cb2696298d5283ee0e892bb042a5aa7111ad694a9aeeb4ba116cd1",
            [
                new("\\b(?:doc\\s*\\.\\s*RootElement|link|root|callElement|element|source|scope|oldLine|line)\\s*\\.\\s*(?<api>GetProperty)\\s*\\(", 6),
            ]),
            // Microsoft.EntityFrameworkCore tracked EntityEntry.OriginalValues (PropertyValues), not reflection.
            // +1 native OriginalValues State read admits owner soft-delete of overseer-closed entries; no reflection. K3 pending.
            ["src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Persistence/WorkDbContext.AssistantMemory.cs"] = new("8a3da9252eb3629a70a03bcb6c2a88fa3688198777c87fdfe78cee6495fd1f7b",
            [
                new("\\b(?:(?:entry|parent)\\s*\\.\\s*OriginalValues|original)\\s*\\.\\s*(?<api>GetValue)\\s*<|\\b(?:image|before|line|x)\\s*[!?]?\\s*\\[[^\\]]+\\]\\s*[!?]?\\s*\\.\\s*(?<api>GetValue)\\s*<", 21),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/AiAskService.ExternalReadPilot.cs"] = new("d00651f73a6fa39f7041f5606f3d05e08d165289aa0c3738ef07965491a740ca",
            [
                new("\\b(?:catalog|decisionIndex|index|package|ReportingCatalogV1)(?<api>\\s*\\.\\s*Find)\\s*\\(", 1),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/Email/AiApprovedEmailServiceV1.cs"] = new("f8711d8f6a91692725a51acc24165c4cf7a060414bd41ebdc7ecacff56ca77be",
            [
                new("\\bowner(?<api>\\s*\\.\\s*FindAsync)\\s*\\(", 2),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/Evaluation/AiEvalDataClassifierV1.cs"] = new("7fdefcd7dd77d2efd9d81b9fe240f5dd01eb04902f214af4bd0e7b1168c4976f",
            [
                new("\\b(?:catalog|decisionIndex|index|package|ReportingCatalogV1)(?<api>\\s*\\.\\s*Find)\\s*\\(", 1),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/Knowledge/DecisionLookupAiTool.cs"] = new("b931692a8dbf5c4a038d12a807371a691b43e5b3b5e983a4ab66b6225d231ff0",
            [
                new("\\b(?:catalog|decisionIndex|index|package|ReportingCatalogV1)(?<api>\\s*\\.\\s*Find)\\s*\\(", 1),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/Knowledge/ReleaseKnowledgeLookupAiTool.cs"] = new("f7dc2517306777de0e32abcc89843d44d6e4299ea4d84854e8682d296d3b0260",
            [
                new("\\b(?:catalog|decisionIndex|index|package|ReportingCatalogV1)(?<api>\\s*\\.\\s*Find)\\s*\\(", 1),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/Pilot/AiExternalReadPilotAdmissionV1.cs"] = new("ce01d57f6fa0a5a35c4b8b44b82e494242625e10f2ae6d92df7866d1711b7d7f",
            [
                new("\\b(?:catalog|decisionIndex|index|package|ReportingCatalogV1)(?<api>\\s*\\.\\s*Find)\\s*\\(", 3),
            ]),
            // AiToolCatalog / AiDecisionIndex / AiReleaseKnowledge / IAiApprovedEmailOwner / ReportingCatalogV1 native read, not DbSet.Find.
            ["src/backend/GoymenERP.Api/Ai/Tools/ReportingOtifAiToolV1.cs"] = new("d8e5df15237a38d1d9c3eb06d7c05cc0c917c5fdaaf06a6b0137eed7c27f4bfd",
            [
                new("\\b(?:catalog|decisionIndex|index|package|ReportingCatalogV1)(?<api>\\s*\\.\\s*Find)\\s*\\(", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            // Coherent priced-preview authority helper; same one catch-type token, no database admission.
            ["src/backend/GoymenERP.Api/WorkRuntime/WorkDecisionHostV1.SalesContractDiscount.cs"] = new("50136a56a1170ebffa763bdc16c55c68c26b6f3bd2ed56b8d8ac05be213512ee",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            // Coherent priced-preview authority helper; same one catch-type token, no database admission.
            ["src/backend/GoymenERP.Api/WorkRuntime/WorkDecisionHostV1.SalesDiscount.cs"] = new("bb8f9937de58da40bbfbfeafc8fe43d1e59124071f7033daf8f92e7ef81665b7",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            // Coherent priced-preview authority helper; same one catch-type token, no database admission.
            ["src/backend/GoymenERP.Api/WorkRuntime/WorkDecisionHostV1.SalesPriceFloor.cs"] = new("8f438f941da429d46f80816665bb449aca5f6d62b93b5ed1269fa3506e3fbe3a",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/CashExchangeBookValueServiceV1.DecisionRead.cs"] = new("4c58afc9a81dd10bde3063fe3dca5d2392a039c27e0db16f927f7df37fdb87be",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // FinanceDbContext.BankTransactionClaims / InventoryDbContext.ExactCostPools,PhysicalBalances tracked rows; actual CompanyId predicate retained.
            ["src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/FinanceBankTransactionClaimV1.cs"] = new("a66fdb80638d1f2b91f0c8bc41091b61d9d64eff11702b68fbd2e17676ca2a70",
            [
                new("\\b(?:db\\s*\\.\\s*BankTransactionClaims|dbContext\\s*\\.\\s*(?:ExactCostPools|PhysicalBalances))(?<api>\\s*\\.\\s*Local)\\b", 1),
            ]),
            // FinanceDbContext.BankTransactionClaims / InventoryDbContext.ExactCostPools,PhysicalBalances tracked rows; actual CompanyId predicate retained.
            ["src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/InventoryStore.BaseUnitCosting.cs"] = new("acae9ccafa579a58227334a74968de6e8f55e3970b176d47af185af30635cb5e",
            [
                new("\\b(?:db\\s*\\.\\s*BankTransactionClaims|dbContext\\s*\\.\\s*(?:ExactCostPools|PhysicalBalances))(?<api>\\s*\\.\\s*Local)\\b", 2),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesContractService.DiscountDecisionRead.cs"] = new("0c9d5bd63eda355fd16b55a25b0de86b563cfaa184d7e307f44137610c2f115c",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesCustomerReturnService.DecisionRead.cs"] = new("4d2783aa2c466c8e0db65d049f1e9d182dd7b8f1ca784ff3585385b62c666bbf",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 2),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesDraftService.DiscountDecisionRead.cs"] = new("af2b89ba52a998ff9b6ec0479f01e53c06a2e0172f0a9835c9d940f94f03dab0",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 2),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesDraftService.DiscountOriginalVersion.cs"] = new("edef039291d6cd74f5cbc95a7a9136a5bc49c593e5a2d43ce41eb864a5e72b82",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesDraftService.OverDeliveryRequestDecisionRead.cs"] = new("799140ccad5e30d3be3d34891f4ff5d84f2c8dc40a9272411c73da9794ea257f",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 2),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesDraftService.PriceFloorDecisionRead.cs"] = new("ff77af829777b65750ce1365de964ae807d4340ac9be60113de6472b079579bf",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 2),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesDraftService.PriceFloorOriginalVersion.cs"] = new("2bf4d53365d468a44c7b039cd59e4b978968a366cf22b8551d04cc1ca34bb271",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesDraftService.RemainderDecisionRead.cs"] = new("67ade952de0c83ac2af87892e27fa046adce0989763f955a2f2c6d9f5ae07e5e",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 3),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Application/SalesRiskExceptionService.DecisionRead.cs"] = new("5a8ff207eaa4e3c0cd4d50b4b5e3f13639d3728a632565f833abf062affd635c",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
            // System.Data.Common.DbException appears solely as a native catch/filter type; no connection or command admission.
            ["src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/WorkInbox/SalesRemainderChangeWorkInboxSourceV1.cs"] = new("71212c4e397bd8bc2f2897ea09a610b421052a5e4f3833ce8de58db994621f3c",
            [
                new("(?<api>System\\s*\\.\\s*Data\\s*\\.\\s*Common)\\s*\\.\\s*DbException\\b", 1),
            ]),
        };

    private sealed record ReviewedTypedCallSource(string Fingerprint, IReadOnlyList<ReviewedTypedCallRule> Rules);
    private sealed record ReviewedTypedCallRule(string ReceiverPattern, int Count);

    private static HashSet<int> ReviewedTypedCallOffsets(string path, string source, string searchableSource,
        ICollection<string> errors)
    {
        var offsets = new HashSet<int>();
        if (!ReviewedTypedCallSources.TryGetValue(NormalizeRepositoryPath(path), out var reviewed)) return offsets;
        if (!string.Equals(ComputeReviewedSourceFingerprint(source), reviewed.Fingerprint, StringComparison.Ordinal))
        {
            errors.Add($"Reviewed typed-call source fingerprint changed: {NormalizeRepositoryPath(path)}");
            return offsets;
        }
        foreach (var rule in reviewed.Rules)
        {
            var matches = Regex.Matches(searchableSource, rule.ReceiverPattern, RegexOptions.CultureInvariant)
                .Cast<Match>().ToArray();
            if (matches.Length != rule.Count || matches.Any(match => !match.Groups["api"].Success))
            {
                errors.Add($"Reviewed typed receiver/count changed: {NormalizeRepositoryPath(path)}");
                return [];
            }
            foreach (var match in matches) offsets.Add(match.Groups["api"].Index);
        }
        return offsets;
    }

    [Fact]
    public void Reviewed_typed_call_inventory_has_exact_hash_receiver_and_token_coverage()
    {
        var root = FindRepositoryRoot();
        foreach (var (path, reviewed) in ReviewedTypedCallSources)
        {
            var source = File.ReadAllText(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
            var searchable = NormalizeExecutableIdentifiers(MaskCommentsAndNonInterpolatedLiterals(source));
            var errors = new List<string>();
            var offsets = ReviewedTypedCallOffsets(path, source, searchable, errors);
            Assert.Empty(errors);
            Assert.Equal(reviewed.Rules.Sum(rule => rule.Count), offsets.Count);
            var scannerOffsets = ForbiddenBypassCapabilityRegex().Matches(searchable).Cast<Match>()
                .Concat(DirectDatabaseBypassCapabilityRegex().Matches(searchable).Cast<Match>())
                .Select(match => match.Index).ToHashSet();
            Assert.True(offsets.IsSubsetOf(scannerOffsets), path);
        }
    }

    [Theory]
    [InlineData("var reflected = type.GetProperty(name);")]
    [InlineData("var unfiltered = rows.Find(id);")]
    [InlineData("var tracked = db.OtherRows.Local;")]
    [InlineData("var connection = database.GetDbConnection();")]
    public void Any_source_edit_invalidates_typed_call_admission_before_scanner_exemptions(string unsafeAppend)
    {
        var path = ReviewedTypedCallSources.Keys.First();
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), path.Replace('/', Path.DirectorySeparatorChar)))
            + "\n" + unsafeAppend;
        var searchable = NormalizeExecutableIdentifiers(MaskCommentsAndNonInterpolatedLiterals(source));
        var errors = new List<string>();
        Assert.Empty(ReviewedTypedCallOffsets(path, source, searchable, errors));
        Assert.Contains(errors, error => error.Contains("fingerprint changed", StringComparison.Ordinal));
    }

    [Fact]
    public void Identical_typed_calls_at_another_path_are_not_reviewed()
    {
        var path = ReviewedTypedCallSources.Keys.First();
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), path.Replace('/', Path.DirectorySeparatorChar)));
        var searchable = NormalizeExecutableIdentifiers(MaskCommentsAndNonInterpolatedLiterals(source));
        Assert.Empty(ReviewedTypedCallOffsets("src/backend/UnreviewedCopy.cs", source, searchable, new List<string>()));
    }
}
