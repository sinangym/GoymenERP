using System.Text;
using System.Text.Json;
using GoymenERP.Api.Ai.Tools;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.Api.WorkRuntime.Ai;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Counterparty.Infrastructure.Ai;
using GoymenERP.Modules.Logistics.Application.Ai;
using GoymenERP.Modules.Manufacturing.Application.Ai;

namespace GoymenERP.Api.Ai;

/// <summary>B1's exact-record READ families. The context constrains both the untrusted hint/plan
/// and the owner's returned source; it never authorizes a read, changes the catalogue or creates grounding.</summary>
internal sealed record AiOpenRecordContextBindingV1(AiOpenRecordContextV1 Context, string ToolId, string ToolVersion, string IdField)
{
    public static bool TryBind(AiOpenRecordContextV1 context, out AiOpenRecordContextBindingV1? binding)
    {
        binding = null;
        if (context.TargetId == Guid.Empty || context.ExpectedSourceVersion is { } version && !IsSourceVersion(version)) return false;
        if (context.TargetKind == WorkApprovalEvidenceAiToolV1.TargetKind)
        {
            if (context.WorkApproval is not { } work || !WorkDecisionHostV1.SupportsAiEvidenceKind(work.Kind)
                || !WorkApprovalEvidenceAiToolV1.IsOwnerVersion(work.ExpectedOwnerVersion)) return false;
            binding = new(context, WorkApprovalEvidenceAiToolV1.ToolId, WorkApprovalEvidenceAiToolV1.ToolVersion, WorkApprovalEvidenceAiToolV1.ItemIdField);
            return true;
        }
        if (context.WorkApproval is not null) return false;
        binding = context.TargetKind switch
        {
            FinanceReceiptSummaryAiToolV1.TargetKind => new(context, FinanceReceiptSummaryAiToolV1.ToolId,
                FinanceReceiptSummaryAiToolV1.ToolVersion, FinanceReceiptSummaryAiToolV1.SourceIdField),
            AccountingJournalSummaryAiToolV1.TargetKind => new(context, AccountingJournalSummaryAiToolV1.ToolId,
                AccountingJournalSummaryAiToolV1.ToolVersion, AccountingJournalSummaryAiToolV1.JournalIdField),
            ManufacturingRecordSummaryAiToolV1.PlanTargetKind => new(context, ManufacturingRecordSummaryAiToolV1.PlanToolId,
                ManufacturingRecordSummaryAiToolV1.ToolVersion, ManufacturingRecordSummaryAiToolV1.PlanIdField),
            ManufacturingRecordSummaryAiToolV1.OrderTargetKind => new(context, ManufacturingRecordSummaryAiToolV1.OrderToolId,
                ManufacturingRecordSummaryAiToolV1.ToolVersion, ManufacturingRecordSummaryAiToolV1.OrderIdField),
            InventoryLabelSummaryAiToolV1.TargetKind => new(context, InventoryLabelSummaryAiToolV1.ToolId,
                InventoryLabelSummaryAiToolV1.ToolVersion, InventoryLabelSummaryAiToolV1.LabelIdField),
            PurchasingOrderSummaryAiToolV1.TargetKind => new(context, PurchasingOrderSummaryAiToolV1.ToolId,
                PurchasingOrderSummaryAiToolV1.ToolVersion, PurchasingOrderSummaryAiToolV1.OrderIdField),
            PurchasingNeedAndServiceSummaryAiToolV1.RequestTargetKind => new(context, PurchasingNeedAndServiceSummaryAiToolV1.RequestToolId,
                PurchasingNeedAndServiceSummaryAiToolV1.ToolVersion, PurchasingNeedAndServiceSummaryAiToolV1.RequestIdField),
            PurchasingNeedAndServiceSummaryAiToolV1.ServiceTargetKind => new(context, PurchasingNeedAndServiceSummaryAiToolV1.ServiceToolId,
                PurchasingNeedAndServiceSummaryAiToolV1.ToolVersion, PurchasingNeedAndServiceSummaryAiToolV1.ServiceIdField),
            SalesCustomerReturnSummaryAiToolV1.TargetKind => new(context, SalesCustomerReturnSummaryAiToolV1.ToolId,
                SalesCustomerReturnSummaryAiToolV1.ToolVersion, SalesCustomerReturnSummaryAiToolV1.ReturnIdField),
            PurchasingInvoiceStatusAiToolV1.TargetKind => new(context, PurchasingInvoiceStatusAiToolV1.ToolId,
                PurchasingInvoiceStatusAiToolV1.ToolVersion, PurchasingInvoiceStatusAiToolV1.InvoiceIdField),
            SalesDraftSummaryAiToolV1.TargetKind => new(context, SalesDraftSummaryAiToolV1.ToolId,
                SalesDraftSummaryAiToolV1.ToolVersion, SalesDraftSummaryAiToolV1.DraftIdField),
            CounterpartyPartySummaryAiTool.TargetKind => new(context, CounterpartyPartySummaryAiTool.ToolId,
                CounterpartyPartySummaryAiTool.ToolVersion, CounterpartyPartySummaryAiTool.PartyIdField),
            LogisticsInstructionShipmentStatusAiTool.TargetKind => new(context, LogisticsInstructionShipmentStatusAiTool.ToolId,
                LogisticsInstructionShipmentStatusAiTool.ToolVersion, LogisticsInstructionShipmentStatusAiTool.InstructionIdField),
            _ => null,
        };
        return binding is not null;
    }

    // Owner source versions are SHA256 digests of their released facts, never UI row versions.
    private static bool IsSourceVersion(string? value) => value is { Length: 71 } && value.StartsWith("sha256:", StringComparison.Ordinal)
        && value[7..].All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    public AiToolHintV1 Hint()
    {
        var fields = new Dictionary<string, string> { [IdField] = Context.TargetId.ToString("D") };
        if (Context.WorkApproval is { } work)
        {
            fields[WorkApprovalEvidenceAiToolV1.KindField] = work.Kind;
            fields[WorkApprovalEvidenceAiToolV1.VersionField] = work.ExpectedOwnerVersion;
        }
        return new(ToolId, ToolVersion, JsonSerializer.Serialize(fields));
    }

    public bool Matches(string? tool, string? version, string? arguments, int maxArgumentBytes)
    {
        if (tool != ToolId || version != ToolVersion || arguments is null
            || Encoding.UTF8.GetByteCount(arguments) > maxArgumentBytes) return false;
        try
        {
            using var document = JsonDocument.Parse(arguments);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            var fields = document.RootElement.EnumerateObject().ToArray();
            if (Context.WorkApproval is not null)
                return AiCanonicalJson.Canonicalize(arguments) == AiCanonicalJson.Canonicalize(Hint().ArgumentsJson);
            return fields.Length == 1 && fields[0].Name == IdField
                && AiReadToolArgumentsV1.TryId(fields[0].Value, out var id) && id == Context.TargetId;
        }
        catch (JsonException) { return false; }
    }

    public bool MatchesSource(AiSourceV1? source) => source is not null && source.ToolId == ToolId && source.ToolVersion == ToolVersion
        && source.TargetKind == Context.TargetKind && source.TargetId == Context.TargetId && IsSourceVersion(source.SourceVersion)
        && (Context.ExpectedSourceVersion is null || source.SourceVersion == Context.ExpectedSourceVersion);
}
