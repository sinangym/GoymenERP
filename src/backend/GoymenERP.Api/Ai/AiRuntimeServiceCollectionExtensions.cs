using GoymenERP.Api.Ai.Email;
using GoymenERP.Api.Ai.DocumentDrafts;
using GoymenERP.Api.Ai.Commands;
using GoymenERP.Api.Ai.External;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.Api.Ai.Knowledge;
using GoymenERP.Api.Ai.SecurityWatch;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Security.SecretStore;
using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai;

public static class AiRuntimeServiceCollectionExtensions
{
    /// <summary>
    /// Registers the AI-3 READ runtime and the platform-owned knowledge READ tools <c>decisions.lookup.v1</c> (Y-A1) and
    /// <c>release-knowledge.lookup.v1</c> (WP-A4). Module READ
    /// tools are added by their owning modules (e.g. Logistics <c>logistics.pending-shipments.v1</c>); every tool still
    /// needs a configuration allowlist entry before the catalog admits it.
    /// </summary>
    public static IServiceCollection AddAiRuntime(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiRuntimeOptions>().Bind(configuration.GetSection(AiRuntimeOptions.SectionName));
        services.AddOptions<ScheduledTasks.AiScheduledTaskApiOptions>()
            .Bind(configuration.GetSection(ScheduledTasks.AiScheduledTaskApiOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<FakeAiModelProvider>();
        // AI-D57: source wiring only; default-disabled policy has no approved users or activation.
        services.AddOptions<Pilot.AiExternalReadPilotOptionsV1>()
            .Bind(configuration.GetSection(Pilot.AiExternalReadPilotOptionsV1.SectionName));
        services.TryAddScoped<Pilot.IAiExternalReadPilotPolicyV1, Pilot.ConfiguredAiExternalReadPilotPolicyV1>();
        services.TryAddScoped<Pilot.AiExternalReadPilotAdmissionV1>();
        services.TryAddScoped<Pilot.AiExternalReadPilotServiceV1>();
        services.TryAddScoped<Pilot.IAiExternalReadPilotAdmissionAuditV1, Pilot.AiExternalReadPilotAdmissionAuditV1>();

        // External provider (Issue #66 NS-06): adapter code only. No provider is selected, no key is configured and
        // the registered transport has no egress, so the external provider stays closed (OPEN-020, AI-D5..AI-D7).
        services.AddOptions<AiExternalOptions>().Bind(configuration.GetSection(AiExternalOptions.SectionName));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAiExternalProtocolAdapterV1, OpenAiChatCompletionsProtocolAdapter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAiExternalProtocolAdapterV1, AnthropicMessagesProtocolAdapter>());
        services.TryAddSingleton<IAiExternalTransportV1, NoEgressAiExternalTransport>();
        // AI-D78: the single last gate is the only service that holds the wire; every external caller receives the gate.
        services.TryAddSingleton<AiExternalEgressGateV1>();
        services.TryAddSingleton<IErpSecretReaderV1, EnvironmentErpSecretReader>();
        services.TryAddScoped<IAiExternalEgressPolicySourceV1, UnconfiguredAiExternalEgressPolicySource>();
        // AI-D78: the masker's company lists and the image inspector. Both closed until the owner read ports and a local
        // inspector exist: free text and images are then not sent (fail-closed).
        services.TryAddScoped<IAiPersonalDataDictionarySourceV1, UnconfiguredAiPersonalDataDictionarySource>();
        services.TryAddSingleton<IAiImagePersonalDataInspectorV1, UnavailableAiImagePersonalDataInspector>();
        services.TryAddScoped<ExternalAiModelProvider>();
        services.TryAddScoped<IAiModelProviderV1>(ResolveModelProvider);
        // Y-A1 / WP-A4: the platform-owned knowledge READ tools over the packaged (API content) knowledge files. Registration
        // only: the catalog admits a tool solely when Ai:AllowedTools lists it, a call still needs its permissions, and a
        // package is a source only after ai.knowledge.approve approved its exact bytes for the company (AI-D32). Without the
        // AiKnowledge module the approval reader answers unavailable, so the tools stay closed.
        services.TryAddSingleton<IAiDecisionIndexSource, PackagedAiDecisionIndexSource>();
        services.TryAddSingleton<IAiReleaseKnowledgeSource, PackagedAiReleaseKnowledgeSource>();
        services.TryAddSingleton<IAiKnowledgePackageCatalogV1, PackagedAiKnowledgeCatalog>();
        services.TryAddScoped<IAiKnowledgeApprovalReaderV1, UnconfiguredAiKnowledgeApprovalReader>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAiOwnerToolV1, DecisionLookupAiTool>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAiOwnerToolV1, ReleaseKnowledgeLookupAiTool>());
        services.AddScoped<AiToolCatalog>();
        services.AddScoped<AiCapabilityService>();
        // AI-D81/AI-D82: first-wave role cards and per-agent flags. Nothing is enabled by default; an agent without a
        // recorded passed security run stays closed and every screen keeps its normal form.
        services.AddOptions<Agents.AiAgentOptions>().Bind(configuration.GetSection(Agents.AiAgentOptions.SectionName));
        services.AddScoped<Agents.AiAgentAvailabilityService>();
        // WP-A1 gateway: the Settings-owned policy port and usage ledger come from the Settings module. Only the in-process
        // Fake composers are registered (one per placement); the runtime never admits the Fake kind in Production, and no
        // external or local composer exists until the provider and hardware decisions (OPEN-020, OPEN-014).
        services.AddSingleton<IAiAnswerComposerV1>(_ => new FakeAiAnswerComposer(AiModelPlacementV1.Cloud));
        services.AddSingleton<IAiAnswerComposerV1>(_ => new FakeAiAnswerComposer(AiModelPlacementV1.OnPremises));
        // AI-D80: the external composer (Cloud placement) and the shared structured-output caller. Selected only when
        // Ai:Provider is External and a provider is ready; every call is AI-D78-masked and goes through the egress gate.
        services.TryAddScoped<AiExternalStructuredModelV1>();
        services.AddScoped<IAiAnswerComposerV1, ExternalAiAnswerComposer>();
        // AI-D80: the provider comparison candidates (test environment only; refused in Production).
        services.TryAddScoped<Evaluation.AiProviderComparisonCandidateFactoryV1>();
        services.AddScoped<IAiGatewayV1, AiGateway>();
        services.AddScoped<ScheduledTasks.AiScheduledTaskBackgroundGatewayV1>();
        services.AddScoped<AiAskService>();
        services.AddScoped<Preparation.AiBankInstitutionPreparationServiceV1>();
        services.AddScoped<Preparation.AiBankInstitutionNaturalPreparationServiceV1>();
        services.AddScoped<Preparation.AiCriticalRoleRequestPreparationServiceV1>();
        services.AddScoped<Preparation.AiRoleAssignmentFormPreparationServiceV1>();
        services.AddScoped<Preparation.AiRolePreparationCapabilityImpactServiceV1>();
        services.AddScoped<IAiOwnerToolV1>(provider => new WorkRuntime.Ai.WorkApprovalEvidenceAiToolV1(
            provider.GetService<WorkRuntime.WorkDecisionHostV1>(),
            provider.GetService<WorkRuntime.WorkInboxReadQueryV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<ICurrentUser>(), provider.GetService<IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));
        // AI-D53: current-owner controls and optional native Work-cycle execution; activation remains closed.
        services.TryAddScoped<IAiScheduledTaskMorningReadV1, ScheduledTasks.AiScheduledTaskMorningReadAdapterV1>();
        services.TryAddScoped<IAiScheduledTaskAuthorityV1, ScheduledTasks.AiScheduledTaskAuthorityAdapterV1>();
        services.TryAddScoped<IAiScheduledTaskSettingsV1, ScheduledTasks.AiScheduledTaskSettingsAdapterV1>();
        services.TryAddScoped<IAiScheduledTaskSummaryComposerV1, ScheduledTasks.AiScheduledTaskSummaryComposerV1>();
        services.TryAddScoped<GoymenERP.Modules.Work.Domain.IWorkScheduledReadAuthorityV1, ScheduledTasks.AiScheduledTaskSystemAuthorityV1>();
        services.TryAddScoped<GoymenERP.Modules.Work.Domain.IWorkPostDigestCycleV1, ScheduledTasks.AiScheduledTaskSystemCycleV1>();
        services.AddScoped<Feedback.AiFeedbackServiceV1>(provider => new(
            provider.GetRequiredService<IOptions<AiRuntimeOptions>>(), provider.GetService<IAiFeedbackPersistenceV1>(),
            provider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetRequiredService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetRequiredService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<GoymenERP.Api.Shell.IActorSessionBindingResolver>(),
            provider.GetRequiredService<GoymenERP.BuildingBlocks.Observability.ICorrelationContext>()));
        // Normal host registers AiKnowledge before this runtime. A standalone runtime without that
        // owner keeps A5's existing not-measured state; it must not fabricate an empty count source.
        if (services.Any(descriptor => descriptor.ServiceType == typeof(IAiFeedbackPersistenceV1)))
            services.TryAddScoped<IAiAcceptanceCountSourceV1>(provider => new Feedback.AiFeedbackAcceptanceCountSourceV1(
                provider.GetService<IAiFeedbackPersistenceV1>(),
                provider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
                provider.GetRequiredService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
                provider.GetRequiredService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<GoymenERP.Api.Shell.IActorSessionBindingResolver>(),
                provider.GetRequiredService<TimeProvider>()));
        services.TryAddScoped<Answers.IAiAnswerReceiptWriterV1>(provider => new Answers.AiAnswerReceiptWriterV1(
            provider.GetService<IAiAnswerReceiptPersistenceV1>(), provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.SalesDraftSummaryAiToolV1(
            provider.GetService<GoymenERP.Modules.Sales.Application.Contracts.ISalesDraftService>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.SalesLineMarginExplanationAiToolV1(
            provider.GetService<GoymenERP.Modules.Sales.Application.Contracts.ISalesDraftService>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        // Native OTIF page only; catalog pin, allowlist, knowledge and runtime gates still control admission.
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.ReportingOtifAiToolV1(
            provider.GetService<GoymenERP.Modules.Reporting.Domain.IReportingServiceV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>()));

        // Native role-request code impact only; no assignment, policy publication or activation.
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.IdentityRoleRequestImpactAiToolV1(
            provider.GetService<GoymenERP.Modules.Identity.Application.Contracts.IIdentityAccessRequestImpactReadV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        // Exact native order identity for B1; aggregate Purchasing tools retain their existing company source.
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.PurchasingOrderSummaryAiToolV1(
            provider.GetService<GoymenERP.Modules.Purchasing.Application.Contracts.IPurchasingOrderRecordReadSourceV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.PurchasingInvoiceStatusAiToolV1(
            provider.GetService<GoymenERP.Modules.Purchasing.Application.Contracts.IPurchaseIncomingInvoiceWorkflowV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        foreach (var serviceOrder in new[] { false, true })
            services.AddScoped<IAiOwnerToolV1>(provider => new Tools.PurchasingNeedAndServiceSummaryAiToolV1(serviceOrder,
                serviceOrder ? null : provider.GetService<GoymenERP.Modules.Purchasing.Application.Contracts.IPurchasingService>(),
                serviceOrder ? provider.GetService<GoymenERP.Modules.Purchasing.Application.Contracts.IPurchaseServiceOrderServiceV1>() : null,
                provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
                provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
                provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.SalesCustomerReturnSummaryAiToolV1(
            provider.GetService<GoymenERP.Modules.Sales.Application.Contracts.ISalesCustomerReturnService>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        // Exact native label snapshot only; no cost, stock command or aggregate source relabeling.
        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.InventoryLabelSummaryAiToolV1(
            provider.GetService<GoymenERP.Modules.Inventory.Application.IInventoryLabelDetailsV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.FinanceReceiptSummaryAiToolV1(
            provider.GetService<GoymenERP.Modules.Finance.Contracts.IManualReceiptService>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
            provider.GetRequiredService<TimeProvider>()));

        services.AddScoped<IAiOwnerToolV1>(provider => new Tools.AccountingJournalSummaryAiToolV1(
            provider.GetService<GoymenERP.Modules.Accounting.Application.IAccountingOwnerReadV1>(),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
            provider.GetService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>()));

        // WP-B3 document drafts: off (Ai:DocumentDrafts:Enabled=false and Ai:Enabled=false). OCR and the local model are
        // closed ports (no engine, OPEN-014); counterparty matching waits for an owner tax-identity port; the product
        // matcher uses the Product owner's candidate ports; the source goes to the object-storage abstraction.
        services.AddOptions<AiDocumentDraftOptions>().Bind(configuration.GetSection(AiDocumentDraftOptions.SectionName));
        services.TryAddSingleton<IAiDocumentOcrV1, UnavailableAiDocumentOcr>();
        services.TryAddSingleton<IAiDocumentLocalModelV1, ClosedAiDocumentLocalModel>();
        services.TryAddSingleton<IAiDocumentCounterpartyMatcherV1, UnconfiguredAiDocumentCounterpartyMatcher>();
        services.TryAddScoped<IAiDocumentProductMatcherV1, ProductCandidatesAiDocumentProductMatcher>();
        services.TryAddScoped<IAiDocumentSourceStoreV1, ObjectStoreAiDocumentSourceStore>();
        // AI-D78/AI-D83 external tier: available only with a ready external provider and Ai:DocumentDrafts:ExternalModelEnabled.
        services.TryAddScoped<IAiDocumentExternalReaderV1, ExternalModelAiDocumentReader>();
        services.AddScoped<AiDocumentDraftService>();
        // WP-C1: the approved write pipeline. Closed: Ai:Commands:Enabled is false, no command tool is allowlisted, the
        // SQL ledger persists state, but no command is enabled. YOL-D27: second approval with password re-entry.
        services.AddOptions<AiCommandOptions>().Bind(configuration.GetSection(AiCommandOptions.SectionName));
        services.TryAddScoped<IAiCommandLedgerV1, SqlAiCommandLedger>();
        services.TryAddScoped<IAiStepUpVerifierV1, AiLocalAccountStepUpVerifier>();
        services.AddScoped<AiCommandToolCatalog>();
        // Resolve the native owner when the scoped tool is requested: the host may add Work later.
        // A missing module keeps these adapters unavailable without preventing unrelated READ tools
        // from resolving. No synthetic Work owner or result is registered.
        services.AddScoped<IAiOwnerToolV1>(provider => new WorkCreateTaskAiToolV1(
            WorkCommandSource(provider),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<ICurrentUser>(), provider.GetRequiredService<IOptionsMonitor<AiCommandOptions>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAiOwnerToolV1>(provider => new WorkAddNoteAiToolV1(
            WorkCommandSource(provider),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<ICurrentUser>(), provider.GetRequiredService<IOptionsMonitor<AiCommandOptions>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAiOwnerToolV1>(provider => new WorkCompletePersonalTaskAiToolV1(
            WorkCommandSource(provider),
            provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
            provider.GetService<ICurrentUser>(), provider.GetRequiredService<IOptionsMonitor<AiCommandOptions>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<AiCommandPipeline>();
        // AI-D55/D56: native human email admission, not an AI command tool or an activated sender.
        services.TryAddScoped<AiEmailNativeAuthorityV1>();
        services.TryAddScoped<IAiEmailAuthorityV1>(provider => provider.GetRequiredService<AiEmailNativeAuthorityV1>());
        services.TryAddScoped<AiEmailRecipientResolverV1>();
        services.TryAddScoped<AiDurableEmailOwnerV1>();
        services.TryAddScoped<IAiApprovedEmailOwnerV1>(provider => provider.GetRequiredService<AiDurableEmailOwnerV1>());
        services.TryAddScoped<AiApprovedEmailServiceV1>();
        services.TryAddScoped<AiIncomingEmailArchiveV1>();
        return services;
    }

    /// <summary>
    /// WP-C10: the read-only <c>security.tech-watch.summary.v1</c> tool and its dependency scan report source. It needs
    /// the SecurityEvents module (its owner digest), so the host calls this after <c>AddSecurityEventsModule</c>.
    /// Registration only: no default report path, no allowlist entry, Confidential data class.
    /// </summary>
    public static IServiceCollection AddAiSecurityWatchTools(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IDependencyScanReportSourceV1, ConfiguredDependencyScanReportSource>();
        services.AddScoped<IAiOwnerToolV1, SecurityTechWatchAiTool>();
        return services;
    }

    private static GoymenERP.Modules.Work.Domain.IWorkAiCommandSourceV1? WorkCommandSource(IServiceProvider services) =>
        services.GetService<GoymenERP.Modules.Work.Domain.IWorkAiCommandSourceV1>()
        ?? services.GetService<GoymenERP.Modules.Work.Domain.IWorkCollaborationServiceV1>()
            as GoymenERP.Modules.Work.Domain.IWorkAiCommandSourceV1;

    private static IAiModelProviderV1 ResolveModelProvider(IServiceProvider services) =>
        string.Equals(
            services.GetRequiredService<IOptions<AiRuntimeOptions>>().Value.Provider,
            AiProviderKindsV1.External,
            StringComparison.Ordinal)
            ? services.GetRequiredService<ExternalAiModelProvider>()
            : services.GetRequiredService<FakeAiModelProvider>();
}
