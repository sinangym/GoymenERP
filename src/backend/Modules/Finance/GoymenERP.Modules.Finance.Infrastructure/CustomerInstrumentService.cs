using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The ADR-009 envelopes of the portfolio commands, each with the roles of its own permission. P2-f1a: without an
/// <see cref="Endorse"/> envelope the endorsement is unavailable (never audited under another command's name).
/// </summary>
public sealed record CustomerInstrumentAuditEnvelopes(
    FinanceAuditEnvelope Receive,
    FinanceAuditEnvelope StatusChange,
    FinanceAuditEnvelope Collect,
    FinanceAuditEnvelope? Endorse = null);

/// <summary>
/// DEC-FIN-016 first release: the customer cheque / promissory note portfolio.
/// <list type="bullet">
/// <item><b>Receive</b> stores the instrument <c>InPortfolio</c> with its first movement: no money event, no receipt
/// source, no allocation — the customer's debt stays open until the instrument is collected.</item>
/// <item><b>Status change</b> moves it one allowed step (<see cref="CustomerInstrumentRules.Target"/>): to a Finance
/// bank account for collection and back, dishonoured (a cheque bounced, a note protested) or returned to the customer.
/// None of these has a money effect.</item>
/// <item><b>Collect</b> is the one money effect: in ONE save the instrument turns <c>Collected</c>, ONE recorded receipt
/// source (the manual bank receipt shape, so F-03 distributes it like any receipt) and ONE money event
/// (<see cref="MoneyEventKinds.CustomerInstrumentCollected"/>) at the face value are written, with the command record,
/// the movement and the audit events. The instrument names that source once (a unique index), so a replay, a stale
/// retry or a race never credits the customer twice. The owners are read again (bank account approved, usable and of
/// the instrument's currency; party account active; the Settings profile in effect, the face value within its scale),
/// and the period follows the collection date (K1, the host's occurredOn rule).</item>
/// <item><b>Endorse</b> (P2-f1a, SINAN-CEVAP 7555933914 item 1): an instrument in the portfolio is endorsed to an active
/// company account carrying the Supplier role (not the instrument's own account). In ONE save the instrument turns
/// <c>Endorsed</c> and ONE movement names the endorsee: the party ledgers read that one movement as the customer's
/// credit (the receivable closes as if collected) and the supplier's debit (the debt closes, like an own cheque
/// given). No bank movement, no money event, no receipt source. The period of the endorsement date must be open.</item>
/// <item>The <b>dishonour of an endorsed</b> instrument (the status change's Dishonour from <c>Endorsed</c>) is the
/// reverse party fact: the one movement re-opens the receivable and the supplier's debt; its period must be open.
/// <b>SettleEndorsement</b> (on or after the due date) only takes the instrument out of the documentary risk.</item>
/// </list>
/// Authority, idempotency and disclosure follow <see cref="ReceiptDraftService"/>: each command's narrow action is
/// measured before anything is read, after every owner read and right before the save, replay included; the same key,
/// payload and actor replays with its first correlation, anything else under the key is a conflict; a missing
/// instrument and a stale version are terminal (ADR-011 §7); the loser of a race reads the key (§8). Every amount —
/// the face value in a command result, a replay, the list and the detail — is shown only with a fresh
/// <c>ReadCustomerInstrumentAmount</c>.
/// </summary>
public sealed class CustomerInstrumentService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceBankAccountReader banks,
    IFinancePartyAccountPort parties,
    ISettingsPrerequisiteProvider settings,
    IFinanceRecordPeriodRule periodRule,
    IAuditEventCollector auditEvents,
    FinanceReceiptDraftBinding binding,
    CustomerInstrumentAuditEnvelopes envelopes,
    TimeProvider timeProvider,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceDocumentNumberReservationV1? documentNumbers = null,
    IFinanceBankTransactionEvidenceV1? bankEvidence = null,
    IFinancePartyAccountPortV2? supplierParties = null,
    IFinancePurchaseOrderReadPortV1? purchaseOrders = null) : ICustomerInstrumentService
{
    public const string ReceiveCommand = "finance.customer-instrument.receive";
    public const string StatusChangeCommand = "finance.customer-instrument.status-change";
    public const string CollectCommand = "finance.customer-instrument.collect";
    public const string EndorseCommand = "finance.customer-instrument.endorse";

    /// <summary>#1292 review A P3-1 / B P3-1: the bulk settlement's own names (its items' key space and its request record).</summary>
    public const string BulkSettleItemCommand = "finance.customer-instrument.bulk-settle.item";
    public const string BulkSettleCommand = "finance.customer-instrument.bulk-settle";

    private const string EntityType = "Finance.CustomerInstrument";

    /// <summary>P2-f1c: the reason a dishonour's reverse entry carries on each released endorsement allocation.</summary>
    internal const string DishonourReleaseReason =
        "Ciro edilen çek/senet karşılıksız döndü; faturaya dağıtımı ters kayıtla geri alındı";
    private const string ReceiptEntityType = "Finance.ReceiptDraft";
    private const int IdentityMaximumLength = 128;
    internal const int ListPageSize = 50;

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();
    private static readonly JsonSerializerOptions AuditJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    /// <summary>
    /// Pasif cari çekirdeği: a receipt into the portfolio for a passive customer account is measured and written in one
    /// SERIALIZABLE transaction (its account lock held to the commit); every other receipt runs exactly as before.
    /// </summary>
    public async Task<CustomerInstrumentCommandResult> ReceiveAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentReceiveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        if (!await PassiveTransactionNeededAsync(context, request.PartyId, request.CompanyAccountId, null, null,
                cancellationToken))
        {
            return await ReceiveCoreAsync(context, metadata, request, cancellationToken);
        }

        return await PassiveTransactionAsync(context, FinanceAction.ReceiveCustomerInstrument, null,
            () => FinancePassivePartyGate.LockAccountAsync(dbContext, context.CompanyId, request.CompanyAccountId,
                request.Money?.CurrencyId ?? Guid.Empty, cancellationToken),
            () => ReceiveCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    private async Task<CustomerInstrumentCommandResult> ReceiveCoreAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentReceiveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ReceiveCustomerInstrument;
        if (await StartAsync(context, metadata, action, null, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(ReceiveCommand, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, ReceiveCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (CustomerInstrumentRules.ValidateShape(request) is { Count: > 0 } shape)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. shape]);
        }

        if (string.IsNullOrWhiteSpace(binding.MoneyOperation))
        {
            return Refused(context, CommandOutcome.Unavailable, Issue("profile", "finance_operation_mapping_unavailable"));
        }

        var operation = binding.MoneyOperation;
        if (await PartyAsync(context, action, null, request.PartyId, request.CompanyAccountId, cancellationToken,
                new PassiveIncoming(request.Money.Amount, request.Money.CurrencyId, null))
            is { Refusal: { } partyRefusal })
        {
            return partyRefusal;
        }

        var profile = await ProfileAsync(context, action, null, request.Money.CurrencyId, operation, request.ReceivedOn,
            cancellationToken);
        if (profile.Refusal is { } profileRefusal)
        {
            return profileRefusal;
        }

        if (CustomerInstrumentRules.ValidateMoney(request, context.CompanyId, profile.Profile, operation) is { Count: > 0 } money)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. money]);
        }

        // The workspace's "araç no mükerrer değil": the same kind, serial, drawer and bank is already in this company's
        // portfolio (whatever its status). Not terminal: a corrected request under the same key is measured again.
        if (await dbContext.CustomerInstruments.AsNoTracking().AnyAsync(row => row.Kind == (int)request.Kind
                && row.SerialNumber == request.SerialNumber && row.Drawer == request.Drawer
                && row.BankName == request.BankName, cancellationToken))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("serialNumber", CustomerInstrumentRules.Duplicate));
        }

        var reference = CustomerInstrumentRules.Reference(profile.Profile!);
        var now = timeProvider.GetUtcNow();
        var row = new CustomerInstrumentRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            Version = 1,
            Kind = (int)request.Kind,
            Status = (int)CustomerInstrumentStatus.InPortfolio,
            PartyId = request.PartyId,
            CompanyAccountId = request.CompanyAccountId,
            SerialNumber = request.SerialNumber,
            Drawer = request.Drawer,
            BankName = request.BankName,
            BranchName = request.BranchName,
            DueOn = request.DueOn,
            ReceivedOn = request.ReceivedOn,
            CurrencyId = request.Money.CurrencyId,
            AmountText = request.Money.Amount,
            ProfileId = reference.ProfileId,
            ProfileVersion = reference.Version,
            Description = request.Description,
            StatusChangedOn = request.ReceivedOn,
            ReceivedBy = context.ActorId,
            ReceivedAtUtc = now,
            UpdatedBy = context.ActorId,
            UpdatedAtUtc = now,
        };
        dbContext.CustomerInstruments.Add(row);
        AddMovement(context, row, Movement(context, row, null, request.ReceivedOn, null, null, null, now));

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, ReceiveCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.Receive, EntityType, row.Id, "finance.customer-instrument.received.v1", "Receive",
            null, row.Version, "{}", InstrumentAudit(row),
            row.Kind == (int)CustomerInstrumentKind.Cheque
                ? "Müşteri çeki portföye alındı (para etkisi yok; müşteri borcu tahsilde kapanır)"
                : "Müşteri senedi portföye alındı (para etkisi yok; müşteri borcu tahsilde kapanır)");

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, ReceiveCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    public Task<CustomerInstrumentCommandResult> ChangeStatusAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentStatusChangeRequest request, CancellationToken cancellationToken) =>
        ChangeStatusCoreAsync(context, metadata, request, StatusChangeCommand, cancellationToken);

    /// <summary>
    /// One status change under a command name: the single command's, or (#1292 review A P3-1) the bulk settlement's item
    /// name, so an item's derived key never shares a key space with a single status change.
    /// </summary>
    private async Task<CustomerInstrumentCommandResult> ChangeStatusCoreAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentStatusChangeRequest request, string commandName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ChangeCustomerInstrumentStatus;
        if (await StartAsync(context, metadata, action, request.InstrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(commandName, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (request.InstrumentId == Guid.Empty || string.IsNullOrWhiteSpace(request.ExpectedVersion))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", "instrument_identity_invalid"));
        }

        if (!Enum.IsDefined(request.Transition))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("transition", CustomerInstrumentRules.TransitionInvalid));
        }

        if (request.Note is { } note && (note.Length == 0 || !string.Equals(note, note.Trim(), StringComparison.Ordinal)
                || note.Length > CustomerInstrumentRules.NoteMaximumLength))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("note", CustomerInstrumentRules.ValueDoesNotFit));
        }

        var row = await dbContext.CustomerInstruments.SingleOrDefaultAsync(candidate => candidate.Id == request.InstrumentId,
            cancellationToken);
        if (row is null)
        {
            return await TerminalAsync(context, commandName, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", CustomerInstrumentRules.NotFound)),
                cancellationToken);
        }

        if (!string.Equals(VersionText(row.Version), request.ExpectedVersion, StringComparison.Ordinal))
        {
            return await TerminalAsync(context, commandName, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        }

        var kind = (CustomerInstrumentKind)row.Kind;
        var from = (CustomerInstrumentStatus)row.Status;
        if (CustomerInstrumentRules.Target(kind, from, request.Transition) is not { } to)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("transition", CustomerInstrumentRules.TransitionNotAllowed));
        }

        if (request.OccurredOn < row.StatusChangedOn)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", CustomerInstrumentRules.DateBeforePrevious));
        }

        // P2-f1a (item 2): an endorsed instrument stays in the documentary risk until it has matured and is paid, so it
        // is never settled before its due date.
        if (to == CustomerInstrumentStatus.EndorsementSettled && request.OccurredOn < row.DueOn)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", CustomerInstrumentRules.EndorsementNotDue));
        }

        // FNS-D276: the settlement carries the document that verifies the endorsee's collection (dated between the
        // endorsement — the Endorsed status's own date — and the settlement), used for no other instrument; every other
        // step carries none. The revoked settlement names its reason in the note.
        var revocation = CustomerInstrumentRules.IsSettlementRevocation(from, to);
        CustomerInstrumentSettlementEvidence? evidence = null;
        string? evidenceKey = null;
        if (to == CustomerInstrumentStatus.EndorsementSettled)
        {
            var evidenceIssues = CustomerInstrumentSettlementEvidenceRules.Validate(request.Evidence, row.StatusChangedOn,
                request.OccurredOn);
            if (evidenceIssues.Count > 0)
            {
                return Refused(context, CommandOutcome.ValidationFailed, [.. evidenceIssues]);
            }

            evidence = request.Evidence!;
            evidenceKey = CustomerInstrumentSettlementEvidenceRules.ReferenceKey(evidence.Kind, evidence.Reference);
            if (await EvidenceReusedAsync(evidenceKey, cancellationToken))
            {
                return EvidenceReused(context);
            }
        }
        else if (request.Evidence is not null)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("evidence", CustomerInstrumentSettlementEvidenceRules.NotApplicable));
        }

        if (revocation && request.Note is null)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("note", CustomerInstrumentSettlementEvidenceRules.RevokeReasonRequired));
        }

        // P2-f1a (item 1): the dishonour of an endorsed instrument re-opens the receivable and the supplier's debt — a
        // party fact of its own date, so that date's period must be open (like the endorsement's).
        var partyStep = CustomerInstrumentRules.IsEndorsementPartyStep(from, to);
        if (partyStep && (row.EndorseePartyId is null || row.EndorseeCompanyAccountId is null))
        {
            throw new InvalidOperationException("Ciro edilmiş çek/senedin ciro edildiği cari okunamadı.");
        }

        // P2-f2 (SINAN-CEVAP 7591553851 item 2): an instrument whose receivable the opening closed re-opens it when it is
        // dishonoured or returned — a party fact of its own date (its period must be open) and one open item.
        var reopensOpening = ReopensOpeningReceivable(row.OpeningStatus, from, to);
        if ((partyStep || reopensOpening) && await PeriodAsync(context, action, row.Id, request.OccurredOn, "occurredOn",
                timeProvider.GetUtcNow(), cancellationToken) is { } periodRefusal)
        {
            return periodRefusal;
        }

        Guid? bankAfter = null;
        if (request.Transition == CustomerInstrumentTransition.DepositForCollection)
        {
            if (request.TreasuryAccountId is not { } treasury || treasury == Guid.Empty)
            {
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("treasuryAccountId", CustomerInstrumentRules.TreasuryRequired));
            }

            if (await BankAsync(context, action, row, treasury, cancellationToken) is { Refusal: { } bankRefusal })
            {
                return bankRefusal;
            }

            bankAfter = treasury;
        }
        else if (request.TreasuryAccountId is not null)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("treasuryAccountId", CustomerInstrumentRules.TreasuryNotApplicable));
        }

        var now = timeProvider.GetUtcNow();
        // P2-f1c (SINAN-CEVAP 7568133617 item 2): the endorsed instrument came back unpaid, so every active allocation of
        // its endorsement is reversed in this same save (released with the dishonour's date; nothing is deleted).
        var reversed = new List<(CustomerInstrumentAllocationRow Allocation, string Before)>();
        if (partyStep && !revocation && await ReverseEndorsementAllocationsAsync(context, action, row, request.OccurredOn, now,
                reversed, cancellationToken) is { } reverseRefusal)
        {
            dbContext.ChangeTracker.Clear();
            return reverseRefusal;
        }

        // FNS-D276: the revoked settlement reverses nothing already used; it measures the used and the unused part, fences
        // the endorsement's allocations (their state) and removes the unused right (transferred positions zeroed).
        FinanceEndorsementRevocation? revoked = null;
        if (revocation)
        {
            var measured = await FinanceEndorsementRevocation.MeasureAsync(dbContext, context, row, now, cancellationToken);
            if (measured.Refusal is { } revokeRefusal)
            {
                dbContext.ChangeTracker.Clear();
                return Refused(context, revokeRefusal.Outcome, revokeRefusal.Issue);
            }

            if (await FenceAsync(context, action, row.Id, cancellationToken) is { } revokeFenced)
            {
                dbContext.ChangeTracker.Clear();
                return revokeFenced;
            }

            revoked = measured.Revocation;
        }

        var versionBefore = row.Version;
        var before = InstrumentAudit(row);
        // The movement keeps the bank the step concerns: the new one on a deposit, the one it leaves otherwise.
        var movementBank = bankAfter ?? row.TreasuryAccountId;
        row.Status = (int)to;
        row.TreasuryAccountId = bankAfter;
        row.StatusChangedOn = request.OccurredOn;
        row.UpdatedBy = context.ActorId;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var movement = Movement(context, row, from, request.OccurredOn, movementBank, null,
            request.Note, now, partyStep ? row.EndorseePartyId : null, partyStep ? row.EndorseeCompanyAccountId : null);
        if (evidence is not null)
        {
            movement.EvidenceKind = (int)evidence.Kind;
            movement.EvidenceReference = CustomerInstrumentSettlementEvidenceRules.StoredReference(evidence.Reference);
            movement.EvidenceReferenceKey = evidenceKey;
            movement.EvidenceDocumentOn = evidence.DocumentOn;
            movement.EvidenceDescription = CustomerInstrumentSettlementEvidenceRules.StoredDescription(evidence.Description);
        }
        if (partyStep)
        {
            // FNS-D166/FNS-D150: an endorsed instrument coming back unpaid takes back exactly the supplier advance its
            // endorsement put in; the endorsement step's frozen purpose and advance part ride the return step unchanged.
            var endorsement = await dbContext.CustomerInstrumentMovements.AsNoTracking()
                .Where(step => step.CompanyId == context.CompanyId && step.InstrumentId == row.Id
                    && step.ToStatus == (int)CustomerInstrumentStatus.Endorsed)
                .OrderByDescending(step => step.Version).FirstOrDefaultAsync(cancellationToken);
            movement.Purpose = endorsement?.Purpose;
            movement.AdvanceAmountText = endorsement?.AdvanceAmountText;
        }
        AddMovement(context, row, movement);
        var review = revoked?.Review(context, row, request.OccurredOn, request.Note!, now);
        if (review is not null)
        {
            dbContext.CustomerInstrumentSettlementReviews.Add(review);
        }

        var reopenedItem = reopensOpening
            ? await AddReopenedOpeningReceivableAsync(context, row, movement, request.OccurredOn, now, cancellationToken)
            : null;

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, commandName, keyHash, payloadHash, row.Id, result, now);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        // P2-f1c: the audit drafts are queued only after the last fence, so a refusal leaves none behind (a bulk
        // settlement runs many status changes in one scope).
        Audit(context, metadata, envelopes.StatusChange, EntityType, row.Id, "finance.customer-instrument.status-changed.v1",
            request.Transition.ToString(), versionBefore, row.Version, before, InstrumentAudit(row),
            revocation
                ? "Ciro tahsil teyidi geri alındı: " + from + " → " + to
                    + " (müşteri alacağı ve tedarikçi borcu yeniden açıldı; kullanılmış kısım ters kaydedilmedi; kullanılmamış hak düştü; Finans incelemesi açıldı)"
                    + (reopenedItem is null ? string.Empty : $"; açılışta kapanan alacak açık kalem oldu ({reopenedItem.Id:D}, vade {reopenedItem.DueOn:yyyy-MM-dd})")
            : evidence is not null
                ? $"Ciro tahsili belgeyle teyit edildi: {from} → {to} (belge türü {evidence.Kind}, belge tarihi {evidence.DocumentOn:yyyy-MM-dd}; para etkisi yok)"
            : partyStep
                ? $"Ciro edilmiş müşteri çeki/senedi karşılıksız döndü: {from} → {to} (müşteri alacağı ve tedarikçi borcu yeniden açıldı; banka etkisi yok)"
                    + (reopenedItem is null ? string.Empty : $"; açılışta kapanan alacak açık kalem oldu ({reopenedItem.Id:D}, vade {reopenedItem.DueOn:yyyy-MM-dd})")
                : reopenedItem is not null
                    ? $"Açılış çeki/senedi {from} → {to}: açılışta kapanan müşteri alacağı yeniden açıldı, açık kalem {reopenedItem.Id:D} (vade {reopenedItem.DueOn:yyyy-MM-dd}; para etkisi yok)"
                    : $"Müşteri çeki/senedi durum değişikliği: {from} → {to} (para etkisi yok)");
        foreach (var (allocation, allocationBefore) in reversed)
        {
            Audit(context, metadata, envelopes.StatusChange, CustomerInstrumentAllocationService.EntityType, allocation.Id,
                "finance.customer-instrument.allocation.released.v1", "Release", allocation.Version - 1, allocation.Version,
                allocationBefore, CustomerInstrumentAllocationService.AuditView(allocation), DishonourReleaseReason);
        }

        if (review is not null)
        {
            Audit(context, metadata, envelopes.StatusChange, FinanceEndorsementRevocation.ReviewEntityType, review.Id,
                "finance.customer-instrument.settlement-review.opened.v1", "Open", null, 1, "{}",
                FinanceEndorsementRevocation.ReviewAudit(review), request.Note!);
        }

        if (await SaveAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            // FNS-D276: a lost race on the evidence index is the reuse refusal (the other instrument's settlement won).
            return evidenceKey is not null && lost.Outcome == CommandOutcome.VersionConflict && !lost.IsReplay
                && await EvidenceReusedAsync(evidenceKey, cancellationToken)
                    ? EvidenceReused(context)
                    : lost;
        }

        return Disclose(result, amountDecision);
    }

    /// <summary>FNS-D276: whether a settlement of this company already holds the document (its normalized key).</summary>
    private Task<bool> EvidenceReusedAsync(string evidenceKey, CancellationToken cancellationToken) =>
        dbContext.CustomerInstrumentMovements.AsNoTracking()
            .AnyAsync(step => step.EvidenceReferenceKey == evidenceKey, cancellationToken);

    private static CustomerInstrumentCommandResult EvidenceReused(FinanceContext context) =>
        Refused(context, CommandOutcome.VersionConflict,
            Issue("evidence.reference", CustomerInstrumentSettlementEvidenceRules.Reused));

    public Task<CustomerInstrumentCommandResult> CollectAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentCollectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        return FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                // Pasif cari çekirdeği: the customer account's lock is the transaction's first step — the instrument's own
                // row read by its key, then the lock — before any range is read.
                var scope = await dbContext.CustomerInstruments.AsNoTracking().Where(row => row.Id == request.InstrumentId)
                        .Select(row => new { row.CompanyAccountId, row.CurrencyId }).SingleOrDefaultAsync(cancellationToken);
                if (scope is not null && !await FinancePassivePartyGate.LockAccountAsync(dbContext, context.CompanyId,
                        scope.CompanyAccountId, scope.CurrencyId, cancellationToken))
                    return Refused(context, CommandOutcome.Unavailable, Issue("money.amount", FinancePassivePartyGate.UnavailableCode));
                var result = await CollectCoreAsync(context, metadata, request, cancellationToken);
                return result.Outcome == CommandOutcome.Succeeded
                    ? await FenceAsync(context, FinanceAction.CollectCustomerInstrument, request.InstrumentId, cancellationToken) ?? result : result;
            },
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable)), auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    private async Task<CustomerInstrumentCommandResult> CollectCoreAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentCollectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.CollectCustomerInstrument;
        if (await StartAsync(context, metadata, action, request.InstrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(CollectCommand, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, CollectCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (request.InstrumentId == Guid.Empty || string.IsNullOrWhiteSpace(request.ExpectedVersion)
            || request.TreasuryAccountId == Guid.Empty)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", "instrument_identity_invalid"));
        }

        if (string.IsNullOrWhiteSpace(binding.MoneyOperation))
        {
            return Refused(context, CommandOutcome.Unavailable, Issue("profile", "finance_operation_mapping_unavailable"));
        }

        var operation = binding.MoneyOperation;
        var row = await dbContext.CustomerInstruments.SingleOrDefaultAsync(candidate => candidate.Id == request.InstrumentId,
            cancellationToken);
        if (row is null)
        {
            return await TerminalAsync(context, CollectCommand, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", CustomerInstrumentRules.NotFound)),
                cancellationToken);
        }

        if (!string.Equals(VersionText(row.Version), request.ExpectedVersion, StringComparison.Ordinal))
        {
            return await TerminalAsync(context, CollectCommand, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        }

        var from = (CustomerInstrumentStatus)row.Status;
        if (!CustomerInstrumentRules.CanCollect(from))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("instrumentId", CustomerInstrumentRules.TransitionNotAllowed));
        }

        if (from == CustomerInstrumentStatus.AtBankForCollection && row.TreasuryAccountId != request.TreasuryAccountId)
        {
            // The bank it was given to collects it; another account would be a second, unexplained bank movement.
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("treasuryAccountId", CustomerInstrumentRules.BankMismatch));
        }

        if (request.CollectedOn < row.StatusChangedOn)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("collectedOn", CustomerInstrumentRules.DateBeforePrevious));
        }

        var bank = await BankAsync(context, action, row, request.TreasuryAccountId, cancellationToken);
        if (bank.Refusal is { } bankRefusal)
        {
            return bankRefusal;
        }

        var party = await PartyAsync(context, action, row.Id, row.PartyId, row.CompanyAccountId, cancellationToken,
            PassiveIncoming.EarlierInstrument);
        if (party.Refusal is { } partyRefusal)
        {
            return partyRefusal;
        }

        var profile = await ProfileAsync(context, action, row.Id, row.CurrencyId, operation, request.CollectedOn,
            cancellationToken);
        if (profile.Refusal is { } profileRefusal)
        {
            return profileRefusal;
        }

        // The recorded receipt this collection becomes, checked exactly as a manual receipt's Record checks its source
        // against the owners' CURRENT answers: approved and usable bank account of the instrument's currency, active
        // party account, the profile in effect on the collection date and the face value within its scale (never
        // rounded). An invalid profile carries no reference; the validator refuses it before using one.
        var reference = profile.Profile is { Profile: { } version } && version.ProfileId != Guid.Empty && version.Version > 0
            ? CustomerInstrumentRules.Reference(profile.Profile)
            : new ProfileReference(string.Empty, string.Empty);
        var preparation = new ReceiptPreparation(row.PartyId, row.CompanyAccountId, request.TreasuryAccountId,
            new MoneyText(row.AmountText, row.CurrencyId), reference, request.CollectedOn, request.ValueOn,
            row.SerialNumber, CollectionDescription(row));
        if (PreparationValidator.Validate(preparation, context.CompanyId, bank.Bank, party.Party, profile.Profile, operation)
            is { Count: > 0 } issues)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. issues]);
        }

        // Ö5 / K1: an OPEN period for the collection date, decided by the host's rule; a refusal lands before any write.
        var now = timeProvider.GetUtcNow();
        var period = await periodRule.CheckAsync(context, request.CollectedOn, request.ValueOn, now, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterPeriod)
        {
            return afterPeriod;
        }

        switch (period.Outcome)
        {
            case RecordPeriodOutcome.Open:
                break;
            case RecordPeriodOutcome.NotOpen:
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("collectedOn", period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode));
            default:
                return Refused(context, CommandOutcome.ValidationFailed,
                    Issue("period", period.Code ?? RecordPeriodAnswer.RuleUnavailableCode));
        }

        var facts = new FinanceBankTransactionRequestV1(context.CompanyId, request.TreasuryAccountId, row.CurrencyId,
            row.AmountText, request.CollectedOn, FinanceBankDirectionV1.Incoming, FinanceBankSourceV1.InstrumentCollection, row.Id);
        var claim = await FinanceBankTransactionClaimV1.VerifyAndStageAsync(dbContext, bankEvidence, context, facts,
            async () => await FenceAsync(context, action, row.Id, cancellationToken) is null, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterBankProof) return afterBankProof;
        if (claim != FinanceBankClaimOutcomeV1.Staged)
            return Refused(context, FinanceBankTransactionClaimV1.OutcomeOf(claim),
                Issue("treasuryAccountId", FinanceBankTransactionClaimV1.CodeOf(claim)));
        if (CustomerInstrumentOpening.ClosedReceivable(row.OpeningStatus))
        {
            // P2-f2 (SINAN-CEVAP 7545199574 item 1 (2)): the opening already closed this instrument's receivable (Mikro's
            // way), so its collection is the bank inflow only — no receipt source, no money event, no customer credit.
            // The collection movement (to Collected, at the bank account) is the treasury's one inflow for it.
            return await CollectOpeningAsync(context, metadata, action, keyHash, payloadHash, row, from, request, now,
                cancellationToken);
        }

        var source = new ReceiptDraftRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            Version = 1,
            CreatedAtUtc = now,
            CreatedBy = context.ActorId,
            Stage = ReceiptStages.Recorded,
            RecordedAtUtc = now,
            RecordedBy = context.ActorId,
        };
        var numbering = await FinanceDocumentNumbering.ReserveAsync(dbContext, documentNumbers, context, metadata,
            envelopes.Collect, SettingsFinanceDocumentPurposeV1.CustomerInstrumentCollect, source.Id, preparation.OccurredOn, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterNumber) return afterNumber;
        if (numbering.Number is not { } number) return Refused(context,
            numbering.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable,
            Issue("documentNumber", numbering.Code ?? SettingsDocumentNumberSeriesProblemCodesV1.Unavailable));
        source.DocumentNumber = number.Number;
        source.DocumentNumberFormatVersion = number.FormatVersion;

        ReceiptDraftService.Apply(source, preparation, now, context.ActorId);
        dbContext.ReceiptDrafts.Add(source);
        dbContext.MoneyEvents.Add(new MoneyEventRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            SourceId = source.Id,
            Kind = MoneyEventKinds.CustomerInstrumentCollected,
            PartyId = source.PartyId,
            CompanyAccountId = source.CompanyAccountId,
            TreasuryAccountId = source.TreasuryAccountId,
            CurrencyId = source.CurrencyId,
            AmountText = source.AmountText,
            ProfileId = source.ProfileId,
            ProfileVersion = source.ProfileVersion,
            OccurredOn = source.OccurredOn,
            ValueOn = source.ValueOn,
            RecordedAtUtc = now,
            RecordedBy = context.ActorId,
            CorrelationId = context.CorrelationId,
        });

        var versionBefore = row.Version;
        var before = InstrumentAudit(row);
        row.Status = (int)CustomerInstrumentStatus.Collected;
        row.TreasuryAccountId = request.TreasuryAccountId;
        row.CollectionSourceId = source.Id;
        row.StatusChangedOn = request.CollectedOn;
        row.UpdatedBy = context.ActorId;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        AddMovement(context, row, Movement(context, row, from, request.CollectedOn,
            request.TreasuryAccountId, source.Id, null, now));

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, CollectCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.Collect, EntityType, row.Id, "finance.customer-instrument.collected.v1",
            "Collect", versionBefore, row.Version, before, InstrumentAudit(row),
            "Müşteri çeki/senedi tahsil edildi (tek para olayı; müşteri nominal tutarla bir kez alacaklanır)");
        Audit(context, metadata, envelopes.Collect, ReceiptEntityType, source.Id, "finance.manual-receipt.recorded.v1",
            "Record", null, source.Version, "{}", CollectionSourceAudit(source, row),
            "Müşteri çeki/senedi tahsilatı kesin kaynak olarak kaydedildi (tek para olayı)");

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, CollectCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    /// <summary>
    /// P2-f2: the collection of an opening instrument whose receivable the opening closed — in ONE save the instrument turns
    /// <c>Collected</c> at the bank account with its movement (no collection source: the schema allows it only for such an
    /// instrument), the staged bank claim, the command record and the audit event. The treasury ledger reads the movement
    /// as the bank inflow; the party ledger writes nothing (the customer was credited at the opening).
    /// </summary>
    private async Task<CustomerInstrumentCommandResult> CollectOpeningAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string keyHash, string payloadHash, CustomerInstrumentRow row, CustomerInstrumentStatus from,
        CustomerInstrumentCollectRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var versionBefore = row.Version;
        var before = InstrumentAudit(row);
        row.Status = (int)CustomerInstrumentStatus.Collected;
        row.TreasuryAccountId = request.TreasuryAccountId;
        row.StatusChangedOn = request.CollectedOn;
        row.UpdatedBy = context.ActorId;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        AddMovement(context, row, Movement(context, row, from, request.CollectedOn,
            request.TreasuryAccountId, null, null, now));
        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, CollectCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.Collect, EntityType, row.Id, "finance.customer-instrument.collected.v1",
            "Collect", versionBefore, row.Version, before, InstrumentAudit(row),
            "Açılış çeki/senedi tahsil edildi (yalnız banka girişi; müşteri alacağı açılışta çekle kapanmıştı)");
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, CollectCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    /// <summary>
    /// Pasif cari çekirdeği: an endorsement that touches a passive customer or supplier account is measured and written in
    /// one SERIALIZABLE transaction (both account locks held to the commit); so is one given as an advance, or to a
    /// supplier that may owe a refund (FNS-D253). Every
    /// other endorsement runs as before.
    /// </summary>
    public async Task<CustomerInstrumentCommandResult> EndorseAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentEndorseRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        var instrument = request.InstrumentId == Guid.Empty
            ? null
            : await dbContext.CustomerInstruments.AsNoTracking()
                .Where(row => row.Id == request.InstrumentId)
                .Select(row => new { row.PartyId, row.CompanyAccountId, row.CurrencyId })
                .SingleOrDefaultAsync(cancellationToken);
        var advance = dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null
            && (request.Purpose == FinanceOutgoingPurposeV1.SupplierAdvance
                || await FinanceSupplierRefundDebt.MayOweAsync(dbContext, context.CompanyId, request.EndorseePartyId, cancellationToken));
        if (instrument is null || !advance && !await PassiveTransactionNeededAsync(context, instrument.PartyId,
                instrument.CompanyAccountId, request.EndorseePartyId, request.EndorseeCompanyAccountId, cancellationToken))
        {
            return await EndorseCoreAsync(context, metadata, request, cancellationToken);
        }

        return await PassiveTransactionAsync(context, FinanceAction.EndorseCustomerInstrument, request.InstrumentId,
            () => FinancePassivePartyGate.LockPairAsync(dbContext, context.CompanyId, instrument.CompanyAccountId,
                request.EndorseeCompanyAccountId, instrument.CurrencyId, cancellationToken),
            () => EndorseCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    private async Task<CustomerInstrumentCommandResult> EndorseCoreAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentEndorseRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.EndorseCustomerInstrument;
        if (await StartAsync(context, metadata, action, request.InstrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(EndorseCommand, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, EndorseCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (request.InstrumentId == Guid.Empty || string.IsNullOrWhiteSpace(request.ExpectedVersion))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", "instrument_identity_invalid"));
        }

        // #1285 review P3: a missing business date is the date field's own issue, not the instrument's identity.
        if (request.EndorsedOn == default)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("endorsedOn", CustomerInstrumentRules.EndorsedOnRequired));
        }

        // FNS-D166: the endorsement says what it pays the supplier for.
        if (request.Purpose is not { } purpose || !Enum.IsDefined(purpose))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("purpose",
                request.Purpose is null ? FinanceOutgoingPurposeCodesV1.Required : FinanceOutgoingPurposeCodesV1.Invalid));
        }

        if (request.EndorseePartyId == Guid.Empty || request.EndorseeCompanyAccountId == Guid.Empty)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("endorseeCompanyAccountId", "identity_required"));
        }

        if (request.Note is { } note && (note.Length == 0 || !string.Equals(note, note.Trim(), StringComparison.Ordinal)
                || note.Length > CustomerInstrumentRules.NoteMaximumLength))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("note", CustomerInstrumentRules.ValueDoesNotFit));
        }

        // Without its own audit envelope or the supplier-role read the endorsement cannot be recorded safely.
        if (envelopes.Endorse is not { } envelope || supplierParties is null)
        {
            return Refused(context, CommandOutcome.Unavailable, Issue("endorseeCompanyAccountId", "party_account_unavailable"));
        }

        var row = await dbContext.CustomerInstruments.SingleOrDefaultAsync(candidate => candidate.Id == request.InstrumentId,
            cancellationToken);
        if (await FenceAsync(context, action, request.InstrumentId, cancellationToken) is { } afterRead)
        {
            return afterRead;
        }

        if (row is null)
        {
            return await TerminalAsync(context, EndorseCommand, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", CustomerInstrumentRules.NotFound)),
                cancellationToken);
        }

        if (!string.Equals(VersionText(row.Version), request.ExpectedVersion, StringComparison.Ordinal))
        {
            return await TerminalAsync(context, EndorseCommand, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        }

        var from = (CustomerInstrumentStatus)row.Status;
        if (!CustomerInstrumentRules.CanEndorse(from))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("instrumentId", CustomerInstrumentRules.TransitionNotAllowed));
        }

        if (request.EndorsedOn < row.StatusChangedOn)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("endorsedOn", CustomerInstrumentRules.DateBeforePrevious));
        }

        // Endorsing to the instrument's own account would close and open the same receivable: never a party fact.
        if (request.EndorseeCompanyAccountId == row.CompanyAccountId)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("endorseeCompanyAccountId", CustomerInstrumentRules.EndorseeSameAccount));
        }

        // The customer's account must still be active (its receivable is closed by this fact), and the endorsee an
        // active supplier account of an active party. Pasif cari çekirdeği: the customer side of an instrument taken before
        // the customer went passive is not measured (ALS-D99 (3)); a passive supplier account receives it only within what
        // the company still owes it (both account locks were taken first, in one fixed order, by EndorseAsync's transaction).

        if (await PartyAsync(context, action, row.Id, row.PartyId, row.CompanyAccountId, cancellationToken,
                PassiveIncoming.EarlierInstrument)
            is { Refusal: { } partyRefusal })
        {
            return partyRefusal;
        }

        if (await SupplierAsync(context, action, row.Id, request.EndorseePartyId, request.EndorseeCompanyAccountId,
                cancellationToken, new MoneyText(row.AmountText, row.CurrencyId)) is { } supplierRefusal)
        {
            return supplierRefusal;
        }

        // FNS-D253 / FNS-D289: while the supplier owes a refund, nothing is endorsed to it as an advance.
        if (await FinanceSupplierRefundDebt.InstrumentRefusalAsync(dbContext, purchaseOrders, context.CompanyId,
                request.EndorseePartyId, request.EndorseeCompanyAccountId, new MoneyText(row.AmountText, row.CurrencyId), request.Purpose, cancellationToken) is { } refundDebt)
        {
            return await FenceAsync(context, action, row.Id, cancellationToken) ?? Refused(context, refundDebt.Outcome, refundDebt.Issue);
        }

        var now = timeProvider.GetUtcNow();
        if (await PeriodAsync(context, action, row.Id, request.EndorsedOn, "endorsedOn", now, cancellationToken)
            is { } periodRefusal)
        {
            return periodRefusal;
        }

        var versionBefore = row.Version;
        var before = InstrumentAudit(row);
        row.Status = (int)CustomerInstrumentStatus.Endorsed;
        row.EndorseePartyId = request.EndorseePartyId;
        row.EndorseeCompanyAccountId = request.EndorseeCompanyAccountId;
        row.StatusChangedOn = request.EndorsedOn;
        row.UpdatedBy = context.ActorId;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var endorsement = Movement(context, row, from, request.EndorsedOn, null, null,
            request.Note, now, request.EndorseePartyId, request.EndorseeCompanyAccountId);
        // FNS-D166: the chosen purpose and the part it puts in the supplier advance, frozen on the endorsement step.
        endorsement.Purpose = (int)request.Purpose.Value;
        endorsement.AdvanceAmountText = FinanceAdvanceAllocationOutboxV1.Outgoing(request.Purpose.Value, row.AmountText);
        AddMovement(context, row, endorsement);

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, EndorseCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelope, EntityType, row.Id, "finance.customer-instrument.endorsed.v1", "Endorse",
            versionBefore, row.Version, before, InstrumentAudit(row),
            "Müşteri çeki/senedi tedarikçiye ciro edildi (müşteri alacağı ve tedarikçi borcu kapandı; banka etkisi yok)");

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, EndorseCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    /// <summary>
    /// P2-f1c (SINAN-CEVAP 7568133617 item 1): mark endorsed instruments paid in bulk. The request is only a carrier:
    /// after the request's own checks (authority, key, 1 to <see cref="CustomerInstrumentRules.BulkSettleMaximumItems"/>
    /// distinct instruments) each item is ONE <see cref="ChangeStatusAsync"/> SettleEndorsement step — its own fence,
    /// expected version, command record, audit and save — under a key derived from the request's key and the instrument,
    /// so a repeated request replays each item it already settled and a stale item is that item's own terminal refusal.
    /// The outcomes are per item (ASSUMPTION: not all-or-nothing; one item's refusal does not undo another's settlement).
    /// </summary>
    public async Task<CustomerInstrumentBulkSettleResult> SettleEndorsementsAsync(FinanceContext context,
        CommandMetadata metadata, CustomerInstrumentBulkSettleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ChangeCustomerInstrumentStatus;
        if (await StartAsync(context, metadata, action, null, cancellationToken) is { } refused)
        {
            return BulkRefused(context, refused.Outcome, [.. refused.Issues]);
        }

        var items = request.Items;
        if (items is null || items.Count == 0 || items.Count > CustomerInstrumentRules.BulkSettleMaximumItems
            || items.Any(item => item is null || item.InstrumentId == Guid.Empty)
            || items.Select(item => item.InstrumentId).Distinct().Count() != items.Count)
        {
            return BulkRefused(context, CommandOutcome.ValidationFailed,
                Issue("items", CustomerInstrumentRules.SettlementItemsInvalid));
        }

        // #1292 review B P3-1 (ADR-011 "same key = same request"): the request is recorded once under its key with the hash
        // of its whole content; the same key with another list, date or note (or another actor) is a request-level
        // conflict and no item is attempted.
        if (await BulkRecordAsync(context, metadata, request, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        // One key per instrument: the request's key is hashed (it may be 128 characters) and the instrument appended.
        var root = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata.IdempotencyKey)))[..32];
        var results = new List<CustomerInstrumentBulkSettleItemResult>(items.Count);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dbContext.ChangeTracker.Clear();
            var answer = await ChangeStatusCoreAsync(context,
                new CommandMetadata($"settle:{root}:{item.InstrumentId:N}"),
                new CustomerInstrumentStatusChangeRequest(item.InstrumentId, item.ExpectedVersion,
                    CustomerInstrumentTransition.SettleEndorsement, request.OccurredOn, null, request.Note, item.Evidence),
                BulkSettleItemCommand, cancellationToken);
            results.Add(new CustomerInstrumentBulkSettleItemResult(item.InstrumentId, answer.Outcome, answer.Resource,
                answer.IsReplay, answer.OriginalCorrelationId, answer.Issues));
        }

        dbContext.ChangeTracker.Clear();
        var replay = results.All(result => result.IsReplay)
            && results.Select(result => result.OriginalCorrelationId).Distinct(StringComparer.Ordinal).Count() == 1;
        return new CustomerInstrumentBulkSettleResult(CommandOutcome.Succeeded, context.CompanyId, results, replay,
            replay ? results[0].OriginalCorrelationId : context.CorrelationId, []);
    }

    /// <summary>
    /// P2-f1c (item 1): the endorsed instruments that are not settled and whose due date is before the as-of day, oldest
    /// due first, in a bounded window (<see cref="CustomerInstrumentRules.OverdueEndorsementWindow"/>), optionally of one
    /// endorsee supplier account. Read-only under <c>ReadCustomerInstruments</c>, fenced before and after like the list;
    /// every amount only with a fresh <c>ReadCustomerInstrumentAmount</c>.
    /// </summary>
    public async Task<ReadResult<CustomerInstrumentOverdueEndorsementPage>> OverdueEndorsementsAuthorizedAsync(
        FinanceContext context, CustomerInstrumentOverdueEndorsementRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentOverdueEndorsementPage>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentOverdueEndorsementPage>(ReadRefusal(read), null);
        }

        // One endorsee account names both ids; a half-named scope reads nothing.
        if (request.EndorseePartyId is null != request.EndorseeCompanyAccountId is null
            || request.EndorseePartyId == Guid.Empty || request.EndorseeCompanyAccountId == Guid.Empty)
        {
            return new ReadResult<CustomerInstrumentOverdueEndorsementPage>(ReadOutcome.NotFound, null);
        }

        const int endorsed = (int)CustomerInstrumentStatus.Endorsed;
        var asOf = request.AsOf;
        var query = dbContext.CustomerInstruments.AsNoTracking().Where(row => row.Status == endorsed && row.DueOn < asOf);
        if (request.EndorseePartyId is { } partyId && request.EndorseeCompanyAccountId is { } accountId)
        {
            query = query.Where(row => row.EndorseePartyId == partyId && row.EndorseeCompanyAccountId == accountId);
        }

        var rows = await query.OrderBy(row => row.DueOn).ThenBy(row => row.ReceivedAtUtc).ThenBy(row => row.Id)
            .Take(CustomerInstrumentRules.OverdueEndorsementWindow + 1)
            .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentOverdueEndorsementPage>(ReadRefusal(again), null);
        }

        return new ReadResult<CustomerInstrumentOverdueEndorsementPage>(ReadOutcome.Found,
            new CustomerInstrumentOverdueEndorsementPage(context.CompanyId, asOf,
                [.. rows.Take(CustomerInstrumentRules.OverdueEndorsementWindow).Select(row => View(row, Disclosure(amount)))],
                rows.Count > CustomerInstrumentRules.OverdueEndorsementWindow));
    }

    /// <summary>
    /// P2-f1c (item 2): the reverse entry of an endorsed instrument's dishonour, staged in the dishonour's own save: each
    /// active allocation of the endorsement is released (kind Dishonour, the dishonour's date and a fixed reason), its
    /// amount returns to the invoice item's outstanding amount, and the instrument's allocation state is touched once —
    /// created when the endorsement was never allocated — so a concurrent allocation of the same endorsement loses the race
    /// (the state's version, or its key). A dishonour dated before an active allocation is refused.
    /// </summary>
    private async Task<CustomerInstrumentCommandResult?> ReverseEndorsementAllocationsAsync(FinanceContext context,
        FinanceAction action, CustomerInstrumentRow row, DateOnly occurredOn, DateTimeOffset now,
        List<(CustomerInstrumentAllocationRow Allocation, string Before)> reversed, CancellationToken cancellationToken)
    {
        // #1292 review A P1-1: the state row (the race fence) is read and tracked FIRST, before the allocation list. An
        // allocation committed after this read changes the state's version (or inserted its key), so this save loses with
        // concurrent_change instead of leaving that allocation active on a dishonoured instrument.
        var state = await dbContext.CustomerInstrumentAllocationStates
            .SingleOrDefaultAsync(candidate => candidate.InstrumentId == row.Id, cancellationToken);
        var allocations = await dbContext.CustomerInstrumentAllocations
            .Where(allocation => allocation.InstrumentId == row.Id && allocation.Status == FinanceAllocationStatuses.Active)
            .OrderBy(allocation => allocation.CreatedAtUtc).ThenBy(allocation => allocation.Id)
            .ToListAsync(cancellationToken);
        var itemIds = allocations.Select(allocation => allocation.OpenItemId).Distinct().ToList();
        var items = itemIds.Count == 0
            ? []
            : await dbContext.OpenItems.Where(item => itemIds.Contains(item.Id)).ToListAsync(cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        if (allocations.Any(allocation => allocation.EconomicDate > occurredOn))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", CustomerInstrumentRules.DateBeforeAllocation));
        }

        if (state is null)
        {
            if (allocations.Count > 0)
            {
                // The first allocation committed between the state read and the list: it won the race (not recorded).
                return Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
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
            return null;
        }

        foreach (var allocation in allocations)
        {
            var item = items.Single(candidate => candidate.Id == allocation.OpenItemId);
            var before = CustomerInstrumentAllocationService.AuditView(allocation);
            FinanceAllocationMutation mutation;
            try
            {
                mutation = FinanceAllocationPolicy.ReleaseEndorsement(allocation, item, state, null, occurredOn);
            }
            catch (FinanceAllocationPolicyException exception)
            {
                // A stored allocation Finance cannot reverse exactly: nothing is written, the dishonour is refused.
                return Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", exception.Code));
            }

            // P2-f1d: the amounts return to the beneficiary that spent them (item 2) and the allocation's realized exchange
            // difference is reversed in this same save (item 1), as a receipt release does.
            await CustomerInstrumentAllocationService.RestoreBeneficiaryAsync(dbContext, allocation, row.CompanyAccountId,
                item, true, cancellationToken);
            CustomerInstrumentAllocationService.Release(allocation, item, state, mutation,
                CustomerInstrumentAllocationReleaseKind.Dishonour, context.ActorId, now, DishonourReleaseReason, occurredOn,
                null);
            await CustomerInstrumentAllocationService.ReverseExchangeAsync(dbContext, allocation, occurredOn, context.ActorId,
                now, cancellationToken);
            reversed.Add((allocation, before));
        }

        // P2-f1d (item 2): the dishonour re-opened the customer's receivable, so the endorsement's unallocated credit is gone
        // from every account a balance transfer moved it to (the positions are zeroed, never deleted).
        await FinancePartyBalanceAssignment.ClearAsync(dbContext, FinanceBalanceAssignmentKinds.Endorsement, row.Id,
            cancellationToken);
        state.Version = checked(state.Version + 1);
        state.UpdatedBy = context.ActorId;
        state.UpdatedAtUtc = now;
        return null;
    }

    /// <summary>
    /// The bulk request's record: absent → written (a lost insert race reads the winner's); present with the same content
    /// and actor → the request is repeated and every item replays or is measured again; anything else → a conflict.
    /// </summary>
    private async Task<CustomerInstrumentBulkSettleResult?> BulkRecordAsync(FinanceContext context, CommandMetadata metadata,
        CustomerInstrumentBulkSettleRequest request, CancellationToken cancellationToken)
    {
        const FinanceAction action = FinanceAction.ChangeCustomerInstrumentStatus;
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = PayloadHash(BulkSettleCommand, request);
        var record = await dbContext.CustomerInstrumentBulkSettlements.AsNoTracking()
            .SingleOrDefaultAsync(row => row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (record is null)
        {
            if (await FenceAsync(context, action, null, cancellationToken) is { } fenced)
            {
                return BulkRefused(context, fenced.Outcome, [.. fenced.Issues]);
            }

            dbContext.CustomerInstrumentBulkSettlements.Add(new CustomerInstrumentBulkSettlementRow
            {
                CompanyId = context.CompanyId,
                IdempotencyKeyHash = keyHash,
                ActorId = context.ActorId,
                PayloadHash = payloadHash,
                ItemCount = request.Items.Count,
                CorrelationId = context.CorrelationId,
                RecordedAtUtc = timeProvider.GetUtcNow(),
            });
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return null;
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
            {
                dbContext.ChangeTracker.Clear();
                record = await dbContext.CustomerInstrumentBulkSettlements.AsNoTracking()
                    .SingleOrDefaultAsync(row => row.IdempotencyKeyHash == keyHash, cancellationToken);
                if (record is null)
                {
                    throw;
                }
            }
        }

        return record.PayloadHash == payloadHash && string.Equals(record.ActorId, context.ActorId, StringComparison.Ordinal)
            ? null
            : BulkRefused(context, CommandOutcome.IdempotencyConflict);
    }

    private static CustomerInstrumentBulkSettleResult BulkRefused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new CustomerInstrumentBulkSettleResult(outcome, context.CompanyId, [], false, context.CorrelationId, issues);

    public async Task<ReadResult<CustomerInstrumentPage>> ListAuthorizedAsync(FinanceContext context, string? cursor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadRefusal(read), null);
        }

        var query = dbContext.CustomerInstruments.AsNoTracking();
        if (cursor is not null)
        {
            if (DraftListCursor.Decode(cursor, context.CompanyId, DraftListCursor.InstrumentOrdering) is not { } after)
            {
                return new ReadResult<CustomerInstrumentPage>(ReadOutcome.NotFound, null);
            }

            var afterReceivedAtUtc = after.CreatedAtUtc;
            var afterId = after.Id;
            query = query.Where(row => row.ReceivedAtUtc < afterReceivedAtUtc
                || (row.ReceivedAtUtc == afterReceivedAtUtc && row.Id.CompareTo(afterId) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.ReceivedAtUtc).ThenByDescending(row => row.Id)
            .Take(ListPageSize + 1)
            .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentPage>(ReadRefusal(again), null);
        }

        var page = rows.Take(ListPageSize).ToList();
        var next = rows.Count > ListPageSize
            ? DraftListCursor.Encode(context.CompanyId, page[^1].ReceivedAtUtc, page[^1].Id, DraftListCursor.InstrumentOrdering)
            : null;
        return new ReadResult<CustomerInstrumentPage>(ReadOutcome.Found, new CustomerInstrumentPage(context.CompanyId,
            [.. page.Select(row => View(row, Disclosure(amount)))], next));
    }

    public async Task<ReadResult<CustomerInstrumentDetail>> DetailAuthorizedAsync(FinanceContext context,
        Guid instrumentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentDetail>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, instrumentId,
            cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentDetail>(ReadRefusal(read), null);
        }

        var row = await dbContext.CustomerInstruments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == instrumentId, cancellationToken);
        var movements = row is null
            ? new List<CustomerInstrumentMovementRow>()
            : await dbContext.CustomerInstrumentMovements.AsNoTracking()
                .Where(movement => movement.InstrumentId == row.Id)
                .OrderBy(movement => movement.Version)
                .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, instrumentId,
            cancellationToken);
        // What this actor may do NEXT: the state's steps, each only with its own fresh grant (never a guess).
        var mayChange = await permissions.CheckAsync(context, FinanceAction.ChangeCustomerInstrumentStatus, instrumentId,
            cancellationToken) == PermissionDecision.Allowed;
        var mayCollect = await permissions.CheckAsync(context, FinanceAction.CollectCustomerInstrument, instrumentId,
            cancellationToken) == PermissionDecision.Allowed;
        var mayEndorse = await permissions.CheckAsync(context, FinanceAction.EndorseCustomerInstrument, instrumentId,
            cancellationToken) == PermissionDecision.Allowed;
        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, instrumentId,
            cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentDetail>(ReadRefusal(again), null);
        }

        if (row is null)
        {
            return new ReadResult<CustomerInstrumentDetail>(ReadOutcome.NotFound, null);
        }

        var actions = CustomerInstrumentRules.StateActions((CustomerInstrumentKind)row.Kind,
                (CustomerInstrumentStatus)row.Status)
            .Where(candidate => candidate switch
            {
                CustomerInstrumentAction.Collect => mayCollect,
                CustomerInstrumentAction.Endorse => mayEndorse,
                _ => mayChange,
            })
            .ToList();
        return new ReadResult<CustomerInstrumentDetail>(ReadOutcome.Found, new CustomerInstrumentDetail(
            View(row, Disclosure(amount)),
            [.. movements.Select(MovementView)],
            actions));
    }

    /// <summary>
    /// DEC-FIN-016 risk tracking (user decision 2026-09-27): the customer's debt closes at collection, and the
    /// instruments' risk is tracked separately — per customer account and currency (and their total), the count and
    /// face amount by risk state, and the open exposure. Read-only under <c>ReadCustomerInstruments</c>, fenced before
    /// and after the read like the list; every amount only with a fresh <c>ReadCustomerInstrumentAmount</c>. Facts
    /// only: no limit or warning (OPEN-010).
    /// <para>
    /// POINT IN TIME (K3 5332370492 P2-1): the picture is the one ON <see cref="CustomerInstrumentRiskRequest.AsOf"/>.
    /// Only instruments received on or before that day count, and each one's state is the status of its LAST movement
    /// whose business date is on or before that day (every movement carries one: the receipt date, the status change's
    /// <c>occurredOn</c>, the collection date; movement dates never decrease along the versions). A step recorded
    /// later but dated earlier counts from its business date; the recording instant is not used.
    /// </para>
    /// <para>
    /// Amounts are formatted at the currency's scale (P3-1): the approved Settings money profile of the currency on
    /// that day; when Settings cannot answer for the day, the widest scale of the stored face values of that currency.
    /// </para>
    /// </summary>
    public async Task<ReadResult<CustomerInstrumentRiskView>> RiskAuthorizedAsync(FinanceContext context,
        CustomerInstrumentRiskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<CustomerInstrumentRiskView>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentRiskView>(ReadRefusal(read), null);
        }

        // One customer account names both ids; a half-named scope reads nothing.
        if (request.PartyId is null != request.CompanyAccountId is null
            || request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty)
        {
            return new ReadResult<CustomerInstrumentRiskView>(ReadOutcome.NotFound, null);
        }

        var asOf = request.AsOf;
        var instruments = dbContext.CustomerInstruments.AsNoTracking().Where(row => row.ReceivedOn <= asOf);
        if (request.PartyId is { } partyId && request.CompanyAccountId is { } accountId)
        {
            instruments = instruments.Where(row => row.PartyId == partyId && row.CompanyAccountId == accountId);
        }

        // Each instrument's last movement on or before the day (no later movement of it dated on or before the day).
        var movements = dbContext.CustomerInstrumentMovements.AsNoTracking();
        var latest = movements.Where(movement => movement.OccurredOn <= asOf
            && !movements.Any(later => later.InstrumentId == movement.InstrumentId && later.OccurredOn <= asOf
                && later.Version > movement.Version));
        var rows = await (
                from instrument in instruments
                join movement in latest on instrument.Id equals movement.InstrumentId
                // P2-f2: an opening reversal never existed for the risk. P2-e3 (#1325 review B P3): a settled dishonoured
                // instrument is a closed record whose money the paying cheques / receipts already show — left out the same way.
                where movement.ToStatus != (int)CustomerInstrumentStatus.OpeningReversed
                    && movement.ToStatus != (int)CustomerInstrumentStatus.DishonouredSettled
                select new
                {
                    instrument.Id, instrument.OpeningStatus,
                    Fact = new CustomerInstrumentRiskFact(instrument.PartyId, instrument.CompanyAccountId,
                        instrument.CurrencyId, movement.ToStatus, instrument.DueOn, instrument.AmountText),
                })
            .ToListAsync(cancellationToken);
        // P2-e3 (SINAN-CEVAP 7655514554 item 1, reviews A/B v2): a linked opening bounced / protested instrument shows what was
        // not yet collected on its KarsiliksizEvrak item on the view's day (each collection by its economic date) — today the
        // same figure as the Sales risk and the credit panel. P2-e3c (7696971544 item 1): the same for a bounced / protested
        // instrument whose receivable the opening closed, by its re-opened receivable item. SINAN-CEVAP 7699654748 (and #1365
        // review B P2-2): a live dishonoured instrument (no item link) is capped by the open receivable exactly like the Sales
        // risk (the one rule, FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync) when the view's day is the company
        // business day TODAY or later — the receivables it caps by are today's. On an earlier day it keeps its whole face value
        // (the open receivable of that day is not reconstructed) and the view flags it (UncappedDishonoured); so does a view
        // whose business day cannot be read (no guess). SINAN-CEVAP 7711195449: a linked one shown with its dated remaining
        // (not the pool's share) raises the same flag.
        var linked = rows.Where(row => FinanceDishonouredInstrumentLink.IsLinkable(row.OpeningStatus, row.Fact.Status))
            .Select(row => row.Id).ToList();
        if (await FinanceDishonouredInstrumentLink.CollectedAsOfAsync(dbContext, linked, asOf, cancellationToken) is not { } collected)
        {
            return new ReadResult<CustomerInstrumentRiskView>(ReadOutcome.Unavailable, null);
        }

        static bool Live(int? openingStatus, int status) => openingStatus is null
            && status is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested;
        var capToday = FinancePartyCollateralService.ReadDate(timeProvider) is { } today && asOf >= today;
        var capped = new Dictionary<Guid, FinanceExactDecimalText>();
        // SINAN-CEVAP 7708109041: today the linked dishonoured instruments share the one pool too (the same rule as the Sales
        // risk), so both kinds take the shared rule's amount; on an earlier day the linked ones keep their dated remaining.
        bool Pooled(Guid id, int? openingStatus, int status) => Live(openingStatus, status)
            || (collected.ContainsKey(id) && FinanceDishonouredInstrumentLink.IsLinkable(openingStatus, status));
        if (capToday)
        {
            foreach (var account in rows.Where(row => Pooled(row.Id, row.OpeningStatus, row.Fact.Status))
                         .Select(row => (row.Fact.PartyId, row.Fact.CompanyAccountId)).Distinct())
            {
                if (await FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync(dbContext, context.CompanyId, account.PartyId,
                        account.CompanyAccountId, cancellationToken) is not { } counted)
                {
                    return new ReadResult<CustomerInstrumentRiskView>(ReadOutcome.Unavailable, null);
                }

                foreach (var instrument in counted) capped[instrument.Id] = instrument.Amount;
            }
        }

        var facts = new List<CustomerInstrumentRiskFact>(rows.Count);
        var uncapped = false;
        foreach (var row in rows)
        {
            if (Pooled(row.Id, row.OpeningStatus, row.Fact.Status) && capped.TryGetValue(row.Id, out var cap))
            {
                // Capped to zero: no part of it is in the risk (a counted bucket never holds a zero amount).
                if (!cap.IsZero) facts.Add(row.Fact with { AmountText = cap.Text });
                continue;
            }

            // SINAN-CEVAP 7711195449 (extends 7699654748 item 1): every dishonoured instrument the shared pool would cap (a live
            // unlinked one, and a linked KarsiliksizEvrak / re-opened one) that this view shows without it — on an earlier day,
            // or when the business day cannot be read — raises the note. Only the text changes, never a figure.
            var pooledNotCapped = Pooled(row.Id, row.OpeningStatus, row.Fact.Status);
            if (collected.TryGetValue(row.Id, out var part))
            {
                if (!FinanceDishonouredInstrumentLink.TryRemaining(row.Fact.AmountText, part, out var remaining))
                {
                    return new ReadResult<CustomerInstrumentRiskView>(ReadOutcome.Unavailable, null);
                }

                // Fully collected by the view's day: left out like a settled one (its settlement step is recorded on the day
                // the last collection was saved, which may be later than that collection's economic date).
                if (!remaining.IsZero)
                {
                    facts.Add(row.Fact with { AmountText = remaining.Text });
                    uncapped |= pooledNotCapped;
                }
            }
            else
            {
                facts.Add(row.Fact);
                uncapped |= pooledNotCapped;
            }
        }
        // Settings is an owner read; the fresh re-check below comes after it, before anything is answered.
        var scales = await ScalesAsync(context, facts, asOf, cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<CustomerInstrumentRiskView>(ReadRefusal(again), null);
        }

        var (customers, totals) = CustomerInstrumentRiskPolicy.Build(facts, asOf, Disclosure(amount), scales);
        return new ReadResult<CustomerInstrumentRiskView>(ReadOutcome.Found, new CustomerInstrumentRiskView(
            context.CompanyId, request.AsOf, request.PartyId, request.CompanyAccountId, customers, totals, uncapped));
    }

    /// <summary>
    /// The display scale of each currency in the answer: its approved Settings profile's scale on the day (the same
    /// operation the face values were judged by). Formatting only — never a refusal: if Settings cannot answer for the
    /// day, the widest scale of the stored face values of that currency is used (a stored value never exceeded it).
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, int>> ScalesAsync(FinanceContext context,
        IReadOnlyList<CustomerInstrumentRiskFact> facts, DateOnly asOf, CancellationToken cancellationToken)
    {
        var scales = new Dictionary<Guid, int>();
        foreach (var currencyId in facts.Select(fact => fact.CurrencyId).Distinct())
        {
            var stored = facts.Where(fact => fact.CurrencyId == currencyId)
                .Select(fact => FinanceExactDecimalText.TryParsePositive(fact.AmountText, out var value) ? value.Scale : 0)
                .Max();
            int? profileScale = null;
            if (!string.IsNullOrWhiteSpace(binding.MoneyOperation))
            {
                try
                {
                    var profile = await settings.GetMoneyProfileAsync(currencyId, binding.MoneyOperation, asOf,
                        cancellationToken);
                    if (profile is { IsActive: true } && profile.CompanyId == context.CompanyId
                        && profile.CurrencyId == currencyId && profile.Scale >= 0)
                    {
                        profileScale = profile.Scale;
                    }
                }
                catch (SettingsPrerequisiteException)
                {
                    // Not answerable for this day (e.g. before the profile's effective date): the stored scale.
                }
            }

            scales[currencyId] = Math.Max(profileScale ?? stored, stored);
        }

        return scales;
    }

    /// <summary>The canonical content of a command: its name and the exact contract JSON of the request.</summary>
    internal static string PayloadHash<T>(string commandName, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            commandName + "\n" + JsonSerializer.Serialize(request, Json)))).ToLowerInvariant();

    internal static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);

    /// <summary>Context, the action's first fence, and the key and context lengths — before anything is read.</summary>
    private async Task<CustomerInstrumentCommandResult?> StartAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, Guid? instrumentId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } denied)
        {
            return denied;
        }

        var key = metadata.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key) || !string.Equals(key, key.Trim(), StringComparison.Ordinal)
            || key.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        }

        return context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength
            ? Refused(context, CommandOutcome.ValidationFailed, Issue("context", "finance_value_does_not_fit"))
            : null;
    }

    /// <summary>
    /// Pasif cari çekirdeği: the money a passive customer account is measured for (<see cref="FinancePassivePartyGate"/>,
    /// incoming); <paramref name="ExceptInstrumentId"/> is the instrument itself, never counted against its own amount.
    /// </summary>
    private sealed record PassiveIncoming(string AmountText, Guid CurrencyId, Guid? ExceptInstrumentId)
    {
        /// <summary>
        /// ALS-D99 (3): an instrument taken before the customer went passive is not measured again — its collection and the
        /// customer side of its endorsement go on whatever the customer's open items now show.
        /// </summary>
        public static readonly PassiveIncoming EarlierInstrument = new(string.Empty, Guid.Empty, null);
    }

    private async Task<(CustomerInstrumentCommandResult? Refusal, PartyAccountEligibility? Party)> PartyAsync(
        FinanceContext context, FinanceAction action, Guid? instrumentId, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken, PassiveIncoming? passive = null)
    {
        var read = await parties.GetAuthorizedAsync(context, partyId, companyAccountId, cancellationToken);
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
        {
            return (fenced, null);
        }

        return read.Outcome switch
        {
            ReadOutcome.Denied => (Refused(context, CommandOutcome.Denied), null),
            ReadOutcome.NotFound => (Refused(context, CommandOutcome.ValidationFailed,
                Issue("companyAccountId", "party_account_ineligible")), null),
            ReadOutcome.Found when read.Resource is { } party =>
                party.CompanyId == context.CompanyId && party.PartyId == partyId
                && party.CompanyAccountId == companyAccountId && !FinancePassivePartyGate.IsPassive(party.IsActive, party.IsPartyActive)
                    ? (null, party)
                    : passive is not null && party.CompanyId == context.CompanyId && party.PartyId == partyId
                        && party.CompanyAccountId == companyAccountId
                        ? await PassiveCustomerAsync(context, action, instrumentId, party, passive, cancellationToken)
                        : (Refused(context, CommandOutcome.ValidationFailed,
                            Issue("companyAccountId", "party_account_ineligible")), null),
            _ => (Refused(context, CommandOutcome.Unavailable, Issue("companyAccountId", "party_account_unavailable")), null),
        };
    }

    /// <summary>
    /// True when a relational store has no transaction open and the customer account (or the endorsee supplier account)
    /// is passive, so the command must run in its own transaction for the passive gate's lock to mean anything. A read
    /// that does not answer Found says false: the command itself reads the account again and refuses as it always did.
    /// Nothing read here is returned to the caller.
    /// </summary>
    private async Task<bool> PassiveTransactionNeededAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
        Guid? endorseePartyId, Guid? endorseeCompanyAccountId, CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null) return false;
        if (partyId == Guid.Empty || companyAccountId == Guid.Empty) return false;
        try
        {
            var customer = await parties.GetAuthorizedAsync(context, partyId, companyAccountId, cancellationToken);
            if (customer is { Outcome: ReadOutcome.Found, Resource: { } read }
                && FinancePassivePartyGate.IsPassive(read.IsActive, read.IsPartyActive)) return true;
            if (endorseePartyId is not { } supplierId || endorseeCompanyAccountId is not { } supplierAccountId
                || supplierId == Guid.Empty || supplierAccountId == Guid.Empty || supplierParties is null)
                return false;
            var supplier = await supplierParties.GetAuthorizedAsync(context, supplierId, supplierAccountId,
                cancellationToken);
            return supplier is { Outcome: ReadOutcome.Found, Resource: { } found }
                && FinancePassivePartyGate.IsPassive(found.IsActive, found.IsPartyActive);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>The command inside a SERIALIZABLE treasury transaction (as a collection), committed only on success.</summary>
    private Task<CustomerInstrumentCommandResult> PassiveTransactionAsync(FinanceContext context, FinanceAction action,
        Guid? instrumentId, Func<Task<bool>> lockFirst, Func<Task<CustomerInstrumentCommandResult>> command,
        CancellationToken cancellationToken) =>
        FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                // The account locks are the transaction's first step, before the command reads any range.
                if (!await lockFirst())
                    return Refused(context, CommandOutcome.Unavailable, Issue("money.amount", FinancePassivePartyGate.UnavailableCode));
                var result = await command();
                return result.Outcome == CommandOutcome.Succeeded
                    ? await FenceAsync(context, action, instrumentId, cancellationToken) ?? result
                    : result;
            },
            async () => await FenceAsync(context, action, instrumentId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable,
                    Issue("money.amount", FinancePassivePartyGate.UnavailableCode)),
            auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);

    /// <summary>
    /// Pasif cari çekirdeği: a passive customer account takes a NEW instrument only within what it still owes on open
    /// receivable items (<see cref="FinancePassivePartyGate"/>, incoming); an instrument it gave before going passive
    /// (<see cref="PassiveIncoming.EarlierInstrument"/>: collection, endorsement) is not measured. Fits: the account is handed
    /// on as eligible; otherwise the gate's refusal.
    /// </summary>
    private async Task<(CustomerInstrumentCommandResult? Refusal, PartyAccountEligibility? Party)> PassiveCustomerAsync(
        FinanceContext context, FinanceAction action, Guid? instrumentId, PartyAccountEligibility party,
        PassiveIncoming passive, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(passive, PassiveIncoming.EarlierInstrument)) return (null, party with { IsActive = true, IsPartyActive = true });
        // Soru 9: a new instrument from a passive account is always taken; the part past what it owes is a warning on the
        // successful answer (read by the command that saves the instrument), never a refusal.
        passiveWarning = await FinancePassivePartyGate.IncomingWarningAsync(dbContext, context.CompanyId, party.PartyId,
            party.CompanyAccountId, passive.CurrencyId, passive.AmountText, "money.amount", passive.ExceptInstrumentId,
            cancellationToken);
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced) return (fenced, null);
        return (null, party with { IsActive = true, IsPartyActive = true });
    }

    /// <summary>The Finance bank account for a deposit or a collection: approved, usable and in the instrument's currency.</summary>
    private async Task<(CustomerInstrumentCommandResult? Refusal, BankAccountView? Bank)> BankAsync(
        FinanceContext context, FinanceAction action, CustomerInstrumentRow row, Guid treasuryAccountId,
        CancellationToken cancellationToken)
    {
        var read = await banks.GetAuthorizedAsync(context, treasuryAccountId, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } fenced)
        {
            return (fenced, null);
        }

        return read.Outcome switch
        {
            ReadOutcome.Denied => (Refused(context, CommandOutcome.Denied), null),
            ReadOutcome.NotFound => (Refused(context, CommandOutcome.ValidationFailed,
                Issue("treasuryAccountId", "bank_account_ineligible")), null),
            ReadOutcome.Found when read.Resource is { } bank =>
                bank.Id == treasuryAccountId && bank.CompanyId == context.CompanyId && bank.CurrencyId == row.CurrencyId
                && bank.IsActive && bank.IsUsableForReceipt
                    ? (null, bank)
                    : (Refused(context, CommandOutcome.ValidationFailed,
                        Issue("treasuryAccountId", "bank_account_ineligible")), null),
            _ => (Refused(context, CommandOutcome.Unavailable, Issue("treasuryAccountId", "bank_account_unavailable")), null),
        };
    }

    /// <summary>Settings' approved money profile for the currency on the date; its owner's codes kept as they are.</summary>
    private async Task<(CustomerInstrumentCommandResult? Refusal, MoneyProfileV1? Profile)> ProfileAsync(
        FinanceContext context, FinanceAction action, Guid? instrumentId, Guid currencyId, string operation,
        DateOnly effectiveOn, CancellationToken cancellationToken)
    {
        MoneyProfileV1? profile;
        try
        {
            profile = await settings.GetMoneyProfileAsync(currencyId, operation, effectiveOn, cancellationToken);
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
            {
                return (fenced, null);
            }

            return (exception.Code switch
            {
                "settings_access_denied" => Refused(context, CommandOutcome.Denied),
                // The currency has no approved profile: an answer about the request, not an outage.
                SettingsPrerequisiteCodesV1.MoneyProfileNotFound =>
                    Refused(context, CommandOutcome.ValidationFailed, Issue("money.currencyId", exception.Code)),
                _ => Refused(context, CommandOutcome.Unavailable, Issue("profile", exception.Code)),
            }, null);
        }

        return await FenceAsync(context, action, instrumentId, cancellationToken) is { } after
            ? (after, null)
            : (null, profile);
    }

    /// <summary>
    /// P2-f1a: the endorsee is an active company account of an active party that carries the Supplier role (the V2
    /// port's roles, as for a given instrument's payee); anything else is refused before any write.
    /// </summary>
    private async Task<CustomerInstrumentCommandResult?> SupplierAsync(FinanceContext context, FinanceAction action,
        Guid instrumentId, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken, MoneyText money)
    {
        ReadResult<PartyAccountEligibilityV2> read;
        try
        {
            read = await supplierParties!.GetAuthorizedAsync(context, partyId, companyAccountId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            read = new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Unavailable, null);
        }

        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return read.Outcome switch
        {
            ReadOutcome.Denied => Refused(context, CommandOutcome.Denied),
            ReadOutcome.NotFound => Refused(context, CommandOutcome.ValidationFailed,
                Issue("endorseeCompanyAccountId", "party_account_ineligible")),
            ReadOutcome.Found when read.Resource is { } party =>
                party.CompanyId != context.CompanyId || party.PartyId != partyId
                || party.CompanyAccountId != companyAccountId
                    ? Refused(context, CommandOutcome.ValidationFailed,
                        Issue("endorseeCompanyAccountId", "party_account_ineligible"))
                    : !party.IsSupplier
                        ? Refused(context, CommandOutcome.ValidationFailed,
                            Issue("endorseeCompanyAccountId", CustomerInstrumentRules.EndorseeNotSupplier))
                        : FinancePassivePartyGate.IsPassive(party.IsActive, party.IsPartyActive)
                            ? await PassiveEndorseeAsync(context, action, instrumentId, party, money, cancellationToken)
                            : null,
            _ => Refused(context, CommandOutcome.Unavailable,
                Issue("endorseeCompanyAccountId", "party_account_unavailable")),
        };
    }

    /// <summary>
    /// Pasif cari çekirdeği: a passive supplier account receives an endorsed instrument only within what the company owes
    /// it (<see cref="FinancePassivePartyGate"/>, outgoing).
    /// </summary>
    private async Task<CustomerInstrumentCommandResult?> PassiveEndorseeAsync(FinanceContext context, FinanceAction action,
        Guid instrumentId, PartyAccountEligibilityV2 party, MoneyText money, CancellationToken cancellationToken)
    {
        var refusal = await FinancePassivePartyGate.RefusalAsync(dbContext, context.CompanyId, party.PartyId,
            party.CompanyAccountId, money.CurrencyId, money.Amount, FinancePassivePartyGate.Direction.Outgoing,
            "money.amount", null, cancellationToken);
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced) return fenced;
        return refusal is { } found ? Refused(context, found.Outcome, found.Issue) : null;
    }

    /// <summary>Ö5 / K1: an OPEN period for a party fact's business date, decided by the host's rule, before any write.</summary>
    private async Task<CustomerInstrumentCommandResult?> PeriodAsync(FinanceContext context, FinanceAction action,
        Guid instrumentId, DateOnly occurredOn, string field, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var period = await periodRule.CheckAsync(context, occurredOn, null, now, cancellationToken);
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return period.Outcome switch
        {
            RecordPeriodOutcome.Open => null,
            RecordPeriodOutcome.NotOpen => Refused(context, CommandOutcome.ValidationFailed,
                Issue(field, period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode)),
            _ => Refused(context, CommandOutcome.ValidationFailed,
                Issue("period", period.Code ?? RecordPeriodAnswer.RuleUnavailableCode)),
        };
    }

    private async Task<CustomerInstrumentCommandResult?> PriorAsync(FinanceContext context, string commandName,
        FinanceAction action, string keyHash, string payloadHash, CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (prior is null)
        {
            return null;
        }

        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<CustomerInstrumentCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı komut sonucu okunamadı.");
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadCustomerInstrumentAmount,
            prior.CustomerInstrumentId, cancellationToken);
        if (await FenceAsync(context, action, prior.CustomerInstrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return Disclose(stored with { IsReplay = true }, amount);
    }

    private async Task<CustomerInstrumentCommandResult?> SaveAsync(FinanceContext context, string commandName,
        FinanceAction action, string keyHash, string payloadHash, CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(dbContext)) throw;
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, commandName, action, keyHash, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
    }

    private async Task<CustomerInstrumentCommandResult> TerminalAsync(FinanceContext context, string commandName,
        FinanceAction action, string keyHash, string payloadHash, Guid? instrumentId, CustomerInstrumentCommandResult refusal,
        CancellationToken cancellationToken)
    {
        AddCommand(context, commandName, keyHash, payloadHash, instrumentId, refusal, timeProvider.GetUtcNow());
        return await SaveAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) ?? refusal;
    }

    private void AddCommand(FinanceContext context, string commandName, string keyHash, string payloadHash,
        Guid? instrumentId, CustomerInstrumentCommandResult result, DateTimeOffset now) =>
        dbContext.Commands.Add(new FinanceCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            CustomerInstrumentId = instrumentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private async Task<CustomerInstrumentCommandResult?> FenceAsync(FinanceContext context, FinanceAction action,
        Guid? instrumentId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        var decision = await permissions.CheckAsync(context, action, instrumentId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, Issue("permission", "finance_permission_mapping_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    /// <summary>The open item source kind written for a re-opened opening receivable (its receipt's kind).</summary>
    internal const string ReopenedReceivableReceiptKind = "finance.customer-instrument.opening-reopen.v1";

    private const string ReopenedReceivableSourceVersion = "v1";

    /// <summary>
    /// P2-f2 (SINAN-CEVAP 7591553851 item 2): the step re-opens a receivable the opening closed — the instrument closed it
    /// before the opening (in the portfolio, at the bank or endorsed) and now goes from the portfolio or the bank to bounced,
    /// protested or returned, or from endorsed to bounced or protested. The same steps the party ledger reads as the
    /// re-opening row (<see cref="PartyLedgerService"/>), so the open item and that row come together, once.
    /// </summary>
    internal static bool ReopensOpeningReceivable(int? openingStatus, CustomerInstrumentStatus from, CustomerInstrumentStatus to) =>
        CustomerInstrumentOpening.ClosedReceivable(openingStatus)
        && (from is CustomerInstrumentStatus.InPortfolio or CustomerInstrumentStatus.AtBankForCollection
            ? to is CustomerInstrumentStatus.Bounced or CustomerInstrumentStatus.Protested or CustomerInstrumentStatus.ReturnedToCustomer
            : CustomerInstrumentRules.IsEndorsedDishonour(from, to));

    /// <summary>
    /// P2-f2: the re-opened receivable as ONE open item, in the status change's own save: initial and outstanding amount the
    /// face value, economic date and due date both the step's (dishonour / return) date — SINAN-CEVAP 7652346901: it ages
    /// from the day the cheque came back. A normal dishonoured cheque writes no open item (its customer invoice simply stays
    /// open with its own due date), so there is no other new-item due-date rule to follow. A foreign-currency item keeps the
    /// opening line's rate and ERP TL value (YOL-D103/D105). Its receipt and id
    /// derive from the movement, so the step writes it once. The party ledger does not read it (the movement's row is the
    /// ledger fact); collections settle it, aging and the sales risk read it.
    /// </summary>
    private async Task<FinanceOpenItemRow> AddReopenedOpeningReceivableAsync(FinanceContext context, CustomerInstrumentRow row,
        CustomerInstrumentMovementRow movement, DateOnly occurredOn, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var line = await dbContext.InstrumentOpeningBatchLines.AsNoTracking()
            .Where(candidate => candidate.InstrumentId == row.Id)
            .Select(candidate => new { candidate.ExchangeRateText, candidate.FunctionalAmountText })
            .SingleOrDefaultAsync(cancellationToken);
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"goymenerp.opening-instrument-reopen.v1|{row.Id:N}|{movement.Id:N}|{row.CurrencyId:N}|{row.AmountText}|{occurredOn:yyyy-MM-dd}"))));
        var receipt = new FinanceOpenItemSourceBatchRow
        {
            Id = FinanceInstrumentOpeningBatchService.Derive(movement.Id, "reopen-receipt", 1), CompanyId = context.CompanyId,
            SourceKind = ReopenedReceivableReceiptKind, SourceVersion = ReopenedReceivableSourceVersion, SourceChecksum = checksum,
            IdempotencyKeyHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"goymenerp.opening-instrument-reopen.v1|receipt|{movement.Id:N}"))),
            PayloadHash = checksum, ActorId = context.ActorId,
            ResultJson = JsonSerializer.Serialize(new
            {
                rule = "SINAN-CEVAP 7591553851 item 2", instrumentId = row.Id, movementId = movement.Id,
                fromStatus = movement.FromStatus, toStatus = movement.ToStatus, openingStatus = row.OpeningStatus,
            }),
            CorrelationId = context.CorrelationId.Trim(), CausationId = context.CausationId, AdmittedAtUtc = now,
        };
        dbContext.OpenItemSourceBatches.Add(receipt);
        var item = new FinanceOpenItemRow
        {
            Id = FinanceInstrumentOpeningBatchService.Derive(movement.Id, "reopen-open-item", 1), CompanyId = context.CompanyId,
            SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable,
            Direction = FinanceOpenItemDirectionCodes.Receivable,
            SourceId = row.Id, SourceLineId = movement.Id, SourceVersion = ReopenedReceivableSourceVersion,
            SourceBatchId = receipt.Id, SourceBatchVersion = ReopenedReceivableSourceVersion, SourceBatchChecksum = checksum,
            PartyId = row.PartyId, CompanyAccountId = row.CompanyAccountId, CurrencyId = row.CurrencyId,
            OriginalAmountText = row.AmountText, OutstandingAmountText = row.AmountText,
            ExchangeRateText = line?.ExchangeRateText, FunctionalAmountText = line?.FunctionalAmountText,
            EconomicDate = occurredOn, DueOn = occurredOn, Status = FinanceOpenItemStatuses.Open, Version = 1,
            CreatedBy = context.ActorId, CreatedAtUtc = now, UpdatedBy = context.ActorId, UpdatedAtUtc = now,
        };
        dbContext.OpenItems.Add(item);
        return item;
    }

    /// <summary>AG-078: every step is written with its party movement event, in the same save.</summary>
    private void AddMovement(FinanceContext context, CustomerInstrumentRow row, CustomerInstrumentMovementRow movement)
    {
        dbContext.CustomerInstrumentMovements.Add(movement);
        FinancePartyMovementOutboxV1.CustomerInstrumentMoved(dbContext, context, row, movement);
    }

    private static CustomerInstrumentMovementRow Movement(FinanceContext context, CustomerInstrumentRow row,
        CustomerInstrumentStatus? from, DateOnly occurredOn, Guid? treasuryAccountId, Guid? collectionSourceId,
        string? note, DateTimeOffset now, Guid? endorseePartyId = null, Guid? endorseeCompanyAccountId = null) =>
        new CustomerInstrumentMovementRow
    {
        Id = Guid.NewGuid(),
        CompanyId = context.CompanyId,
        InstrumentId = row.Id,
        Version = row.Version,
        FromStatus = from is null ? null : (int)from,
        ToStatus = row.Status,
        OccurredOn = occurredOn,
        TreasuryAccountId = treasuryAccountId,
        CollectionSourceId = collectionSourceId,
        EndorseePartyId = endorseePartyId,
        EndorseeCompanyAccountId = endorseeCompanyAccountId,
        Note = note,
        RecordedBy = context.ActorId,
        RecordedAtUtc = now,
        CorrelationId = context.CorrelationId,
    };

    private static string CollectionDescription(CustomerInstrumentRow row) =>
        (row.Kind == (int)CustomerInstrumentKind.Cheque ? "Müşteri çeki tahsili · " : "Müşteri senedi tahsili · ")
        + row.SerialNumber;

    private static CustomerInstrumentView View(CustomerInstrumentRow row, AmountDisclosure disclosure) => new CustomerInstrumentView(
        row.Id, row.CompanyId, VersionText(row.Version), (CustomerInstrumentKind)row.Kind,
        (CustomerInstrumentStatus)row.Status, row.PartyId, row.CompanyAccountId, row.SerialNumber, row.Drawer,
        row.BankName, row.BranchName, row.DueOn, row.ReceivedOn, row.CurrencyId,
        disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible, new MoneyText(row.AmountText, row.CurrencyId))
            : new AmountView(disclosure, null),
        row.Description, row.TreasuryAccountId, row.StatusChangedOn, row.CollectionSourceId, row.ReceivedBy,
        row.ReceivedAtUtc, row.EndorseePartyId, row.EndorseeCompanyAccountId);

    private static CustomerInstrumentMovementView MovementView(CustomerInstrumentMovementRow row) => new CustomerInstrumentMovementView(
        VersionText(row.Version), row.FromStatus is { } from ? (CustomerInstrumentStatus)from : null,
        (CustomerInstrumentStatus)row.ToStatus, row.OccurredOn, row.TreasuryAccountId, row.CollectionSourceId, row.Note,
        row.RecordedBy, row.RecordedAtUtc,
        row.EvidenceKind is { } evidenceKind && row.EvidenceReference is { } reference && row.EvidenceDocumentOn is { } documentOn
            ? new CustomerInstrumentSettlementEvidence((CustomerInstrumentSettlementEvidenceKind)evidenceKind, reference,
                documentOn, row.EvidenceDescription)
            : null);

    private CustomerInstrumentCommandResult Succeeded(FinanceContext context, CustomerInstrumentRow row) =>
        new CustomerInstrumentCommandResult(CommandOutcome.Succeeded, View(row, AmountDisclosure.Visible), IsReplay: false,
            context.CorrelationId, passiveWarning is { } warning ? [warning] : []);

    /// <summary>
    /// Soru 9: the passive-account warning of THIS command (one service instance per request scope), set by the passive
    /// check of a new instrument and carried by its successful answer; null on every other command.
    /// </summary>
    private ValidationIssue? passiveWarning;

    /// <summary>A FRESH amount decision on a result (#497 P2-1): no amount of the resource survives without the grant.</summary>
    private static CustomerInstrumentCommandResult Disclose(CustomerInstrumentCommandResult result, PermissionDecision amount)
    {
        if (result.Resource is not { } resource || amount == PermissionDecision.Allowed)
        {
            return result;
        }

        return result with { Resource = resource with { Amount = new AmountView(Disclosure(amount), null) } };
    }

    private static AmountDisclosure Disclosure(PermissionDecision decision) => decision switch
    {
        PermissionDecision.Allowed => AmountDisclosure.Visible,
        PermissionDecision.Denied => AmountDisclosure.Redacted,
        _ => AmountDisclosure.Unavailable,
    };

    private static ReadOutcome ReadRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied;

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, string entityType,
        Guid entityId, string eventType, string operation, long? versionBefore, long? versionAfter, string before,
        string after, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId,
            eventType,
            entityType,
            entityId.ToString("D"),
            operation,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            context.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            after,
            reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));

    /// <summary>The instrument's identities, dates and status; the face value is never copied into audit JSON.</summary>
    private static string InstrumentAudit(CustomerInstrumentRow row) => JsonSerializer.Serialize(new
    {
        row.Id,
        version = VersionText(row.Version),
        kind = ((CustomerInstrumentKind)row.Kind).ToString(),
        status = ((CustomerInstrumentStatus)row.Status).ToString(),
        row.PartyId,
        row.CompanyAccountId,
        row.SerialNumber,
        row.BankName,
        row.DueOn,
        row.ReceivedOn,
        row.CurrencyId,
        row.TreasuryAccountId,
        row.StatusChangedOn,
        row.CollectionSourceId,
        row.EndorseePartyId,
        row.EndorseeCompanyAccountId,
    }, AuditJson);

    /// <summary>The collection's receipt source, named with the instrument it came from; no amount.</summary>
    private static string CollectionSourceAudit(ReceiptDraftRow source, CustomerInstrumentRow instrument) =>
        JsonSerializer.Serialize(new
        {
            source.Id,
        documentNumber = FinanceDocumentNumbering.View(source),
            version = VersionText(source.Version),
            stage = "Recorded",
            source.RecordedAtUtc,
            source.PartyId,
            source.CompanyAccountId,
            source.TreasuryAccountId,
            source.CurrencyId,
            source.OccurredOn,
            source.ValueOn,
            profile = new { source.ProfileId, source.ProfileVersion },
            channel = "CustomerInstrument",
            instrumentId = instrument.Id,
            instrumentKind = ((CustomerInstrumentKind)instrument.Kind).ToString(),
        }, AuditJson);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static CustomerInstrumentCommandResult Refused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new CustomerInstrumentCommandResult(outcome, null, IsReplay: false, context.CorrelationId, issues);
}
