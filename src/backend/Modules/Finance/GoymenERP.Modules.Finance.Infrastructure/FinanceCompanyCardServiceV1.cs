using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D201 (E-42; FNS-D9, DEC-FIN-015): company credit card tracking.
/// <list type="bullet">
/// <item>A card (issuing bank's party account, label, last four digits only, currency, limit) is opened, re-limited and
/// closed only by a proposal another user approves. The limit is the bank's
/// figure; a card closes only with no open balance.</item>
/// <item>A spend (slip) names its document, spender and Settings expense type (FNS-D9) and moves no money; above the limit
/// it is recorded and the answer says so. Before it joins a statement it may be cancelled.</item>
/// <item>A statement takes the statement and due dates and reference from the bank; every recorded spend up to the
/// statement date not yet on a statement joins it, and its total is the backend's sum. No cut-off, due or late rule is
/// chosen here (NEEDS-SINAN).</item>
/// <item>The bank outflow is one existing recorded bank expense payment; a statement payment only links it (made after the
/// statement, card currency, no more than the open balance, linked once). A payment later rejected no longer counts.</item>
/// <item>Usage = recorded spends − effective statement payments; remaining = limit − usage.</item>
/// </list>
/// </summary>
public sealed class FinanceCompanyCardServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IFinancePermissionPort permissions,
    ISettingsMoneyCandidateReaderV2 currencies,
    IFinanceCreditLenderPortV1? parties,
    IFinanceExpenseItemCatalog expenseItems,
    IAuditEventCollector audit,
    FinanceCompanyCardEnvelopes envelopes,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceRecordPeriodRule? periods = null,
    IFinanceTryRateSourceV1? rates = null,
    IFinanceSupplierReturnPendingPortV1? supplierReturns = null) : IFinanceCompanyCardServiceV1
{
    public const string ProposeCommand = "finance.company-cards.propose";
    public const string ApproveCommand = "finance.company-cards.approve";
    public const string RejectCommand = "finance.company-cards.reject";
    public const string SpendCommand = "finance.company-cards.spend";
    public const string PayableSpendCommand = "finance.company-cards.payable-spend";
    public const string CancelSpendCommand = "finance.company-cards.spend-cancel";
    public const string StatementCommand = "finance.company-cards.statement";
    public const string PayCommand = "finance.company-cards.statement-pay";
    /// <summary>The card currency is one of the bank credit plan's Settings money currencies (the bank credit source).</summary>
    public const string CurrencyOperation = FinanceCreditAccountService.PlanMoneyOperation;
    private const string CardEntity = "Finance.CompanyCard";
    private const string ProposalEntity = "Finance.CompanyCardProposal";
    private const string SpendEntity = "Finance.CompanyCardSpend";
    private const string StatementEntity = "Finance.CompanyCardStatement";
    private const int IdentityMaximumLength = 128;
    private const int ReasonMaximumLength = 1000;
    private const int AmountMaximumLength = 64;
    private const int ReferenceMaximumLength = 128;
    private const int LabelMaximumLength = 100;
    private const int DescriptionMaximumLength = 500;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<ReadResult<FinanceCompanyCardWorkspaceV1>> WorkspaceAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new ReadResult<FinanceCompanyCardWorkspaceV1>(refused, null);
        var cards = await database.CompanyCards.AsNoTracking().OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var ledger = await LedgerAsync(cards.Select(x => x.Id).ToArray(), cancellationToken);
        var pending = await database.CompanyCardProposals.AsNoTracking().Where(x => x.Status == FinanceCompanyCardStates.Proposed)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new ReadResult<FinanceCompanyCardWorkspaceV1>(late, null);
        var views = new List<FinanceCompanyCardViewV1>();
        foreach (var card in cards)
        {
            if (CardView(card, ledger) is not { } view) return new ReadResult<FinanceCompanyCardWorkspaceV1>(ReadOutcome.Unavailable, null);
            views.Add(view);
        }
        // KK-2: the proposal form's currency list is the candidate read the proposal is checked against; a caller Settings refuses
        // gets none, an unavailable Settings makes the workspace unavailable.
        IReadOnlyList<FinanceCompanyCardCurrencyV1> currencyViews;
        try
        {
            currencyViews = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                    await currencies.GetMoneyCurrencyCandidatesAsync(CurrencyOperation, cancellationToken))
                .Select(x => new FinanceCompanyCardCurrencyV1(x.CurrencyId, x.Code, x.DisplayLabel)).ToArray();
        }
        catch (SettingsPrerequisiteException exception) when (exception.Code == "settings_access_denied")
        {
            currencyViews = [];
        }
        catch (SettingsPrerequisiteException)
        {
            return new ReadResult<FinanceCompanyCardWorkspaceV1>(ReadOutcome.Unavailable, null);
        }
        // The payment accounts the listed cards and proposals name; a proposer also sees every account a proposal may name
        // (approved and money-movement eligible, the rule PaymentAccountAsync applies).
        var named = cards.Select(x => x.PaymentBankAccountId).Concat(pending.Select(x => x.PaymentBankAccountId)).Distinct().ToArray();
        var mayPropose = await permissions.CheckAsync(context, FinanceAction.ProposeCompanyCard, null, cancellationToken)
            == PermissionDecision.Allowed;
        // #1495 inceleme/B P3: the accounts the listed cards and proposals name are always read (never cut by name order); the
        // eligible accounts a proposer may choose are read separately and capped.
        var accounts = await database.BankAccounts.AsNoTracking().Where(x => named.Contains(x.Id))
            .Select(x => new FinanceCompanyCardPaymentAccountV1(x.Id, x.CurrencyId, x.DisplayName)).ToListAsync(cancellationToken);
        if (mayPropose)
            accounts.AddRange(await database.BankAccounts.AsNoTracking().Where(x => !named.Contains(x.Id)
                    && x.Status == FinanceBankAccountService.Approved && x.MoneyMovementEligible == true)
                .OrderBy(x => x.DisplayName).ThenBy(x => x.Id).Take(FinanceCompanyCardDetailLimitsV1.MaximumCandidates)
                .Select(x => new FinanceCompanyCardPaymentAccountV1(x.Id, x.CurrencyId, x.DisplayName)).ToListAsync(cancellationToken));
        accounts = [.. accounts.OrderBy(x => x.DisplayName, StringComparer.Ordinal).ThenBy(x => x.BankAccountId)];
        if (await ReadFenceAsync(context, cancellationToken) is { } fenced) return new ReadResult<FinanceCompanyCardWorkspaceV1>(fenced, null);
        return new ReadResult<FinanceCompanyCardWorkspaceV1>(ReadOutcome.Found,
            new FinanceCompanyCardWorkspaceV1(views, pending.Select(x => ProposalView(x, context)).ToArray(), currencyViews, accounts, []));
    }

    public async Task<ReadResult<FinanceCompanyCardDetailV1>> CardAsync(FinanceContext context, Guid cardId, CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new ReadResult<FinanceCompanyCardDetailV1>(refused, null);
        var card = await database.CompanyCards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == cardId, cancellationToken);
        var ledger = card is null ? null : await LedgerAsync([card.Id], cancellationToken);
        var proposals = card is null ? [] : await database.CompanyCardProposals.AsNoTracking().Where(x => x.CardId == cardId)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new ReadResult<FinanceCompanyCardDetailV1>(late, null);
        if (card is null || ledger is null) return new ReadResult<FinanceCompanyCardDetailV1>(ReadOutcome.NotFound, null);
        if (CardView(card, ledger) is not { } view) return new ReadResult<FinanceCompanyCardDetailV1>(ReadOutcome.Unavailable, null);
        var statements = new List<FinanceCompanyCardStatementViewV1>();
        foreach (var statement in ledger.Statements.OrderByDescending(x => x.StatementDate).ThenBy(x => x.Id))
        {
            if (StatementView(statement, ledger) is not { } statementView)
                return new ReadResult<FinanceCompanyCardDetailV1>(ReadOutcome.Unavailable, null);
            statements.Add(statementView);
        }
        var candidates = await CandidatesAsync(context, card, cancellationToken);
        if (candidates is null) return new ReadResult<FinanceCompanyCardDetailV1>(ReadOutcome.Unavailable, null);
        if (await ReadFenceAsync(context, cancellationToken) is { } fenced) return new ReadResult<FinanceCompanyCardDetailV1>(fenced, null);
        return new ReadResult<FinanceCompanyCardDetailV1>(ReadOutcome.Found, new FinanceCompanyCardDetailV1(view,
            ledger.Spends.OrderByDescending(x => x.SpentOn).ThenBy(x => x.Id).Select(SpendView).ToArray(), statements,
            proposals.Select(x => ProposalView(x, context)).ToArray(), candidates.Value.Items, candidates.Value.Payables,
            candidates.Value.Payments, candidates.Value.Truncated, []));
    }

    /// <summary>
    /// KK-2: what the record commands would accept on this card now, for a caller who may record. The commands check every rule
    /// again; this read only spares the screen from guessing ids. Payables need the party ledger amount read too (they name a
    /// supplier and its outstanding amount). <c>null</c> when Settings' expense catalog is unavailable to a recorder.
    /// </summary>
    private async Task<(IReadOnlyList<FinanceCompanyCardExpenseItemV1> Items, IReadOnlyList<FinanceCompanyCardPayableItemV1> Payables,
        IReadOnlyList<FinanceCompanyCardStatementPaymentCandidateV1> Payments, bool Truncated)?> CandidatesAsync(FinanceContext context,
        FinanceCompanyCardRow card, CancellationToken cancellationToken)
    {
        async Task<bool> Allowed(FinanceAction action) =>
            await permissions.CheckAsync(context, action, null, cancellationToken) == PermissionDecision.Allowed;
        if (!await Allowed(FinanceAction.RecordCompanyCard)) return ([], [], [], false);
        const int maximum = FinanceCompanyCardDetailLimitsV1.MaximumCandidates;
        ReadResult<ExpenseItemCatalogView> catalog;
        try { catalog = await expenseItems.ReadAsync(context, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { catalog = new ReadResult<ExpenseItemCatalogView>(ReadOutcome.Unavailable, null); }
        if (catalog.Outcome == ReadOutcome.Denied) return ([], [], [], false);
        if (catalog.Outcome != ReadOutcome.Found || catalog.Resource is null) return null;
        var items = catalog.Resource.Items.Take(maximum).Select(x => new FinanceCompanyCardExpenseItemV1(x.Id, x.Code, x.DisplayName,
            x.IsCardStatementPayment)).ToArray();
        var truncated = catalog.Resource.Items.Count > maximum;
        var marked = catalog.Resource.Items.Where(x => x.IsCardStatementPayment).Select(x => x.Id).ToArray();
        var payments = marked.Length != 1 || card.Status != FinanceCompanyCardStates.CardActive ? []
            : await database.ExpensePayments.AsNoTracking().Where(x => x.ExpenseItemId == marked[0]
                    && x.Status == ExpensePaymentStatuses.Recorded && x.SourceKind == (int)ExpensePaymentSourceKind.Bank
                    && x.RecordedAtUtc != null && (x.RecordApproval == null || x.RecordApproval == ExpensePaymentRecordApprovals.Approved)
                    && x.CurrencyId == card.CurrencyId && x.TreasuryAccountId == card.PaymentBankAccountId
                    && !database.ExpensePaymentRejections.Any(r => r.PaymentId == x.Id)
                    && !database.CompanyCardStatementPayments.Any(l => l.ExpensePaymentId == x.Id))
                .OrderByDescending(x => x.RecordedAtUtc).ThenBy(x => x.Id).Take(maximum + 1).ToListAsync(cancellationToken);
        truncated |= payments.Count > maximum;
        var paymentViews = payments.Take(maximum).Select(x => new FinanceCompanyCardStatementPaymentCandidateV1(x.Id, x.AmountText,
            x.OccurredOn, x.RecordedAtUtc!.Value, x.Reference)).ToArray();
        var payableViews = new List<FinanceCompanyCardPayableItemV1>();
        // KK-1c: closing a payable by card also needs the card approval permission.
        var fx = rates is not null && rates.TryCurrencyId != Guid.Empty;
        if (card.Status == FinanceCompanyCardStates.CardActive && await Allowed(FinanceAction.ApproveCompanyCard)
            && await Allowed(FinanceAction.ReadPartyLedger) && await Allowed(FinanceAction.ReadPartyLedgerAmount))
        {
            // The PayableSpendCoreAsync rules: an open payable in the card currency (a foreign one only with the rate source) with its day, not transferred and with
            // no live DBS assignment.
            var rows = await database.OpenItems.AsNoTracking().Where(x => x.Direction == FinanceOpenItemDirectionCodes.Payable
                    && x.Status == FinanceOpenItemStatuses.Open && x.CurrencyId == card.CurrencyId && (fx || x.ExchangeRateText == null)
                    && x.EconomicDate != null
                    && !database.PartyBalanceAssignments.Any(a => a.Kind == FinanceBalanceAssignmentKinds.OpenItem && a.SourceId == x.Id)
                    && !database.DbsAssignments.Any(a => a.OpenItemId == x.Id && (a.Status == FinanceDbsStates.AssignmentOpen
                        || (a.Status == FinanceDbsStates.AssignmentSettled
                            && !database.Allocations.Any(z => z.Id == a.SettlementAllocationId && z.Status == FinanceAllocationStatuses.Active)
                            && !database.PaymentAllocations.Any(z => z.Id == a.SettlementAllocationId
                                && z.Status == FinanceAllocationStatuses.Active)))))
                .OrderBy(x => x.EconomicDate).ThenBy(x => x.Id).Take(maximum + 1).ToListAsync(cancellationToken);
            truncated |= rows.Count > maximum;
            foreach (var row in rows.Take(maximum))
                if (FinanceExactDecimalText.TryParsePositive(row.OutstandingAmountText, out var outstanding))
                    payableViews.Add(new FinanceCompanyCardPayableItemV1(row.Id, row.PartyId, row.CompanyAccountId, outstanding.Text,
                        row.EconomicDate!.Value, row.DueOn, row.Version.ToString(CultureInfo.InvariantCulture)));
        }
        return (items, payableViews, paymentViews, truncated);
    }

    public async Task<FinanceCompanyCardCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinanceCompanyCardV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposeCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || request is null || !ValidProposal(request))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        return await RunAsync(context, () => ProposeCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    public Task<FinanceCompanyCardCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceCompanyCardProposalV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, proposalId, request, approve: true, cancellationToken);

    public Task<FinanceCompanyCardCommandResultV1> RejectAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceCompanyCardProposalV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, proposalId, request, approve: false, cancellationToken);

    public async Task<FinanceCompanyCardCommandResultV1> RecordSpendAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceCompanyCardSpendV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || request is null || request.SpendId == Guid.Empty || request.CardId == Guid.Empty
            || request.SpentOn == default || !Amount(request.Amount) || !FreeText(request.DocumentReference, ReferenceMaximumLength)
            || !Text(request.SpenderUserId, IdentityMaximumLength) || request.ExpenseItemId == Guid.Empty
            || (request.Description is not null && !FreeText(request.Description, DescriptionMaximumLength)))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        return await RunAsync(context, () => SpendCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    public async Task<FinanceCompanyCardCommandResultV1> RecordPayableSpendAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceCompanyCardPayableSpendV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        // KK-1c: closing a supplier payable by card also needs the card
        // approval permission; one person enters it, and a cancellation restores the payable.
        if (await FenceAsync(context, FinanceAction.ApproveCompanyCard, cancellationToken) is { } approval) return Refused(context, approval);
        if (!Key(metadata) || request is null || request.SpendId == Guid.Empty || request.CardId == Guid.Empty
            || request.SpentOn == default || !Amount(request.Amount) || !FreeText(request.DocumentReference, ReferenceMaximumLength)
            || !Text(request.SpenderUserId, IdentityMaximumLength) || request.PayableOpenItemId == Guid.Empty
            || !Version(request.PayableExpectedVersion, out _)
            || (request.Description is not null && !FreeText(request.Description, DescriptionMaximumLength)))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        return await RunAsync(context, () => PayableSpendCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    public async Task<FinanceCompanyCardCommandResultV1> CancelSpendAsync(FinanceContext context, CommandMetadata metadata, Guid spendId,
        CancelFinanceCompanyCardSpendV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || spendId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || !FreeText(request.Reason, ReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        return await RunAsync(context, () => CancelSpendCoreAsync(context, metadata, spendId, request, cancellationToken), cancellationToken);
    }

    public async Task<FinanceCompanyCardCommandResultV1> CreateStatementAsync(FinanceContext context, CommandMetadata metadata,
        CreateFinanceCompanyCardStatementV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || request is null || request.StatementId == Guid.Empty || request.CardId == Guid.Empty
            || !Version(request.CardExpectedVersion, out _) || request.StatementDate == default || request.DueDate == default
            || (request.Reference is not null && !FreeText(request.Reference, ReferenceMaximumLength)))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        if (request.DueDate < request.StatementDate)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.DueBeforeStatement);
        return await RunAsync(context, () => StatementCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    public async Task<FinanceCompanyCardCommandResultV1> PayStatementAsync(FinanceContext context, CommandMetadata metadata,
        PayFinanceCompanyCardStatementV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || request is null || request.StatementId == Guid.Empty || request.ExpensePaymentId == Guid.Empty
            || !Version(request.StatementExpectedVersion, out _))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        return await RunAsync(context, () => PayCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    private Task<FinanceCompanyCardCommandResultV1> RunAsync(FinanceContext context, Func<Task<FinanceCompanyCardCommandResultV1>> core,
        CancellationToken cancellationToken) =>
        FinanceTreasuryTransaction.ExecuteAsync(database, core,
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable)),
            auditOwner, cancellationToken);

    private async Task<FinanceCompanyCardCommandResultV1> ProposeCoreAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinanceCompanyCardV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(ProposeCommand, request);
        if (await PriorAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposeCompanyCard, cancellationToken) is { } prior)
            return prior;
        if (await database.CompanyCardProposals.AsNoTracking().AnyAsync(x => x.Id == request.ProposalId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict);
        FinanceCompanyCardProposalRow row;
        var now = clock.GetUtcNow();
        if (request.Kind == FinanceCompanyCardProposalKindV1.Open)
        {
            if (await database.CompanyCards.AsNoTracking().AnyAsync(x => x.Id == request.CardId, cancellationToken))
                return Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict);
            if (await CurrencyAsync(context, request.CurrencyId!.Value, cancellationToken) is { } currency) return currency;
            if (await BankAsync(context, request.BankPartyId!.Value, request.BankCompanyAccountId!.Value, cancellationToken) is { } bank)
                return bank;
            if (await PaymentAccountAsync(context, request.PaymentBankAccountId!.Value, request.CurrencyId!.Value, cancellationToken)
                is { } account) return account;
            if (await database.CompanyCards.AsNoTracking().AnyAsync(x => x.Status == FinanceCompanyCardStates.CardActive
                    && x.BankCompanyAccountId == request.BankCompanyAccountId && x.LastFour == request.LastFour
                    && x.CurrencyId == request.CurrencyId, cancellationToken))
                return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardExists);
            row = NewProposal(context, request, request.BankPartyId!.Value, request.BankCompanyAccountId!.Value,
                request.PaymentBankAccountId!.Value, request.Label!,
                request.LastFour!, request.CurrencyId!.Value, null, now);
        }
        else
        {
            var card = await database.CompanyCards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.CardId, cancellationToken);
            if (card is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotFound);
            Version(request.CardExpectedVersion, out var expected);
            if (card.Version != expected)
                return await TerminalAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposeCompanyCard,
                    Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
            if (card.Status != FinanceCompanyCardStates.CardActive)
                return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotActive);
            row = NewProposal(context, request, card.BankPartyId, card.BankCompanyAccountId, card.PaymentBankAccountId, card.Label, card.LastFour, card.CurrencyId,
                expected, now);
        }
        if (await database.CompanyCardProposals.AsNoTracking().AnyAsync(x => x.Status == FinanceCompanyCardStates.Proposed
                && x.CardId == request.CardId, cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.AlreadyPending);
        database.CompanyCardProposals.Add(row);
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, ProposalView(row, context),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, ProposeCommand, payload, result);
        Audit(context, metadata, envelopes.Propose, ProposalEntity, row.Id, "finance.company-card.proposed.v1", "Propose", null,
            row.Version, "{}", Serialize(ProposalView(row, context) with { IsOwnProposal = false }), null,
            "Şirket kartı önerildi; onaya kadar kart değişmez");
        return await SaveAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposeCompanyCard, result, cancellationToken);
    }

    private async Task<FinanceCompanyCardCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata, Guid proposalId,
        DecideFinanceCompanyCardProposalV1 request, bool approve, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ApproveCompanyCard, cancellationToken) is { } refusal) return Refused(context, refusal);
        if (!Key(metadata) || proposalId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || (request.Reason is not null && !FreeText(request.Reason, ReasonMaximumLength)) || (!approve && request.Reason is null))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.RequestInvalid);
        return await RunAsync(context, () => DecideCoreAsync(context, metadata, proposalId, request, approve, cancellationToken),
            cancellationToken);
    }

    private async Task<FinanceCompanyCardCommandResultV1> DecideCoreAsync(FinanceContext context, CommandMetadata metadata,
        Guid proposalId, DecideFinanceCompanyCardProposalV1 request, bool approve, CancellationToken cancellationToken)
    {
        var command = approve ? ApproveCommand : RejectCommand;
        var payload = PayloadHash(command, new { proposalId, request });
        if (await PriorAsync(context, metadata, command, payload, FinanceAction.ApproveCompanyCard, cancellationToken) is { } prior)
            return prior;
        var row = await database.CompanyCardProposals.SingleOrDefaultAsync(x => x.Id == proposalId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.ProposalNotFound);
        Version(request.ExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApproveCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
        if (row.Status != FinanceCompanyCardStates.Proposed)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApproveCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.NotPending), cancellationToken);
        if (approve && string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.Denied, FinanceCompanyCardCodesV1.ApproverIsProposer);
        var now = clock.GetUtcNow();
        var before = Serialize(ProposalView(row, context) with { IsOwnProposal = false });
        var versionBefore = row.Version;
        FinanceCompanyCardRow? card = null;
        if (approve)
        {
            if (row.Kind == FinanceCompanyCardStates.Open)
            {
                if (await database.CompanyCards.AsNoTracking().AnyAsync(x => x.Id == row.CardId || (x.Status == FinanceCompanyCardStates.CardActive
                        && x.BankCompanyAccountId == row.BankCompanyAccountId && x.LastFour == row.LastFour && x.CurrencyId == row.CurrencyId),
                        cancellationToken))
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardExists);
                card = new FinanceCompanyCardRow
                {
                    Id = row.CardId, CompanyId = context.CompanyId, BankPartyId = row.BankPartyId,
                    BankCompanyAccountId = row.BankCompanyAccountId, PaymentBankAccountId = row.PaymentBankAccountId,
                    Label = row.Label, LastFour = row.LastFour,
                    CurrencyId = row.CurrencyId, LimitAmountText = row.LimitAmountText!, Status = FinanceCompanyCardStates.CardActive,
                    CreatedBy = context.ActorId, CreatedAtUtc = now, UpdatedBy = context.ActorId, UpdatedAtUtc = now, Version = 1,
                };
                database.CompanyCards.Add(card);
            }
            else
            {
                card = await database.CompanyCards.SingleOrDefaultAsync(x => x.Id == row.CardId, cancellationToken);
                if (card is null) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
                if (card.Version != row.CardExpectedVersion)
                    return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApproveCompanyCard,
                        Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
                if (card.Status != FinanceCompanyCardStates.CardActive)
                    return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotActive);
                if (row.Kind == FinanceCompanyCardStates.Close)
                {
                    // A card with spends not yet on a statement, or an unpaid statement, stays open.
                    var ledger = await LedgerAsync([card.Id], cancellationToken);
                    if (ledger.Spends.Any(x => x.Status == FinanceCompanyCardStates.SpendRecorded && x.StatementId is null)
                        || ledger.Statements.Any(x => StatementView(x, ledger) is not { IsPaid: true }))
                        return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardHasOpenBalance);
                    card.Status = FinanceCompanyCardStates.CardClosed;
                }
                else card.LimitAmountText = row.LimitAmountText!;
                card.UpdatedBy = context.ActorId;
                card.UpdatedAtUtc = now;
                card.Version = checked(card.Version + 1);
            }
            row.Status = FinanceCompanyCardStates.Approved;
        }
        else row.Status = FinanceCompanyCardStates.Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = request.Reason;
        row.Version = checked(row.Version + 1);
        FinanceCompanyCardViewV1? cardView = null;
        if (card is not null)
        {
            cardView = CardView(card, await LedgerAsync([card.Id], cancellationToken));
            if (cardView is null) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        }
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, ProposalView(row, context), cardView,
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, command, payload, result);
        var approval = Serialize(new { rule = "maker-checker", proposedBy = row.ProposedBy, decidedBy = context.ActorId,
            decision = approve ? "approved" : "rejected" });
        Audit(context, metadata, envelopes.Approve, ProposalEntity, row.Id,
            approve ? "finance.company-card.approved.v1" : "finance.company-card.rejected.v1", approve ? "Approve" : "Reject",
            versionBefore, row.Version, before, Serialize(ProposalView(row, context) with { IsOwnProposal = false }), approval,
            approve ? "Şirket kartı önerisi onaylandı; kart güncellendi" : "Şirket kartı önerisi reddedildi; kart değişmedi");
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApproveCompanyCard, result, cancellationToken);
    }

    private async Task<FinanceCompanyCardCommandResultV1> SpendCoreAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceCompanyCardSpendV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(SpendCommand, request);
        if (await PriorAsync(context, metadata, SpendCommand, payload, FinanceAction.RecordCompanyCard, cancellationToken) is { } prior)
            return prior;
        if (await database.CompanyCardSpends.AsNoTracking().AnyAsync(x => x.Id == request.SpendId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict);
        var card = await database.CompanyCards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.CardId, cancellationToken);
        if (card is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotFound);
        if (card.Status != FinanceCompanyCardStates.CardActive)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotActive);
        if (await ExpenseItemAsync(context, request.ExpenseItemId, cancellationToken) is { } item) return item;
        // #1495 inceleme: the expense stays on the slips; the type Settings
        // marks as the card statement payment closes card debt and is never a slip's expense, whatever the screen offers.
        if (await CatalogAsync(context, x => x.Id == request.ExpenseItemId && !x.IsCardStatementPayment,
                FinanceCompanyCardCodesV1.ExpenseItemIsStatementPayment, cancellationToken) is { } marked)
            return marked;
        var now = clock.GetUtcNow();
        // #1479 inceleme: a slip is never dated in the future (Europe/Istanbul business day). An earlier date than the card's
        // opening here is allowed: a card used at the bank before it is entered here still brings its open slips.
        if (!FinanceBusinessDay.TryDateOf(now, out var businessDay))
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        if (request.SpentOn > businessDay)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendDateInvalid);
        var row = new FinanceCompanyCardSpendRow
        {
            Id = request.SpendId, CompanyId = context.CompanyId, CardId = card.Id, SpentOn = request.SpentOn,
            AmountText = Canonical(request.Amount), DocumentReference = request.DocumentReference, SpenderUserId = request.SpenderUserId,
            ExpenseItemId = request.ExpenseItemId, Description = request.Description, Status = FinanceCompanyCardStates.SpendRecorded,
            CreatedBy = context.ActorId, CreatedAtUtc = now, Version = 1,
        };
        database.CompanyCardSpends.Add(row);
        // AG-078 extension: the card spend's event, in this same save.
        FinanceCompanyCardOutboxV1.SpendRecorded(database, context, card, row, null);
        var ledger = await LedgerAsync([card.Id], cancellationToken);
        ledger.Spends.Add(row);
        if (CardView(card, ledger) is not { } cardView) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, null, cardView, SpendView(row),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, SpendCommand, payload, result);
        Audit(context, metadata, envelopes.Record, SpendEntity, row.Id, "finance.company-card.spend-recorded.v1", "Record", null, row.Version,
            "{}", Serialize(SpendView(row)), null, cardView.ExceedsLimit
                ? "Kart harcaması kaydedildi; kart limiti aşıldı (uyarı)" : "Kart harcaması kaydedildi; para hareketi yok");
        return await SaveAsync(context, metadata, SpendCommand, payload, FinanceAction.RecordCompanyCard, result, cancellationToken);
    }

    /// <summary>
    /// KK-1b: a supplier invoice paid by the card. The payable item closes by the
    /// amount in the same save (as an approved offset does: outstanding down, version +1) and the spend is the card debt; no money
    /// event is written. Refused for a transferred item (the amount belongs to an assignment position) and for an item with an
    /// open DBS assignment (that line awaits the bank's payment of the same item).
    /// </summary>
    private async Task<FinanceCompanyCardCommandResultV1> PayableSpendCoreAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceCompanyCardPayableSpendV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(PayableSpendCommand, request);
        if (await PriorAsync(context, metadata, PayableSpendCommand, payload, FinanceAction.RecordCompanyCard, cancellationToken) is { } prior)
            return prior;
        if (await database.CompanyCardSpends.AsNoTracking().AnyAsync(x => x.Id == request.SpendId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict);
        var card = await database.CompanyCards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.CardId, cancellationToken);
        if (card is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotFound);
        if (card.Status != FinanceCompanyCardStates.CardActive)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotActive);
        var item = await database.OpenItems.SingleOrDefaultAsync(x => x.Id == request.PayableOpenItemId, cancellationToken);
        if (item is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PayableNotFound);
        Version(request.PayableExpectedVersion, out var expected);
        if (item.Version != expected)
            return await TerminalAsync(context, metadata, PayableSpendCommand, payload, FinanceAction.RecordCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
        if (item.Direction != FinanceOpenItemDirectionCodes.Payable || item.Status != FinanceOpenItemStatuses.Open
            || item.CurrencyId != card.CurrencyId || item.EconomicDate is not { } itemDay || request.SpentOn < itemDay)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PayableNotEligible);
        // KK-1c: a foreign payable closes by a card in its currency with
        // its realized exchange difference at the spend day's TCMB rate (the offset rule, FinanceRealizedExchangeDifferences);
        // without the Settings rate source that difference cannot be named, so the closing is refused (fail-closed).
        if (item.ExchangeRateText is not null && (rates is null || rates.TryCurrencyId == Guid.Empty))
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.RateSourceUnavailable);
        var amount = Parsed(request.Amount);
        if (!FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding))
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        if (amount.CompareTo(outstanding) > 0)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PayableExceedsOutstanding);
        if (await database.PartyBalanceAssignments.AsNoTracking().AnyAsync(x => x.Kind == FinanceBalanceAssignmentKinds.OpenItem
                && x.SourceId == item.Id, cancellationToken)
            // #1492 inceleme: a settled DBS assignment whose settling allocation was released is live again (it uses the line).
            || await database.DbsAssignments.AsNoTracking().AnyAsync(x => x.OpenItemId == item.Id
                && (x.Status == FinanceDbsStates.AssignmentOpen || (x.Status == FinanceDbsStates.AssignmentSettled
                    && !database.Allocations.Any(a => a.Id == x.SettlementAllocationId && a.Status == FinanceAllocationStatuses.Active)
                    && !database.PaymentAllocations.Any(a => a.Id == x.SettlementAllocationId
                        && a.Status == FinanceAllocationStatuses.Active))), cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PayableBusy);
        // AG-080 / Q-06: the card may not close the part of the invoice whose goods were returned and await their return invoice.
        try
        {
            await FinanceSupplierReturnPaymentCap.RequireAsync(database, supplierReturns, context.CompanyId, item, amount.Text,
                cancellationToken, accountWide: true);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return Refused(context, exception.Code == FinanceSupplierReturnPaymentCap.UnavailableCode
                ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed, exception.Code);
        }
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } afterReturns)
            return Refused(context, afterReturns);
        var now = clock.GetUtcNow();
        if (!FinanceBusinessDay.TryDateOf(now, out var businessDay))
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        if (request.SpentOn > businessDay)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendDateInvalid);
        if (await PeriodAsync(context, request.SpentOn, now, cancellationToken) is { } closed) return closed;
        var itemVersionBefore = item.Version;
        var itemBefore = item.OutstandingAmountText;
        if (await FinanceRealizedExchangeDifferences.RecordAsync(rates, FinanceRealizedExchangeDifferenceSources.CompanyCardPayable,
                context.CompanyId, request.SpendId, item, item.PartyId, item.CompanyAccountId, amount.Text, request.SpentOn,
                request.SpentOn, context.ActorId, now, cancellationToken) is { } fact)
            database.RealizedExchangeDifferences.Add(fact);
        Adjust(item, outstanding.Subtract(amount), context.ActorId, now);
        var row = new FinanceCompanyCardSpendRow
        {
            Id = request.SpendId, CompanyId = context.CompanyId, CardId = card.Id, SpentOn = request.SpentOn, AmountText = amount.Text,
            DocumentReference = request.DocumentReference, SpenderUserId = request.SpenderUserId, PayableOpenItemId = item.Id,
            Description = request.Description, Status = FinanceCompanyCardStates.SpendRecorded, CreatedBy = context.ActorId,
            CreatedAtUtc = now, Version = 1,
        };
        database.CompanyCardSpends.Add(row);
        // AG-078 extension: the supplier payable moved to the card, named with the item's version after this spend.
        FinanceCompanyCardOutboxV1.SpendRecorded(database, context, card, row, item);
        var ledger = await LedgerAsync([card.Id], cancellationToken);
        ledger.Spends.Add(row);
        if (CardView(card, ledger) is not { } cardView) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, null, cardView, SpendView(row),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, PayableSpendCommand, payload, result);
        Audit(context, metadata, envelopes.Record, SpendEntity, row.Id, "finance.company-card.payable-spend-recorded.v1", "Record", null,
            row.Version, "{}", Serialize(new { Spend = SpendView(row), OpenItemId = item.Id, ItemVersionBefore = itemVersionBefore,
                ItemVersionAfter = item.Version, OutstandingBefore = itemBefore, OutstandingAfter = item.OutstandingAmountText }), null,
            cardView.ExceedsLimit
                ? "Tedarikçi faturası kartla ödendi; borç karta geçti, para hareketi yok; kart limiti aşıldı (uyarı)"
                : "Tedarikçi faturası kartla ödendi; borç karta geçti, para hareketi yok");
        // #1496 inceleme: the approval permission is measured again right before the save, like the record permission.
        if (await FenceAsync(context, FinanceAction.ApproveCompanyCard, cancellationToken) is { } revoked)
        {
            database.ChangeTracker.Clear();
            return Refused(context, revoked);
        }
        return await SaveAsync(context, metadata, PayableSpendCommand, payload, FinanceAction.RecordCompanyCard, result, cancellationToken);
    }

    /// <summary>The item's new outstanding amount, its open/closed state and one version step (as an approved offset does).</summary>
    private static void Adjust(FinanceOpenItemRow item, FinanceExactDecimalText left, string actor, DateTimeOffset now)
    {
        item.OutstandingAmountText = left.Text;
        item.Status = left.IsZero ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open;
        item.Version = checked(item.Version + 1);
        item.UpdatedBy = actor;
        item.UpdatedAtUtc = now;
    }

    private static FinanceExactDecimalText Parsed(string amount)
    {
        FinanceExactDecimalText.TryParsePositive(amount, out var parsed);
        return parsed;
    }

    private async Task<FinanceCompanyCardCommandResultV1?> PeriodAsync(FinanceContext context, DateOnly occurredOn, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (periods is null) return Refused(context, CommandOutcome.Unavailable, "finance_period_rule_unavailable");
        var period = await periods.CheckAsync(context, occurredOn, null, now, cancellationToken);
        if (period.Outcome == RecordPeriodOutcome.Open) return null;
        return Refused(context, period.Outcome == RecordPeriodOutcome.NotOpen ? CommandOutcome.ValidationFailed
            : CommandOutcome.Unavailable, period.Code ?? "finance_period_rule_unavailable");
    }

    private async Task<FinanceCompanyCardCommandResultV1> CancelSpendCoreAsync(FinanceContext context, CommandMetadata metadata,
        Guid spendId, CancelFinanceCompanyCardSpendV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(CancelSpendCommand, new { spendId, request });
        if (await PriorAsync(context, metadata, CancelSpendCommand, payload, FinanceAction.RecordCompanyCard, cancellationToken) is { } prior)
            return prior;
        var row = await database.CompanyCardSpends.SingleOrDefaultAsync(x => x.Id == spendId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendNotFound);
        Version(request.ExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, CancelSpendCommand, payload, FinanceAction.RecordCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
        if (row.Status != FinanceCompanyCardStates.SpendRecorded)
            return await TerminalAsync(context, metadata, CancelSpendCommand, payload, FinanceAction.RecordCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.SpendNotRecorded), cancellationToken);
        if (row.StatementId is not null)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.SpendOnStatement);
        var card = await database.CompanyCards.AsNoTracking().SingleAsync(x => x.Id == row.CardId, cancellationToken);
        var now = clock.GetUtcNow();
        var before = Serialize(SpendView(row));
        var versionBefore = row.Version;
        if (!FinanceBusinessDay.TryDateOf(now, out var cancelledOn))
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        FinanceOpenItemRow? returned = null;
        if (row.PayableOpenItemId is { } payableId)
        {
            // KK-1b: the supplier's payable returns by the amount from the cancellation's business day (one version step).
            var today = cancelledOn;
            var item = await database.OpenItems.SingleOrDefaultAsync(x => x.Id == payableId, cancellationToken);
            if (item is null || item.Status is not (FinanceOpenItemStatuses.Open or FinanceOpenItemStatuses.Closed)
                || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var left)
                || !FinanceExactDecimalText.TryParsePositive(item.OriginalAmountText, out var original))
                return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
            var restored = left.Add(Parsed(row.AmountText));
            if (restored.CompareTo(original) > 0) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
            if (await PeriodAsync(context, today, now, cancellationToken) is { } closed) return closed;
            Adjust(item, restored, context.ActorId, now);
            row.CancelledOn = today;
            returned = item;
            // KK-1c: the closing's exchange difference is reversed on the cancellation day (nothing is updated or deleted).
            if (await FinanceRealizedExchangeDifferences.ReverseAsync(database, FinanceRealizedExchangeDifferenceSources.CompanyCardPayable,
                    row.Id, today, context.ActorId, now, cancellationToken) is { } reversal)
                database.RealizedExchangeDifferences.Add(reversal);
        }
        row.Status = FinanceCompanyCardStates.SpendCancelled;
        row.CancelReason = request.Reason;
        row.ClosedBy = context.ActorId;
        row.ClosedAtUtc = now;
        row.Version = checked(row.Version + 1);
        // AG-078 extension: the cancellation's counter event on its own day, naming the cancelled version.
        FinanceCompanyCardOutboxV1.SpendCancelled(database, context, card, row, returned, versionBefore, cancelledOn);
        var ledger = await LedgerAsync([card.Id], cancellationToken);
        ledger.Spends.RemoveAll(x => x.Id == row.Id);
        if (CardView(card, ledger) is not { } cardView) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, null, cardView, SpendView(row),
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, CancelSpendCommand, payload, result);
        Audit(context, metadata, envelopes.Record, SpendEntity, row.Id, "finance.company-card.spend-cancelled.v1", "Cancel", versionBefore,
            row.Version, before, Serialize(SpendView(row)), null, "Kart harcaması ekstreden önce iptal edildi");
        return await SaveAsync(context, metadata, CancelSpendCommand, payload, FinanceAction.RecordCompanyCard, result, cancellationToken);
    }

    private async Task<FinanceCompanyCardCommandResultV1> StatementCoreAsync(FinanceContext context, CommandMetadata metadata,
        CreateFinanceCompanyCardStatementV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(StatementCommand, request);
        if (await PriorAsync(context, metadata, StatementCommand, payload, FinanceAction.RecordCompanyCard, cancellationToken) is { } prior)
            return prior;
        if (await database.CompanyCardStatements.AsNoTracking().AnyAsync(x => x.Id == request.StatementId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict);
        var card = await database.CompanyCards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.CardId, cancellationToken);
        if (card is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotFound);
        Version(request.CardExpectedVersion, out var expected);
        if (card.Version != expected)
            return await TerminalAsync(context, metadata, StatementCommand, payload, FinanceAction.RecordCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
        if (card.Status != FinanceCompanyCardStates.CardActive)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.CardNotActive);
        if (await database.CompanyCardStatements.AsNoTracking().AnyAsync(x => x.CardId == card.Id
                && x.StatementDate == request.StatementDate, cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.StatementExists);
        var spends = await database.CompanyCardSpends.Where(x => x.CardId == card.Id && x.Status == FinanceCompanyCardStates.SpendRecorded
            && x.StatementId == null && x.SpentOn <= request.StatementDate).OrderBy(x => x.SpentOn).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (spends.Count == 0) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.NoSpendsToStatement);
        FinanceExactDecimalText.TryParseNonNegative("0", out var total);
        foreach (var spend in spends)
        {
            if (!FinanceExactDecimalText.TryParsePositive(spend.AmountText, out var amount))
                return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
            total = total.Add(amount);
        }
        var now = clock.GetUtcNow();
        var row = new FinanceCompanyCardStatementRow
        {
            Id = request.StatementId, CompanyId = context.CompanyId, CardId = card.Id, StatementDate = request.StatementDate,
            DueDate = request.DueDate, Reference = request.Reference, TotalAmountText = total.Text, CreatedBy = context.ActorId,
            CreatedAtUtc = now, Version = 1,
        };
        database.CompanyCardStatements.Add(row);
        foreach (var spend in spends)
        {
            spend.StatementId = row.Id;
            spend.Version = checked(spend.Version + 1);
        }
        var ledger = await LedgerAsync([card.Id], cancellationToken);
        ledger.Statements.Add(row);
        if (CardView(card, ledger) is not { } cardView || StatementView(row, ledger) is not { } statementView)
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, null, cardView, null, statementView,
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, StatementCommand, payload, result);
        Audit(context, metadata, envelopes.Record, StatementEntity, row.Id, "finance.company-card.statement-created.v1", "Create", null,
            row.Version, "{}", Serialize(statementView), null, "Kart ekstresi oluşturuldu; para hareketi yok");
        return await SaveAsync(context, metadata, StatementCommand, payload, FinanceAction.RecordCompanyCard, result, cancellationToken);
    }

    private async Task<FinanceCompanyCardCommandResultV1> PayCoreAsync(FinanceContext context, CommandMetadata metadata,
        PayFinanceCompanyCardStatementV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(PayCommand, request);
        if (await PriorAsync(context, metadata, PayCommand, payload, FinanceAction.RecordCompanyCard, cancellationToken) is { } prior)
            return prior;
        var row = await database.CompanyCardStatements.SingleOrDefaultAsync(x => x.Id == request.StatementId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.StatementNotFound);
        Version(request.StatementExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, PayCommand, payload, FinanceAction.RecordCompanyCard,
                Refused(context, CommandOutcome.VersionConflict, FinanceCompanyCardCodesV1.VersionConflict), cancellationToken);
        var card = await database.CompanyCards.AsNoTracking().SingleAsync(x => x.Id == row.CardId, cancellationToken);
        var payment = await database.ExpensePayments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.ExpensePaymentId
            && x.CompanyId == context.CompanyId, cancellationToken);
        if (payment is null) return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentNotFound);
        // DEC-FIN-015 / FNS-D9: the bank outflow is the recorded bank expense payment; a cash or rejected payment is not it.
        if (payment.Status != ExpensePaymentStatuses.Recorded || payment.SourceKind != (int)ExpensePaymentSourceKind.Bank
            || await database.ExpensePaymentRejections.AsNoTracking().AnyAsync(x => x.PaymentId == payment.Id, cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentNotBankRecorded);
        if (payment.RecordedAtUtc is not { } recordedAt)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentNotBankRecorded);
        // #1479 inceleme: a record-first payment counts only once its four-eyes record approval is given (E-35).
        if (payment.RecordApproval is not null && payment.RecordApproval != ExpensePaymentRecordApprovals.Approved)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentAwaitingApproval);
        if (payment.CurrencyId != card.CurrencyId)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentCurrencyMismatch);
        // #1479 inceleme: only an outflow from the card's approved payment account pays its statement.
        if (payment.TreasuryAccountId != card.PaymentBankAccountId)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentFromOtherAccount);
        // kural (option A): only an expense payment of the one expense type Settings marks as the
        // card statement payment links; the expense itself stays on the slips (no double expense).
        if (await StatementPaymentItemAsync(context, payment.ExpenseItemId, cancellationToken) is { } item) return item;
        if (recordedAt < row.CreatedAtUtc)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentBeforeStatement);
        if (await database.CompanyCardStatementPayments.AsNoTracking().AnyAsync(x => x.ExpensePaymentId == payment.Id, cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentAlreadyLinked);
        var ledger = await LedgerAsync([card.Id], cancellationToken);
        if (StatementView(row, ledger) is not { } beforeView || !FinanceExactDecimalText.TryParseNonNegative(beforeView.OpenAmount, out var open)
            || !FinanceExactDecimalText.TryParsePositive(payment.AmountText, out var paid))
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        if (paid.CompareTo(open) > 0)
            return Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentExceedsBalance);
        var now = clock.GetUtcNow();
        var link = new FinanceCompanyCardStatementPaymentRow
        {
            CompanyId = context.CompanyId, StatementId = row.Id, ExpensePaymentId = payment.Id, AmountText = paid.Text,
            CreatedBy = context.ActorId, CreatedAtUtc = now,
        };
        database.CompanyCardStatementPayments.Add(link);
        var versionBefore = row.Version;
        row.Version = checked(row.Version + 1);
        row.LastPaymentBy = context.ActorId;
        row.LastPaymentAtUtc = now;
        ledger.Payments.Add(link);
        ledger.EffectivePayments.Add(payment.Id);
        if (CardView(card, ledger) is not { } cardView || StatementView(row, ledger) is not { } statementView)
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        var result = new FinanceCompanyCardCommandResultV1(CommandOutcome.Succeeded, null, null, cardView, null, statementView,
            OriginalCorrelationId: context.CorrelationId);
        AddCommand(context, metadata, PayCommand, payload, result);
        Audit(context, metadata, envelopes.Record, StatementEntity, row.Id, "finance.company-card.statement-paid.v1", "Pay", versionBefore,
            row.Version, Serialize(beforeView), Serialize(statementView), null,
            "Kart ekstresine kayıtlı banka masraf ödemesi bağlandı; ikinci para hareketi yok");
        return await SaveAsync(context, metadata, PayCommand, payload, FinanceAction.RecordCompanyCard, result, cancellationToken);
    }

    /// <summary>The cards' recorded spends, statements, payment links and which linked payments still count.</summary>
    private sealed record Ledger(List<FinanceCompanyCardSpendRow> Spends, List<FinanceCompanyCardStatementRow> Statements,
        List<FinanceCompanyCardStatementPaymentRow> Payments, HashSet<Guid> EffectivePayments);

    private async Task<Ledger> LedgerAsync(Guid[] cardIds, CancellationToken cancellationToken)
    {
        if (cardIds.Length == 0) return new Ledger([], [], [], []);
        var spends = await database.CompanyCardSpends.AsNoTracking().Where(x => cardIds.Contains(x.CardId)
            && x.Status == FinanceCompanyCardStates.SpendRecorded).ToListAsync(cancellationToken);
        var statements = await database.CompanyCardStatements.AsNoTracking().Where(x => cardIds.Contains(x.CardId)).ToListAsync(cancellationToken);
        var statementIds = statements.Select(x => x.Id).ToArray();
        var payments = await database.CompanyCardStatementPayments.AsNoTracking().Where(x => statementIds.Contains(x.StatementId))
            .ToListAsync(cancellationToken);
        var paymentIds = payments.Select(x => x.ExpensePaymentId).ToArray();
        var bank = (int)ExpensePaymentSourceKind.Bank;
        var effective = await database.ExpensePayments.AsNoTracking().Where(x => paymentIds.Contains(x.Id)
                && x.Status == ExpensePaymentStatuses.Recorded && x.SourceKind == bank
                && (x.RecordApproval == null || x.RecordApproval == ExpensePaymentRecordApprovals.Approved)
                && !database.ExpensePaymentRejections.Any(r => r.PaymentId == x.Id))
            .Select(x => x.Id).ToListAsync(cancellationToken);
        return new Ledger(spends, statements, payments, effective.ToHashSet());
    }

    /// <summary>Usage = recorded spends − effective statement payments; null when a stored figure is not exact (fail-closed).</summary>
    private static FinanceCompanyCardViewV1? CardView(FinanceCompanyCardRow card, Ledger ledger)
    {
        if (!FinanceExactDecimalText.TryParsePositive(card.LimitAmountText, out var limit)
            || !FinanceExactDecimalText.TryParseNonNegative("0", out var spent)
            || !FinanceExactDecimalText.TryParseNonNegative("0", out var paid)) return null;
        foreach (var spend in ledger.Spends.Where(x => x.CardId == card.Id && x.Status == FinanceCompanyCardStates.SpendRecorded))
        {
            if (!FinanceExactDecimalText.TryParsePositive(spend.AmountText, out var amount)) return null;
            spent = spent.Add(amount);
        }
        var statementIds = ledger.Statements.Where(x => x.CardId == card.Id).Select(x => x.Id).ToHashSet();
        foreach (var payment in ledger.Payments.Where(x => statementIds.Contains(x.StatementId) && ledger.EffectivePayments.Contains(x.ExpensePaymentId)))
        {
            if (!FinanceExactDecimalText.TryParsePositive(payment.AmountText, out var amount)) return null;
            paid = paid.Add(amount);
        }
        if (paid.CompareTo(spent) > 0) return null;
        var used = spent.Subtract(paid);
        var exceeds = used.CompareTo(limit) > 0;
        var remaining = exceeds ? "-" + used.Subtract(limit).Text : limit.Subtract(used).Text;
        return new FinanceCompanyCardViewV1(card.Id, card.CompanyId, card.BankPartyId, card.BankCompanyAccountId, card.PaymentBankAccountId,
            card.Label, card.LastFour,
            card.CurrencyId, limit.Text, used.Text, remaining, exceeds, (FinanceCompanyCardStatusV1)card.Status,
            card.Version.ToString(CultureInfo.InvariantCulture));
    }

    private static FinanceCompanyCardStatementViewV1? StatementView(FinanceCompanyCardStatementRow row, Ledger ledger)
    {
        if (!FinanceExactDecimalText.TryParsePositive(row.TotalAmountText, out var total)
            || !FinanceExactDecimalText.TryParseNonNegative("0", out var paid)) return null;
        var links = ledger.Payments.Where(x => x.StatementId == row.Id).OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.ExpensePaymentId).ToArray();
        var views = new List<FinanceCompanyCardStatementPaymentViewV1>();
        foreach (var link in links)
        {
            if (!FinanceExactDecimalText.TryParsePositive(link.AmountText, out var amount)) return null;
            var effective = ledger.EffectivePayments.Contains(link.ExpensePaymentId);
            if (effective) paid = paid.Add(amount);
            views.Add(new FinanceCompanyCardStatementPaymentViewV1(link.ExpensePaymentId, amount.Text, effective, link.CreatedAtUtc));
        }
        if (paid.CompareTo(total) > 0) return null;
        var open = total.Subtract(paid);
        return new FinanceCompanyCardStatementViewV1(row.Id, row.CompanyId, row.CardId, row.StatementDate, row.DueDate, row.Reference,
            total.Text, paid.Text, open.Text, open.IsZero, views, row.Version.ToString(CultureInfo.InvariantCulture));
    }

    internal static FinanceCompanyCardProposalViewV1 ProposalView(FinanceCompanyCardProposalRow row, FinanceContext context) =>
        new FinanceCompanyCardProposalViewV1(row.Id, row.CompanyId, row.CardId, (FinanceCompanyCardProposalKindV1)row.Kind, row.BankPartyId,
            row.BankCompanyAccountId, row.PaymentBankAccountId, row.Label, row.LastFour, row.CurrencyId, row.LimitAmountText,
            row.CardExpectedVersion?.ToString(CultureInfo.InvariantCulture), row.Reason, (FinanceCompanyCardProposalStatusV1)row.Status,
            string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal), row.ProposedAtUtc, row.DecidedAtUtc,
            row.DecisionReason, row.Version.ToString(CultureInfo.InvariantCulture));

    internal static FinanceCompanyCardSpendViewV1 SpendView(FinanceCompanyCardSpendRow row) => new FinanceCompanyCardSpendViewV1(row.Id,
        row.CompanyId, row.CardId, row.SpentOn, row.AmountText, row.DocumentReference, row.SpenderUserId, row.ExpenseItemId,
        row.PayableOpenItemId,
        row.Description, row.StatementId, (FinanceCompanyCardSpendStatusV1)row.Status, row.CancelReason,
        row.Version.ToString(CultureInfo.InvariantCulture));

    private FinanceCompanyCardProposalRow NewProposal(FinanceContext context, ProposeFinanceCompanyCardV1 request, Guid bankParty,
        Guid bankAccount, Guid paymentAccount, string label, string lastFour, Guid currency, long? expected, DateTimeOffset now) => new FinanceCompanyCardProposalRow
    {
        Id = request.ProposalId, CompanyId = context.CompanyId, CardId = request.CardId, Kind = (int)request.Kind, BankPartyId = bankParty,
        BankCompanyAccountId = bankAccount, PaymentBankAccountId = paymentAccount, Label = label, LastFour = lastFour, CurrencyId = currency, CardExpectedVersion = expected,
        LimitAmountText = request.Kind == FinanceCompanyCardProposalKindV1.Close ? null : Canonical(request.LimitAmount!),
        Reason = request.Reason, Status = FinanceCompanyCardStates.Proposed, ProposedBy = context.ActorId, ProposedAtUtc = now, Version = 1,
    };

    private static bool ValidProposal(ProposeFinanceCompanyCardV1 request)
    {
        if (request.ProposalId == Guid.Empty || request.CardId == Guid.Empty || !Enum.IsDefined(request.Kind)
            || !FreeText(request.Reason, ReasonMaximumLength)) return false;
        return request.Kind switch
        {
            FinanceCompanyCardProposalKindV1.Open => request.CardExpectedVersion is null && request.BankPartyId is { } bank && bank != Guid.Empty
                && request.BankCompanyAccountId is { } account && account != Guid.Empty
                && request.PaymentBankAccountId is { } payFrom && payFrom != Guid.Empty && FreeText(request.Label, LabelMaximumLength)
                && request.LastFour is { Length: 4 } lastFour && lastFour.All(char.IsAsciiDigit)
                && request.CurrencyId is { } currency && currency != Guid.Empty && Amount(request.LimitAmount),
            FinanceCompanyCardProposalKindV1.ChangeLimit => Version(request.CardExpectedVersion, out _) && Amount(request.LimitAmount)
                && CardFieldsAbsent(request),
            FinanceCompanyCardProposalKindV1.Close => Version(request.CardExpectedVersion, out _) && request.LimitAmount is null
                && CardFieldsAbsent(request),
            _ => false,
        };
    }

    private static bool CardFieldsAbsent(ProposeFinanceCompanyCardV1 request) => request.BankPartyId is null
        && request.BankCompanyAccountId is null && request.PaymentBankAccountId is null && request.Label is null && request.LastFour is null && request.CurrencyId is null;

    private static string Canonical(string amount)
    {
        FinanceExactDecimalText.TryParsePositive(amount, out var parsed);
        return parsed.Text;
    }

    private Task<FinanceCompanyCardCommandResultV1?> ExpenseItemAsync(FinanceContext context, Guid itemId,
        CancellationToken cancellationToken) =>
        CatalogAsync(context, x => x.Id == itemId, FinanceCompanyCardCodesV1.ExpenseItemInvalid, cancellationToken);

    /// <summary>kural: the Settings expense type marked as the card statement payment.</summary>
    private Task<FinanceCompanyCardCommandResultV1?> StatementPaymentItemAsync(FinanceContext context, Guid itemId,
        CancellationToken cancellationToken) =>
        CatalogAsync(context, x => x.Id == itemId && x.IsCardStatementPayment, FinanceCompanyCardCodesV1.PaymentNotStatementItem,
            cancellationToken);

    private async Task<FinanceCompanyCardCommandResultV1?> CatalogAsync(FinanceContext context, Func<ExpenseItemView, bool> match,
        string missing, CancellationToken cancellationToken)
    {
        ReadResult<ExpenseItemCatalogView> catalog;
        try { catalog = await expenseItems.ReadAsync(context, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { catalog = new ReadResult<ExpenseItemCatalogView>(ReadOutcome.Unavailable, null); }
        if (await FenceAsync(context, FinanceAction.RecordCompanyCard, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (catalog.Outcome == ReadOutcome.Denied) return Refused(context, CommandOutcome.Denied);
        if (catalog.Outcome != ReadOutcome.Found || catalog.Resource is null)
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        return catalog.Resource.Items.Any(match) ? null : Refused(context, CommandOutcome.ValidationFailed, missing);
    }

    private async Task<FinanceCompanyCardCommandResultV1?> CurrencyAsync(FinanceContext context, Guid currencyId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MoneyCurrencyCandidateV1> candidates;
        try
        {
            candidates = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                await currencies.GetMoneyCurrencyCandidatesAsync(CurrencyOperation, cancellationToken));
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, FinanceAction.ProposeCompanyCard, cancellationToken) is { } fenced) return Refused(context, fenced);
            return exception.Code == "settings_access_denied" ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        }
        if (await FenceAsync(context, FinanceAction.ProposeCompanyCard, cancellationToken) is { } after) return Refused(context, after);
        return candidates.Any(x => x.CurrencyId == currencyId) ? null
            : Refused(context, CommandOutcome.ValidationFailed, "currency_not_a_candidate");
    }

    /// <summary>The issuing bank's party account, read through Counterparty ownership (fail-closed).</summary>
    /// <summary>Our approved, money-movement-eligible treasury bank account in the card's currency (the account the bank debits).</summary>
    private async Task<FinanceCompanyCardCommandResultV1?> PaymentAccountAsync(FinanceContext context, Guid accountId, Guid currencyId,
        CancellationToken cancellationToken)
    {
        var account = await database.BankAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == accountId, cancellationToken);
        return account is null || account.Status != FinanceBankAccountService.Approved || account.MoneyMovementEligible != true
            || account.CurrencyId != currencyId
            ? Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.PaymentBankAccountNotAvailable)
            : null;
    }

    private async Task<FinanceCompanyCardCommandResultV1?> BankAsync(FinanceContext context, Guid partyId, Guid accountId,
        CancellationToken cancellationToken)
    {
        if (parties is null) return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        FinanceCreditLenderAnswerV1? answer;
        try { answer = await parties.ReadAsync(context.CompanyId, partyId, accountId, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException) { answer = null; }
        if (await FenceAsync(context, FinanceAction.ProposeCompanyCard, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (answer is null || answer.CompanyId != context.CompanyId || answer.PartyId != partyId
            || answer.CompanyPartyAccountId != accountId || answer.Status == FinanceCreditLenderStatusV1.Unavailable)
            return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable);
        return answer.Status == FinanceCreditLenderStatusV1.Available ? null
            : Refused(context, CommandOutcome.ValidationFailed, FinanceCompanyCardCodesV1.BankNotAvailable);
    }

    private async Task<FinanceCompanyCardCommandResultV1?> PriorAsync(FinanceContext context, CommandMetadata metadata, string command,
        string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var key = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await database.CompanyCardCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.KeyHash == key, cancellationToken);
        if (prior is null) return null;
        if (await FenceAsync(context, action, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return Refused(context, CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinanceCompanyCardCommandResultV1>(prior.ResultJson, Json) ?? throw new JsonException();
            return stored with { Replayed = true };
        }
        catch (JsonException) { return Refused(context, CommandOutcome.Unavailable, FinanceCompanyCardCodesV1.Unavailable); }
    }

    private void AddCommand(FinanceContext context, CommandMetadata metadata, string command, string payload,
        FinanceCompanyCardCommandResultV1 result) =>
        database.CompanyCardCommands.Add(new FinanceCompanyCardCommandRow
        {
            CompanyId = context.CompanyId, CommandName = command, KeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId, PayloadHash = payload, ResultJson = JsonSerializer.Serialize(result, Json),
        });

    private async Task<FinanceCompanyCardCommandResultV1> TerminalAsync(FinanceContext context, CommandMetadata metadata, string command,
        string payload, FinanceAction action, FinanceCompanyCardCommandResultV1 refusal, CancellationToken cancellationToken)
    {
        database.ChangeTracker.Clear();
        AddCommand(context, metadata, command, payload, refusal);
        return await SaveAsync(context, metadata, command, payload, action, refusal, cancellationToken);
    }

    private async Task<FinanceCompanyCardCommandResultV1> SaveAsync(FinanceContext context, CommandMetadata metadata, string command,
        string payload, FinanceAction action, FinanceCompanyCardCommandResultV1 result, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, action, cancellationToken) is { } fenced)
        {
            database.ChangeTracker.Clear();
            return Refused(context, fenced);
        }
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(database)) throw;
            database.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, command, payload, action, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, "concurrent_change");
        }
        return result;
    }

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, string entity, Guid id,
        string eventType, string operation, long? versionBefore, long versionAfter, string before, string after,
        string? approvalContextJson, string reason) =>
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventType, entity, id.ToString("D"), operation, versionBefore,
            versionAfter, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes, before, after, reason,
            approvalContextJson, AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress,
            envelope.UserAgent, context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private async Task<CommandOutcome?> FenceAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return CommandOutcome.Denied;
        foreach (var required in new[] { action, FinanceAction.ReadCompanyCards }.Distinct())
        {
            var decision = await permissions.CheckAsync(context, required, null, cancellationToken);
            if (!Same(context)) return CommandOutcome.Denied;
            if (decision != PermissionDecision.Allowed)
                return decision == PermissionDecision.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable;
        }
        return null;
    }

    private async Task<ReadOutcome?> ReadFenceAsync(FinanceContext context, CancellationToken cancellationToken) =>
        await FenceAsync(context, FinanceAction.ReadCompanyCards, cancellationToken) switch
        {
            null => null,
            CommandOutcome.Denied => ReadOutcome.Denied,
            _ => ReadOutcome.Unavailable,
        };

    private bool Same(FinanceContext context) => context is not null && company.IsResolved
        && company.CompanyId == context.CompanyId && context.CompanyId != Guid.Empty && user.IsAuthenticated
        && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId)
        && Text(context.ActorId, IdentityMaximumLength) && Text(context.CorrelationId, IdentityMaximumLength)
        && (context.CausationId is null || Text(context.CausationId, IdentityMaximumLength));

    private static bool Key(CommandMetadata? metadata) => metadata is not null && Text(metadata.IdempotencyKey, IdentityMaximumLength);

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();

    /// <summary>A user-written free text (label, document, description, reason, statement reference): never a whole card number.</summary>
    private static bool FreeText(string? value, int maximum) => Text(value, maximum) && !HoldsCardNumber(value!);

    /// <summary>
    /// #1479 inceleme: only the last four digits of a card are ever stored, so a free text that carries a whole card number
    /// (15-19 digits, spaces or dashes allowed between them, passing the Luhn check) is refused. Shorter runs (an e-invoice
    /// number's 13 digits, a slip's authorisation code) are not card numbers and pass.
    /// </summary>
    internal static bool HoldsCardNumber(string value)
    {
        var digits = new List<int>();
        for (var i = 0; i <= value.Length; i++)
        {
            var c = i < value.Length ? value[i] : '\0';
            if (char.IsAsciiDigit(c)) { digits.Add(c - '0'); continue; }
            if ((c == ' ' || c == '-') && digits.Count > 0 && i + 1 < value.Length && char.IsAsciiDigit(value[i + 1])) continue;
            if (digits.Count >= 15 && digits.Count <= 19 && Luhn(digits)) return true;
            digits.Clear();
        }
        return false;
    }

    private static bool Luhn(List<int> digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Count; i++)
        {
            var d = digits[digits.Count - 1 - i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }

    private static bool Amount(string? value) =>
        value is { Length: > 0 and <= AmountMaximumLength } && FinanceExactDecimalText.TryParsePositive(value, out _);

    private static bool Version(string? text, out long version)
    {
        version = 0;
        return text is { Length: > 0 and <= 19 } && text[0] != '0' && text.All(char.IsAsciiDigit)
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1;
    }

    internal static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    private static FinanceCompanyCardCommandResultV1 Refused(FinanceContext context, CommandOutcome outcome, string? code = null) =>
        new FinanceCompanyCardCommandResultV1(outcome, code, OriginalCorrelationId: context?.CorrelationId);
}

public sealed record FinanceCompanyCardEnvelopes(FinanceAuditEnvelope Propose, FinanceAuditEnvelope Approve, FinanceAuditEnvelope Record);
