using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

public sealed partial class SalesDraftServiceTests
{
    private const string IndependentApprover = "a6f91e4a-1ee6-4eed-8e55-cc218c48d431";
    /// <summary>YOL-D23: successful setup decisions use a different synthetic actor. The real command and permission fences run;
    /// no grant, production bypass or domain-state seeding is introduced. The scenario's original actor is restored afterwards.</summary>
    private static async Task<T> WithIndependentApproverAsync<T>(World world, Func<Task<T>> command)
    {
        const string second = "a6f91e4a-1ee6-4eed-8e55-cc218c48d432";
        var original = world.User.Id;
        world.User.Id = original == IndependentApprover ? second : IndependentApprover;
        try { return await command(); }
        finally { world.User.Id = original; }
    }

    /// <summary>SAT-D553 (a): a quantity increase drops an over-limit line's discount approval; another person approves it again
    /// before the revision is submitted (the real command and its person fence run).</summary>
    private static async Task<SalesOrderDraftResponse> ReapproveDiscountAfterIncreaseAsync(World world, Guid id, SalesOrderDraftResponse revised,
        string key)
    {
        var waiting = Assert.Single(world.Store.Drafts, x => x.Id == id).Lines.Where(x => SalesOrderDraft.NeedsDiscountExceptionApproval(x)
            && x.Commercial.DiscountCheck is { IsApproved: false }).Select(x => new SalesDraftDiscountExceptionApprovalLineV1(x.Id, "SENTETIK artış onayı")).ToArray();
        Assert.NotEmpty(waiting);
        return await WithIndependentApproverAsync(world, () => world.Service().ApproveDiscountExceptionsAsync(id,
            new SalesDraftDiscountExceptionApprovalRequest(revised.Detail.Draft.Version, waiting), Metadata(key)));
    }
}
