namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// FNS-D264 A4: the optional supporting document of a manual normal journal draft (Turkish: dayanak belge), written once with
/// the draft and part of its immutable content (content hash). Type, number and date come together or not at all; an
/// in-app document reference (<see cref="AttachmentId"/>, no cross-module FK) may stand alone or with them.
/// </summary>
public sealed record NormalJournalSupportingDocumentV1(
    string? DocumentType,
    string? DocumentNumber,
    DateOnly? DocumentDate,
    Guid? AttachmentId)
{
    /// <summary>
    /// The draft has a support: type AND number AND date, or the in-app reference. A free text alone (for example a type that
    /// says there is no document) never counts; a partial triple is refused before it is stored.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSupport => HasDocumentFacts || AttachmentId is { } attachment && attachment != Guid.Empty;

    /// <summary>Type, number and date are all present.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasDocumentFacts => !string.IsNullOrWhiteSpace(DocumentType) && !string.IsNullOrWhiteSpace(DocumentNumber)
        && DocumentDate is not null;
}

/// <summary>FNS-D264 A4: the optional supporting document of a create request (all members optional).</summary>
public sealed record NormalJournalSupportingDocumentRequestV1(
    string? DocumentType = null,
    string? DocumentNumber = null,
    DateOnly? DocumentDate = null,
    Guid? AttachmentId = null);

/// <summary>FNS-D264 A4: the shape checks of a supporting document (technical sizes, not a business policy).</summary>
public static class NormalJournalSupportingDocumentRulesV1
{
    /// <summary>Maximum length of the document type text (column size).</summary>
    public const int TypeMaximumLength = 100;

    /// <summary>Maximum length of the document number text (column size).</summary>
    public const int NumberMaximumLength = 100;

    /// <summary>The problem field of a malformed supporting document.</summary>
    public const string Field = "supportingDocument";

    /// <summary>
    /// Normalizes a request: null or an all-empty request is no support (null). Type, number and date must be all present or
    /// all absent; texts are trimmed and fit their columns; a present reference is not the empty id. False = malformed.
    /// </summary>
    public static bool TryNormalize(NormalJournalSupportingDocumentRequestV1? request, out NormalJournalSupportingDocumentV1? support)
    {
        support = null;
        if (request is null) return true;
        var type = Blank(request.DocumentType) ? null : request.DocumentType!.Trim();
        var number = Blank(request.DocumentNumber) ? null : request.DocumentNumber!.Trim();
        var present = (type is not null ? 1 : 0) + (number is not null ? 1 : 0) + (request.DocumentDate is not null ? 1 : 0);
        if (present is not 0 and not 3) return false;
        if (type?.Length > TypeMaximumLength || number?.Length > NumberMaximumLength) return false;
        if (request.DocumentDate is { } date && date == default) return false;
        if (request.AttachmentId is { } attachment && attachment == Guid.Empty) return false;
        if (present == 0 && request.AttachmentId is null) return true;
        support = new NormalJournalSupportingDocumentV1(type, number, request.DocumentDate, request.AttachmentId);
        return true;
    }

    private static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);
}
