using System.Text.Json;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

// Controlled native owner seam; actual Accounting SQL and browser acceptance remain train gates.
public sealed class AiAccountingJournalSummaryToolTests
{
    [Fact]
    public async Task One_native_journal_releases_exact_owner_amounts_source_links_and_canonical_digest()
    {
        var f = new Fixture();
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(AiToolOutcomeV1.Succeeded, result.Outcome);
        Assert.Equal(AiDataClassV1.Confidential, f.Tool.Descriptor.DataClass);
        Assert.Equal(AiDataClassV1.Confidential, result.Source!.DataClass);
        Assert.Equal(f.Id, f.Owner.ReadId); Assert.Equal(1, f.Owner.Calls);
        Assert.Equal((AccountingJournalSummaryAiToolV1.TargetKind, f.Id, f.Owner.Detail.Journal.StoredAtUtc),
            (result.Source.TargetKind, result.Source.TargetId, result.Source.AsOfUtc));
        Assert.Equal(AiSourceVersionV1.Of([result.ContentJson!]), result.Source.SourceVersion);
        var detail = JsonSerializer.Deserialize<JournalDetailV1>(result.ContentJson!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(f.Owner.Detail.Journal, detail.Journal);
        Assert.Equal(f.Owner.Detail.Lines, detail.Lines);
        Assert.Equal("12345678901234567890.1200", detail.Journal.TotalDebit);
        Assert.Equal(f.Owner.Detail.Journal.SourceId, detail.Journal.SourceId);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("actor")]
    [InlineData("permission")]
    [InlineData("foreign-journal")]
    [InlineData("malformed-amount")]
    [InlineData("line-count")]
    public async Task Native_owner_scope_loss_or_malformed_record_never_releases_journal_facts(string fault)
    {
        var f = new Fixture();
        f.Owner.After = () =>
        {
            if (fault == "company") f.Company.Set(TestCompanyIds.CompanyB);
            if (fault == "actor") f.User.Actor = Guid.NewGuid().ToString();
            if (fault == "permission") f.Authority.Revoke(AccountingPermissionManifestV1.JournalsRead);
        };
        if (fault == "foreign-journal") f.Owner.Detail = f.Owner.Detail with { Journal = f.Owner.Detail.Journal with { JournalId = Guid.NewGuid() } };
        if (fault == "malformed-amount") f.Owner.Detail = f.Owner.Detail with { Journal = f.Owner.Detail.Journal with { TotalDebit = "unknown" } };
        if (fault == "line-count") f.Owner.Detail = f.Owner.Detail with { Lines = [] };
        var result = await f.Tool.ReadAsync(new(f.Arguments), f.Context);
        Assert.Equal(fault is "company" or "actor" or "permission" ? AiToolOutcomeV1.Denied : AiToolOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Source); Assert.Null(result.ContentJson);
    }

    [Theory]
    [InlineData(AccountingApiStatus.Denied, AiToolOutcomeV1.Denied)]
    [InlineData(AccountingApiStatus.NotFound, AiToolOutcomeV1.NotFound)]
    [InlineData(AccountingApiStatus.Unavailable, AiToolOutcomeV1.Unavailable)]
    public async Task Native_owner_refusal_is_preserved_without_queue_or_list_fallback(AccountingApiStatus status, AiToolOutcomeV1 expected)
    {
        var f = new Fixture(); f.Owner.Status = status;
        Assert.Equal(expected, (await f.Tool.ReadAsync(new(f.Arguments), f.Context)).Outcome);
        Assert.Equal(1, f.Owner.Calls);
    }

    [Theory]
    [InlineData("companyId")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    public async Task Only_exact_native_journal_argument_is_admitted(string fault)
    {
        var f = new Fixture();
        var args = fault switch { "missing" => "{}", "duplicate" => f.Arguments.Insert(1, "\"journalId\":\"" + f.Id + "\","),
            _ => f.Arguments.Insert(1, "\"companyId\":\"" + f.Company.CompanyId + "\",") };
        Assert.Equal(AiToolOutcomeV1.Invalid, (await f.Tool.ReadAsync(new(args), f.Context)).Outcome);
        Assert.Equal(0, f.Owner.Calls);
    }

    [Fact]
    public async Task Default_port_and_unapproved_catalogue_do_not_activate_journal_reads()
    {
        IAccountingOwnerReadV1 legacy = new LegacyOwner();
        Assert.Equal(AccountingApiStatus.Unavailable, (await legacy.GetJournalAsync(Guid.NewGuid(), default)).Status);
        var f = new Fixture();
        var options = new AiRuntimeOptions { AllowedTools = [] };
        Assert.Empty(new AiToolCatalog([f.Tool], Options.Create(options)).Descriptors);
        Assert.Equal(0, f.Owner.Calls);
    }

    internal sealed class Fixture
    {
        internal Guid Id = Guid.NewGuid();
        internal AiSalesLineMarginExplanationToolTests.MarginCompany Company = new();
        internal AiSalesLineMarginExplanationToolTests.MarginUser User;
        internal AiSalesLineMarginExplanationToolTests.MarginAuthority Authority = new();
        internal Owner Owner;
        internal AccountingJournalSummaryAiToolV1 Tool;
        internal Fixture()
        {
            Company.Set(TestCompanyIds.CompanyA); User = new(Company.CompanyId); Owner = new(Id);
            Authority.ActorSource = () => User.Actor;
            Tool = new(Owner, Company, User, Authority);
        }
        internal string Arguments => JsonSerializer.Serialize(new { journalId = Id });
        internal AiServerContextV1 Context => new(Company.CompanyId, User.Actor, "SENTETIK-session", "scope-1", "authority-1", "SENTETIK-correlation", null, null, null);
    }
    internal class LegacyOwner : IAccountingOwnerReadV1
    {
        public Task<AccountingApiResult<PeriodPageV1>> ListPeriodsAsync(int? pageSize, string? cursor, CancellationToken token) => throw new NotSupportedException();
        public Task<AccountingApiResult<JournalPageV1>> ListJournalsAsync(Guid? period, int? pageSize, string? cursor, CancellationToken token) => throw new NotSupportedException();
        public Task<AccountingApiResult<PostingQueuesV1>> GetPostingQueuesAsync(CancellationToken token) => throw new NotSupportedException();
    }
    internal sealed class Owner(Guid id) : LegacyOwner, IAccountingOwnerReadV1
    {
        internal int Calls; internal Guid ReadId; internal Action? After; internal AccountingApiStatus Status = AccountingApiStatus.Ok;
        internal JournalDetailV1 Detail = new(new(id, "Original", Guid.NewGuid(), "SENTETIK-purpose", "SENTETIK-rule-1", Guid.NewGuid(),
            new(2026, 11, 28), new(2026, 11, 28), null, Guid.NewGuid(), null, "12345678901234567890.1200", "12345678901234567890.1200", 2,
            DateTimeOffset.Parse("2026-11-28T06:00:00Z")),
            [new(1, Guid.NewGuid(), "12345678901234567890.1200", "0"), new(2, Guid.NewGuid(), "0", "12345678901234567890.1200")]);
        public Task<AccountingApiResult<JournalDetailV1>> GetJournalAsync(Guid journalId, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Calls++; ReadId = journalId; After?.Invoke(); return Task.FromResult(new AccountingApiResult<JournalDetailV1>(Status, Status == AccountingApiStatus.Ok ? Detail : null, false, null)); }
    }
}
