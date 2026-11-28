using System.Text.Json;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Work;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class WorkDecisionHostTests
{
    [Fact]
    public async Task Ai_evidence_reads_native_snapshot_codes_without_human_preview_or_values()
    {
        var fixture = new EvidenceFixture(Company, Actor.ToString("D"));
        fixture.AddSensitiveProof();
        var proof = await fixture.Host.ReadAiEvidenceAsync(fixture.Kind, ItemId, "7", default);
        Assert.Equal(new[] { "finance.rule" }, proof.RuleCodes);
        Assert.Equal(new[] { "party" }, proof.ReferenceRoles);
        var json = JsonSerializer.Serialize(proof);
        foreach (var secret in new[] { "SENTETIK private label", "123456789", "TR-SECRET", "SENTETIK-maker", "999.99" })
            Assert.DoesNotContain(secret, json);
        Assert.Equal("7", proof.OwnerVersion);
        Assert.False(fixture.OwnerWritten);
    }

    [Theory]
    [InlineData("maker", 403)]
    [InlineData("permission", 403)]
    [InlineData("foreign", 503)]
    [InlineData("version", 409)]
    public async Task Ai_evidence_retains_native_company_maker_current_permission_and_exact_version(string fault, int status)
    {
        var fixture = new EvidenceFixture(Company, Actor.ToString("D"));
        if (fault == "maker") fixture.SetMaker(Actor.ToString("D"));
        if (fault == "permission") fixture.Revoke();
        if (fault == "foreign") fixture.SetSourceCompany(Guid.NewGuid());
        if (fault == "version") fixture.SetVersion("8");
        Assert.Equal(status, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            fixture.Host.ReadAiEvidenceAsync(fixture.Kind, ItemId, "7", default))).Status);
        Assert.False(fixture.OwnerWritten);
    }

    internal sealed class EvidenceFixture
    {
        private readonly Run run;
        internal EvidenceFixture(Guid company, string actor) => run = new("finance.cash-account.v1", company, actor);
        internal WorkDecisionHostV1 Host => run.Host;
        internal string Kind => run.Source.Kind;
        internal Guid Id => ItemId;
        internal bool OwnerWritten => run.Owner.Written;
        internal void Revoke() => run.Raw.Allowed = false;
        internal void SetVersion(string version) => run.Source.Version = version;
        internal void SetMaker(string maker) => run.Source.Maker = maker;
        internal void SetSourceCompany(Guid company) => run.Source.CompanyId = company;
        internal void AddSensitiveProof()
        {
            run.Source.Rules = [new("finance.rule", "123456789", "999.99", null, "TRY")];
            run.Source.References = [new("party", "SENTETIK private label", Guid.NewGuid(), null)];
        }
    }
}
