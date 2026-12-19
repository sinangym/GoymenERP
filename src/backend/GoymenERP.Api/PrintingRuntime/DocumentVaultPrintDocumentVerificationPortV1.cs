using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Printing.Application.Contracts;

namespace GoymenERP.Api.PrintingRuntime;

/// <summary>
/// Sinan R8 (4)/(5): verifies a print's original with the actor's OWN vault read (<see cref="IDocumentService.ListVersionsAsync"/>:
/// <c>documents.files.read</c> plus a readable linked owner record, KLN-D49; company bound by the vault). The named version
/// must be the CURRENT version of a clean, downloadable PDF, PNG or JPEG; content and hash were checked by the vault at
/// upload and are re-verified at every download. Anything else, or any failure, is not Verified (fail closed). The print
/// module never reads document tables.
/// </summary>
public sealed class DocumentVaultPrintDocumentVerificationPortV1(IDocumentService documents) : IPrintDocumentVerificationPortV1
{
    internal static readonly IReadOnlySet<string> AcceptedContentTypes =
        new HashSet<string>(["application/pdf", "image/png", "image/jpeg"], StringComparer.Ordinal);

    public async Task<PrintDocumentVerificationV1> VerifyOriginalAsync(Guid documentId, string documentVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (documentId == Guid.Empty || string.IsNullOrWhiteSpace(documentVersion)) return PrintDocumentVerificationV1.NotVerified;
        DocumentVersionHistoryResponse history;
        try
        {
            history = await documents.ListVersionsAsync(documentId, 1, null, cancellationToken);
        }
        catch (DocumentServiceException exception)
        {
            return exception.Status switch
            {
                401 or 403 => PrintDocumentVerificationV1.Denied,
                404 => PrintDocumentVerificationV1.NotFound,
                _ => PrintDocumentVerificationV1.Unavailable,
            };
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return PrintDocumentVerificationV1.Unavailable;
        }

        if (history is null || history.DocumentId != documentId || history.Versions is not { Count: 1 } versions
            || versions[0].Id != documentId || versions[0].VersionNo < 1)
            return PrintDocumentVerificationV1.Unavailable;
        var view = versions[0];
        var current = view.VersionNo.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return string.Equals(current, documentVersion, StringComparison.Ordinal) && AcceptedContentTypes.Contains(view.ContentType)
            && view.Downloadable
            ? PrintDocumentVerificationV1.Verified
            : PrintDocumentVerificationV1.NotVerified;
    }
}
