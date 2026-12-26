using GoymenERP.Api.SalesRuntime;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D543: the approver counts only when Identity finds them holding the Sales over-delivery approval.</summary>
public sealed class LogisticsSalesOverDeliveryApproverHostTests
{
    [Fact]
    public async Task Only_a_found_holder_of_the_sales_over_delivery_approval_counts()
    {
        var company = Guid.NewGuid();
        var approver = Guid.NewGuid();
        var holders = new Holders();
        var host = new LogisticsSalesOverDeliveryApproverHost(holders);
        Task<bool> Ask(string id) => host.MayApproveOverDeliveryAsync(company, "SENTETIK-shipper", id, default);

        holders.Answer = new(UserDirectoryOutcomeV1.Found, true);
        Assert.True(await Ask(approver.ToString("D")));
        Assert.Equal((company, "SENTETIK-shipper", approver, SalesPermissionManifestV1.OrdersOverDeliveryApprove),
            (holders.Asked!.CompanyId, holders.Asked.ActorId, holders.Asked.UserId, holders.Asked.Permission));
        Assert.False(await Ask("not-a-user-id"));
        holders.Answer = new(UserDirectoryOutcomeV1.Found, false);
        Assert.False(await Ask(approver.ToString("D")));
        holders.Answer = new(UserDirectoryOutcomeV1.Unavailable, true);
        Assert.False(await Ask(approver.ToString("D")));
        holders.Answer = null;
        Assert.False(await Ask(approver.ToString("D")));
    }

    private sealed class Holders : IUserPermissionHolderReadPortV1
    {
        public UserPermissionHolderAnswerV1? Answer { get; set; }
        public UserPermissionHolderRequestV1? Asked { get; private set; }

        public Task<UserPermissionHolderAnswerV1> HoldsAsync(UserPermissionHolderRequestV1 request,
            CancellationToken cancellationToken = default)
        {
            Asked = request;
            return Answer is { } answer ? Task.FromResult(answer) : throw new InvalidOperationException("SENTETIK");
        }
    }
}
