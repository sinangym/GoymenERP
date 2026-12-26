using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoymenERP.Modules.Accounting.Application;

public sealed partial class AccountingJournalReversalServiceV1
{
    public static string JournalReversalApprovalKeyHash(string key) => AccountingApiService.Sha256(key.Trim());
    public static string JournalReversalApprovalPayloadHash(Guid proposalId, int expectedVersion) => AccountingApiService.Sha256(
        AccountingJournalReversalCommandNamesV1.Approve + "|" + JsonSerializer.Serialize(new { proposalId, expectedVersion }, Json));
    public static string JournalReversalOriginalResultDigest(AccountingApiResult<AccountingJournalReversalProposalViewV1> answer) =>
        AccountingApiService.Sha256(JsonSerializer.Serialize(answer with { IsReplay = false, OriginalCorrelationId = null }, Json));

    private async Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> AttachJournalReversalReceiptAsync(
        AccountingApiResult<AccountingJournalReversalProposalViewV1> answer, Guid id, int expected, string key,
        Guid company, Guid actor, string actorId, CancellationToken token)
    {
        if (answer.Status != AccountingApiStatus.Ok || answer.Resource is null || proposals is not IAccountingJournalReversalDecisionStoreV1 reader) return answer;
        await ReceiptFence(token);
        var command = await commands.FindCommandAsync(AccountingJournalReversalCommandNamesV1.Approve, JournalReversalApprovalKeyHash(key), token);
        await ReceiptFence(token);
        var source = await reader.ReadJournalReversalDecisionAsync(id, ReceiptFence, token);
        await ReceiptFence(token);
        var receipt = source is null || !ValidJournalReversalSource(source, company, id) ? null
            : BindJournalReversalApprovalReceipt(command, source, answer, expected, key, actor);
        return answer with { Resource = answer.Resource with { ApprovalReceipt = receipt } };
        Task ReceiptFence(CancellationToken cancellationToken) =>
            FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve, company, actor, actorId, cancellationToken);
    }

    /// <summary>
    /// S26b (Onaylarım): after an approval answered <c>AwaitingGeneralManager</c>, reads the recorded approval command and the
    /// waiting step under the same approval fence and binds them. Null when anything does not match (the caller fails closed).
    /// Kept apart from the proposal view so the view's contract does not change.
    /// </summary>
    public async Task<AccountingJournalReversalWaitingReceiptV1?> ReadJournalReversalWaitingReceiptAsync(
        AccountingApiResult<AccountingJournalReversalProposalViewV1> answer, Guid id, int expected, string key,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (answer.Status != AccountingApiStatus.Ok
            || answer.Resource?.Status != nameof(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager)
            || string.IsNullOrWhiteSpace(key) || proposals is not IAccountingJournalReversalDecisionStoreV1 reader
            || !HasContext() || ActorGuid() is not { } actor) return null;
        var company = companyContext.CompanyId;
        var actorId = currentUser.UserId!;
        await ReceiptFence(token);
        var command = await commands.FindCommandAsync(AccountingJournalReversalCommandNamesV1.Approve, JournalReversalApprovalKeyHash(key), token);
        await ReceiptFence(token);
        var source = await reader.ReadJournalReversalDecisionAsync(id, ReceiptFence, token);
        await ReceiptFence(token);
        return source is null || !ValidJournalReversalSource(source, company, id) ? null
            : BindJournalReversalWaitingReceipt(command, source, answer, expected, key, actor);
        Task ReceiptFence(CancellationToken cancellationToken) =>
            FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve, company, actor, actorId, cancellationToken);
    }

    public static AccountingJournalReversalApprovalReceiptV1? BindJournalReversalApprovalReceipt(AccountingCommandRecord? command,
        AccountingJournalReversalDecisionSourceV1 source, AccountingApiResult<AccountingJournalReversalProposalViewV1> answer,
        int expectedVersion, string key, Guid actor)
    {
        var proposal = source.Proposal;
        if (expectedVersion < 1 || expectedVersion == int.MaxValue || string.IsNullOrWhiteSpace(key) || actor == Guid.Empty
            || proposal.ProposedBy == actor || !ValidJournalReversalSource(source, proposal.CompanyId, proposal.ProposalId)
            || !source.ReversalJournalBound || command is null || command.CommandName != AccountingJournalReversalCommandNamesV1.Approve
            || command.IdempotencyKeyHash != JournalReversalApprovalKeyHash(key)
            || command.RequestHash != JournalReversalApprovalPayloadHash(proposal.ProposalId, expectedVersion)
            || !Guid.TryParse(command.ActorId, out var commandActor) || commandActor != actor
            || string.IsNullOrWhiteSpace(command.OriginalCorrelationId) || command.OriginalCorrelationId != source.ReversalCorrelationId) return null;
        AccountingApiResult<AccountingJournalReversalProposalViewV1>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<AccountingApiResult<AccountingJournalReversalProposalViewV1>>(command.ResultJson, Json);
            if (!JsonNode.DeepEquals(JsonNode.Parse(command.ResultJson), JsonSerializer.SerializeToNode(stored, Json))) return null;
        }
        catch (JsonException) { return null; }
        if (stored is not { Status: AccountingApiStatus.Ok, Resource: { } original, IsReplay: false, Code: null, Field: null,
                ExpectedVersion: null, CurrentVersion: null, OriginalCorrelationId: null }
            || answer is not { Status: AccountingApiStatus.Ok, Resource: not null, Code: null, Field: null, ExpectedVersion: null, CurrentVersion: null }
            || (answer.IsReplay ? answer.OriginalCorrelationId != command.OriginalCorrelationId : answer.OriginalCorrelationId is not null)
            || original.Status != "Approved" || original.Version != expectedVersion + 1 || original.DecidedBy != actor
            || original.DecidedAtUtc is not { } approved || approved.Offset != TimeSpan.Zero || original.ReversalJournalId is not { } reversal
            || JsonSerializer.Serialize(original, Json) != JsonSerializer.Serialize(View(proposal), Json)
            || JsonSerializer.Serialize(original, Json) != JsonSerializer.Serialize(answer.Resource, Json)) return null;
        return new(proposal.CompanyId, proposal.ProposalId, proposal.SourceJournalId, reversal, proposal.PeriodId,
            command.CommandName, command.IdempotencyKeyHash, command.RequestHash, actor, expectedVersion, original.Version,
            command.OriginalCorrelationId, approved, JournalReversalSourceFactsDigest(original), AccountingApiService.Sha256(command.ResultJson))
        {
            CancellationSourceActorId = source.CancellationSourceActorId, CancellationSourceActorProofEstablished = true,
            FinanceExcludedPeople = FinanceExcludedPeople(source), FinanceExcludedPeopleUnestablished = source.FinanceDecidersUnestablished,
        };
    }

    /// <summary>
    /// S26b: binds a manager approval that stored <c>AwaitingGeneralManager</c>. Same command checks as the approval receipt;
    /// the proposal must still wait with exactly one step whose manager is the actor, no journal and no decision.
    /// </summary>
    public static AccountingJournalReversalWaitingReceiptV1? BindJournalReversalWaitingReceipt(AccountingCommandRecord? command,
        AccountingJournalReversalDecisionSourceV1 source, AccountingApiResult<AccountingJournalReversalProposalViewV1> answer,
        int expectedVersion, string key, Guid actor)
    {
        var proposal = source.Proposal;
        if (expectedVersion < 1 || expectedVersion == int.MaxValue || string.IsNullOrWhiteSpace(key) || actor == Guid.Empty
            || proposal.ProposedBy == actor || !ValidJournalReversalSource(source, proposal.CompanyId, proposal.ProposalId)
            || proposal.Status != AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager
            || source.WaitingStep is not { } step || step.ManagerApprovedBy != actor || source.ReversalJournalBound
            || command is null || command.CommandName != AccountingJournalReversalCommandNamesV1.Approve
            || command.IdempotencyKeyHash != JournalReversalApprovalKeyHash(key)
            || command.RequestHash != JournalReversalApprovalPayloadHash(proposal.ProposalId, expectedVersion)
            || !Guid.TryParse(command.ActorId, out var commandActor) || commandActor != actor
            || string.IsNullOrWhiteSpace(command.OriginalCorrelationId)) return null;
        AccountingApiResult<AccountingJournalReversalProposalViewV1>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<AccountingApiResult<AccountingJournalReversalProposalViewV1>>(command.ResultJson, Json);
            if (!JsonNode.DeepEquals(JsonNode.Parse(command.ResultJson), JsonSerializer.SerializeToNode(stored, Json))) return null;
        }
        catch (JsonException) { return null; }
        if (stored is not { Status: AccountingApiStatus.Ok, Resource: { } original, IsReplay: false, Code: null, Field: null,
                ExpectedVersion: null, CurrentVersion: null, OriginalCorrelationId: null }
            || answer is not { Status: AccountingApiStatus.Ok, Resource: not null, Code: null, Field: null, ExpectedVersion: null, CurrentVersion: null }
            || (answer.IsReplay ? answer.OriginalCorrelationId != command.OriginalCorrelationId : answer.OriginalCorrelationId is not null)
            || original.Status != nameof(AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager)
            || original.Version != expectedVersion + 1 || original.DecidedBy is not null || original.DecidedAtUtc is not null
            || original.ReversalJournalId is not null || original.DecisionReason is not null
            || JsonSerializer.Serialize(original, Json) != JsonSerializer.Serialize(View(proposal), Json)
            || JsonSerializer.Serialize(original, Json) != JsonSerializer.Serialize(answer.Resource, Json)) return null;
        return new(proposal.CompanyId, proposal.ProposalId, proposal.SourceJournalId, proposal.PeriodId, command.CommandName,
            command.IdempotencyKeyHash, command.RequestHash, actor, expectedVersion, original.Version, command.OriginalCorrelationId,
            step.ManagerApprovedAtUtc, JournalReversalSourceFactsDigest(original), AccountingApiService.Sha256(command.ResultJson))
        {
            CancellationSourceActorId = source.CancellationSourceActorId, CancellationSourceActorProofEstablished = true,
            FinanceExcludedPeople = FinanceExcludedPeople(source), FinanceExcludedPeopleUnestablished = source.FinanceDecidersUnestablished,
        };
    }
}
