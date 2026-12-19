using GoymenERP.Modules.Printing.Domain;

namespace GoymenERP.Modules.Printing.Application.Contracts;

/// <summary>
/// AG-112: the ONLY seam to a physical printer. This slice ships the interface and a recording test/development adapter;
/// a real printer, driver or local agent is a separate, human-approved step (ADR draft, OPEN-PRINT-01). The request names
/// the stored ORIGINAL document version only — there is no field for a cover, a summary or a watermark (K-05). The job
/// id and attempt number form the adapter's own idempotency key, so a resend of the same attempt is recognisable.
/// </summary>
public sealed record PrintDispatchRequestV1(
    Guid CompanyId,
    Guid JobId,
    int Attempt,
    string PrinterKey,
    Guid DocumentId,
    string DocumentVersion,
    PrintContentMode ContentMode,
    int Copies);

public enum PrintDispatchOutcomeV1
{
    /// <summary>The adapter took the job. This is "gönderildi", never "basıldı".</summary>
    Accepted = 1,

    /// <summary>The adapter refused the job (bad target, unsupported document…).</summary>
    Rejected = 2,

    /// <summary>No adapter, no answer, offline: the job fails visibly and can be retried.</summary>
    Unavailable = 3,
}

public sealed record PrintDispatchResultV1(PrintDispatchOutcomeV1 Outcome);

public interface IPrinterDispatchPortV1
{
    Task<PrintDispatchResultV1> SendAsync(PrintDispatchRequestV1 request, CancellationToken cancellationToken);
}
