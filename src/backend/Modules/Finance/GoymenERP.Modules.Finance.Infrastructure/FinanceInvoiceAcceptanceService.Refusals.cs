using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// KT-16: Finance keeps the refusal of an offered customer return, so Sales can read a permanent one instead of trusting its
/// own caller. The acceptance and the refusal of one return are decided under one lock (<see cref="ReturnLockResource"/>),
/// so a return is never both.
/// </summary>
public sealed partial class FinanceInvoiceAcceptanceService
{
    internal const string ReturnLockUnavailableCode = "finance_customer_return_lock_unavailable";

    /// <summary>Taken right after the opening cut-off lock of the transaction and before every row of the acceptance.</summary>
    internal static string ReturnLockResource(Guid companyId, Guid documentId) =>
        $"finance.customer-return:{companyId:D}:{documentId:D}";

    /// <summary>The newest refusal of the return; the unique sequence orders them.</summary>
    internal static Task<FinanceCustomerReturnRefusalRow?> LatestRefusalAsync(FinanceDbContext database, Guid documentId,
        CancellationToken cancellationToken) =>
        database.CustomerReturnRefusals.AsNoTracking().Where(row => row.DocumentId == documentId)
            .OrderByDescending(row => row.Sequence).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The code this exact version was refused with for good, whatever was answered to other versions since.</summary>
    private Task<string?> PermanentRefusalCodeAsync(FinanceInvoiceAcceptanceV2 acceptance, CancellationToken cancellationToken) =>
        dbContext.CustomerReturnRefusals.AsNoTracking()
            .Where(row => row.DocumentId == acceptance.DocumentId && row.DocumentVersion == acceptance.DocumentVersion
                && row.Permanence == (int)FinanceCustomerReturnRefusalPermanenceV1.Permanent)
            .Select(row => row.Code).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Answers a refusal of the offered return and, for a customer return, stores it in the acceptance's own transaction. The
    /// caller already found no acceptance of the return, under the return's lock.
    /// </summary>
    private async Task<FinanceInvoiceAcceptanceResultV2> RefuseReturnAsync(FinanceContext context, CommandMetadata metadata,
        FinanceInvoiceAcceptanceV2 acceptance, ValidationIssue issue, CancellationToken cancellationToken)
    {
        var refused = Refused(context, CommandOutcome.ValidationFailed, issue);
        if (acceptance.Kind != FinanceInvoiceAcceptanceKindV2.CustomerReturn) return refused;

        // Only the refusal is written: nothing the judgement read or prepared goes with it.
        dbContext.ChangeTracker.Clear();
        var latest = await LatestRefusalAsync(dbContext, acceptance.DocumentId, cancellationToken);
        if (latest is not null && latest.DocumentVersion == acceptance.DocumentVersion && latest.Code == issue.Code) return refused;
        if (await FenceAsync(context, acceptance, cancellationToken) is { } late) return late;

        var row = new FinanceCustomerReturnRefusalRow
        {
            CompanyId = context.CompanyId,
            Id = Guid.NewGuid(),
            DocumentId = acceptance.DocumentId,
            Sequence = checked((latest?.Sequence ?? 0) + 1),
            DocumentVersion = acceptance.DocumentVersion,
            OriginalInvoiceId = acceptance.OriginalInvoiceId,
            Code = issue.Code,
            Permanence = (int)FinanceCustomerReturnRefusalRow.PermanenceOf(issue.Code),
            ActorId = context.ActorId,
            CorrelationId = context.CorrelationId,
            RefusedAtUtc = timeProvider.GetUtcNow(),
        };
        dbContext.CustomerReturnRefusals.Add(row);
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, "finance.customer-return-refusals.recorded.v1", "Finance.CustomerReturnRefusal", row.Id.ToString("D"),
            "Refuse", null, 1, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes, "{}",
            JsonSerializer.Serialize(new
            {
                row.DocumentId,
                row.DocumentVersion,
                row.OriginalInvoiceId,
                row.Sequence,
                row.Code,
                Permanence = ((FinanceCustomerReturnRefusalPermanenceV1)row.Permanence).ToString(),
            }, Json),
            "Offered customer return invoice refused",
            ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null,
            envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        await dbContext.SaveChangesAsync(cancellationToken);
        return refused;
    }
}

/// <summary>KT-16: see <see cref="IFinanceCustomerReturnStandingReadPortV1"/>.</summary>
public sealed class FinanceCustomerReturnStandingReadPortV1(FinanceDbContext dbContext, ICompanyContext companyContext)
    : IFinanceCustomerReturnStandingReadPortV1
{
    public async Task<FinanceCustomerReturnStandingAnswerV1?> ReadAsync(Guid companyId, Guid customerReturnId,
        CancellationToken cancellationToken = default)
    {
        if (companyId == Guid.Empty || customerReturnId == Guid.Empty || !companyContext.IsResolved
            || companyContext.CompanyId != companyId)
            throw new InvalidOperationException("The customer return standing was asked for outside its own company context.");

        // The refusal is read first: an acceptance that lands between the two reads is seen and wins.
        var refusal = await FinanceInvoiceAcceptanceService.LatestRefusalAsync(dbContext, customerReturnId, cancellationToken);
        if (await dbContext.CustomerReturnCredits.AsNoTracking().AnyAsync(row => row.DocumentId == customerReturnId
                && row.SourceKind == FinanceCustomerReturnCreditRules.SourceKind, cancellationToken))
            return new FinanceCustomerReturnStandingAnswerV1(companyId, customerReturnId, FinanceCustomerReturnStandingV1.Accepted, null);
        return refusal is null
            ? null
            : new FinanceCustomerReturnStandingAnswerV1(companyId, customerReturnId, FinanceCustomerReturnStandingV1.Refused,
                new FinanceCustomerReturnRefusalV1(refusal.Id, refusal.Code,
                    (FinanceCustomerReturnRefusalPermanenceV1)refusal.Permanence, refusal.RefusedAtUtc, refusal.DocumentVersion));
    }
}
