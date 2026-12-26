using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Domain.SalesContracts;

/// <summary>How one allocation revision came about (SAT-D524, K-04).</summary>
public enum SalesContractAllocationChange
{
    /// <summary>The first revision: an order line is bound to the contract with a quantity.</summary>
    Bound = 1,

    /// <summary>A later revision of the same allocation with a new quantity; only the difference is counted (K-04: 20 → 22 adds 2).</summary>
    Revised = 2,

    /// <summary>The user withdrew the allocation; its quantity returns to the contract's remaining (K-04: "geri çekme kalanı geri açar").</summary>
    Withdrawn = 3,

    /// <summary>
    /// The server released the allocation because its order was cancelled, its line was removed, or its order/line was closed (then
    /// down to the shipped quantity only). SAT-D524 / AG-079: "iptal/kapama kalanını geri açar".
    /// </summary>
    Released = 4,
}

/// <summary>R6: the state of one bağlantı increase proposal.</summary>
public enum SalesContractIncreaseState
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
}

/// <summary>
/// R6: a commercial revision proposal that raises the bağlantı (e.g. 100 → 120 t). Until it is approved the ceiling stays
/// <see cref="FromQuantity"/>; the approval applies the difference once; a rejection keeps the old quantity. The proposer never
/// decides their own proposal. Nothing here creates an order, a shipment or a stock movement.
/// </summary>
public sealed record SalesContractIncreaseProposal(
    Guid ProposalId,
    int ProposalNo,
    decimal FromQuantity,
    decimal ToQuantity,
    SalesContractIncreaseState State,
    string ProposedBy,
    DateTimeOffset ProposedAtUtc,
    string? Reason,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason);

/// <summary>
/// R6: what the approval of an increase re-checks besides the version and the bound total, read by the caller from the owners at the
/// moment of the decision. Every figure is required: an owner that cannot answer makes the approval impossible (fail-closed, the
/// caller says why) — nothing is guessed.
/// <list type="bullet">
/// <item><see cref="ContractInEffect"/>: the contract's commercial terms are in force today (Active and inside its validity).</item>
/// <item><see cref="Lines"/>: per bound order line its CURRENT approved line quantity, its allocation and its RAW net definite
/// shipment (never capped). R8 verification: the displayed S caps each line at its allocation (bound share shipped first,
/// ASSUMPTION), so a check against that capped figure could never fire; the approval therefore checks the raw figures — a line
/// shipped above its line quantity (over-shipment; for a fully bound line that is also above its allocation) or an allocation above
/// its line refuses the approval.</item>
/// <item><see cref="ActiveAllocationCount"/>: the Inventory owner's active allocations (reservations) on the bound lines. Sales only
/// requires the picture to be READABLE: the reservation limit is the allocation owner's invariant (its quantities are kilograms,
/// not the bağlantı unit, and an increase never moves them), so no reservation bound is checked here.</item>
/// </list>
/// </summary>
public sealed record SalesContractIncreaseApprovalFacts(bool ContractInEffect, IReadOnlyList<SalesContractBoundLineFacts> Lines,
    int ActiveAllocationCount);

/// <summary>R8: one bound order line at the increase approval — its approved line quantity, its allocation and its RAW net shipment.</summary>
public sealed record SalesContractBoundLineFacts(Guid OrderLineId, decimal LineQuantity, decimal Allocated, decimal Shipped);

/// <summary>
/// One revision of one allocation. The allocation's identity (<see cref="AllocationId"/>) never changes; every change appends the
/// next <see cref="Revision"/>; only the LAST revision counts (K-04: "yalnız son geçerli sürüm sayılır"). <see cref="Quantity"/> is
/// the allocation's total after this revision (0 = withdrawn/released); <see cref="Delta"/> is exactly what this revision moved on
/// the contract (new − previous), so the same quantity is never counted twice.
/// </summary>
public sealed record SalesContractAllocationRevision(
    Guid AllocationId,
    int Revision,
    Guid OrderId,
    Guid OrderLineId,
    Guid ProductId,
    decimal Quantity,
    decimal Delta,
    SalesContractAllocationChange Change,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? Reason,
    int? CoveredByOrderRevision = null,
    string? CoveredByApprover = null);

/// <summary>
/// AG-079 / AG-108 — the bağlantı (SAT-D524; K-04): the committed quantity a sales contract (SAT-D28) carries and the order lines
/// bound to it. A separate Sales record next to the contract (one per contract), so the contract's own immutable facts and its
/// discount decision (S-11) do not move.
/// <list type="bullet">
/// <item><b>Committed</b> (e.g. 100 t): set once, in one order unit, positive, at most <see cref="QuantityScale"/> decimals (Ö2: never
/// rounded). A change of the committed quantity is a separate commercial revision that is NOT opened here
/// (<c>NEEDS-SINAN</c>); a bind that would exceed it is refused with <see cref="SalesRuleCodes.ContractCommitmentExceeded"/>.</item>
/// <item><b>Allocation</b> = one order line's share of the commitment. The line carries the product, so binding a line is also the
/// product determination of that share (AG-108: "ürün belirleme"); <see cref="Remaining"/> is the share whose product is not yet
/// determined ("ürün bekleyen pay").</item>
/// <item><b>Versioned:</b> an allocation keeps its id, every change appends a revision, only the last one counts; a revision moves
/// the contract by its delta only (20 → 22 moves 2; the remaining goes 80 → 78).</item>
/// <item><b>Never above:</b> <see cref="AllocatedQuantity"/> ≤ <see cref="CommittedQuantity"/> after every change (the server
/// refuses; the SQL check constraint refuses the same). Every change moves <see cref="Version"/> by one, so two concurrent binds of
/// the same contract are serialized by the optimistic token: the loser writes nothing.</item>
/// <item><b>No stock, no money:</b> nothing here touches stock or an amount; physical stock leaves only with the definite shipment
/// (K-04).</item>
/// </list>
/// </summary>
public sealed class SalesContractCommitment
{
    /// <summary>Ö2's widest quantity scale (kilograms ≤ 3 decimals); a representation bound, not a tolerance.</summary>
    public const int MaximumQuantityScale = 3;

    /// <summary>Technical bound (payload size), not a business policy: the most allocation revisions one commitment carries.</summary>
    public const int MaximumRevisions = 2000;

    public const int MaximumReasonLength = SalesOrderDraft.MaximumNoteLength;

    public const int MaximumActorLength = SalesOrderDraft.MaximumActorLength;

    private readonly List<SalesContractAllocationRevision> revisions = [];

    private SalesContractCommitment(Guid contractId, Guid companyId, Guid partyId, Guid companyAccountId, Guid unitId,
        decimal committedQuantity, string createdBy, DateTimeOffset now)
    {
        ContractId = Identity.Require(contractId, nameof(contractId));
        CompanyId = Identity.Require(companyId, nameof(companyId));
        PartyId = Identity.Require(partyId, nameof(partyId));
        CompanyAccountId = Identity.Require(companyAccountId, nameof(companyAccountId));
        UnitId = Identity.Require(unitId, nameof(unitId));
        CommittedQuantity = RequirePositive(committedQuantity, SalesRuleCodes.ContractCommitmentQuantityInvalid);
        CreatedBy = RequireActor(createdBy);
        CreatedAtUtc = now.ToUniversalTime();
        UpdatedAtUtc = CreatedAtUtc;
    }

    /// <summary>The contract this commitment belongs to (one commitment per contract); also its identity.</summary>
    public Guid ContractId { get; }

    public Guid CompanyId { get; }

    /// <summary>The contract's customer, copied at creation: only an order of the same party and account may bind.</summary>
    public Guid PartyId { get; }

    public Guid CompanyAccountId { get; }

    /// <summary>The order unit the commitment is counted in (Settings unit id); a line in another unit is refused, never converted.</summary>
    public Guid UnitId { get; }

    /// <summary>Always <see cref="MaximumQuantityScale"/>: the stored precision; a line's own scale bounds its bound quantity.</summary>
    public int QuantityScale => MaximumQuantityScale;

    /// <summary>The bağlantı quantity (e.g. 100 t).</summary>
    public decimal CommittedQuantity { get; private set; }

    private readonly List<SalesContractIncreaseProposal> proposals = [];
    private readonly HashSet<Guid> changedProposals = [];

    /// <summary>R6: every increase proposal, in number order (decided ones stay).</summary>
    public IReadOnlyList<SalesContractIncreaseProposal> IncreaseProposals => proposals.AsReadOnly();

    /// <summary>R6: the pending increase, or null. At most one is pending.</summary>
    public SalesContractIncreaseProposal? PendingIncrease => proposals.FirstOrDefault(item => item.State == SalesContractIncreaseState.Pending);

    /// <summary>The proposals added or decided since this instance was created or restored (what one save writes).</summary>
    public IReadOnlyList<SalesContractIncreaseProposal> ChangedProposals =>
        [.. proposals.Where(item => changedProposals.Contains(item.ProposalId))];

    /// <summary>
    /// R6: proposes raising the bağlantı to <paramref name="toQuantity"/> (above the current quantity, exact). Only one proposal is
    /// pending at a time. The ceiling does not move until the approval.
    /// </summary>
    public SalesContractIncreaseProposal ProposeIncrease(long expectedVersion, Guid proposalId, decimal toQuantity, string actorId,
        string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        Identity.Require(proposalId, nameof(proposalId));
        var actor = RequireActor(actorId);
        if (PendingIncrease is not null)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict, "Bağlantının bekleyen bir artış önerisi var.");
        }

        var to = RequirePositive(toQuantity, SalesRuleCodes.ContractCommitmentQuantityInvalid);
        if (to <= CommittedQuantity)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractCommitmentQuantityInvalid,
                "Artış önerisi mevcut bağlantı miktarından büyük olmalıdır (azaltma bu yolla yapılmaz).");
        }

        var proposal = new SalesContractIncreaseProposal(proposalId, proposals.Count + 1, CommittedQuantity, to,
            SalesContractIncreaseState.Pending, actor, now.ToUniversalTime(), RequireReason(reason, required: false), null, null, null);
        proposals.Add(proposal);
        changedProposals.Add(proposalId);
        Step(now);
        return proposal;
    }

    /// <summary>
    /// R6: approves the pending increase. Never by its proposer. Re-checked at approval: the version, that the proposal still starts
    /// from today's quantity and that the bound total fits. Only the difference is applied, once.
    /// </summary>
    public SalesContractIncreaseProposal ApproveIncrease(long expectedVersion, Guid proposalId, string actorId,
        SalesContractIncreaseApprovalFacts facts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        RequireVersion(expectedVersion);
        var (index, pending, actor) = RequireDecidable(proposalId, actorId);
        if (!facts.ContractInEffect)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict,
                "Sözleşmenin ticari koşulları bugün geçerli değil (etkin değil ya da geçerlilik dışında); artış onaylanmaz.");
        }

        var active = Allocations.Where(item => item.Quantity > 0m).ToArray();
        if (facts.Lines is null || facts.ActiveAllocationCount < 0
            || active.Any(item => facts.Lines.All(line => line.OrderLineId != item.OrderLineId))
            || facts.Lines.Any(line => active.FirstOrDefault(item => item.OrderLineId == line.OrderLineId) is not { } bound
                || bound.Quantity != line.Allocated))
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict,
                "Artış onayı bağlı satırların güncel olgularını eksiksiz görmeden verilmez; otomatik kabul yok.");
        }

        if (facts.Lines.Any(line => line.Shipped < 0m || line.Shipped > line.LineQuantity || line.Allocated > line.LineQuantity))
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict,
                "Bağlı bir satır onaylı miktarının üstünde sevk edilmiş ya da tahsisi satırı aşıyor; otomatik kabul yok, durum incelenmeli.");
        }

        if (pending.FromQuantity != CommittedQuantity || AllocatedQuantity > pending.ToQuantity)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict,
                "Artış önerisi bugünkü bağlantıyla uyuşmuyor; otomatik kabul yok, öneri yeniden hazırlanmalı.");
        }

        var decided = pending with
        {
            State = SalesContractIncreaseState.Approved, DecidedBy = actor, DecidedAtUtc = now.ToUniversalTime(), DecisionReason = null,
        };
        proposals[index] = decided;
        changedProposals.Add(proposalId);
        CommittedQuantity = decided.ToQuantity;
        Step(now);
        return decided;
    }

    /// <summary>R6: rejects the pending increase with a reason (never by its proposer); the bağlantı keeps its quantity.</summary>
    public SalesContractIncreaseProposal RejectIncrease(long expectedVersion, Guid proposalId, string actorId, string? reason,
        DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var text = RequireReason(reason, required: true);
        var (index, pending, actor) = RequireDecidable(proposalId, actorId);
        var decided = pending with
        {
            State = SalesContractIncreaseState.Rejected, DecidedBy = actor, DecidedAtUtc = now.ToUniversalTime(), DecisionReason = text,
        };
        proposals[index] = decided;
        changedProposals.Add(proposalId);
        Step(now);
        return decided;
    }

    private (int Index, SalesContractIncreaseProposal Pending, string Actor) RequireDecidable(Guid proposalId, string actorId)
    {
        var actor = RequireActor(actorId);
        var index = proposals.FindIndex(item => item.ProposalId == proposalId);
        if (index < 0)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationNotFound, "Artış önerisi bu bağlantıda bulunamadı.");
        }

        var pending = proposals[index];
        if (pending.State != SalesContractIncreaseState.Pending)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict, "Artış önerisi zaten karara bağlanmış.");
        }

        if (string.Equals(pending.ProposedBy, actor, StringComparison.Ordinal))
        {
            throw new SalesRuleException(SalesRuleCodes.ContractSelfDecision, "Artışı hazırlayan kendi artışını onaylayamaz ya da reddedemez.");
        }

        return (index, pending, actor);
    }

    private void Step(DateTimeOffset now)
    {
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
    }

    /// <summary>Persistence only: restores the stored increase proposals (validated; the last approved one names today's quantity).</summary>
    public void RestoreIncreaseProposals(IReadOnlyList<SalesContractIncreaseProposal> stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (proposals.Count != 0 || changedProposals.Count != 0)
        {
            throw new InvalidOperationException("Artış önerileri yalnız bir kez geri yüklenir.");
        }

        var pendingCount = 0;
        for (var index = 0; index < stored.Count; index++)
        {
            var item = stored[index];
            var consistent = item.ProposalNo == index + 1 && item.ToQuantity > item.FromQuantity && item.FromQuantity > 0m
                && Enum.IsDefined(item.State) && !string.IsNullOrWhiteSpace(item.ProposedBy)
                && (item.State == SalesContractIncreaseState.Pending
                    ? item.DecidedBy is null && item.DecidedAtUtc is null
                    : item.DecidedBy is { } by && !string.Equals(by, item.ProposedBy, StringComparison.Ordinal) && item.DecidedAtUtc is not null);
            if (!consistent || (item.State == SalesContractIncreaseState.Pending && ++pendingCount > 1))
            {
                throw new InvalidOperationException("Kayıtlı bağlantı artış önerileri tutarsız.");
            }
        }

        var lastApproved = stored.LastOrDefault(item => item.State == SalesContractIncreaseState.Approved);
        if (lastApproved is not null && lastApproved.ToQuantity != CommittedQuantity)
        {
            throw new InvalidOperationException("Kayıtlı bağlantı miktarı son onaylı artışla uyuşmuyor.");
        }

        proposals.AddRange(stored);
    }

    /// <summary>The sum of the LAST revision of every allocation (0 for a withdrawn or released one).</summary>
    public decimal AllocatedQuantity { get; private set; }

    /// <summary>"Bağlantı kalan" / "ürün bekleyen pay": committed − allocated, never below zero.</summary>
    public decimal Remaining => CommittedQuantity - AllocatedQuantity;

    public string CreatedBy { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>Optimistic concurrency: 1 at creation, +1 on every allocation change.</summary>
    public long Version { get; private set; } = 1;

    /// <summary>Every revision of every allocation, in the order they were recorded (append-only).</summary>
    public IReadOnlyList<SalesContractAllocationRevision> Revisions => revisions.AsReadOnly();

    /// <summary>The revisions recorded since this instance was created or restored (what one save appends).</summary>
    public IReadOnlyList<SalesContractAllocationRevision> PendingRevisions => revisions.Skip(restoredCount).ToArray();

    private int restoredCount;

    /// <summary>The last revision of every allocation, in the order the allocations were first bound.</summary>
    public IReadOnlyList<SalesContractAllocationRevision> Allocations =>
        [.. revisions.GroupBy(item => item.AllocationId).Select(group => group.Last())];

    /// <summary>The last revision of <paramref name="allocationId"/>, or null.</summary>
    public SalesContractAllocationRevision? Current(Guid allocationId) => revisions.LastOrDefault(item => item.AllocationId == allocationId);

    /// <summary>The allocation of <paramref name="orderLineId"/> (any state), or null. One order line has at most one allocation.</summary>
    public SalesContractAllocationRevision? CurrentForLine(Guid orderLineId) =>
        Allocations.FirstOrDefault(item => item.OrderLineId == orderLineId);

    /// <summary>
    /// Records the bağlantı of <paramref name="contract"/>: the contract must be <see cref="SalesContractState.Active"/> (a pending or
    /// rejected discount never governs), of the same company; the committed quantity is positive and fits
    /// <see cref="MaximumQuantityScale"/>.
    /// </summary>
    public static SalesContractCommitment Create(SalesContract contract, Guid unitId, decimal committedQuantity, string createdBy,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (contract.State != SalesContractState.Active)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict,
                $"Bağlantı yalnız etkin (onaylı) sözleşmeye yazılır (durum: {contract.State}).");
        }

        return new SalesContractCommitment(contract.Id, contract.CompanyId, contract.PartyId, contract.CompanyAccountId, unitId,
            committedQuantity, createdBy, now);
    }

    /// <summary>
    /// Binds an order line to the commitment (AG-079) — the product determination of that share (AG-108). The line must be of the
    /// contract's customer (<paramref name="line"/> facts are the order's, read by the caller) and in the commitment's unit, not
    /// already bound (one allocation per line; a changed quantity is a revision of the same allocation), and the quantity is
    /// positive, at most the line's quantity and at most the remaining. A refusal changes nothing.
    /// </summary>
    public SalesContractAllocationRevision Bind(long expectedVersion, Guid allocationId, SalesContractBindableLine line,
        decimal quantity, string actorId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        ArgumentNullException.ThrowIfNull(line);
        Identity.Require(allocationId, nameof(allocationId));
        var actor = RequireActor(actorId);
        RequireLine(line);
        if (revisions.Any(item => item.AllocationId == allocationId))
        {
            throw new SalesRuleException(SalesRuleCodes.DuplicateLineId, "Bu tahsis kimliği bu bağlantıda zaten var; değişiklik yeni sürümdür.");
        }

        if (CurrentForLine(line.OrderLineId) is not null)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractCommitmentLineAlreadyBound,
                "Sipariş satırı bu bağlantıya zaten bağlı; miktar değişikliği aynı tahsisin yeni sürümüdür.");
        }

        var amount = RequireAllocationQuantity(quantity, line, allowZero: false);
        RequireIndependentCover(line, actor);
        return Append(new SalesContractAllocationRevision(allocationId, 1, line.OrderId, line.OrderLineId, line.ProductId, amount,
            amount, SalesContractAllocationChange.Bound, actor, now.ToUniversalTime(), null, line.ApprovedRevision, line.ApprovedBy), now);
    }

    /// <summary>
    /// A new revision of the same allocation with the new total <paramref name="quantity"/> (positive). Only the difference moves the
    /// contract: an increase needs that much remaining (K-04: 20 → 22 needs 2), a decrease returns it. A withdrawn or released
    /// allocation may be bound again by a revision (its line still the same). The line's current facts bound the quantity.
    /// </summary>
    public SalesContractAllocationRevision Revise(long expectedVersion, Guid allocationId, SalesContractBindableLine line,
        decimal quantity, string actorId, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        ArgumentNullException.ThrowIfNull(line);
        var actor = RequireActor(actorId);
        var current = Current(allocationId) ?? throw new SalesRuleException(SalesRuleCodes.ContractAllocationNotFound,
            "Tahsis bu bağlantıda bulunamadı.");
        if (current.OrderLineId != line.OrderLineId || current.OrderId != line.OrderId)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationNotFound, "Tahsis başka bir sipariş satırına aittir.");
        }

        RequireLine(line);
        var amount = RequireAllocationQuantity(quantity, line, allowZero: false);
        if (amount == current.Quantity)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationUnchanged, "Yeni sürüm aynı miktarı taşıyor; kaydedilecek fark yok.");
        }

        var increase = amount > current.Quantity;
        if (increase)
        {
            RequireIndependentCover(line, actor);
        }
        else
        {
            RequireAboveShareFloor(amount, line.ShareFloor);
        }

        return Append(current with
        {
            Revision = current.Revision + 1,
            ProductId = line.ProductId,
            Quantity = amount,
            Delta = amount - current.Quantity,
            Change = SalesContractAllocationChange.Revised,
            RecordedBy = actor,
            RecordedAtUtc = now.ToUniversalTime(),
            // SAT-D561: a share going below what was shipped (goods came back) always says why.
            Reason = RequireReason(reason, required: amount < line.ShippedQuantity && !increase),
            CoveredByOrderRevision = increase ? line.ApprovedRevision : null,
            CoveredByApprover = increase ? line.ApprovedBy : null,
        }, now);
    }

    /// <summary>
    /// The user withdraws the allocation (reason required); its whole quantity returns to the remaining. S16: refused while the line
    /// has shipped quantity or open shipment requests (<paramref name="shareFloor"/>, read by the caller).
    /// </summary>
    public SalesContractAllocationRevision Withdraw(long expectedVersion, Guid allocationId, string actorId, string? reason,
        DateTimeOffset now, decimal shareFloor = 0m)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        var text = RequireReason(reason, required: true);
        var current = Current(allocationId) ?? throw new SalesRuleException(SalesRuleCodes.ContractAllocationNotFound,
            "Tahsis bu bağlantıda bulunamadı.");
        if (current.Quantity == 0m)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict, "Tahsis zaten geri çekilmiş ya da serbest bırakılmış.");
        }

        RequireAboveShareFloor(0m, shareFloor);

        return Append(current with
        {
            Revision = current.Revision + 1,
            Quantity = 0m,
            Delta = -current.Quantity,
            Change = SalesContractAllocationChange.Withdrawn,
            CoveredByOrderRevision = null,
            CoveredByApprover = null,
            RecordedBy = actor,
            RecordedAtUtc = now.ToUniversalTime(),
            Reason = text,
        }, now);
    }

    /// <summary>
    /// The server's release (AG-079: iptal/kapama): the allocation goes down to <paramref name="keptQuantity"/> — 0 for a cancelled
    /// order or a removed line, the shipped quantity for a closed order/line. Never up (a release never consumes); a release that
    /// would not lower the allocation appends nothing and answers null. Recorded in the same save as the command that found it,
    /// under that command's actor and version step.
    /// </summary>
    public SalesContractAllocationRevision? Release(Guid allocationId, decimal keptQuantity, string actorId, string reason,
        DateTimeOffset now)
    {
        var actor = RequireActor(actorId);
        var text = RequireReason(reason, required: true);
        var current = Current(allocationId) ?? throw new SalesRuleException(SalesRuleCodes.ContractAllocationNotFound,
            "Tahsis bu bağlantıda bulunamadı.");
        if (keptQuantity < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(keptQuantity));
        }

        if (keptQuantity >= current.Quantity)
        {
            return null;
        }

        var revision = current with
        {
            Revision = current.Revision + 1,
            Quantity = keptQuantity,
            Delta = keptQuantity - current.Quantity,
            Change = SalesContractAllocationChange.Released,
            CoveredByOrderRevision = null,
            CoveredByApprover = null,
            RecordedBy = actor,
            RecordedAtUtc = now.ToUniversalTime(),
            Reason = text,
        };
        revisions.Add(revision);
        AllocatedQuantity += revision.Delta;
        UpdatedAtUtc = now.ToUniversalTime();
        return revision;
    }

    /// <summary>
    /// Rebuilds a stored commitment (persistence only): the facts are validated as on creation, then every stored revision is
    /// replayed in order under the same arithmetic (revision numbers contiguous per allocation, delta = new − previous, never above
    /// the committed quantity). The stored allocated total must equal the replay's. A corrupt row is refused, never repaired.
    /// </summary>
    public static SalesContractCommitment Restore(Guid contractId, Guid companyId, Guid partyId, Guid companyAccountId, Guid unitId,
        decimal committedQuantity, decimal storedAllocated, string createdBy, DateTimeOffset createdAtUtc, long storedVersion,
        DateTimeOffset updatedAtUtc, IReadOnlyList<SalesContractAllocationRevision> stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        try
        {
            var commitment = new SalesContractCommitment(contractId, companyId, partyId, companyAccountId, unitId, committedQuantity,
                createdBy, createdAtUtc);
            var allocated = 0m;
            foreach (var revision in stored)
            {
                var previous = commitment.Current(revision.AllocationId);
                var expectedRevision = previous is null ? 1 : previous.Revision + 1;
                var previousQuantity = previous?.Quantity ?? 0m;
                if (revision.Revision != expectedRevision || revision.Quantity < 0m
                    || revision.Delta != revision.Quantity - previousQuantity
                    || (previous is not null && (previous.OrderLineId != revision.OrderLineId || previous.OrderId != revision.OrderId))
                    || (previous is null) != (revision.Change == SalesContractAllocationChange.Bound)
                    || !Enum.IsDefined(revision.Change)
                    || string.IsNullOrWhiteSpace(revision.RecordedBy))
                {
                    throw new InvalidOperationException("Kayıtlı bağlantı tahsis sürümleri tutarsız.");
                }

                commitment.revisions.Add(revision);
                allocated += revision.Delta;
                if (allocated < 0m || allocated > committedQuantity)
                {
                    throw new InvalidOperationException("Kayıtlı bağlantı tahsisleri bağlantı miktarını aşıyor.");
                }
            }

            if (allocated != storedAllocated || storedVersion < 1)
            {
                throw new InvalidOperationException("Kayıtlı bağlantı toplamı ya da sürümü tahsislerle uyuşmuyor.");
            }

            commitment.AllocatedQuantity = allocated;
            commitment.Version = storedVersion;
            commitment.UpdatedAtUtc = updatedAtUtc.ToUniversalTime();
            commitment.restoredCount = commitment.revisions.Count;
            return commitment;
        }
        catch (SalesRuleException exception)
        {
            throw new InvalidOperationException("Kayıtlı bağlantı olguları kuralları karşılamıyor.", exception);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("Kayıtlı bağlantı olguları kuralları karşılamıyor.", exception);
        }
    }

    /// <summary>
    /// Moves the version by exactly one for the whole command (bind/revise/withdraw plus any releases found on the way). Called once
    /// by every command after its changes; a command that appended nothing is refused before this.
    /// </summary>
    private SalesContractAllocationRevision Append(SalesContractAllocationRevision revision, DateTimeOffset now)
    {
        if (revisions.Count >= MaximumRevisions)
        {
            throw new SalesRuleException(SalesRuleCodes.TooManyLines, $"Bir bağlantı en fazla {MaximumRevisions} tahsis sürümü taşır.");
        }

        if (revision.Delta > 0m && revision.Delta > Remaining)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractCommitmentExceeded,
                "Bağlantı miktarı aşılıyor; aşım ayrı ticari revizyon ister. Kalan: "
                + Remaining.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        revisions.Add(revision);
        AllocatedQuantity += revision.Delta;
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
        return revision;
    }

    /// <summary>
    /// A release found by a command that otherwise changed nothing still needs its own version step (the save writes the ledger).
    /// </summary>
    public void TouchForReleases(DateTimeOffset now)
    {
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
    }

    /// <summary>
    /// R7: an increase of the determined product (a bind, or a revision upwards) rides on the order approval chain — the order line
    /// is approved at a quantity covering the new total (checked by <see cref="RequireLine"/> / the line quantity bound, which is the
    /// APPROVED quantity of an unchanged line) and the order's approver is someone other than the actor. The user's own revision of the
    /// determination is never commercial authority by itself.
    /// </summary>
    private static void RequireIndependentCover(SalesContractBindableLine line, string actor)
    {
        // R8: the proof is the approval of the revision IN FORCE whose line quantity covers the new total (the caller's line is open
        // only when it is that revision's unchanged line; RequireAllocationQuantity caps the total at it) — given by someone who
        // neither submitted that revision nor makes this increase. An old approval from another person alone is not enough.
        if (line.ApprovedRevision is null
            || line.ApprovedBy is not { Length: > 0 } approver
            || string.Equals(approver, actor, StringComparison.Ordinal)
            || (line.SubmittedBy is { Length: > 0 } submitter && string.Equals(approver, submitter, StringComparison.Ordinal)))
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationNeedsIndependentApproval,
                "Ürün belirleme artışı, geçerli sipariş revizyonunun bu miktarı kapsayan bağımsız onayını ister (onaylayan ne artışı "
                + "yapan ne de revizyonu hazırlayan olabilir). Yol: sipariş detayında 'Revizyon oluştur' (miktar revizyonu, "
                + "POST /api/v1/sales/drafts/{id}/quantity-revision) ile satır miktarını artırın, 'Onaya gönder' ile gönderin ve satış "
                + "sipariş onay yetkilisine onaylatın; onaydan sonra ürün belirlemesini yeni sürümle artırın — yalnız fark bir kez işlenir.");
        }
    }

    private void RequireLine(SalesContractBindableLine line)
    {
        Identity.Require(line.OrderId, nameof(line.OrderId));
        Identity.Require(line.OrderLineId, nameof(line.OrderLineId));
        Identity.Require(line.ProductId, nameof(line.ProductId));
        if (line.CompanyId != CompanyId)
        {
            throw new SalesRuleException(SalesRuleCodes.SnapshotCompanyMismatch, "Sipariş satırı başka şirketin.");
        }

        if (line.PartyId != PartyId || line.CompanyAccountId != CompanyAccountId)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractCommitmentCustomerMismatch,
                "Sipariş sözleşmenin müşterisine (cari ve hesap) ait değil.");
        }

        if (line.UnitId != UnitId)
        {
            throw new SalesRuleException(SalesRuleCodes.UnitMismatch, "Sipariş satırının birimi bağlantının birimi değil; birim çevrilmez.");
        }

        if (!line.IsOpen)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict,
                "İptal edilmiş, kapanmış siparişin ya da kaldırılmış/kapanmış satırın miktarı bağlantıya bağlanmaz.");
        }
    }

    private static decimal RequireAllocationQuantity(decimal quantity, SalesContractBindableLine line, bool allowZero)
    {
        if ((allowZero ? quantity < 0m : quantity <= 0m)
            || Monetary(quantity) > Math.Min(line.QuantityScale, MaximumQuantityScale))
        {
            throw new SalesRuleException(SalesRuleCodes.ContractCommitmentQuantityInvalid,
                $"Bağlanan miktar pozitif olmalı ve en fazla {Math.Min(line.QuantityScale, MaximumQuantityScale)} ondalık taşımalıdır; yuvarlanmaz.");
        }

        if (quantity > line.LineQuantity)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationAboveLine,
                "Bağlanan miktar sipariş satırının miktarını aşamaz.");
        }

        return quantity;
    }

    /// <summary>S16: the new bound share must still cover what is shipped and openly requested (18 t open → never 10 t).</summary>
    private static void RequireAboveShareFloor(decimal newQuantity, decimal shareFloor)
    {
        if (shareFloor < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(shareFloor), "Pay tabanı eksi olamaz.");
        }

        if (newQuantity < shareFloor)
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationBelowOpenRequests,
                $"Bağlı pay, satırda sevk edilen ve açık talep edilen toplamın ({shareFloor}) altına inemez; önce talep azaltılır ya da geri çekilir.");
        }
    }

    private static decimal RequirePositive(decimal quantity, string code)
    {
        if (quantity <= 0m || Monetary(quantity) > MaximumQuantityScale || quantity >= 1_000_000_000_000_000m)
        {
            throw new SalesRuleException(code,
                $"Bağlantı miktarı pozitif olmalı ve en fazla {MaximumQuantityScale} ondalık taşımalıdır; yuvarlanmaz.");
        }

        return quantity;
    }

    private static int Monetary(decimal value) => GoymenERP.BuildingBlocks.Monetary.Money.SignificantDecimals(value);

    private static string? RequireReason(string? reason, bool required)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            if (required)
            {
                throw new SalesRuleException(SalesRuleCodes.ContractReasonRequired, "Geri çekme ve payı sevk edilen toplamın altına indirme gerekçe ister.");
            }

            return null;
        }

        var text = reason.Trim();
        return text.Length <= MaximumReasonLength
            ? text
            : throw new SalesRuleException(SalesRuleCodes.ContractReasonTooLong,
                $"Gerekçe en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
    }

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion != Version)
        {
            throw new SalesVersionConflictException(expectedVersion, Version);
        }
    }

    private static string RequireActor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Değer boş olamaz.", nameof(value));
        }

        var text = value.Trim();
        return text.Length <= MaximumActorLength
            ? text
            : throw new ArgumentException($"Değer en fazla {MaximumActorLength} karakterdir.", nameof(value));
    }
}

/// <summary>
/// The order line facts a bind needs, read by the caller from the Sales order (same module): the order's company and customer, the
/// line's product, order unit, quantity and applied scale, and whether the order/line is still open (not cancelled, not closed, the
/// line not removed and not closed).
/// </summary>
public sealed record SalesContractBindableLine(
    Guid CompanyId,
    Guid OrderId,
    Guid OrderLineId,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid ProductId,
    Guid UnitId,
    decimal LineQuantity,
    int QuantityScale,
    bool IsOpen)
{
    /// <summary>
    /// R7: who approved the order revision in force (the order approval chain's decider); null when the order is not approved. A
    /// determination increase by this same person is not independently approved.
    /// </summary>
    public string? ApprovedBy { get; init; }

    /// <summary>R8: who submitted the approved revision in force (the covering approval must not be theirs).</summary>
    public string? SubmittedBy { get; init; }

    /// <summary>R8: the order revision in force whose approval covers the line (null = no approved revision covers it).</summary>
    public int? ApprovedRevision { get; init; }

    /// <summary>
    /// S16 + S29 decision:
    /// the least the line's bound share may become — what is already SHIPPED plus the OPEN shipment requests, i.e.
    /// max(requested total, shipped). A decrease or a withdrawal never goes below it, so a shipped quantity never returns to the
    /// bağlantı's remaining (it would be bound twice) and the requests never exceed the share (R6).
    /// </summary>
    public decimal ShareFloor { get; init; }

    /// <summary>SAT-D561: the line's whole definite shipment in the bağlantı's unit, returns not deducted; a lower share needs a reason.</summary>
    public decimal ShippedQuantity { get; init; }

    /// <summary>The facts of <paramref name="lineId"/> on <paramref name="draft"/>, or null when the draft has no such line.</summary>
    public static SalesContractBindableLine? Of(SalesOrderDraft draft, Guid lineId)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var line = draft.AllLines.FirstOrDefault(item => item.Id == lineId);
        if (line is null)
        {
            return null;
        }

        // R7 / AG-110 Option 3: only a line of the approved revision in force — approved and not changed by a pending revision —
        // is open, so its quantity IS the approved quantity (the order approval chain's word) and caps the determination.
        var open = ShipmentRequests.SalesShipmentRequestLine.HoldOf(draft, line) == ShipmentRequests.SalesShipmentRequestHold.None;
        // R11 (finding 1): the same revision in force the shipment request reads (customer acceptance included).
        var inForce = ShipmentRequests.SalesShipmentRequestLine.RevisionInForce(draft);
        var inForceApproval = inForce.Approval;
        var inForceRevision = inForce.Revision;

        return new SalesContractBindableLine(draft.CompanyId, draft.Id, line.Id, draft.Header.PartyId, draft.Header.CompanyAccountId,
            line.Product.ProductId, line.OrderUnit.UnitId, ShipmentRequests.SalesShipmentRequestLine.InForceQuantity(draft, line),
            SalesOrderDraft.AppliedScale(line.OrderUnit), open)
        {
            ApprovedBy = open ? inForceApproval.DecidedBy : null,
            SubmittedBy = open ? inForceApproval.SubmittedBy : null,
            ApprovedRevision = open ? inForceRevision : null,
        };
    }
}
