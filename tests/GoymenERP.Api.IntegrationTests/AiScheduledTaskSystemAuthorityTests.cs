using GoymenERP.Api.Ai.ScheduledTasks;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Work.Domain;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiScheduledTaskSystemAuthorityTests
{
    [Fact]
    public async Task System_target_owner_uses_native_active_holder_list_and_existing_record_permission_metadata()
    {
        var company = new AiReportingOtifToolTests.TestCompany(); var holder = new Holders();
        var bridge = new AiScheduledTaskSystemAuthorityV1(company, holder);
        Assert.Equal(WorkRecordAccessOutcomeV1.Readable, await bridge.CheckRecordAsync(TestCompanyIds.CompanyA,
            Holders.Owner, new(WorkRecordTypeV1.SalesInvoice, Guid.NewGuid())));
        Assert.Equal(new[] { ErpPermissions.AiPanelUse, ErpPermissions.SalesInvoicesRead,
            ErpPermissions.SalesOrdersPriceRead, ErpPermissions.AiPanelUse }, holder.Permissions);
    }

    [Theory]
    [InlineData("not-member", WorkPersonOutcomeV1.Denied)]
    [InlineData("scoped", WorkPersonOutcomeV1.Denied)]
    [InlineData("unknown", WorkPersonOutcomeV1.Unavailable)]
    [InlineData("duplicate", WorkPersonOutcomeV1.Unavailable)]
    [InlineData("late-company", WorkPersonOutcomeV1.Denied)]
    public async Task Unknown_or_scoped_holder_evidence_does_not_create_scheduled_authority(string fault, WorkPersonOutcomeV1 expected)
    {
        var company = new AiReportingOtifToolTests.TestCompany(); var holder = new Holders();
        if (fault == "not-member") holder.Found = false;
        if (fault == "scoped") holder.Wide = false;
        if (fault == "unknown") holder.Outcome = UserDirectoryOutcomeV1.Unavailable;
        if (fault == "duplicate") holder.Duplicate = true;
        if (fault == "late-company") holder.After = () => company.Set(TestCompanyIds.CompanyB);
        Assert.Equal(expected, await new AiScheduledTaskSystemAuthorityV1(company, holder)
            .CheckOwnerAsync(TestCompanyIds.CompanyA, Holders.Owner));
    }

    private sealed class Holders : IPermissionHolderListPortV1
    {
        internal static readonly Guid Owner = Guid.Parse("37426c12-310c-498a-b199-b451adcc202a");
        internal bool Found = true, Wide = true, Duplicate;
        internal UserDirectoryOutcomeV1 Outcome = UserDirectoryOutcomeV1.Found;
        internal Action? After;
        internal readonly List<string> Permissions = [];
        public Task<PermissionHolderListAnswerV1> ListAsync(PermissionHolderListRequestV1 request, CancellationToken token = default)
        {
            Assert.Equal(TestCompanyIds.CompanyA, request.CompanyId); Permissions.Add(request.Permission);
            var row = new PermissionHolderV1(Owner, Wide, [], [], []);
            IReadOnlyList<PermissionHolderV1> rows = !Found ? [] : Duplicate ? [row, row] : [row];
            After?.Invoke(); return Task.FromResult(new PermissionHolderListAnswerV1(Outcome, rows));
        }
    }
}
