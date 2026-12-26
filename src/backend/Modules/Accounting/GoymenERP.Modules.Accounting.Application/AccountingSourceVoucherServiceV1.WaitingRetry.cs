using System.Text.Json;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>AG-078: what one retry of a waiting document gave: its draft, or the reason it still waits for.</summary>
public sealed record AccountingWaitingSourceDocumentRetryResultV1(Guid SourceDocumentId, string Outcome, string ReasonCode, Guid? VoucherDraftId)
{
    public const string Drafted = "drafted";
    public const string Waiting = "waiting";

    /// <summary>The held sales cost reached the cost queue. It has its own preparation and approval, so there is no voucher draft here.</summary>
    public const string CostProposed = "cost-proposed";
}

/// <summary>
/// Names the person who asked for a retry. The document itself is offered under the identity that delivered it, so without this record
/// the audit trail would show only the system.
/// </summary>
public interface IAccountingWaitingRetryAuditV1
{
    /// <summary>Stored before the offer. False, with nothing stored, when the document does not wait in the resolved company.</summary>
    Task<bool> RecordRequestAsync(Guid sourceDocumentId, AccountingCommandMetadata person, CancellationToken cancellationToken = default);
}

public sealed partial class AccountingSourceVoucherServiceV1
{
    /// <summary>
    /// Offers one waiting document again on a person's request, under its original key, content and identity. The caller needs the draft
    /// permission and is named in the audit trail; the answer is at most a draft, so another person still approves it. The same key answers the first result again. With the
    /// admission switch closed the document is not offered, no command is recorded and the same key can be sent later.
    /// </summary>
    public async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> RetryWaitingAsync(
        Guid sourceDocumentId, string key, CancellationToken cancellationToken = default)
    {
        const string command = "accounting.source-voucher.waiting-retry.v1";
        const string permission = NormalJournalPermissionNamesV1.DraftCreate;
        if (sourceDocumentId == Guid.Empty || string.IsNullOrWhiteSpace(key) || key.Length > 128)
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        if (!Capture(out var companyId, out var actor, out var actorText)
            || !await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingWaitingSourceDocumentRetryResultV1>();
        if (waitingDocuments is null || retryAudit is null) return new(AccountingApiStatus.Unavailable, null, false, null);

        var keyHash = AccountingApiService.Sha256(key.Trim());
        var requestHash = AccountingApiService.Sha256(command + "|" + sourceDocumentId.ToString("D"));
        try
        {
            if (await commands.FindCommandAsync(command, keyHash, cancellationToken) is { } prior) return await AnswerAsync(ReplayRetry(prior));
            if (!await retryAudit.RecordRequestAsync(sourceDocumentId, new(actorText, permission, [], correlation.CorrelationId,
                    correlation.CausationId, key.Trim(), correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent), cancellationToken))
                return await AnswerAsync(new(AccountingApiStatus.NotFound, null, false, null));

            if (waitingCosts is not null && await waitingCosts.OfferAsync(sourceDocumentId, cancellationToken) is { } cost)
            {
                return await RecordAsync(new(sourceDocumentId, cost.Proposed ? AccountingWaitingSourceDocumentRetryResultV1.CostProposed
                    : AccountingWaitingSourceDocumentRetryResultV1.Waiting, cost.ReasonCode, null));
            }

            if (!await waitingDocuments.HoldsAsync(sourceDocumentId, cancellationToken))
                return await AnswerAsync(new(AccountingApiStatus.NotFound, null, false, null));

            var answer = await waitingDocuments.RetryAsync(sourceDocumentId, cancellationToken);
            if (answer.Outcome == AccountingSourceDocumentAdmissionOutcomeV1.Unavailable)
                return await AnswerAsync(new(AccountingApiStatus.Unavailable, null, false, null));

            var drafted = answer is { Outcome: AccountingSourceDocumentAdmissionOutcomeV1.Admitted, VoucherDraftId: not null };
            return await RecordAsync(new(sourceDocumentId,
                drafted ? AccountingWaitingSourceDocumentRetryResultV1.Drafted : AccountingWaitingSourceDocumentRetryResultV1.Waiting,
                answer.Reason, drafted ? answer.VoucherDraftId : null));
        }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        catch (AccountingInvoiceJournalRetryException) { return new(AccountingApiStatus.Unavailable, null, false, null); }

        async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> RecordAsync(AccountingWaitingSourceDocumentRetryResultV1 value)
        {
            var result = new AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>(AccountingApiStatus.Ok, value, false, null);
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingWaitingSourceDocumentRetryResultV1>();
            try
            {
                await commands.RecordCommandAsync(new(command, keyHash, actorText, requestHash, JsonSerializer.Serialize(result, Json),
                    correlation.CorrelationId), cancellationToken);
                return result;
            }
            catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
            {
                // The same key ran at the same time: both offered the same document, so its first recorded answer is the answer.
                return await AnswerAsync(await commands.FindCommandAsync(command, keyHash, cancellationToken) is { } winner
                    ? ReplayRetry(winner) : new(AccountingApiStatus.Conflict, null, false, exception.Code));
            }
        }

        async Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> AnswerAsync(
            AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> result) =>
            await Allowed(permission, companyId, actor, actorText, cancellationToken) ? result : Denied<AccountingWaitingSourceDocumentRetryResultV1>();

        AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> ReplayRetry(AccountingCommandRecord previous) =>
            previous.ActorId != actorText || previous.RequestHash != requestHash
                ? new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict)
                : (JsonSerializer.Deserialize<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>>(previous.ResultJson, Json)
                    ?? throw new InvalidOperationException("Bekleyen belge komut sonucu okunamadı."))
                    with { IsReplay = true, OriginalCorrelationId = previous.OriginalCorrelationId };
    }
}
