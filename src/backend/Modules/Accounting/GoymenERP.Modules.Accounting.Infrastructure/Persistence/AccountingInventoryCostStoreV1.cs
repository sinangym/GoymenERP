using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>Immutable source queue and human proposal versions, using Accounting's existing journal/reversal owners.</summary>
public sealed partial class AccountingInventoryCostStoreV1(AccountingDbContext db, AccountingStore posting,
    IAccountingInventoryCostSourceReaderV1 sources, IAccountingCogsAccountResolverV1 cogs,
    IActiveAccountPlanReaderV1 plans, ISettingsMoneyCandidateReader currencies, AccountingAmountScaleVerifier amounts,
    ICompanyContext company, IAuditEventCollector audit, IAuditTransactionWriterV1 auditWriter, TimeProvider clock,
    IPostedManufacturingShipmentCostReaderV1? postedManufacturing = null,
    IPurchaseFirstCostLineageReaderV1? purchaseLineage = null,
    IPostedPurchaseShipmentCostReaderV1? postedPurchasing = null, IAccountingVoucherOwnerReadPortV1? voucherOwners = null,
    IAccountingProductAccountReaderV1? productAccounts = null)
    : IAccountingInventoryCostStoreV1, IAccountingWaitingInventoryCostStoreV1
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public Task RecordAttemptAsync(AccountingCommandRecord record, Func<CancellationToken, Task> freshFence,
        CancellationToken cancellationToken = default) => IsOwnedApproval
        ? RecordOwnedApprovalRefusalAsync(record, cancellationToken)
        : Atomic(new AccountingCommandMetadata(record.ActorId, "", [], record.OriginalCorrelationId,
            null, record.IdempotencyKeyHash, SourceChannels.System), freshFence, () =>
        {
            db.Commands.Add(new AccountingCommandRow() { CompanyId = Company(), CommandName = record.CommandName, IdempotencyKeyHash = record.IdempotencyKeyHash,
                ActorId = record.ActorId, PayloadHash = record.RequestHash, ResultJson = record.ResultJson,
                CorrelationId = record.OriginalCorrelationId, RecordedAtUtc = clock.GetUtcNow() });
            return Task.FromResult(true);
        }, cancellationToken);

    private async Task AcceptSourceAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        var captured = Company();
        AccountingInventoryCostSourceValidationV1.RequireEnvelope(envelope, captured);
        var actor = "inbox." + AccountingInventoryCostInboxV1.ConsumerName;
        var metadata = new AccountingCommandMetadata(actor, actor, [], envelope.CorrelationId,
            envelope.CausationId ?? envelope.EventId.ToString("D"), envelope.EventId.ToString("D"), SourceChannels.System);
        await Atomic(metadata, null, async () =>
        {
            var previous = await db.InventoryCostSources.AsNoTracking().SingleOrDefaultAsync(x => x.EventId == envelope.EventId, cancellationToken);
            if (previous is not null)
            {
                if (previous.PayloadHash != AccountingInventoryCostSourceValidationV1.Sha256(envelope.PayloadJson)) throw Refuse("inventory_cost_source_conflict");
                return true; // Replay uses the accepted immutable proof, never today's Inventory/Logistics values.
            }
            var source = await sources.ReadAsync(envelope, cancellationToken);
            RequireCompany(captured);
            AccountingInventoryCostSourceValidationV1.Require(envelope, source, captured);
            var observedSource = Encode(source);
            await RequireHistoricalCancellation(source, cancellationToken);
            if (await db.InventoryCostSources.AnyAsync(x => x.Kind == (int)source.Kind && x.InvoiceId == source.InvoiceId
                && x.InvoiceVersion == source.InvoiceVersion, cancellationToken)) throw Refuse("inventory_cost_source_conflict");
            source = await RecordObsoleteComponents(source, cancellationToken);
            source = await NormalizeSuccessions(source, cancellationToken);
            if (source.Components.Any(x => x.ClaimSuccession is not null))
            {
                // Re-check the actual Sales/Inventory owner after the awaited release proof reads.
                // Economic ownership itself is serialized by this Accounting transaction; this is a freshness fence,
                // not a claim that the external owner's separate connection shares this transaction.
                var fresh = await sources.ReadAsync(envelope, cancellationToken);
                RequireCompany(captured);
                AccountingInventoryCostSourceValidationV1.Require(envelope, fresh, captured);
                if (Encode(fresh) != observedSource) throw Refuse("inventory_cost_source_changed");
            }
            db.InventoryCostSources.Add(new AccountingInventoryCostSourceRow() { CompanyId = captured, EventId = source.EventId, Kind = (int)source.Kind,
                InvoiceId = source.InvoiceId, InvoiceVersion = source.InvoiceVersion, AdmissionId = source.AdmissionId,
                SourceJson = Encode(source), PayloadHash = source.SourcePayloadSha256,
                OccurredAtUtc = envelope.OccurredAtUtc, ReceivedAtUtc = clock.GetUtcNow() });
            audit.Enqueue(new AuditEventDraft(captured, "accounting.inventory-cost.source-received.v1", "Accounting.InventoryCostSource",
                source.EventId.ToString("D"), "received", null, 1, AuditActorTypes.System, actor, actor, [], "{}", Encode(source),
                "Gerçek kaynak kanıtı alındı; muhasebe fişi yazılmadı.", Encode(new { source.EventId, source.SourcePayloadSha256 }),
                AuditAiInvolvement.None, null, SourceChannels.System, null, null, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            foreach (var component in source.Components)
            {
                if (source.ObsoleteComponents?.Any(x => x.ComponentKey == component.ComponentKey) == true) continue;
                var hasPurchasePhysicalSource = await RecordPurchaseCandidates(envelope, source, component, cancellationToken);
                await ClaimPhysicalCost(source, component, cancellationToken);
                AccountingInventoryCostAmountsV1.TryRead(component.UnpostedTlAmount ?? component.SignedTlAmount, out var amount, out _);
                var view = new AccountingInventoryCostProposalV1(Guid.NewGuid(), captured, source.EventId, source.Kind,
                    source.InvoiceId, source.InvoiceVersion, source.AdmissionId, source.InvoiceDate, source.OfficialInvoiceNumber,
                    component, 1, component.HasPostedComponents && (component.UnpostedTlAmount is null || amount == 0) ? "AlreadyAccounted"
                        : amount == 0 && (component.RecordedRounding is null || hasPurchasePhysicalSource == false)
                            ? "NoCost" : "AwaitingPreparation", envelope.OccurredAtUtc);
                Add(view);
                Audit(view, metadata, "received", null, system: true);
            }
            return true;
        }, cancellationToken);
    }

    private async Task RequireHistoricalCancellation(AccountingInventoryCostSourceV1 source, CancellationToken token)
    {
        if (source.HistoricalCancellation is not { } expected) return;
        var actual = await db.SourceInvoiceCancellations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.SourceDocumentId == source.AdmissionId, token);
        RequireCompany(source.CompanyId);
        if (actual is null)
            throw new GoymenERP.Modules.Accounting.Application.Inbox.AccountingInvoiceJournalRetryException(
                "inventory_cost_cancellation_receipt_pending", "Tarihsel maliyet payı için gerçek iptal kaydının alınması bekleniyor.");
        if (actual.CompanyId != source.CompanyId || actual.DocumentKind != AccountingSourceDocumentKindsV1.SalesInvoice
            || actual.InvoiceId != source.InvoiceId || actual.FinalizedVersion != source.InvoiceVersion
            || actual.CancellationId != expected.CancellationId || actual.CancelledBy != expected.CancelledBy
            || actual.CancelledAtUtc != expected.CancelledAtUtc || actual.Reason != expected.Reason)
            throw Refuse("inventory_cost_cancellation_proof_invalid");
    }

    public async Task<IReadOnlyList<AccountingInventoryCostProposalV1>> ListAsync(AccountingInventoryCostKindV1 kind,
        CancellationToken cancellationToken = default)
    {
        var captured = Company();
        if (!Enum.IsDefined(kind)) throw Refuse("inventory_cost_request_invalid");
        var rows = await (from row in db.InventoryCostProposals.AsNoTracking()
            join source in db.InventoryCostSources.AsNoTracking() on row.EventId equals source.EventId
            where source.Kind == (int)kind select row).ToListAsync(cancellationToken);
        var views = new List<AccountingInventoryCostProposalV1>();
        foreach (var row in rows.GroupBy(x => x.Id).Select(x => x.MaxBy(y => y.Version)!))
            views.Add(await CurrentState(await ReadStored(row, cancellationToken), cancellationToken));
        var holds = new Dictionary<DateOnly, string?>();
        for (var i = 0; i < views.Count; i++)
        {
            if (views[i].Status is not ("AwaitingPreparation" or "Prepared" or "Stale")) continue;
            var date = views[i].Preparation?.AccountingDate ?? views[i].InvoiceDate;
            if (!holds.TryGetValue(date, out var hold))
                holds[date] = hold = await AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, captured, AccountingVoucherOwnerRulesV1.CostOfGoodsSold, date, cancellationToken);
            if (hold is not null)
                views[i] = views[i] with { MikroOwned = hold == AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro ? true : null,
                    OwnerUnknown = hold == AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro ? null : true };
        }

        RequireCompany(captured);
        return views.OrderBy(x => x.SourceOccurredAtUtc).ThenBy(x => x.InvoiceId).ThenBy(x => x.Component.ComponentKey, StringComparer.Ordinal).ToArray();
    }

    public async Task<InvoiceLineCogsOptionsV1> OptionsAsync(CancellationToken cancellationToken = default)
    {
        var captured = Company();
        var plan = await Plan(cancellationToken);
        var periods = await db.Periods.AsNoTracking().Where(x => x.Status == 1).OrderBy(x => x.StartsOn)
            .Select(x => new InvoiceLineCogsPeriodOptionV1(x.Id, x.StartsOn, x.EndsOn)).ToListAsync(cancellationToken);
        RequireCompany(captured);
        return new InvoiceLineCogsOptionsV1(captured, plan.Package.Mirror.Rows.OrderBy(x => x.Code, StringComparer.Ordinal)
            .Select(x => new InvoiceLineCogsAccountV1(x.Account.AccountId, x.Code, x.Name)).ToArray(), periods);
    }

    public Task<AccountingInventoryCostProposalV1> PrepareAsync(Guid proposalId, AccountingInventoryCostKindV1 kind,
        PrepareAccountingInventoryCostV1 request, Guid actorId, Func<CancellationToken, Task> freshFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        Atomic(metadata, freshFence, async () =>
        {
            Actor(actorId, metadata);
            var view = await Load(proposalId, kind, request.ExpectedVersion, cancellationToken);
            if (view.Status is not ("AwaitingPreparation" or "Prepared" or "Stale")) throw Refuse("inventory_cost_not_preparable");
            if (view.Status == "Stale") await RequireUnrenewedStale(view, cancellationToken);
            if (request.TransactionDate == default || string.IsNullOrWhiteSpace(request.Reason) || request.Reason != request.Reason.Trim()
                || request.Reason.Length > 1000) throw Refuse("inventory_cost_request_invalid");
            await Period(request.PeriodId, request.AccountingDate, cancellationToken);
            var classification = await Classification(view, request.AccountingDate, cancellationToken);
            var stock = await StockAccount(view, classification, request.AccountingDate, cancellationToken);
            if (stock.AccountId != request.CounterAccountId) throw Refuse("inventory_cost_stock_account_mismatch");
            var plan = await Plan(cancellationToken);
            var counter = plan.Package.Mirror.Lookup(new AccountRef(Company(), request.CounterAccountId));
            if (counter is null || plan.Package.Mirror.Lookup(new AccountRef(Company(), classification.AccountId)) is null
                || request.CounterAccountId == classification.AccountId
                || (await AccountingPostingAccountMappingStoreV1.ClosedAccountsAsync(db, [request.CounterAccountId, classification.AccountId], cancellationToken)).Count > 0)
                throw Refuse("inventory_cost_account_invalid");
            var currency = await TlCurrency(cancellationToken);
            var moneyProfile = await amounts.ReadProfileAsync(Company(), currency, request.AccountingDate, cancellationToken);
            RequireCompany(view.CompanyId);
            if (!AccountingInventoryCostRoundingV1Rules.TryResolve(view.Component, currency, moneyProfile.Profile.ProfileId,
                    moneyProfile.Profile.Version, moneyProfile.Scale, out var amount, out var rounding))
                throw Refuse(view.Component.RecordedRounding is null ? "inventory_cost_amount_not_representable" : "inventory_cost_source_money_profile_changed");
            var preparation = new AccountingInventoryCostPreparationV1(request.PeriodId, request.AccountingDate, request.TransactionDate,
                currency, amount.ToString("0.############################", CultureInfo.InvariantCulture),
                moneyProfile.Profile.ProfileId, moneyProfile.Profile.Version, moneyProfile.Scale, classification,
                new InvoiceLineCogsAccountV1(counter.Account.AccountId, counter.Code, counter.Name), plan.PackageId, plan.Version, plan.CatalogVersion,
                plan.AccountPlanSourceVersion, plan.AccountsSourceSha256, actorId, clock.GetUtcNow(), request.Reason, rounding, stock.Rule);
            var result = view with { Version = checked(view.Version + 1), Status = "Prepared", Preparation = preparation,
                ProposalId = view.Status == "Stale" ? Guid.NewGuid() : view.ProposalId,
                StaleClosure = null,
                RenewedFrom = view.Status == "Stale"
                    ? new(view.ProposalId, view.Version, view.StaleClosure!.EventId) : view.RenewedFrom };
            Add(result); Audit(result, metadata, "prepared", view);
            return result;
        }, cancellationToken);

    public Task<AccountingInventoryCostProposalV1> ApproveAsync(Guid proposalId, AccountingInventoryCostKindV1 kind,
        long expectedVersion, Guid actorId, Func<CancellationToken, Task> freshFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default) =>
        Atomic(metadata, freshFence, async () =>
        {
            Actor(actorId, metadata);
            var view = await ApprovalRead(() => Load(proposalId, kind, expectedVersion, cancellationToken), cancellationToken);
            var prepared = view.Preparation;
            if (view.Status != "Prepared" || prepared is null || prepared.PreparedBy == actorId) throw Refuse("inventory_cost_approval_refused");
            // YOL-D258 owner gate
            if (await ApprovalRead(() => AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, Company(), AccountingVoucherOwnerRulesV1.CostOfGoodsSold,
                    prepared.AccountingDate, cancellationToken), cancellationToken) is not null) throw Refuse(AccountingVoucherOwnerRulesV1.CostApprovalRefused);
            await Period(prepared.PeriodId, prepared.AccountingDate, cancellationToken);
            await ApprovalReadFence(cancellationToken);
            var classification = await ApprovalRead(() => Classification(view, prepared.AccountingDate, cancellationToken), cancellationToken);
            var plan = await ApprovalRead(() => Plan(cancellationToken), cancellationToken);
            var moneyProfile = await ApprovalRead(() => amounts.ReadProfileAsync(Company(), prepared.CurrencyId, prepared.AccountingDate, cancellationToken), cancellationToken);
            var stock = await ApprovalRead(() => StockAccount(view, classification, prepared.AccountingDate, cancellationToken), cancellationToken);
            // An account verified since the preparation is the same account; another account, rule or version is a new preparation.
            if (stock.AccountId != prepared.CounterAccount.AccountId || stock.Rule with { AccountVerified = false } != (prepared.StockAccount is { } used ? used with { AccountVerified = false } : null))
                return CloseStale(view, metadata);
            if (classification != prepared.Classification || plan.PackageId != prepared.AccountPlanPackageId
                || plan.Version != prepared.AccountPlanPackageVersion || plan.CatalogVersion != prepared.AccountPlanCatalogVersion
                || plan.AccountPlanSourceVersion != prepared.AccountPlanSourceVersion || plan.AccountsSourceSha256 != prepared.AccountPlanSha256
                || await ApprovalRead(() => TlCurrency(cancellationToken), cancellationToken) != prepared.CurrencyId || moneyProfile.Profile.ProfileId != prepared.MoneyProfileId
                || moneyProfile.Profile.Version != prepared.MoneyProfileVersion || moneyProfile.Scale != prepared.MoneyScale)
                return CloseStale(view, metadata);
            decimal signed;
            if (prepared.Rounding is { } recordedRounding)
            {
                // Verification of the frozen preparation, not a second monetary rounding or source mutation.
                if (!AccountingInventoryCostRoundingV1Rules.TryResolve(view.Component, prepared.CurrencyId,
                        moneyProfile.Profile.ProfileId, moneyProfile.Profile.Version, moneyProfile.Scale,
                        out signed, out var expectedRounding) || recordedRounding != expectedRounding
                    || recordedRounding.RoundedSignedAmount != prepared.SignedAmount)
                    throw Refuse("inventory_cost_source_conflict");
            }
            else if (view.Component.UnpostedTlAmount is not null
                || !AccountingInventoryCostAmountsV1.TryExactDecimal(view.Component.SignedTlAmount, 28, out signed)
                || signed.ToString("0.############################", CultureInfo.InvariantCulture) != prepared.SignedAmount)
                throw Refuse("inventory_cost_source_conflict"); // An old exact preparation retains its original semantics.
            // FNS-D265 GM hold: an ordinary voucher whose accounts both come from approved rules needs only its second person.
            if (!prepared.AccountsComeFromApprovedRules()) HoldForGeneralManager();
            await freshFence(cancellationToken);
            if (IsOwnedApproval) cancellationToken.ThrowIfCancellationRequested();
            if (signed == 0)
            {
                if (prepared.Rounding is null) throw Refuse("inventory_cost_source_conflict");
                if (AccountingInventoryCostRoundingV1Rules.ZerosHideMoney(await StoredSource(view.EventId, cancellationToken), prepared.CurrencyId, prepared.MoneyScale))
                    throw Refuse("inventory_cost_zero_total_not_zero");
                var zeroResult = view with { Version = checked(view.Version + 1), Status = "RoundedNoCost", ApprovedBy = actorId,
                    ApprovedAtUtc = clock.GetUtcNow() };
                Add(zeroResult);
                await RecordPurchaseApproval(zeroResult, freshFence, cancellationToken);
                await ApprovalReadFence(cancellationToken);
                Audit(zeroResult, metadata, "approved-zero-without-journal", view);
                return zeroResult;
            }
            var purpose = view.Kind == AccountingInventoryCostKindV1.SalesInvoicedShipment
                ? AccountingInventoryCostTraceV1.SalesPurpose(view.Component.InvoiceLineId!.Value, view.InvoiceVersion)
                : AccountingInventoryCostTraceV1.PurchaseDifferencePurpose;
            var sourceId = view.Kind == AccountingInventoryCostKindV1.SalesInvoicedShipment ? view.InvoiceId : view.ProposalId;
            var cogsSide = signed > 0 ? PostingSide.Debit : PostingSide.Credit;
            var counterSide = signed > 0 ? PostingSide.Credit : PostingSide.Debit;
            var request = new PostingRequest(AccountingInventoryCostInboxV1.ConsumerName, view.ProposalId.ToString("D"),
                Guid.NewGuid(), new SourceReference(Company(), sourceId, purpose), "human-cost-proposal/" + view.Version.ToString(CultureInfo.InvariantCulture),
                prepared.CurrencyId, new PostingDates(prepared.TransactionDate, prepared.AccountingDate, null, clock.GetUtcNow()),
                [new ProposedLine("cogs", new AccountRef(Company(), classification.AccountId), cogsSide, Math.Abs(signed)),
                 new ProposedLine("selected-counter", new AccountRef(Company(), prepared.CounterAccount.AccountId), counterSide, Math.Abs(signed))]);
            // KIM-D153: closed since the preparation; the person sees the account, not a technical failure.
            if ((await ApprovalRead(() => AccountingPostingAccountMappingStoreV1.ClosedAccountsAsync(db, [classification.AccountId, prepared.CounterAccount.AccountId],
                cancellationToken), cancellationToken)).Count > 0) throw Refuse("inventory_cost_account_invalid");
            var posted = await posting.ReceiveAsync(request, prepared.PeriodId,
                metadata with { Completion = null, FreshAuthorityFence = freshFence }, cancellationToken);
            await ApprovalReadFence(cancellationToken);
            if (posted.Kind != PostingOutcomeKind.Posted || posted.Journal is null) throw Refuse("inventory_cost_posting_conflict");
            var result = view with { Version = checked(view.Version + 1), Status = "Posted", ApprovedBy = actorId,
                ApprovedAtUtc = clock.GetUtcNow(), JournalId = posted.Journal.Id };
            Add(result);
            await RecordPurchaseApproval(result, freshFence, cancellationToken);
            await ApprovalReadFence(cancellationToken);
            Audit(result, metadata, "approved", view);
            return result;
        }, cancellationToken);

    private async Task<AccountingInventoryCostProposalV1> Load(Guid id, AccountingInventoryCostKindV1 kind, long version, CancellationToken token)
    {
        // First resolve immutable identity, then use the same cancellation -> proposal order as the revenue voucher owner.
        var identity = await ApprovalRead(() => db.InventoryCostProposals.AsNoTracking().Where(x => x.Id == id).OrderBy(x => x.Version)
            .FirstOrDefaultAsync(token), token) ?? throw Refuse("inventory_cost_not_found");
        var first = await ApprovalRead(() => ReadStored(identity, token), token);
        if (first.Kind != kind) throw Refuse("inventory_cost_not_found");
        var cancellation = await ApprovalRead(() => Cancellation(first, token), token);
        var row = await ApprovalRead(() => db.InventoryCostProposals.AsNoTracking().Where(x => x.Id == id).OrderByDescending(x => x.Version).FirstAsync(token), token);
        if (version < 1 || row.Version != version) throw new AccountingVersionConflictException(version, row.Version);
        if (cancellation is not null) throw Refuse("inventory_cost_source_cancelled");
        // SAT-D544: Inventory took this difference back; the serializable read keeps the reversal out until this decision ends.
        if (await ApprovalRead(() => db.PurchaseCostReversals.AsNoTracking().AnyAsync(x => x.ReversedDifferenceEventId == first.EventId, token), token))
            throw Refuse("inventory_cost_source_cancelled");
        return await ApprovalRead(() => ReadStored(row, token), token);
    }

    private void Add(AccountingInventoryCostProposalV1 view) => db.InventoryCostProposals.Add(new AccountingInventoryCostProposalRow()
    {
        CompanyId = view.CompanyId, Id = view.ProposalId, Version = view.Version, EventId = view.EventId,
        ComponentKey = view.Component.ComponentKey, Status = view.Status switch
        { "AwaitingPreparation" => 1, "Prepared" => 2, "Posted" => 3, "NoCost" => 4, "AlreadyAccounted" => 5, "RoundedNoCost" => 6,
            "Stale" => 7, _ => throw Refuse("inventory_cost_state_invalid") },
        PreparedBy = view.Preparation?.PreparedBy, ApprovedBy = view.ApprovedBy, PeriodId = view.Preparation?.PeriodId,
        JournalId = view.JournalId, ViewJson = Encode(view), RecordedAtUtc = clock.GetUtcNow(),
    });

    private async Task<T> Atomic<T>(AccountingCommandMetadata metadata, Func<CancellationToken, Task>? fence,
        Func<Task<T>> operation, CancellationToken token)
    {
        if (IsOwnedApproval) return await AtomicApproval(metadata, fence, operation, token);
        var captured = Company();
        if (db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Refuse("inventory_cost_source_unavailable");
        var started = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            started = true;
            if (fence is not null) await fence(token);
            var result = await operation();
            if (fence is not null) await fence(token);
            RequireCompany(captured);
            if (metadata.Completion?.Invoke(result!) is { } command) db.Commands.Add(new AccountingCommandRow()
            { CompanyId = captured, CommandName = command.CommandName, IdempotencyKeyHash = command.IdempotencyKeyHash,
                ActorId = command.ActorId, PayloadHash = command.RequestHash, ResultJson = command.ResultJson,
                CorrelationId = command.OriginalCorrelationId, RecordedAtUtc = clock.GetUtcNow() });
            await auditWriter.WritePendingAsync(transaction.GetDbTransaction(), token);
            await db.SaveChangesAsync(token);
            if (fence is not null) await fence(token);
            RequireCompany(captured);
            await transaction.CommitAsync(token);
            return result;
        }
        catch (DbUpdateConcurrencyException) { throw Refuse(AccountingStoreCodes.ConcurrentChange); }
        // A deadlock victim in any of its four shapes (EF's execution strategy may wrap it) remains a concurrent-change refusal, never a retry.
        catch (Exception e) when (AccountingStore.IsPeriodTransactionDeadlock(e)) { throw Refuse(AccountingStoreCodes.ConcurrentChange); }
        catch (DbUpdateException e) when (e.GetBaseException() is SqlException { Number: 2601 or 2627 }) { throw Refuse(AccountingStoreCodes.ConcurrentChange); }
        catch (DbUpdateException) { throw Refuse("inventory_cost_source_unavailable"); }
        catch (System.Data.Common.DbException) { throw Refuse("inventory_cost_source_unavailable"); }
        finally { if (started) { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); } }
    }

    private void Audit(AccountingInventoryCostProposalV1 view, AccountingCommandMetadata metadata, string action,
        AccountingInventoryCostProposalV1? before, bool system = false) => audit.Enqueue(new AuditEventDraft(view.CompanyId,
        "accounting.inventory-cost." + action + ".v1", "Accounting.InventoryCostProposal", view.ProposalId.ToString("D"), action,
        before?.Version, view.Version, system ? AuditActorTypes.System : AuditActorTypes.User,
        metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes, before is null ? "{}" : Encode(before), Encode(view),
        view.StaleClosure?.ReasonText ?? view.Preparation?.Reason ?? "Gerçek stok maliyeti muhasebe önerisi olarak alındı; yevmiye kaydı oluşturulmadı.",
        Encode(new { view.EventId, view.InvoiceId, view.Component.SourceProofSha256 }), AuditAiInvolvement.None, null,
        metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
    private Guid Company() => company.IsResolved && company.CompanyId != Guid.Empty ? company.CompanyId : throw Refuse(AccountingStoreCodes.CompanyContextMismatch);
    private void RequireCompany(Guid id) { if (Company() != id) throw Refuse(AccountingStoreCodes.CompanyContextMismatch); }
    private static void Actor(Guid id, AccountingCommandMetadata metadata)
    { if (id == Guid.Empty || !Guid.TryParse(metadata.ActorId, out var actor) || actor != id) throw Refuse("inventory_cost_authority_denied"); }
    private static string Encode<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static T Decode<T>(string value) => JsonSerializer.Deserialize<T>(value, Json) ?? throw Refuse("inventory_cost_source_unavailable");
    private static AccountingStoreException Refuse(string code) => new AccountingStoreException(code, "SMM kaynak önerisi işlemi tamamlanamadı.");

    /// <summary>FNS-D265 (temporary): an account a person chose needs the General Manager; no journal until that step exists.</summary>
    private static void HoldForGeneralManager() => AccountingCostCorrectionGeneralManagerHoldV1.RefuseUntilGeneralManagerStep();
}
