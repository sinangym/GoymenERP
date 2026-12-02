using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Ai.Gateway;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Grounds only native released owner counts. Gateway owns reservation/settlement; no tool/model bypass.</summary>
public sealed class AiScheduledTaskSummaryComposerV1(ICompanyContext company, ICurrentUser user,
    IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> options,
    IWorkScheduledMorningGroundingReadV1? morning = null, IAiGatewayV1? gateway = null, AiScheduledTaskBackgroundGatewayV1? backgroundGateway = null) : IAiScheduledTaskSummaryComposerV1
{
    private const string ToolId = "work.scheduled-morning-summary";
    private const string ToolVersion = "v1";
    private const string TargetKind = "work.digest";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AiScheduledTaskSummaryV1?> ComposeAsync(AiScheduledTaskSummaryRequestV1 request,
        Func<CancellationToken, Task> freshOwnerFence, CancellationToken token = default)
    {
        var first = await Read(request, freshOwnerFence, token);
        if (first is null || (request.ActualActorId == AiScheduledTaskSystemExecutionV1.ActorId
            ? backgroundGateway is null : gateway is null)) return null;
        var hash = SourceHash(request, first);
        var source = new AiSourceV1(ToolId, ToolVersion, TargetKind, first.DigestId, AiScheduledTaskSummaryTextV1.Title, hash,
            first.SlotUtc, AiDataClassV1.Internal);
        await Fence(request, freshOwnerFence, token);
        var gatewayRequest = new AiGatewayRequestV1(AiFeatureV1.Scheduled, AiTaskKindV1.Summarize,
            AiScheduledTaskSummaryTextV1.Instruction, AiDataClassV1.Internal,
            [new(ToolId, ToolVersion, JsonSerializer.Serialize(first.Counts.ToDictionary(x => x.Kind, x => x.Count, StringComparer.Ordinal), Json), source)],
            new(request.CompanyId, request.ActualActorId, request.Metadata.CorrelationId, request.Metadata.CausationId));
        var result = request.ActualActorId == AiScheduledTaskSystemExecutionV1.ActorId
            ? await backgroundGateway!.ComposeAsync(gatewayRequest, Guid.Parse(request.OwnerActorId),
                ct => Fence(request, freshOwnerFence, ct), token)
            : await gateway!.ComposeAsync(gatewayRequest, token);
        await Fence(request, freshOwnerFence, token);
        if (result is not { Status: AiGatewayStatusV1.Answered, Answer: { Grounded: true } answer }
            || string.IsNullOrWhiteSpace(answer.Text) || string.IsNullOrWhiteSpace(answer.PolicyVersion)
            || answer.Citations is not { Count: 1 }) return null;
        if (answer.Citations[0] is not { } citation) return null;
        var summary = new AiScheduledTaskSummaryV1(answer.Text, hash,
            new(citation.ToolId, citation.ToolVersion, citation.TargetKind, citation.TargetId, citation.Title,
                citation.SourceVersion, citation.AsOfUtc), answer.PolicyVersion);
        return await ValidateAsync(request, summary, freshOwnerFence, token) ? summary : null;
    }

    public async Task<bool> ValidateAsync(AiScheduledTaskSummaryRequestV1 request, AiScheduledTaskSummaryV1 summary,
        Func<CancellationToken, Task> freshOwnerFence, CancellationToken token = default)
    {
        var current = await Read(request, freshOwnerFence, token);
        if (current is null || summary is null || string.IsNullOrWhiteSpace(summary.Text)
            || string.IsNullOrWhiteSpace(summary.PolicyVersion)) return false;
        var hash = SourceHash(request, current);
        var expected = new AiScheduledTaskSummaryCitationV1(ToolId, ToolVersion, TargetKind, current.DigestId,
            AiScheduledTaskSummaryTextV1.Title, hash, current.SlotUtc);
        return summary.SourceSha256 == hash && summary.Citation == expected;
    }

    private async Task<WorkMorningSummaryV1?> Read(AiScheduledTaskSummaryRequestV1 request,
        Func<CancellationToken, Task> freshOwnerFence, CancellationToken token)
    {
        await Fence(request, freshOwnerFence, token);
        if (morning is null) return null;
        WorkMorningSummaryV1? result;
        try
        {
            result = await morning.ReadGroundingAsync(new(request.CompanyId, Guid.Parse(request.OwnerActorId),
                request.SlotUtc, request.ScheduleVersion), token);
        }
        catch (WorkCollaborationException failure)
        {
            throw new AiScheduledTaskException(failure.Status is 401 or 403 ? 403 : 503,
                failure.Status is 401 or 403 ? "forbidden" : "ai_scheduled_task_unavailable");
        }
        await Fence(request, freshOwnerFence, token);
        if (result is null) return null;
        if (result.CompanyId != request.CompanyId || result.DigestId == Guid.Empty || result.SlotUtc != request.SlotUtc
            || result.ScheduleVersion != request.ScheduleVersion || result.Counts is null
            || result.Counts.Any(x => x is null || x.Count < 0 || string.IsNullOrWhiteSpace(x.Kind))
            || result.Counts.Select(x => x.Kind).Distinct(StringComparer.Ordinal).Count() != result.Counts.Count) throw Unavailable();
        return result with { Counts = result.Counts.OrderBy(x => x.Kind, StringComparer.Ordinal).ToArray() };
    }

    private async Task Fence(AiScheduledTaskSummaryRequestV1 request, Func<CancellationToken, Task> freshOwnerFence,
        CancellationToken token)
    {
        Fresh();
        await freshOwnerFence(token);
        Fresh();
        void Fresh()
        {
            token.ThrowIfCancellationRequested();
            if (!company.IsResolved || company.CompanyId != request.CompanyId || request.CompanyId == Guid.Empty
                || request.TaskId == Guid.Empty || !Guid.TryParse(request.OwnerActorId, out var owner) || owner == Guid.Empty
                || request.SlotUtc.Offset != TimeSpan.Zero || string.IsNullOrWhiteSpace(request.ScheduleVersion)) throw Unavailable();
            if (request.ActualActorId != AiScheduledTaskSystemExecutionV1.ActorId
                && (!user.IsAuthenticated || user.UserId != request.ActualActorId || request.ActualActorId != request.OwnerActorId
                    || !user.CanAccessCompany(request.CompanyId))) throw new AiScheduledTaskException(403, "forbidden");
            if (!AiRuntimeOptionsReader.TryRead(runtime, out var configured) || !configured!.Enabled
                || !AiScheduledTaskApiOptions.IsEnabled(options)) throw Unavailable();
        }
    }

    private static string SourceHash(AiScheduledTaskSummaryRequestV1 request, WorkMorningSummaryV1 source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            request.CompanyId, request.TaskId, request.OwnerActorId, source.DigestId, source.SlotUtc,
            source.ScheduleVersion, source.Counts,
        }, Json)))).ToLowerInvariant();
    private static AiScheduledTaskException Unavailable() => new(503, "ai_scheduled_task_unavailable");
}
