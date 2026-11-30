using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.Commands;

public enum WorkAiCommandFamilyV1 { CreateTask = 1, AddNote = 2, CompletePersonalTask = 3 }
public sealed class WorkCreateTaskAiToolV1(IWorkAiCommandSourceV1? owner, ICompanyContext? company, ICurrentUser? user,
    IOptionsMonitor<AiCommandOptions> options, TimeProvider clock)
    : WorkAiCommandToolV1(WorkAiCommandFamilyV1.CreateTask, owner, company, user, options, clock);
public sealed class WorkAddNoteAiToolV1(IWorkAiCommandSourceV1? owner, ICompanyContext? company, ICurrentUser? user,
    IOptionsMonitor<AiCommandOptions> options, TimeProvider clock)
    : WorkAiCommandToolV1(WorkAiCommandFamilyV1.AddNote, owner, company, user, options, clock);
public sealed class WorkCompletePersonalTaskAiToolV1(IWorkAiCommandSourceV1? owner, ICompanyContext? company, ICurrentUser? user,
    IOptionsMonitor<AiCommandOptions> options, TimeProvider clock)
    : WorkAiCommandToolV1(WorkAiCommandFamilyV1.CompletePersonalTask, owner, company, user, options, clock);

/// <summary>Only C1 calls this adapter after a concrete human approval. Model planning never calls native writes.</summary>
public abstract class WorkAiCommandToolV1(WorkAiCommandFamilyV1 family, IWorkAiCommandSourceV1? owner,
    ICompanyContext? company, ICurrentUser? user, IOptionsMonitor<AiCommandOptions> options, TimeProvider clock)
    : IAiOwnerCommandToolV1, IAiOwnerCommandEffectsV1
{
    public IReadOnlyCollection<AiCommandEffectV1> Effects { get; } = [AiCommandEffectV1.RecordChange];
    public AiToolDescriptorV1 Descriptor { get; } = Describe(family);

    public async Task<AiPreviewResultV1> PreviewAsync(AiToolInputV1 input, AiServerContextV1 context, CancellationToken token = default)
    {
        if (owner is null || company is null || user is null) return new(AiToolOutcomeV1.Unavailable);
        if (!Current(context)) return new(AiToolOutcomeV1.Denied);
        if (!TryInput(family, input.ArgumentsJson, out var native)) return new(AiToolOutcomeV1.Invalid);
        if (options.CurrentValue.PreviewLifetime is not { } lifetime || lifetime <= TimeSpan.Zero) return new(AiToolOutcomeV1.Unavailable);
        try
        {
            var source = await owner.ReadCommandTargetAsync(native!, token);
            if (!Current(context) || source.CompanyId != context.CompanyId || !Guid.TryParse(context.ActorId, out var actor) || source.ActorUserId != actor)
                return new(AiToolOutcomeV1.Denied);
            var now = clock.GetUtcNow();
            using var arguments = JsonDocument.Parse(input.ArgumentsJson);
            return new(AiToolOutcomeV1.Succeeded, new AiPreviewV1(Guid.NewGuid(), source.TargetKind, source.TargetId, source.TargetVersion,
                input.ArgumentsJson, JsonSerializer.Serialize(new { operation = Descriptor.OwnerCommandName, inputs = arguments.RootElement,
                    owner = "Work", commercialApproval = false, payment = false }), [], now, now + lifetime));
        }
        catch (WorkCollaborationException error) { return new(error.Status switch { 401 or 403 => AiToolOutcomeV1.Denied, 404 => AiToolOutcomeV1.NotFound, 409 => AiToolOutcomeV1.Conflict, 400 or 422 => AiToolOutcomeV1.Invalid, _ => AiToolOutcomeV1.Unavailable }); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return new(AiToolOutcomeV1.Unavailable); }
    }

    public async Task<AiOwnerRecordedResultV1> ExecuteAsync(AiOwnerCommandRequestV1 request, CancellationToken token = default)
    {
        var input = RequireRequest(request);
        var commandOwner = owner ?? throw new InvalidOperationException("Native Work owner is unavailable.");
        var current = await commandOwner.ReadCommandTargetAsync(input, token);
        if (!Current(request.ServerContext) || current.CompanyId != request.ServerContext.CompanyId
            || !Guid.TryParse(request.ServerContext.ActorId, out var actor) || current.ActorUserId != actor
            || current.TargetKind != request.Preview.TargetKind || current.TargetId != request.Preview.TargetId
            || current.TargetVersion != request.Preview.TargetVersion) throw new InvalidOperationException("Work preview is no longer current.");
        var result = await commandOwner.ExecuteCommandAsync(input, Metadata(request), token);
        return Recorded(request, result, false);
    }
    public async Task<AiOwnerLookupResultV1> FindResultAsync(AiOwnerCommandRequestV1 request, CancellationToken token = default)
    {
        var input = RequireRequest(request);
        var commandOwner = owner ?? throw new InvalidOperationException("Native Work owner is unavailable.");
        var result = await commandOwner.FindCommandResultAsync(input, Metadata(request), token);
        return result is null ? new(request) : new(request, recordedResult: Recorded(request, result, true));
    }
    private AiOwnerRecordedResultV1 Recorded(AiOwnerCommandRequestV1 request, WorkAiCommandReceiptV1 receipt, bool replay)
    {
        if (!Current(request.ServerContext) || receipt.CompanyId != request.ServerContext.CompanyId
            || !Guid.TryParse(request.ServerContext.ActorId, out var actor) || receipt.ActorUserId != actor
            || receipt.Command != Descriptor.OwnerCommandName || receipt.OriginalCorrelationId != request.ServerContext.CorrelationId
            || receipt.TargetId == Guid.Empty || string.IsNullOrWhiteSpace(receipt.RequestHash)
            || !receipt.EvidenceReference.StartsWith("work.collaboration-attempt:", StringComparison.Ordinal)
            || receipt.RecordedAtUtc < request.CommandContext.Audit.ApprovedAtUtc)
            throw new InvalidOperationException("Native Work receipt does not bind this approved request.");
        var input = RequireRequest(request);
        var target = input switch
        {
            WorkAiCreateTaskV1 create => (Kind: "work.task-assignment", Id: create.Request.AssigneeUserId, Version: "new:" + receipt.RequestHash),
            WorkAiAddNoteV1 note => (Kind: "work.record-note", Id: note.RecordId, Version: "append:" + receipt.RequestHash),
            WorkAiCompleteTaskV1 complete => (Kind: "work.personal-task", Id: complete.TaskId, Version: complete.ExpectedVersion),
            _ => throw new InvalidOperationException("Unknown Work command."),
        };
        if (request.Preview.TargetKind != target.Kind || request.Preview.TargetId != target.Id || request.Preview.TargetVersion != target.Version)
            throw new InvalidOperationException("Receipt does not bind the original preview target.");
        var result = receipt.Outcome switch
        {
            "Applied" when receipt.ResultVersion is not null && receipt.RefusalCode is null => new AiCommandResultV1(AiCommandOutcomeV1.Applied, receipt.ResultVersion, isReplay: replay),
            "Refused" when receipt.ResultVersion is null && receipt.RefusalCode is not null => new AiCommandResultV1(AiCommandOutcomeV1.Refused, refusalCode: receipt.RefusalCode, isReplay: replay),
            _ => throw new InvalidOperationException("Unsupported native Work receipt."),
        };
        return new(request, new(request.RequestIdentityJson, request.CommandContext.IdempotencyKey, Descriptor.OwnerModule,
            Descriptor.OwnerCommandName!, Descriptor.Contract.SourceContract, receipt.EvidenceReference, clock.GetUtcNow()), result);
    }
    private WorkAiCommandInputV1 RequireRequest(AiOwnerCommandRequestV1 request)
    {
        if (!Current(request.ServerContext) || request.Tool.ToolId != Descriptor.ToolId || request.Tool.Version != Descriptor.Version
            || request.Tool.OwnerCommandName != Descriptor.OwnerCommandName || request.Tool.Contract != Descriptor.Contract
            || !TryInput(family, request.Preview.CanonicalCommandJson, out var input)) throw new InvalidOperationException("Unbound Work command request.");
        return input!;
    }
    private bool Current(AiServerContextV1 context) => owner is not null && company is { IsResolved: true }
        && company.CompanyId == context.CompanyId && user is { IsAuthenticated: true }
        && Guid.TryParse(user.UserId, out var actor) && Guid.TryParse(context.ActorId, out var expected) && actor == expected && user.CanAccessCompany(context.CompanyId);
    private static WorkCommandMetadataV1 Metadata(AiOwnerCommandRequestV1 request) =>
        new(request.CommandContext.IdempotencyKey, request.ServerContext.CorrelationId, request.ServerContext.CausationId);

    public static bool TryInput(WorkAiCommandFamilyV1 family, string json, out WorkAiCommandInputV1? input)
    {
        input = null;
        try
        {
            using var document = JsonDocument.Parse(json); var value = document.RootElement;
            if (value.ValueKind != JsonValueKind.Object) return false;
            var fields = Fields(family);
            var names = value.EnumerateObject().Select(property => property.Name).ToArray();
            if (names.Length != fields.Length || names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Except(fields, StringComparer.Ordinal).Any()) return false;
            JsonElement Property(string name) => value.TryGetProperty(name, out var field) ? field : throw new FormatException();
            string Text(string name) => Property(name).GetString() ?? throw new FormatException();
            Guid Id(string name) => Guid.TryParseExact(Text(name), "D", out var id) && id != Guid.Empty ? id : throw new FormatException();
            string? Optional(string name) => Property(name).ValueKind == JsonValueKind.Null ? null : Text(name);
            if (family == WorkAiCommandFamilyV1.CreateTask)
            {
                var recordType = Optional("recordType");
                Guid? recordId = Property("recordId").ValueKind == JsonValueKind.Null ? null : Id("recordId");
                if ((recordType is null) != (recordId is null) || recordType is not null && !WorkRecordTypesV1.TryParse(recordType, out _)) return false;
                var dueText = Text("dueAtUtc");
                if (!dueText.EndsWith("Z", StringComparison.Ordinal) && !dueText.EndsWith("+00:00", StringComparison.Ordinal)) return false;
                var due = Property("dueAtUtc").Deserialize<DateTimeOffset>();
                if (due.Offset != TimeSpan.Zero) return false;
                input = new WorkAiCreateTaskV1(new(Text("title"), Optional("details"), Id("assigneeUserId"), due, recordType, recordId));
            }
            else if (family == WorkAiCommandFamilyV1.AddNote)
            {
                var recordType = Text("recordType"); if (!WorkRecordTypesV1.TryParse(recordType, out _)) return false;
                input = new WorkAiAddNoteV1(recordType, Id("recordId"), Text("body"));
            }
            else if (family == WorkAiCommandFamilyV1.CompletePersonalTask)
            {
                var version = Text("expectedVersion");
                if (!long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1 || parsed == long.MaxValue || parsed.ToString(CultureInfo.InvariantCulture) != version) return false;
                input = new WorkAiCompleteTaskV1(Id("taskId"), version);
            }
            return input is not null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or ArgumentException) { return false; }
    }
    public static bool TryFamily(string? toolId, out WorkAiCommandFamilyV1 family)
    {
        foreach (var candidate in Enum.GetValues<WorkAiCommandFamilyV1>())
            if (Describe(candidate).ToolId == toolId) { family = candidate; return true; }
        family = default; return false;
    }
    private static string[] Fields(WorkAiCommandFamilyV1 family) => family switch
    {
        WorkAiCommandFamilyV1.CreateTask => ["title", "details", "assigneeUserId", "dueAtUtc", "recordType", "recordId"],
        WorkAiCommandFamilyV1.AddNote => ["recordType", "recordId", "body"],
        WorkAiCommandFamilyV1.CompletePersonalTask => ["taskId", "expectedVersion"],
        _ => [],
    };
    private static AiToolDescriptorV1 Describe(WorkAiCommandFamilyV1 family)
    {
        var (id, permission, command) = family switch
        {
            WorkAiCommandFamilyV1.CreateTask => ("work.task-create.v1", WorkPermissionManifestV1.TasksAssign, WorkCollaborationCommandsV1.CreateTask),
            WorkAiCommandFamilyV1.AddNote => ("work.record-note-add.v1", WorkPermissionManifestV1.NotesWrite, WorkCollaborationCommandsV1.AddNote),
            WorkAiCommandFamilyV1.CompletePersonalTask => ("work.personal-task-complete.v1", WorkPermissionManifestV1.TasksComplete, WorkCollaborationCommandsV1.CompleteTask),
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
        return new(id, "1", "Work", AiToolRiskClassV1.Write, AiDataClassV1.Confidential, [permission], Fields(family), command,
            new("work.commands.input@1", "work.commands.receipt@1", "strict-native-fields@1", "work.collaboration-limits@1",
                "contracts/ai/tool-catalog-v1.json", "current-company+native-permission@1", "work.collaboration-attempts@1", "on-premises-only@1"),
            "Prepare only one native Work task creation, record note addition or completion of the current user's personal task. "
            + "Execution requires the existing C1 concrete human preview approval. Never approve commercial records, pay, assign authority or publish policy. "
            + "Task completion is not approval. Input contains no company; owner enforces current company, permission, assignee, record access and expected task version. "
            + "Create/append operations have no existing parent version to change. Unknown results only read the original durable key; never resend or infer no effect.");
    }
}
