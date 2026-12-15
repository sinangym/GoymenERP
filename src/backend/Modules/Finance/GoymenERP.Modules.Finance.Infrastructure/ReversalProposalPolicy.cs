using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

internal enum ReversalPolicyFailure
{
    InvalidRequest,
    VersionConflict,
    SourceNotRecorded,
    ProposalNotPending,
    ApproverIsProposer,

    /// <summary>#66 round 20 (coordinator decision under Sinan's delegation, temporary assumption): a reversal
    /// cannot occur before the source it reverses — the payment (API-23) or the receipt (FIN-T06).</summary>
    OccursBeforeSource,
}

internal sealed class ReversalPolicyException(ReversalPolicyFailure failure) : InvalidOperationException
{
    public ReversalPolicyFailure Failure { get; } = failure;
}

internal sealed record ApprovedReversalRows(ReceiptDraftRow Source, MoneyEventRow Event);

/// <summary>
/// Deterministic FIN-T06/B1-B2 state transitions. Authorization, allocation and
/// period checks happen before these methods; their successful rows are saved in
/// one transaction with command and audit records by the application service.
/// </summary>
internal static class ReversalProposalPolicy
{
    public static ReversalProposalRow Propose(
        ReceiptDraftRow original,
        ProposeReversalRequest request,
        Guid proposalId,
        string actorId,
        DateTimeOffset proposedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(request);
        if (proposalId == Guid.Empty || request.SourceId != original.Id || string.IsNullOrWhiteSpace(actorId)
            || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.InvalidRequest);
        }

        EnsureVersion(request.ExpectedVersion, original.Version);
        if (original.Stage != ReceiptStages.Recorded)
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.SourceNotRecorded);
        }
        EnsureNotBeforeReceipt(request.OccurredOn, original);

        return new ReversalProposalRow
        {
            Id = proposalId,
            CompanyId = original.CompanyId,
            OriginalSourceId = original.Id,
            OccurredOn = request.OccurredOn,
            Reason = request.Reason.Trim(),
            Status = ReversalProposalStatuses.Pending,
            ProposedBy = actorId,
            ProposedAtUtc = proposedAtUtc,
            Version = 1,
        };
    }

    public static ApprovedReversalRows Approve(
        ReceiptDraftRow original,
        ReversalProposalRow proposal,
        ApproveReversalRequest request,
        Guid reversalSourceId,
        Guid reversalEventId,
        string actorId,
        string correlationId,
        DateTimeOffset recordedAtUtc)
    {
        ValidateApproval(original, proposal, request, actorId);
        if (reversalSourceId == Guid.Empty || reversalEventId == Guid.Empty || reversalSourceId == original.Id
            || string.IsNullOrWhiteSpace(correlationId))
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.InvalidRequest);
        }

        var rows = ReversalRows(original, reversalSourceId, reversalEventId, proposal.OccurredOn, proposal.Reason, actorId,
            correlationId, recordedAtUtc);

        proposal.Status = ReversalProposalStatuses.Approved;
        proposal.DecidedBy = actorId;
        proposal.DecidedAtUtc = recordedAtUtc;
        proposal.DecisionReason = null;
        proposal.ReversalSourceId = reversalSourceId;
        proposal.Version++;
        return rows;
    }

    /// <summary>
    /// The one immutable counter-source and counter-event of a receipt reversal, in the original's book. Shared by the
    /// maker-checker reversal and (E-35 / FNS-D211) the rejection of a recorded cash receipt.
    /// </summary>
    internal static ApprovedReversalRows ReversalRows(ReceiptDraftRow original, Guid reversalSourceId, Guid reversalEventId,
        DateOnly occurredOn, string reason, string actorId, string correlationId, DateTimeOffset recordedAtUtc)
    {
        var source = new ReceiptDraftRow
        {
            Id = reversalSourceId,
            CompanyId = original.CompanyId,
            Version = 1,
            PartyId = original.PartyId,
            CompanyAccountId = original.CompanyAccountId,
            TreasuryAccountId = original.TreasuryAccountId,
            CurrencyId = original.CurrencyId,
            AmountText = original.AmountText,
            ProfileId = original.ProfileId,
            ProfileVersion = original.ProfileVersion,
            OccurredOn = occurredOn,
            ValueOn = null,
            BankReference = original.BankReference,
            Description = reason,
            Stage = ReceiptStages.Recorded,
            CreatedAtUtc = recordedAtUtc,
            CreatedBy = actorId,
            UpdatedAtUtc = recordedAtUtc,
            UpdatedBy = actorId,
            RecordedAtUtc = recordedAtUtc,
            RecordedBy = actorId,
            // DEC-FIN-014: a reversed POS collection is reversed with the same gross, commission and net facts.
            PosCommissionAmountText = original.PosCommissionAmountText,
            PosBankNetAmountText = original.PosBankNetAmountText,
            PosCommissionBearer = original.PosCommissionBearer,
            // E-35: the reversal stays in the original's book (FNS-D6).
            TreasuryKind = original.TreasuryKind,
        };
        var moneyEvent = new MoneyEventRow
        {
            Id = reversalEventId,
            CompanyId = original.CompanyId,
            SourceId = reversalSourceId,
            Kind = MoneyEventKinds.ManualBankReceiptReversed,
            PartyId = original.PartyId,
            CompanyAccountId = original.CompanyAccountId,
            TreasuryAccountId = original.TreasuryAccountId,
            CurrencyId = original.CurrencyId,
            AmountText = original.AmountText,
            ProfileId = original.ProfileId,
            ProfileVersion = original.ProfileVersion,
            OccurredOn = occurredOn,
            ValueOn = null,
            RecordedAtUtc = recordedAtUtc,
            RecordedBy = actorId,
            CorrelationId = correlationId,
            PosCommissionAmountText = original.PosCommissionAmountText,
            PosBankNetAmountText = original.PosBankNetAmountText,
            PosCommissionBearer = original.PosCommissionBearer,
            TreasuryKind = original.TreasuryKind,
        };

        return new ApprovedReversalRows(source, moneyEvent);
    }

    internal static void ValidateApproval(ReceiptDraftRow original, ReversalProposalRow proposal,
        ApproveReversalRequest request, string actorId)
    {
        ValidateDecision(original, proposal, request.ProposalId, request.ExpectedVersion, actorId);
        EnsureNotBeforeReceipt(proposal.OccurredOn, original);
    }

    public static void Reject(
        ReceiptDraftRow original,
        ReversalProposalRow proposal,
        RejectReversalRequest request,
        string actorId,
        DateTimeOffset decidedAtUtc)
    {
        ValidateDecision(original, proposal, request.ProposalId, request.ExpectedVersion, actorId);
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.InvalidRequest);
        }

        proposal.Status = ReversalProposalStatuses.Rejected;
        proposal.DecidedBy = actorId;
        proposal.DecidedAtUtc = decidedAtUtc;
        proposal.DecisionReason = request.Reason.Trim();
        proposal.ReversalSourceId = null;
        proposal.Version++;
    }

    private static void ValidateDecision(
        ReceiptDraftRow original,
        ReversalProposalRow proposal,
        Guid proposalId,
        string expectedVersion,
        string actorId)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(proposal);
        if (proposalId == Guid.Empty || proposal.Id != proposalId || proposal.CompanyId != original.CompanyId
            || proposal.OriginalSourceId != original.Id || string.IsNullOrWhiteSpace(actorId))
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.InvalidRequest);
        }

        EnsureVersion(expectedVersion, proposal.Version);
        if (proposal.Status != ReversalProposalStatuses.Pending)
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.ProposalNotPending);
        }
        if (string.Equals(proposal.ProposedBy, actorId, StringComparison.Ordinal))
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.ApproverIsProposer);
        }
    }

    /// <summary>
    /// #66 round 20 (coordinator decision under Sinan's delegation, the API-23 rule applied to FIN-T06): the
    /// reversal date is on or after the receipt date; an earlier date is refused. Approval checks it again so a
    /// proposal stored before this rule cannot record an earlier reversal. The closed-period rule applies separately.
    /// </summary>
    internal static void EnsureNotBeforeReceipt(DateOnly reversalOn, ReceiptDraftRow receipt)
    {
        if (reversalOn < receipt.OccurredOn)
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.OccursBeforeSource);
        }
    }

    private static void EnsureVersion(string expectedVersion, long actualVersion)
    {
        if (!long.TryParse(expectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed <= 0 || parsed != actualVersion
            || !string.Equals(parsed.ToString(CultureInfo.InvariantCulture), expectedVersion, StringComparison.Ordinal))
        {
            throw new ReversalPolicyException(ReversalPolicyFailure.VersionConflict);
        }
    }
}
