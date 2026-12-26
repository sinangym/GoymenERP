using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoymenERP.Modules.Accounting.Application;

public sealed partial class NormalJournalDraftServiceV1
{
    public static string ApprovalKeyHash(string key) => AccountingApiService.Sha256(key.Trim());
    public static string ApprovalPayloadHash(Guid draftId, long expectedVersion, Guid periodId) =>
        AccountingApiService.Sha256(NormalJournalCommandNamesV1.ApproveDraft + "|"
            + JsonSerializer.Serialize(new { draftId, expectedVersion, periodId }, Json));
    public static string ApprovalOriginalResultDigest(AccountingApiResult<NormalJournalDraftViewV1> answer) =>
        AccountingApiService.Sha256(JsonSerializer.Serialize(answer with { IsReplay = false, OriginalCorrelationId = null }, Json));

    private async Task<AccountingApiResult<NormalJournalDraftViewV1>> AttachNormalApprovalReceiptAsync(
        AccountingApiResult<NormalJournalDraftViewV1> answer, Guid id, long expectedVersion, Guid periodId,
        string key, Guid company, Guid actor, CancellationToken token)
    {
        if (answer.Status != AccountingApiStatus.Ok || answer.Resource is null
            || drafts is not IAccountingNormalJournalDraftDecisionStoreV1 reader) return answer;
        await ReceiptFence(token);
        var command = await commands.FindCommandAsync(NormalJournalCommandNamesV1.ApproveDraft,
            ApprovalKeyHash(key), token);
        await ReceiptFence(token);
        var source = await reader.ReadNormalDraftDecisionAsync(id, ReceiptFence, token);
        await ReceiptFence(token);
        var bound = source is not null && source.Record.CompanyId == company && source.Record.Id == id;
        // S26c: the manager's approval above the FNS-D136 limit stored AwaitingGeneralManager; its own receipt binds it.
        if (answer.Resource.Status == nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager))
            return answer with { Resource = answer.Resource with { WaitingReceipt = bound
                ? BindNormalWaitingReceipt(command, source!.Record, answer, expectedVersion, periodId, key, actor, source.IsCreditSource)
                    is { } waiting ? waiting with { TransferRecordedBy = source.TransferRecordedBy } : null : null } };
        var proof = !bound ? null
            : BindNormalApprovalReceipt(command, source!.Record, answer, expectedVersion, periodId, key, actor, source.IsCreditSource)
                is { } approval ? approval with { TransferRecordedBy = source.TransferRecordedBy } : null;
        return answer with { Resource = answer.Resource with { ApprovalReceipt = proof } };
        Task ReceiptFence(CancellationToken cancellationToken) => FenceAsync(permissions.ApprovePermission, actor, cancellationToken, company);
    }

    /// <summary>Only the original persisted result supplies decision fields. Current source supplies retained immutable facts.</summary>
    public static NormalJournalDraftApprovalReceiptV1? BindNormalApprovalReceipt(
        AccountingCommandRecord? command, NormalJournalDraftRecordV1 source,
        AccountingApiResult<NormalJournalDraftViewV1> answer, long expectedVersion, Guid periodId, string key, Guid actor, bool? isCreditSource = null)
    {
        if (isCreditSource is null || command is null || !ValidNormalDecisionRecord(source) || expectedVersion <= 0 || expectedVersion == long.MaxValue || periodId == Guid.Empty
            || actor == Guid.Empty || string.IsNullOrWhiteSpace(key) || source.PreparedByUserId == actor
            || command.CommandName != NormalJournalCommandNamesV1.ApproveDraft
            || command.IdempotencyKeyHash != ApprovalKeyHash(key)
            || !Guid.TryParse(command.ActorId, out var commandActor) || commandActor != actor || string.IsNullOrWhiteSpace(command.OriginalCorrelationId)
            || command.RequestHash != ApprovalPayloadHash(source.Id, expectedVersion, periodId)) return null;
        AccountingApiResult<NormalJournalDraftViewV1>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<AccountingApiResult<NormalJournalDraftViewV1>>(command.ResultJson, Json);
            // JsonIgnore/unknown fields are not provenance. Only an exact canonical native envelope is certifiable.
            if (!JsonNode.DeepEquals(JsonNode.Parse(command.ResultJson), JsonSerializer.SerializeToNode(stored, Json))) return null;
        }
        catch (JsonException) { return null; }
        if (stored is not { Status: AccountingApiStatus.Ok, IsReplay: false, Code: null, Resource: { } original }
            || stored.OriginalCorrelationId is not null || stored.Field is not null || stored.ExpectedVersion is not null || stored.CurrentVersion is not null
            || answer.Code is not null || answer.Field is not null || answer.ExpectedVersion is not null || answer.CurrentVersion is not null
            || !answer.IsReplay && answer.OriginalCorrelationId is not null || answer.Status != AccountingApiStatus.Ok || answer.Resource is not { } actual
            || original.CompanyId != source.CompanyId || original.DraftId != source.Id
            || original.Version != expectedVersion + 1 || source.Version < original.Version || original.Status != "Approved"
            || original.ApprovedByUserId != actor || original.ApprovedAtUtc is not { } at
            || original.PeriodId != periodId || original.PostedJournalId != source.Id
            || original.Lines is null || actual.Lines is null
            || NormalViewFactsDigest(original) != NormalViewFactsDigest(View(source))
            || JsonSerializer.Serialize(original, Json) != JsonSerializer.Serialize(actual, Json)
            || answer.IsReplay && answer.OriginalCorrelationId != command.OriginalCorrelationId) return null;
        return new(source.CompanyId, source.Id, command.CommandName, command.IdempotencyKeyHash, command.RequestHash,
            actor, expectedVersion, original.Version, periodId, source.Id, command.OriginalCorrelationId, at,
            NormalSourceFactsDigest(source), AccountingApiService.Sha256(command.ResultJson)) { IsCreditSource = isCreditSource };
    }

    /// <summary>
    /// S26c: the receipt of a manager approval that stored the draft AwaitingGeneralManager (FNS-D136): the original persisted
    /// answer at the next version, no approver, period or journal on the draft yet; the current source carries the same facts.
    /// </summary>
    public static NormalJournalDraftWaitingReceiptV1? BindNormalWaitingReceipt(
        AccountingCommandRecord? command, NormalJournalDraftRecordV1 source,
        AccountingApiResult<NormalJournalDraftViewV1> answer, long expectedVersion, Guid periodId, string key, Guid actor, bool? isCreditSource = null)
    {
        if (isCreditSource is null || command is null || !ValidNormalDecisionRecord(source) || expectedVersion <= 0 || expectedVersion == long.MaxValue || periodId == Guid.Empty
            || actor == Guid.Empty || string.IsNullOrWhiteSpace(key) || source.PreparedByUserId == actor
            || command.CommandName != NormalJournalCommandNamesV1.ApproveDraft
            || command.IdempotencyKeyHash != ApprovalKeyHash(key)
            || !Guid.TryParse(command.ActorId, out var commandActor) || commandActor != actor || string.IsNullOrWhiteSpace(command.OriginalCorrelationId)
            || command.RequestHash != ApprovalPayloadHash(source.Id, expectedVersion, periodId)) return null;
        AccountingApiResult<NormalJournalDraftViewV1>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<AccountingApiResult<NormalJournalDraftViewV1>>(command.ResultJson, Json);
            if (!JsonNode.DeepEquals(JsonNode.Parse(command.ResultJson), JsonSerializer.SerializeToNode(stored, Json))) return null;
        }
        catch (JsonException) { return null; }
        if (stored is not { Status: AccountingApiStatus.Ok, IsReplay: false, Code: null, Resource: { } original }
            || stored.OriginalCorrelationId is not null || stored.Field is not null || stored.ExpectedVersion is not null || stored.CurrentVersion is not null
            || answer.Code is not null || answer.Field is not null || answer.ExpectedVersion is not null || answer.CurrentVersion is not null
            || !answer.IsReplay && answer.OriginalCorrelationId is not null || answer.Status != AccountingApiStatus.Ok || answer.Resource is not { } actual
            || original.CompanyId != source.CompanyId || original.DraftId != source.Id
            || original.Version != expectedVersion + 1 || source.Version < original.Version
            || original.Status != nameof(NormalJournalDraftStatusV1.AwaitingGeneralManager)
            || original.ApprovedByUserId is not null || original.ApprovedAtUtc is not null
            || original.PeriodId is not null || original.PostedJournalId is not null
            || original.Lines is null || actual.Lines is null
            || NormalViewFactsDigest(original) != NormalViewFactsDigest(View(source))
            || JsonSerializer.Serialize(original, Json) != JsonSerializer.Serialize(actual, Json)
            || answer.IsReplay && answer.OriginalCorrelationId != command.OriginalCorrelationId) return null;
        return new(source.CompanyId, source.Id, command.CommandName, command.IdempotencyKeyHash, command.RequestHash,
            actor, expectedVersion, original.Version, periodId, command.OriginalCorrelationId,
            NormalSourceFactsDigest(source), AccountingApiService.Sha256(command.ResultJson)) { IsCreditSource = isCreditSource };
    }
}
