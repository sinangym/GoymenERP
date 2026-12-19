namespace GoymenERP.Modules.Printing.Application.Contracts;

/// <summary>
/// AG-112: the print module's own permission names. Company-wide, not critical. They are NOT in the central catalogue
/// yet (<c>ErpPermissions</c> belongs to another lane; the hand-off lists them), and an unregistered name is measured as
/// Denied by the central authority, so every route answers 403 until the catalogue knows them. Any grant is a human gate.
/// A reprint is its own name: reading or retrying confers no reprint (K-05, DEC-LBL-004/005 pattern).
/// </summary>
public static class PrintingPermissionNamesV1
{
    /// <summary>See the print queue and the print history.</summary>
    public const string JobsRead = "printing.jobs.read";

    /// <summary>Re-queue a failed job (or a queued job whose dispatch never answered). Not a reprint.</summary>
    public const string JobsRetry = "printing.jobs.retry";

    /// <summary>Print a document again on purpose, with a reason. A new job; never automatic.</summary>
    public const string JobsReprint = "printing.jobs.reprint";

    /// <summary>Record the physical outcome of a sent job (printed / not printed) seen at the printer.</summary>
    public const string JobsConfirm = "printing.jobs.confirm";

    public static readonly IReadOnlyList<string> Names = [JobsRead, JobsRetry, JobsReprint, JobsConfirm];
}
