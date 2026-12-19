using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.DocumentsRuntime;

/// <summary>
/// AG-111 (AI off; K-01): the manual bank payment names its ORIGINAL bank receipt (dekont) through the Document Vault.
/// Until now <see cref="IManualBankPaymentDocumentValidationPort"/> had only the fail-closed
/// <c>UnavailableManualBankPaymentDocumentValidationPort</c>, so no draft could name a dekont. This host adapter answers
/// with the actor's OWN vault read (<see cref="IDocumentService.ListVersionsAsync"/>: <c>documents.files.read</c> plus at
/// least one linked record the actor may read, KLN-D49) — Finance never reads document tables. The named version must be
/// the CURRENT version of a clean, downloadable PDF, PNG or JPEG of the context company; the opaque version Finance keeps is
/// that version number. Anything else, or any failure, is a non-Found answer (fail closed). Nothing is read by AI, no
/// field is extracted, nothing is written: the dekont is stored and linked by the vault's own upload/link commands.
/// </summary>
public sealed class DocumentVaultManualBankPaymentDocumentValidationPortV1(IDocumentService documents)
    : IManualBankPaymentDocumentValidationPort
{
    /// <summary>The original dekont arrives as the bank's PDF or as a scanned image (the vault's standard kinds).</summary>
    internal static readonly IReadOnlySet<string> AcceptedContentTypes =
        new HashSet<string>(["application/pdf", "image/png", "image/jpeg"], StringComparer.Ordinal);

    public async Task<ManualBankPaymentDocumentValidationResult> ValidateAsync(FinanceContext context, Guid documentId,
        string expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (context.CompanyId == Guid.Empty || documentId == Guid.Empty || !ManualBankPaymentValidator.IsOpaqueVersion(expectedVersion))
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.Invalid);
        }

        DocumentVersionHistoryResponse history;
        try
        {
            // The newest version only: the record pins the version the vault holds now.
            history = await documents.ListVersionsAsync(documentId, 1, null, cancellationToken);
        }
        catch (DocumentServiceException exception)
        {
            return Answer(exception.Status switch
            {
                401 or 403 => ManualBankPaymentDocumentValidationOutcome.Denied,
                404 => ManualBankPaymentDocumentValidationOutcome.NotFound,
                _ => ManualBankPaymentDocumentValidationOutcome.Unavailable,
            });
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.Unavailable);
        }

        if (history is null || history.DocumentId != documentId || history.Versions is not { Count: 1 } versions)
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.Unavailable);
        }

        var view = versions[0];
        if (view.Id != documentId || view.VersionNo < 1)
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.Unavailable);
        }

        if (view.CompanyId != context.CompanyId)
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.NotFound);
        }

        if (!AcceptedContentTypes.Contains(view.ContentType) || !view.Downloadable)
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.Invalid);
        }

        var current = VersionText(view.VersionNo);
        if (!string.Equals(current, expectedVersion, StringComparison.Ordinal))
        {
            return Answer(ManualBankPaymentDocumentValidationOutcome.VersionConflict);
        }

        return new ManualBankPaymentDocumentValidationResult(ManualBankPaymentDocumentValidationOutcome.Found,
            new ManualBankPaymentLinkedDocument(documentId, current));
    }

    internal static string VersionText(int versionNo) => versionNo.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static ManualBankPaymentDocumentValidationResult Answer(ManualBankPaymentDocumentValidationOutcome outcome) =>
        new(outcome, null);
}

/// <summary>
/// Host wiring for <see cref="DocumentVaultManualBankPaymentDocumentValidationPortV1"/>. Finance registers the fail-closed
/// port with <c>TryAddScoped</c>; this REPLACES it, so it is order-independent. Not yet called from the composition root
/// (the hand-off names the single line); until then the fail-closed answer stays.
/// </summary>
public static class DocumentVaultManualBankPaymentValidationExtensions
{
    public static IServiceCollection AddDocumentVaultManualBankPaymentValidation(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Scoped<IManualBankPaymentDocumentValidationPort,
            DocumentVaultManualBankPaymentDocumentValidationPortV1>());
        return services;
    }
}
