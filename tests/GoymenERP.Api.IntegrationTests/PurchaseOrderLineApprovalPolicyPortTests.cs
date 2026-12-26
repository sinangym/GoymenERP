using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-031: the host's two reads around the line approval rule.</summary>
public sealed class PurchaseOrderLineApprovalPolicyPortTests
{
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public async Task Nothing_published_is_off_and_a_failed_settings_read_is_never_off()
    {
        var policy = await new SettingsPurchaseOrderLineApprovalPolicyPort(new Settings(() => null), Unread).ReadAsync(Company);
        Assert.Equal((Company, 0L, false), (policy.CompanyId, policy.Version, policy.Enabled));

        await Assert.ThrowsAsync<SettingsPrerequisiteException>(() => new SettingsPurchaseOrderLineApprovalPolicyPort(new Settings(
            () => throw new SettingsPrerequisiteException("settings_provider_unavailable")), Unread).ReadAsync(Company));
    }

    [Fact]
    public async Task The_general_manager_is_who_identity_says_among_the_investment_approvers_and_an_unread_answer_is_an_error()
    {
        var manager = Guid.NewGuid(); var other = Guid.NewGuid();
        var identity = new Holders(new(UserDirectoryOutcomeV1.Found,
            [new(manager, true, [], [], [], IsGeneralManager: true), new(other, true, [], [], [])]));
        var port = new IdentityPurchaseGeneralManagerReadPort(identity);

        Assert.True(await port.IsGeneralManagerAsync(Company, manager));
        Assert.False(await port.IsGeneralManagerAsync(Company, other));
        Assert.Equal(new(Company, PurchaseOrderLineApprovalPermissionNamesV1.ApproveInvestment), identity.Asked);
        foreach (var outcome in new[] { UserDirectoryOutcomeV1.Denied, UserDirectoryOutcomeV1.Unavailable })
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new IdentityPurchaseGeneralManagerReadPort(new Holders(new(outcome, []))).IsGeneralManagerAsync(Company, other));
    }

    [Fact]
    public async Task A_rule_that_is_on_carries_the_general_managers_and_one_that_is_off_does_not_ask_for_them()
    {
        var manager = Guid.NewGuid(); var other = Guid.NewGuid();
        var identity = new Holders(new(UserDirectoryOutcomeV1.Found, [new(manager, true, [], [], [], IsGeneralManager: true), new(other, true, [], [], [])]));
        SettingsPurchaseOrderLineApprovalPolicyV1 Rule(bool enabled) => new(Company, Guid.NewGuid(), 1, enabled, 0m, 10m, Guid.NewGuid(), []);

        var on = await new SettingsPurchaseOrderLineApprovalPolicyPort(new Settings(() => Rule(true)), identity).ReadAsync(Company);
        Assert.Equal([manager.ToString("D")], on.GeneralManagerIds);
        Assert.Equal([manager.ToString("D"), other.ToString("D")], on.InvestmentApproverIds);
        Assert.Null((await new SettingsPurchaseOrderLineApprovalPolicyPort(new Settings(() => Rule(false)), Unread).ReadAsync(Company)).GeneralManagerIds);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SettingsPurchaseOrderLineApprovalPolicyPort(new Settings(() => Rule(true)), Unread).ReadAsync(Company));
    }

    private static Holders Unread => new(new(UserDirectoryOutcomeV1.Unavailable, []));

    private sealed class Settings(Func<SettingsPurchaseOrderLineApprovalPolicyV1?> read) : ISettingsPurchaseOrderLineApprovalPolicyProviderV1
    {
        public Task<SettingsPurchaseOrderLineApprovalPolicyV1?> GetAsync(Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(read());
    }

    private sealed class Holders(PermissionHolderListAnswerV1 answer) : IPermissionHolderListPortV1
    {
        public PermissionHolderListRequestV1? Asked { get; private set; }

        public Task<PermissionHolderListAnswerV1> ListAsync(PermissionHolderListRequestV1 request, CancellationToken cancellationToken = default)
        {
            Asked = request;
            return Task.FromResult(answer);
        }
    }
}
