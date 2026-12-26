using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D276: the revoked endorsement settlement (EndorsementSettled → Bounced / Protested). "The unused right
/// is removed, pending operations tied to that amount stop, the used part is NOT deleted, and it goes to Finance review with
/// a reason." Staged in the revocation's own save:
/// <list type="bullet">
/// <item>the instrument's allocation state (the race fence of its allocations) is read FIRST and touched once — created
/// when the endorsement was never allocated — so a concurrent allocation of the same endorsement loses the race;</item>
/// <item>no allocation is released: what was allocated stays allocated (the used part);</item>
/// <item>the endorsement's unallocated credit moved to other accounts by a balance transfer is zeroed (never deleted);</item>
/// <item>the review row records the used and the unused part. Unused = the verified right that disappears (the
/// unallocated part of a verified settlement, 0 for an unverified one or an opening one that gave the customer no ERP
/// credit); used = face value − unused for a verified settlement and the allocated part for an unverified one.</item>
/// </list>
/// The status leaving EndorsementSettled is what stops the right: every reader of the shared verified-endorsement measure
/// counts only EndorsementSettled with evidence, so the pending operations' existing re-checks see 0 from this save on.
/// </summary>
internal sealed class FinanceEndorsementRevocation
{
    internal const string ReviewEntityType = "Finance.CustomerInstrumentSettlementReview";

    /// <summary>The allocation state disagrees with its instrument (never shown or used as a figure).</summary>
    internal const string StateUnreadable = "instrument_allocation_state_unreadable";

    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    private FinanceEndorsementRevocation(string usedAmountText, string unusedAmountText, bool verified)
    {
        UsedAmountText = usedAmountText;
        UnusedAmountText = unusedAmountText;
        Verified = verified;
    }

    public string UsedAmountText { get; }
    public string UnusedAmountText { get; }
    public bool Verified { get; }

    internal sealed record RefusalInfo(CommandOutcome Outcome, ValidationIssue Issue);

    internal static async Task<(FinanceEndorsementRevocation? Revocation, RefusalInfo? Refusal)> MeasureAsync(
        FinanceDbContext dbContext, FinanceContext context, CustomerInstrumentRow row, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // The state row (the race fence) is read and tracked FIRST, before the allocations.
        var state = await dbContext.CustomerInstrumentAllocationStates
            .SingleOrDefaultAsync(candidate => candidate.InstrumentId == row.Id, cancellationToken);
        var active = await dbContext.CustomerInstrumentAllocations.AsNoTracking()
            .CountAsync(allocation => allocation.InstrumentId == row.Id
                && allocation.Status == FinanceAllocationStatuses.Active, cancellationToken);
        var verified = await IsVerifiedAsync(dbContext, row.Id, cancellationToken);
        if (!FinanceExactDecimalText.TryParsePositive(row.AmountText, out var face))
        {
            throw new InvalidOperationException("Ciro edilen çek/senedin tutarı okunamadı.");
        }

        FinanceExactDecimalText unallocated;
        if (state is null)
        {
            if (active > 0)
            {
                // The first allocation committed between the state read and the count: it won the race (not recorded).
                return (null, new RefusalInfo(CommandOutcome.VersionConflict, new ValidationIssue("request", "concurrent_change")));
            }

            dbContext.CustomerInstrumentAllocationStates.Add(new CustomerInstrumentAllocationStateRow
            {
                CompanyId = context.CompanyId,
                InstrumentId = row.Id,
                CurrencyId = row.CurrencyId,
                OriginalAmountText = row.AmountText,
                UnallocatedAmountText = row.AmountText,
                Version = 1,
                UpdatedBy = context.ActorId,
                UpdatedAtUtc = now,
            });
            unallocated = face;
        }
        else
        {
            if (state.CurrencyId != row.CurrencyId || !FinanceExactDecimalText.Equal(state.OriginalAmountText, row.AmountText)
                || !FinanceExactDecimalText.TryParseNonNegative(state.UnallocatedAmountText, out unallocated)
                || unallocated.CompareTo(face) > 0)
            {
                return (null, new RefusalInfo(CommandOutcome.ValidationFailed,
                    new ValidationIssue("instrumentId", StateUnreadable)));
            }

            state.Version = checked(state.Version + 1);
            state.UpdatedBy = context.ActorId;
            state.UpdatedAtUtc = now;
        }

        // P2-f1d: the unused credit a balance transfer moved to another account disappears with the right.
        await FinancePartyBalanceAssignment.ClearAsync(dbContext, FinanceBalanceAssignmentKinds.Endorsement, row.Id,
            cancellationToken);
        var countable = verified && !CustomerInstrumentOpening.ClosedReceivable(row.OpeningStatus);
        var unused = countable ? unallocated : new FinanceExactDecimalText(0, 0);
        var used = countable ? face.Subtract(unused) : face.Subtract(unallocated);
        return (new FinanceEndorsementRevocation(FinancePartyCashCoverReadV1.Canonical(used),
            FinancePartyCashCoverReadV1.Canonical(unused), verified), null);
    }

    /// <summary>
    /// FNS-D276: whether the instrument's settlement step carries the document that verifies the endorsee's collection. A
    /// settlement before this slice (or an opening one) carries none: NOT verified.
    /// </summary>
    internal static Task<bool> IsVerifiedAsync(FinanceDbContext dbContext, Guid instrumentId,
        CancellationToken cancellationToken) =>
        dbContext.CustomerInstrumentMovements.AsNoTracking()
            .AnyAsync(step => step.InstrumentId == instrumentId
                && step.FromStatus == (int)CustomerInstrumentStatus.Endorsed
                && step.ToStatus == (int)CustomerInstrumentStatus.EndorsementSettled
                && step.EvidenceReferenceKey != null, cancellationToken);

    internal CustomerInstrumentSettlementReviewRow Review(FinanceContext context, CustomerInstrumentRow row,
        DateOnly revokedOn, string reason, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = context.CompanyId,
        InstrumentId = row.Id,
        InstrumentVersion = row.Version,
        CurrencyId = row.CurrencyId,
        UsedAmountText = UsedAmountText,
        UnusedAmountText = UnusedAmountText,
        Reason = reason,
        RevokedOn = revokedOn,
        Status = (int)CustomerInstrumentSettlementReviewStatus.Open,
        RecordedBy = context.ActorId,
        RecordedAtUtc = now,
        CorrelationId = context.CorrelationId,
    };

    /// <summary>The review's identities, dates and status; no amount is copied into audit JSON.</summary>
    internal static string ReviewAudit(CustomerInstrumentSettlementReviewRow review) => JsonSerializer.Serialize(new
    {
        review.Id,
        review.InstrumentId,
        instrumentVersion = CustomerInstrumentService.VersionText(review.InstrumentVersion),
        review.CurrencyId,
        review.RevokedOn,
        status = ((CustomerInstrumentSettlementReviewStatus)review.Status).ToString(),
        review.RecordedBy,
    }, AuditJson);
}
