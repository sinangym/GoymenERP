using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Agents;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D81 (2)/(3) and AI-D82/AI-D83: two flags ("AI açık" + per agent), an agent without a passed security test run for
/// its current card version stays closed, a failing AI step falls back to the normal form, and the first-wave cards
/// carry only draft/suggestion/task/notification autonomy. SENTETIK references only.
/// </summary>
public sealed class AiAgentFlagTests
{
    // Rows are plain strings so test discovery lists one case per row (the verifier binds discovery to execution).
    [Theory]
    [InlineData("timeout", "timeout")]
    [InlineData("cancelled-by-timeout", "timeout")]
    [InlineData("cancelled", "cancelled")]
    [InlineData("transport", "transport")]
    [InlineData("payload", "payload")]
    [InlineData("state", "state")]
    [InlineData("other", "other")]
    public void A_failure_is_logged_as_a_fixed_kind_without_reflection_or_content(string failure, string kind)
    {
        Exception exception = failure switch
        {
            "timeout" => new TimeoutException(),
            "cancelled-by-timeout" => new TaskCanceledException("SENTETIK", new TimeoutException()),
            "cancelled" => new OperationCanceledException(),
            "transport" => new HttpRequestException(),
            "payload" => new System.Text.Json.JsonException(),
            "state" => new InvalidOperationException(),
            "other" => new ArgumentException(),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, null),
        };

        Assert.Equal(kind, AiNormalFormFallbackV1.FailureKindOf(exception));
    }

    private static readonly AiAgentRoleCardV1 Card = AiAgentCatalogV1.FirstWave[0];

    [Fact]
    public void With_ai_off_every_agent_is_closed_whatever_its_own_flag_says()
    {
        Assert.Equal(AiAgentStatusValuesV1.AiOff, AiAgentFlagRulesV1.Evaluate(Card, aiOn: false, [Flag(enabled: true)]));
    }

    [Fact]
    public void An_agent_without_an_entry_or_with_its_flag_off_is_closed()
    {
        Assert.Equal(AiAgentStatusValuesV1.AgentOff, AiAgentFlagRulesV1.Evaluate(Card, aiOn: true, []));
        Assert.Equal(AiAgentStatusValuesV1.AgentOff, AiAgentFlagRulesV1.Evaluate(Card, aiOn: true, [Flag(enabled: false)]));
        Assert.Equal(AiAgentStatusValuesV1.AgentOff, AiAgentFlagRulesV1.Evaluate(Card, aiOn: true, [Flag(enabled: true), Flag(enabled: true)]));
    }

    [Theory]
    [InlineData(null, "1")]
    [InlineData(" ", "1")]
    [InlineData("SENTETIK-GUVENLIK-KOSUSU", "")]
    [InlineData("SENTETIK-GUVENLIK-KOSUSU", "0")]
    public void An_enabled_agent_without_a_passed_security_run_for_its_card_version_stays_closed(string? reference, string? cardVersion)
    {
        var status = AiAgentFlagRulesV1.Evaluate(Card, aiOn: true, [Flag(enabled: true, reference, cardVersion)]);

        Assert.Equal(AiAgentStatusValuesV1.SecurityTestsMissing, status);
        Assert.False(AiAgentFlagRulesV1.IsOpen(status));
    }

    [Fact]
    public void Both_flags_on_and_a_passed_security_run_open_the_agent()
    {
        Assert.Equal(AiAgentStatusValuesV1.Open,
            AiAgentFlagRulesV1.Evaluate(Card, aiOn: true, [Flag(enabled: true, "SENTETIK-GUVENLIK-KOSUSU", Card.CardVersion)]));
    }

    [Fact]
    public async Task A_failing_ai_step_returns_null_so_the_screen_continues_with_the_normal_form()
    {
        var result = await AiNormalFormFallbackV1.RunAsync<string>(_ => throw new InvalidOperationException("SENTETIK"), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task The_callers_own_cancellation_is_not_swallowed()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AiNormalFormFallbackV1.RunAsync<string>(token => Task.FromException<string?>(new OperationCanceledException(token)), cancellation.Token));
    }

    [Fact]
    public void The_first_wave_cards_are_the_decided_roles_with_unique_ids_and_bounded_autonomy()
    {
        var cards = AiAgentCatalogV1.FirstWave;

        Assert.Equal(
            new[]
            {
                AiAgentCatalogV1.SalesOrderAssistant, AiAgentCatalogV1.PurchasingAssistant, AiAgentCatalogV1.ApprovalFollowUpCoordinator,
                AiAgentCatalogV1.ShipmentFollowUp, AiAgentCatalogV1.CollectionFollowUp,
            },
            cards.Select(card => card.AgentId));
        Assert.Equal(cards.Count, cards.Select(card => card.AgentId).Distinct(StringComparer.Ordinal).Count());
        var permissionNames = typeof(ErpPermissions).GetFields()
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            Assert.False(string.IsNullOrWhiteSpace(card.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(card.CardVersion));
            Assert.Contains(card.ResponsiblePermission, permissionNames);
            Assert.NotEmpty(card.Triggers);
            Assert.NotEmpty(card.AllowedToolIds);
            Assert.All(card.AllowedToolIds, tool => Assert.Matches(@"\A[a-z][a-z0-9.\-]*\.v[0-9]+\z", tool));
            Assert.NotEmpty(card.Autonomy);
            Assert.All(card.Autonomy, level => Assert.True(Enum.IsDefined(level)));
        }
    }

    [Fact]
    public void Autonomy_has_no_level_that_saves_approves_pays_or_sends()
    {
        Assert.Equal(
            new[] { "Draft", "Suggestion", "Task", "Notification" },
            Enum.GetNames<AiAgentAutonomyV1>());
    }

    [Fact]
    public async Task The_list_holds_only_agents_whose_unit_permission_the_user_holds_and_none_without_the_panel()
    {
        var company = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000000d7");
        var sales = await Service(company, ErpPermissions.AiPanelUse, ErpPermissions.SalesDraftsCreate).GetAsync();
        var noPanel = await Service(company, ErpPermissions.SalesDraftsCreate).GetAsync();

        var only = Assert.Single(sales.Agents);
        Assert.Equal(AiAgentCatalogV1.SalesOrderAssistant, only.AgentId);
        Assert.True(only.HeldByCurrentUser);
        Assert.True(only.UseNormalForm);
        Assert.Equal(AiAgentStatusValuesV1.AiOff, only.Status);
        Assert.False(sales.AiOn);
        Assert.Empty(noPanel.Agents);
    }

    [Fact]
    public async Task A_company_the_user_cannot_access_lists_no_agent()
    {
        var context = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000000d7");
        var other = Guid.Parse("bbbbbbbb-0000-4000-8000-0000000000d7");
        var service = new AiAgentAvailabilityService(Options.Create(new AiRuntimeOptions()), new FixedMonitor(new AiAgentOptions()),
            new Host(), new FakeAiModelProvider(), new User(other), new Company(context),
            new Authorization(ErpPermissions.AiPanelUse, ErpPermissions.SalesDraftsCreate));

        Assert.Empty((await service.GetAsync()).Agents);
    }

    [Fact]
    public async Task A_failing_authority_read_returns_the_closed_answer_instead_of_an_error()
    {
        var company = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000000d7");
        var service = new AiAgentAvailabilityService(Options.Create(new AiRuntimeOptions()), new FixedMonitor(new AiAgentOptions()),
            new Host(), new FakeAiModelProvider(), new User(company), new Company(company), new Authorization { Throw = true });

        var answer = await service.GetAsync();

        Assert.False(answer.AiOn);
        Assert.Empty(answer.Agents);
        Assert.Equal(AiAgentCatalogV1.ContractVersion, answer.ContractVersion);
    }

    private static AiAgentAvailabilityService Service(Guid company, params string[] granted) => new(
        Options.Create(new AiRuntimeOptions()),
        new FixedMonitor(new AiAgentOptions()),
        new Host(),
        new FakeAiModelProvider(),
        new User(company),
        new Company(company),
        new Authorization(granted));

    private sealed class FixedMonitor(AiAgentOptions value) : IOptionsMonitor<AiAgentOptions>
    {
        public AiAgentOptions CurrentValue => value;
        public AiAgentOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiAgentOptions, string?> listener) => null;
    }

    private sealed class Host : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class User(Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "11111111-1111-4111-8111-1111111111d7";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class Company(Guid company) : ICompanyContext
    {
        public bool IsResolved => true;
        public Guid CompanyId => company;
        public void Set(Guid companyId) => throw new NotSupportedException();
    }

    private sealed class Authorization(params string[] granted) : IErpAuthorizationService
    {
        public bool Throw { get; init; }

        public Task<AuthorizationSnapshot> GetAuthorizationSnapshotAsync(Guid companyId, IReadOnlyCollection<string> permissions,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> HasPermissionAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(granted.Contains(permission, StringComparer.Ordinal));

        public Task<PermissionScope> GetPermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Throw ? throw new InvalidOperationException("SENTETIK") : Task.FromResult(granted.Contains(permission, StringComparer.Ordinal)
                ? new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }

    private static AiAgentFlagOptions Flag(bool enabled, string? reference = "SENTETIK-GUVENLIK-KOSUSU", string? cardVersion = null) => new()
    {
        AgentId = Card.AgentId,
        Enabled = enabled,
        SecurityTestsPassedRef = reference,
        CardVersion = cardVersion ?? Card.CardVersion,
    };
}
