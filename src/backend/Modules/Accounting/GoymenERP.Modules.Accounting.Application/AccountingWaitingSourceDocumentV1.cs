using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>The frozen content of a waiting source document. A retry offers exactly this content; no date or amount is read again.</summary>
public static class AccountingWaitingSourceDocumentV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Freeze(AccountingSourceDocumentAdmissionRequestV1 request) => JsonSerializer.Serialize(request, Json);

    /// <summary>Null when the stored content is unreadable or belongs to another company or document.</summary>
    public static AccountingSourceDocumentAdmissionRequestV1? Thaw(string? json, Guid companyId, Guid sourceDocumentId)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var request = JsonSerializer.Deserialize<AccountingSourceDocumentAdmissionRequestV1>(json, Json);
            return request is not null && request.CompanyId == companyId && request.SourceDocumentId == sourceDocumentId ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Reads the waiting documents of the server-resolved company that hold their frozen content.</summary>
public interface IAccountingWaitingSourceDocumentReadV1
{
    /// <summary>The frozen content; null when the document is not waiting or holds none.</summary>
    Task<string?> ReadHeldRequestAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default);

    /// <summary>The waiting documents, oldest first.</summary>
    Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reports a waiting document that could not be offered again after a mapping activation.</summary>
public interface IAccountingWaitingSourceDocumentLogV1
{
    /// <summary><paramref name="sourceDocumentId"/> is null when the waiting list itself could not be read.</summary>
    void OfferFailed(Guid? sourceDocumentId, string errorType);
}

/// <summary>
/// FNS-D259: Finance's documented TL amount of a held foreign movement. The host reads it from Finance under the current user; without a
/// host the movement keeps waiting. Accounting never converts an amount itself.
/// </summary>
public interface IAccountingFinanceMovementTlReadV1
{
    /// <summary>The exact TL amount as decimal text; null while Finance has none, refuses the reader or cannot be read.</summary>
    Task<string?> ReadTlAmountAsync(Guid companyId, string documentKind, Guid sourceId, long sourceVersion, CancellationToken cancellationToken = default);

    /// <summary>FNS-D267: the TL amount with its rate, from one read. A host that only knows the amount answers without a rate.</summary>
    async Task<AccountingFinanceKnownTlV1> ReadKnownTlAsync(Guid companyId, string documentKind, Guid sourceId, long sourceVersion,
        CancellationToken cancellationToken = default) =>
        new(await ReadTlAmountAsync(companyId, documentKind, sourceId, sourceVersion, cancellationToken), null);
}

/// <summary>What Finance knows of a foreign movement's TL side; either may be missing and nothing missing is estimated.</summary>
public sealed record AccountingFinanceKnownTlV1(string? Amount, AccountingFinanceRateV1? Rate);

/// <summary>
/// Retries waiting source documents under their original key through the one admission port, so a repeated or concurrent retry can
/// only answer the same draft. The document keeps the identity that delivered it; the caller needs the draft permission.
/// </summary>
public sealed class AccountingWaitingSourceDocumentRetryServiceV1(
    IAccountingWaitingSourceDocumentReadV1 waiting,
    IAccountingSourceDocumentAdmissionPortV1 admission,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    IAccountingWaitingSourceDocumentLogV1? log = null,
    IAccountingFinanceMovementTlReadV1? tlAmounts = null)
{
    public async Task<AccountingSourceDocumentAdmissionAnswerV1> RetryAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!correlation.IsResolved || !TryContext(out var company, out var actor) || !await AllowedAsync(company, actor, cancellationToken))
        {
            return Denied;
        }

        var request = AccountingWaitingSourceDocumentV1.Thaw(
            await waiting.ReadHeldRequestAsync(sourceDocumentId, cancellationToken), company, sourceDocumentId);
        if (!await AllowedAsync(company, actor, cancellationToken))
        {
            return Denied;
        }

        return request is null
            ? AccountingSourceDocumentAdmissionAnswerV1.Unavailable
            : await admission.AdmitAsync(await WithKnownTlAsync(request, cancellationToken) with { CorrelationId = correlation.CorrelationId, CausationId = request.CorrelationId },
                cancellationToken);
    }

    /// <summary>True while the document waits in the resolved company and its frozen content can be read.</summary>
    public async Task<bool> HoldsAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default) =>
        companyContext.IsResolved && AccountingWaitingSourceDocumentV1.Thaw(
            await waiting.ReadHeldRequestAsync(sourceDocumentId, cancellationToken), companyContext.CompanyId, sourceDocumentId) is not null;

    /// <summary>One attempt per waiting document; a document that still waits or fails does not stop the next one.</summary>
    public async Task<IReadOnlyDictionary<Guid, AccountingSourceDocumentAdmissionAnswerV1>> RetryAllAsync(
        CancellationToken cancellationToken = default)
    {
        var answers = new Dictionary<Guid, AccountingSourceDocumentAdmissionAnswerV1>();
        if (!TryContext(out var company, out var actor) || !await AllowedAsync(company, actor, cancellationToken))
        {
            return answers;
        }

        foreach (var id in await waiting.ListAsync(cancellationToken))
        {
            answers[id] = await RetryAsync(id, cancellationToken);
        }

        return answers;
    }

    /// <summary>
    /// Offers every held document again after a mapping was activated. The activation passed its own fences and answers what these
    /// documents wait for, so no draft permission is asked of the activator: each offer still passes the admission authority under the
    /// identity that delivered it and yields at most a draft. The activation is already committed: a document that fails stays visible
    /// as waiting, never stops the next one and never changes the activation's answer.
    /// </summary>
    public async Task ResumeAfterActivationAsync(CancellationToken cancellationToken = default)
    {
        if (!correlation.IsResolved || !TryContext(out var company, out _))
        {
            return;
        }

        IReadOnlyList<Guid> held = [];
        await ContainAsync(null, async () => held = await waiting.ListAsync(cancellationToken));
        foreach (var id in held)
        {
            await ContainAsync(id, () => OfferHeldAsync(id));
        }

        async Task OfferHeldAsync(Guid id)
        {
            if (AccountingWaitingSourceDocumentV1.Thaw(await waiting.ReadHeldRequestAsync(id, cancellationToken), company, id) is { } request)
            {
                await admission.AdmitAsync(await WithKnownTlAsync(request, cancellationToken) with { CorrelationId = correlation.CorrelationId, CausationId = request.CorrelationId },
                    cancellationToken);
            }
        }
    }

    /// <summary>The held content with Finance's TL amount once there is one. Same document and key, so it can only become one voucher.</summary>
    private async Task<AccountingSourceDocumentAdmissionRequestV1> WithKnownTlAsync(AccountingSourceDocumentAdmissionRequestV1 request,
        CancellationToken cancellationToken)
    {
        // A claim's lines carry no TL amounts of their own, so its total alone completes nothing. A bank receipt's event does not state its
        // POS commission, so a total would credit the wrong amount: it goes on waiting for its rule.
        if (tlAmounts is null || AccountingSourceDocumentKindsV1.IsExpenseClaim(request.DocumentKind)
            || request.DocumentKind == AccountingSourceDocumentKindsV1.PartyBankReceipt || request is not { Finance.ReversesSourceId: null, FunctionalTotals: { Net: "", Vat: "", Withholding: "", Payable: "" } })
        {
            return request;
        }

        var (amount, rate) = await tlAmounts.ReadKnownTlAsync(request.CompanyId, request.DocumentKind, request.InvoiceId, request.FinalizedVersion,
            cancellationToken);
        return AccountingSourceDocumentAmountsV1.TryParse(amount, out var value) && value > 0m
            ? request with { FunctionalTotals = new(amount!, "0", "0", amount!), Finance = request.Finance! with { Rate = rate } } : request;
    }

    private async Task ContainAsync(Guid? sourceDocumentId, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception exception)
        {
            // Not lost: the document keeps its waiting row and content, and the next activation or retry offers it again.
            // Only a fixed name is logged: an exception text can carry amounts or names.
            log?.OfferFailed(sourceDocumentId, FailureName(exception));
        }
    }

    private static string FailureName(Exception exception) => exception switch
    {
        AccountingStoreException => nameof(AccountingStoreException),
        OperationCanceledException => nameof(OperationCanceledException),
        TimeoutException => nameof(TimeoutException),
        InvalidOperationException => nameof(InvalidOperationException),
        _ => nameof(Exception),
    };

    private static AccountingSourceDocumentAdmissionAnswerV1 Denied =>
        AccountingSourceDocumentAdmissionAnswerV1.Refused(AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied);

    private bool TryContext(out Guid company, out Guid actor)
    {
        company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        actor = Guid.Empty;
        return company != Guid.Empty && currentUser.IsAuthenticated && currentUser.CanAccessCompany(company)
            && Guid.TryParse(currentUser.UserId, out actor) && actor != Guid.Empty;
    }

    private async Task<bool> AllowedAsync(Guid company, Guid actor, CancellationToken cancellationToken)
    {
        var scope = await authority.RevalidatePermissionScopeAsync(NormalJournalPermissionNamesV1.DraftCreate, company, cancellationToken);
        return scope is { IsGranted: true, IsCompanyWide: true }
            && TryContext(out var currentCompany, out var currentActor) && currentCompany == company && currentActor == actor;
    }
}
