using GoymenERP.Api.Ai.Agents;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AI-D81 (2)/(3) and AI-D82/AI-D83: two flags ("AI açık" + per agent), an agent without a passed security test run for
/// its current card version stays closed, a failing AI step falls back to the normal form, and the first-wave cards
/// carry only draft/suggestion/task/notification autonomy. SENTETIK references only.
/// </summary>
public sealed class AiAgentFlagTests
{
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
    public void The_first_wave_cards_are_the_four_decided_roles_with_unique_ids_and_bounded_autonomy()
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

    private static AiAgentFlagOptions Flag(bool enabled, string? reference = "SENTETIK-GUVENLIK-KOSUSU", string? cardVersion = null) => new()
    {
        AgentId = Card.AgentId,
        Enabled = enabled,
        SecurityTestsPassedRef = reference,
        CardVersion = cardVersion ?? Card.CardVersion,
    };
}
