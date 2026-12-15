using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.Ai.Agents;

/// <summary>
/// AI-D82 ("tek motor + adlı rol kartları"): one gateway, one tool catalog, one audit trail; each agent is a reviewed
/// role card, not a separate model. A card names the agent, the human responsibility (the permission the person who
/// owns its work holds — which roles get it is a human decision, AI-D81 / NEEDS-SINAN (b)), the triggers, the tools it
/// may use, its autonomy and its version. First wave (AI-D83) autonomy is only draft, suggestion, task and notification:
/// an agent never saves, approves or sends on its own (AI-D25 closed list, AI-D34, preparer ≠ approver).
/// </summary>
public static class AiAgentCatalogV1
{
    public const string ContractVersion = "ai-agents.v1";

    public const string SalesOrderAssistant = "sales-order-assistant";
    public const string PurchasingAssistant = "purchasing-assistant";
    public const string ApprovalFollowUpCoordinator = "approval-follow-up-coordinator";
    public const string ShipmentFollowUp = "shipment-follow-up";
    public const string CollectionFollowUp = "collection-follow-up";

    /// <summary>The first-wave cards (AI-D83). Changing a card is a new <see cref="AiAgentRoleCardV1.CardVersion"/>.</summary>
    public static IReadOnlyList<AiAgentRoleCardV1> FirstWave { get; } =
    [
        new(SalesOrderAssistant, "Satış Sipariş Asistanı", "1",
            ErpPermissions.SalesDraftsCreate,
            [AiAgentTriggerV1.UserMessage, AiAgentTriggerV1.InboundChannel],
            ["counterparty.party-lookup.v1", "sales.draft-summary.v1", "sales.order-status.v1", "sales.quote-status.v1"],
            [AiAgentAutonomyV1.Draft, AiAgentAutonomyV1.Suggestion]),
        new(PurchasingAssistant, "Satınalma Asistanı", "1",
            ErpPermissions.PurchasingOrdersCreate,
            [AiAgentTriggerV1.UserMessage, AiAgentTriggerV1.InboundChannel, AiAgentTriggerV1.ScheduledReview],
            ["purchasing.request-summary.v1", "purchasing.order-status.v1", "purchasing.order-summary.v1", "purchasing.pending-receipts.v1"],
            [AiAgentAutonomyV1.Draft, AiAgentAutonomyV1.Suggestion, AiAgentAutonomyV1.Task]),
        new(ApprovalFollowUpCoordinator, "Onay ve takip koordinatörü", "1",
            ErpPermissions.WorkApprovalsEscalate,
            [AiAgentTriggerV1.WorkEvent, AiAgentTriggerV1.ScheduledReview],
            ["work.approval-evidence.v1", "work.inbox-awaiting-me.v1", "work.overdue-approvals.v1", "sales.pending-approvals.v1"],
            [AiAgentAutonomyV1.Suggestion, AiAgentAutonomyV1.Task, AiAgentAutonomyV1.Notification]),
        new(ShipmentFollowUp, "Sevkiyat takipçisi", "1",
            ErpPermissions.LogisticsLoadingInstructionsCreate,
            [AiAgentTriggerV1.WorkEvent, AiAgentTriggerV1.ScheduledReview],
            ["logistics.pending-shipments.v1", "logistics.instruction-shipment-status.v1", "logistics.order-dispatch-notes.v1"],
            [AiAgentAutonomyV1.Draft, AiAgentAutonomyV1.Task, AiAgentAutonomyV1.Notification]),
        new(CollectionFollowUp, "Tahsilat takipçisi", "1",
            ErpPermissions.FinanceCustomerInstrumentCollect,
            [AiAgentTriggerV1.ScheduledReview],
            ["finance.due-open-items.v1", "finance.due-customer-instruments.v1", "finance.receipt-summary.v1"],
            [AiAgentAutonomyV1.Draft, AiAgentAutonomyV1.Task, AiAgentAutonomyV1.Notification]),
    ];

    public static AiAgentRoleCardV1? Find(string? agentId) =>
        FirstWave.SingleOrDefault(card => string.Equals(card.AgentId, agentId, StringComparison.Ordinal));
}

/// <summary>What starts an agent's work. Agents never talk to each other freely; ERP events and states order the steps.</summary>
public enum AiAgentTriggerV1
{
    /// <summary>The user wrote in the single assistant box.</summary>
    UserMessage = 1,

    /// <summary>A recorded inbound item (e-mail, pasted message, file) in the inbound work log.</summary>
    InboundChannel = 2,

    /// <summary>An ERP event or state change (an approval waiting, a shipment due).</summary>
    WorkEvent = 3,

    /// <summary>A scheduled review (morning summary, due items).</summary>
    ScheduledReview = 4,
}

/// <summary>
/// AI-D82: first-wave autonomy levels. There is deliberately no level that saves, approves, pays or sends: the record is
/// saved by the user and approved by an authorized person (AI-D25, AI-D34; the AI-27 autonomy increase stays deferred).
/// </summary>
public enum AiAgentAutonomyV1
{
    Draft = 1,
    Suggestion = 2,
    Task = 3,
    Notification = 4,
}

/// <summary>One reviewed role card (AI-D82).</summary>
public sealed record AiAgentRoleCardV1(
    string AgentId,
    string DisplayName,
    string CardVersion,
    string ResponsiblePermission,
    IReadOnlyList<AiAgentTriggerV1> Triggers,
    IReadOnlyList<string> AllowedToolIds,
    IReadOnlyList<AiAgentAutonomyV1> Autonomy);
