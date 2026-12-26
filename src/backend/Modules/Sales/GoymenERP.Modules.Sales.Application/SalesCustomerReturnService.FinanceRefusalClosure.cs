using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// KT-16 / YOL-D153: the smallest safe exit for an APPROVED customer return Finance refused for good.
/// <list type="bullet">
/// <item><b>Authority:</b> <c>sales.returns.approve</c>; the closer is none of the
/// preparer, the submitter and the approver (domain + CK_CustomerReturns_MakerChecker).</item>
/// <item><b>Finance first:</b> Finance's refusal record is read through <see cref="ISalesCustomerReturnFinanceRefusalSourceV1"/>; only a
/// PERMANENT refusal of THIS version of THIS return of THIS company closes it. None, Accepted, Temporary or another version: 409
/// (not recorded — Finance may change). Port not bound, failing or answering another record: 503 (not recorded). Production has
/// no binding until Finance 52702 lands, so the command stays closed.</item>
/// <item><b>Race:</b> the finalisation (Finance acceptance) and this closure both take the next version of the same return; the
/// store's version and the guard trigger let one of them win.</item>
/// <item><b>Nothing moves:</b> an approved return never counted (only Finalized does), so the invoice capacity and the customer's
/// balance stay; the record stays as "Finans reddetti, kapatıldı" with Finance's refusal identity and code.</item>
/// </list>
/// </summary>
public sealed partial class SalesCustomerReturnService
{
    private static readonly SalesDraftStateAudit FinanceRefusalClosedAudit =
        new("sales.customer-return.closed-after-finance-refusal.v1", "CloseCustomerReturnAfterFinanceRefusal",
            "Onaylı müşteri iadesi Finans'ın kalıcı reddi üzerine kapatıldı (KT-16; gerekçe zorunlu, kayıt korunur)");

    private ISalesCustomerReturnFinanceRefusalSourceV1? financeRefusals;
    private ISalesCustomerReturnPhysicalReceiptSourceV1? physicalReceipts;

    /// <summary>The host binds Finance's refusal read (KT-16); unbound, the closure is 503.</summary>
    public SalesCustomerReturnService WithFinanceRefusals(ISalesCustomerReturnFinanceRefusalSourceV1? source)
    { financeRefusals = source; return this; }

    /// <summary>The host binds Logistics' physical arrival read; unbound, the screen shows "Bilinmiyor".</summary>
    public SalesCustomerReturnService WithPhysicalReceipts(ISalesCustomerReturnPhysicalReceiptSourceV1? source)
    { physicalReceipts = source; return this; }

    public async Task<SalesCustomerReturnCommandResult> CloseCustomerReturnAfterFinanceRefusalAsync(Guid customerReturnId,
        SalesDraftStateCommandRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        var scope = await RequireAsync(ApprovePermission, cancellationToken);
        var expectedVersion = ExpectedVersion(request);
        const string commandName = SalesCustomerReturnCommands.CloseAfterFinanceRefusalV1;
        var requestHash = SalesCustomerReturnHash.ComputeDecision(commandName, customerReturnId, request);
        var envelope = Envelope(scope, metadata, ApprovePermission);
        var replay = await FindReplayAsync(scope, envelope, requestHash, commandName, cancellationToken, ApprovePermission);
        if (replay is not null)
        {
            return Replayed(replay);
        }

        if (customerReturnId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var source = financeRefusals
            ?? throw new SalesDraftServiceException(503, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalUnavailable);
        var target = await StoreAsync(scope, () => returns.FindCustomerReturnAsync(customerReturnId, cancellationToken), cancellationToken,
            ApprovePermission) ?? throw new SalesDraftServiceException(404, "not_found");

        // The domain's own preconditions first (version, state, reason, the second person): they never reach Finance.
        var refusal = await DryRunAsync(scope, envelope, requestHash, commandName, target.Id, ApprovePermission,
            () => Copy(target).CloseAfterFinanceRefusal(expectedVersion, scope.ActorId, request.Reason,
                new SalesCustomerReturnFinanceRefusal(Guid.NewGuid(), "dry-run", target.Version), timeProvider.GetUtcNow()),
            cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var reading = await ReadRefusalAsync(scope, source, target, cancellationToken);
        if (reading.Evidence is not { } evidence)
        {
            throw reading.Failure!;
        }

        // The last fence that can still prevent the write; none after the commit.
        await RequireStillAsync(scope, ApprovePermission, cancellationToken);
        SalesCustomerReturnStoreResult? result = null;
        var decided = await DecisionAsync(scope, envelope, requestHash, commandName, target.Id, ApprovePermission, async () =>
            result = await returns.DecideCustomerReturnAsync(envelope, requestHash, commandName, target.Id,
                (item, now) => item.CloseAfterFinanceRefusal(expectedVersion, scope.ActorId, request.Reason, evidence, now),
                FinanceRefusalClosedAudit, cancellationToken), cancellationToken);
        if (decided is not null)
        {
            return decided;
        }

        return result is null ? throw new SalesDraftServiceException(404, "not_found") : Result(result);
    }

    public async Task<SalesCustomerReturnFinanceClosureView> GetCustomerReturnFinanceClosureAsync(Guid customerReturnId,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        if (customerReturnId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        var item = await StoreAsync(scope, () => returns.FindCustomerReturnAsync(customerReturnId, cancellationToken), cancellationToken,
            ReadPermission) ?? throw new SalesDraftServiceException(404, "not_found");
        var closure = item.State == SalesCustomerReturnState.FinanceRefusedClosed
            ? new SalesCustomerReturnFinanceClosureV1(item.Facts.FinanceClosedBy!, item.Facts.FinanceClosedAtUtc!.Value,
                item.Facts.FinanceClosureReason!, item.Facts.FinanceRefusalId!.Value, item.Facts.FinanceRefusalCode!)
            : null;

        string financeReading;
        string? code = null;
        if (closure is not null)
        {
            financeReading = "RefusedPermanent";
            code = closure.FinanceRefusalCode;
        }
        else if (financeRefusals is null)
        {
            financeReading = "Unavailable";
        }
        else
        {
            var answer = await ReadRefusalAsync(scope, financeRefusals, item, cancellationToken, ReadPermission);
            financeReading = answer.Reading;
            code = answer.Code;
        }

        var physical = "Unknown";
        if (physicalReceipts is not null)
        {
            try
            {
                var shipments = item.Lines.Select(line => line.ShipmentId).Distinct().Order().ToArray();
                physical = await physicalReceipts.ReadAsync(scope.CompanyId, item.Id, shipments, cancellationToken) switch
                {
                    SalesCustomerReturnPhysicalReceiptV1.Received => "Received",
                    SalesCustomerReturnPhysicalReceiptV1.NotReceived => "NotReceived",
                    _ => "Unknown",
                };
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                physical = "Unknown";
            }

            await RequireStillAsync(scope, ReadPermission, cancellationToken);
        }

        return new SalesCustomerReturnFinanceClosureView(item.Id, item.State.ToString(),
            item.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), closure, financeReading, code, physical);
    }

    private sealed record RefusalReading(SalesCustomerReturnFinanceRefusal? Evidence, SalesDraftServiceException? Failure, string Reading,
        string? Code);

    /// <summary>Finance's refusal record for the return, classified; fenced on the caller's authority before and after.</summary>
    private async Task<RefusalReading> ReadRefusalAsync(Scope scope, ISalesCustomerReturnFinanceRefusalSourceV1 source,
        SalesCustomerReturn item, CancellationToken cancellationToken, string? permission = null)
    {
        var measured = permission ?? ApprovePermission;
        await RequireStillAsync(scope, measured, cancellationToken);
        SalesCustomerReturnFinanceRefusalReadV1? answer;
        try
        {
            answer = await source.ReadAsync(scope.CompanyId, item.Id, cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return Unavailable();
        }

        await RequireStillAsync(scope, measured, cancellationToken);
        if (answer is null)
        {
            return NotPermanent("None", null);
        }

        if (answer.CompanyId != scope.CompanyId || answer.SalesCustomerReturnId != item.Id || !Enum.IsDefined(answer.State)
            || (answer.State == SalesCustomerReturnFinanceStateV1.Refused) != (answer.LatestRefusal is not null))
        {
            return Unavailable();
        }

        if (answer.State != SalesCustomerReturnFinanceStateV1.Refused)
        {
            return NotPermanent(answer.State == SalesCustomerReturnFinanceStateV1.Accepted ? "Accepted" : "None", null);
        }

        var fact = answer.LatestRefusal!;
        if (fact.RefusalId == Guid.Empty || string.IsNullOrWhiteSpace(fact.Code) || fact.Code.Length > SalesCustomerReturn.MaximumFinanceRefusalCodeLength
            || !Enum.IsDefined(fact.Permanence))
        {
            return Unavailable();
        }

        if (fact.Permanence != SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent)
        {
            return NotPermanent("RefusedTemporary", fact.Code);
        }

        if (fact.SalesReturnVersion != item.Version)
        {
            return NotPermanent("RefusedOtherVersion", fact.Code);
        }

        return new RefusalReading(new SalesCustomerReturnFinanceRefusal(fact.RefusalId, fact.Code, fact.SalesReturnVersion), null,
            "RefusedPermanent", fact.Code);

        static RefusalReading Unavailable() => new(null,
            new SalesDraftServiceException(503, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalUnavailable), "Unavailable", null);

        static RefusalReading NotPermanent(string reading, string? code) => new(null,
            new SalesDraftServiceException(409, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalNotPermanent,
                [new("financeRefusal", SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalNotPermanent)]), reading, code);
    }
}
