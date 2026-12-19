namespace GoymenERP.Modules.Printing.Domain;

/// <summary>
/// K-05 (19 December 2026): where one print job stands. <see cref="Queued"/> (kuyrukta) is the ERP's own record;
/// <see cref="Sent"/> (gönderildi) means the printer adapter ACCEPTED the job, which is never a printed page;
/// <see cref="Printed"/> (basıldı) is a separate, later confirmation; <see cref="Failed"/> (hata) is visible and
/// retryable. "Kuyruğa girdi" is never counted as "basıldı".
/// </summary>
public enum PrintJobStatus
{
    Queued = 1,
    Sent = 2,
    Printed = 3,
    Failed = 4,
}

/// <summary>Why a job exists: once automatically for one document and trigger, or a separately authorized reprint.</summary>
public enum PrintJobOrigin
{
    Automatic = 1,
    ManualReprint = 2,
}

/// <summary>One append-only history step of a job (baskı geçmişi).</summary>
public enum PrintJobEventKind
{
    Queued = 1,
    Sent = 2,
    Printed = 3,
    Failed = 4,
    RetryRequested = 5,
    ReprintRequested = 6,
}

/// <summary>
/// What is printed. The only mode is the ORIGINAL stored document version, byte for byte: no ERP summary page, no
/// cover and no watermark is added (K-05). A second mode would be a new decision, not a configuration value.
/// </summary>
public enum PrintContentMode
{
    OriginalOnly = 1,
}

/// <summary>The allowed status moves. Anything else is refused before persistence.</summary>
public static class PrintJobTransitions
{
    public static bool IsAllowed(PrintJobStatus from, PrintJobStatus to) => (from, to) switch
    {
        (PrintJobStatus.Queued, PrintJobStatus.Sent) => true,
        (PrintJobStatus.Queued, PrintJobStatus.Failed) => true,
        (PrintJobStatus.Sent, PrintJobStatus.Printed) => true,
        (PrintJobStatus.Sent, PrintJobStatus.Failed) => true,
        (PrintJobStatus.Failed, PrintJobStatus.Queued) => true,
        _ => false,
    };

    /// <summary>A retry re-queues a failed job, or a queued job whose dispatch was claimed but never answered.</summary>
    public static bool CanRetry(PrintJobStatus status, bool dispatchClaimed) =>
        status == PrintJobStatus.Failed || status == PrintJobStatus.Queued && dispatchClaimed;
}
