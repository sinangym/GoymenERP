using GoymenERP.Modules.Printing.Application.Contracts;

namespace GoymenERP.Modules.Printing.Infrastructure.Dispatch;

/// <summary>
/// Production default until a printer connection is approved (OPEN-PRINT-01: agent, driver and network are a human
/// gate): every dispatch answers Unavailable, so a job fails VISIBLY ("printer_unavailable") and can be retried later.
/// It never pretends a page was printed.
/// </summary>
public sealed class UnavailablePrinterDispatchAdapterV1 : IPrinterDispatchPortV1
{
    public Task<PrintDispatchResultV1> SendAsync(PrintDispatchRequestV1 request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new PrintDispatchResultV1(PrintDispatchOutcomeV1.Unavailable));
    }
}

/// <summary>
/// Development/Testing stand-in: records every request in memory and answers the configured outcome (Accepted by
/// default). It talks to no device. Registered only when the host allows development adapters.
/// </summary>
public sealed class RecordingPrinterDispatchAdapterV1 : IPrinterDispatchPortV1
{
    private readonly Lock gate = new();
    private readonly List<PrintDispatchRequestV1> requests = [];

    public PrintDispatchOutcomeV1 NextOutcome { get; set; } = PrintDispatchOutcomeV1.Accepted;

    public IReadOnlyList<PrintDispatchRequestV1> Requests
    {
        get
        {
            lock (gate)
            {
                return [.. requests];
            }
        }
    }

    public Task<PrintDispatchResultV1> SendAsync(PrintDispatchRequestV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            requests.Add(request);
            return Task.FromResult(new PrintDispatchResultV1(NextOutcome));
        }
    }
}
