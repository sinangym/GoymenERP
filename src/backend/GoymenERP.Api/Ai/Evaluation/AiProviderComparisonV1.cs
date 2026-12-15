using GoymenERP.Api.Ai.External;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Evaluation;

/// <summary>
/// AI-D80 comparison run: Anthropic and OpenAI are compared at once on the synthetic evaluation set
/// (<see cref="AiEvalRunner.CompareAsync"/>), each as its own candidate pinned to one provider entry — the planner and the
/// external composer both use only that entry and never fall back to the other, so the two reports measure the two
/// providers separately. Every call still goes through the AI-D78 masking and <see cref="AiExternalEgressGateV1"/>.
/// The run is refused in the Production environment (AI-D80 implementation note: the comparison runs in the test
/// environment); keys, contracts and zero-retention evidence are Sinan's (AI-D81 (4)).
/// </summary>
public sealed class AiProviderComparisonCandidateFactoryV1(
    IOptions<AiRuntimeOptions> runtimeOptions,
    IHostEnvironment environment,
    IOptionsMonitor<AiExternalOptions> externalOptions,
    IEnumerable<IAiExternalProtocolAdapterV1> adapters,
    AiExternalEgressGateV1 gate,
    IErpSecretReaderV1 secrets,
    IAiExternalEgressPolicySourceV1 policySource,
    IAiPersonalDataDictionarySourceV1 dictionarySource,
    IAiImagePersonalDataInspectorV1 imageInspector,
    ISettingsAiGatewayPolicyProviderV1 gatewayPolicies,
    ISettingsAiBudgetLedgerV1 budgetLedger)
{
    private readonly IAiExternalProtocolAdapterV1[] adapters = adapters.ToArray();

    /// <summary>Builds the candidate for one configured provider entry (its <see cref="AiExternalProviderOptions.Name"/>).</summary>
    public AiEvalCandidateV1 Create(string providerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        if (environment.IsProduction())
            throw new InvalidOperationException("The provider comparison runs only outside Production (AI-D80).");

        var pinned = new PinnedExternalOptions(externalOptions, providerName);
        if ((pinned.CurrentValue.Providers ?? []).Count(entry => entry is not null
                && string.Equals(entry.Name, providerName, StringComparison.Ordinal)) != 1)
            throw new ArgumentException("Unknown or duplicate provider entry.", nameof(providerName));

        var planner = new ExternalAiModelProvider(pinned, adapters, gate, secrets, policySource, environment, dictionarySource);
        var model = new AiExternalStructuredModelV1(runtimeOptions, policySource, pinned, adapters, gate, secrets, imageInspector, environment);
        var gateway = new AiGateway(runtimeOptions, environment, planner,
            [new ExternalAiAnswerComposer(model, policySource, dictionarySource)], gatewayPolicies, budgetLedger);
        return new AiEvalCandidateV1(providerName, AiEvalCandidateKindV1.External, planner, gateway);
    }

    /// <summary>The configured options with only <paramref name="providerName"/> active and no backup.</summary>
    private sealed class PinnedExternalOptions(IOptionsMonitor<AiExternalOptions> inner, string providerName) : IOptionsMonitor<AiExternalOptions>
    {
        public AiExternalOptions CurrentValue => Pin(inner.CurrentValue);

        public AiExternalOptions Get(string? name) => Pin(inner.Get(name));

        public IDisposable? OnChange(Action<AiExternalOptions, string?> listener) => null;

        private AiExternalOptions Pin(AiExternalOptions? source) => new()
        {
            ActiveProvider = providerName,
            FallbackProvider = null,
            ProductionActivationRef = source?.ProductionActivationRef,
            Providers = [.. source?.Providers ?? []],
        };
    }
}
