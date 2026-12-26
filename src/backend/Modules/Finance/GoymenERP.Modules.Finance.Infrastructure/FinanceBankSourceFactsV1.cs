using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// S02: one bank leg of a source as its owner will ask the bank evidence to prove it at its final step. <c>RecordAction</c>
/// and <c>DecideAction</c> are the source's own names (no new permission name: the record side enters the bank number, the
/// approve side confirms it; a source with one name uses it for both, and the confirmer is still another person).
/// </summary>
internal sealed record FinanceBankLegV1(FinanceBankTransactionRequestV1 Facts, FinanceAction RecordAction, FinanceAction DecideAction);

/// <summary>
/// S02: the bank legs of a source, built exactly as the source's final step builds the facts it passes to
/// <c>FinanceBankTransactionClaimV1.VerifyAndStageAsync</c> (same account, currency, amount text, date, direction). A leg the
/// source would not claim (cash, a zero POS net) is not listed. Null when the source does not exist in the company.
/// Each source kind is added here with its own SQL fact; a kind not yet listed answers null (no confirmation can be made).
/// </summary>
internal static class FinanceBankSourceFactsV1
{
    private static readonly JsonSerializerOptions CreditJson = FinanceJson.CreateOptions();

    /// <param name="requested">
    /// The account and date the confirmation names. Only a cheque/note leg uses them: its final command chooses the collection
    /// account (customer instrument) and the date (both) itself, so the leg is the instrument's amount on that account and day.
    /// </param>
    internal static async Task<IReadOnlyList<FinanceBankLegV1>?> LegsAsync(FinanceDbContext db, Guid companyId,
        FinanceBankSourceV1 kind, Guid sourceId, (Guid BankAccountId, DateOnly TransactionOn, string? Amount, FinanceBankDirectionV1? Direction)? requested,
        CancellationToken token)
    {
        switch (kind)
        {
            case FinanceBankSourceV1.Receipt:
            {
                var row = await db.ReceiptDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is null) return null;
                if (row.TreasuryKind == TreasuryKinds.Cash) return [];
                var amount = row.PosBankNetAmountText ?? row.AmountText;
                if (!FinanceExactDecimalText.TryParseNonNegative(amount, out var exact) || exact.Unscaled.Sign <= 0) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, row.TreasuryAccountId, row.CurrencyId, amount,
                    row.OccurredOn, FinanceBankDirectionV1.Incoming, kind, row.Id), FinanceAction.Record, FinanceAction.ApproveRecordedReceipt)];
            }
            case FinanceBankSourceV1.ManualPayment:
            {
                var row = await db.ManualBankPayments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is null) return null;
                if (row.TreasuryKind == TreasuryKinds.Cash) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, row.TreasuryAccountId, row.CurrencyId,
                    row.AmountText, row.OccurredOn, FinanceBankDirectionV1.Outgoing, kind, row.Id),
                    FinanceAction.RecordManualBankPayment, FinanceAction.ApproveManualBankPayment)];
            }
            case FinanceBankSourceV1.ExpensePayment:
            {
                var row = await db.ExpensePayments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is null) return null;
                if (row.SourceKind != ExpensePaymentSourceKinds.Bank) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, row.TreasuryAccountId, row.CurrencyId,
                    row.AmountText, row.OccurredOn, FinanceBankDirectionV1.Outgoing, kind, row.Id),
                    FinanceAction.RecordExpensePayment, FinanceAction.ApproveExpensePayment)];
            }
            case FinanceBankSourceV1.CreditMovement:
            {
                var row = await db.CreditMovements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is null) return null;
                // The approval claims the source's bank effect exactly as the movement service reads it (FinanceJson options).
                var source = JsonSerializer.Deserialize<CreditMovementProposeV1>(row.SourceJson, CreditJson);
                if (source?.BankEffect is not { } bank) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, bank.BankAccountId, row.CurrencyId, bank.Amount,
                    source.TransactionDate, source.Kind == CreditMovementKindV1.Drawdown ? FinanceBankDirectionV1.Incoming : FinanceBankDirectionV1.Outgoing,
                    kind, row.Id), FinanceAction.ProposeCredit, FinanceAction.ApproveCredit)];
            }
            case FinanceBankSourceV1.InstrumentCollection:
            {
                var row = await db.CustomerInstruments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is null) return null;
                if (requested is not { } chosen
                    || !await db.BankAccounts.AsNoTracking().AnyAsync(x => x.Id == chosen.BankAccountId && x.CurrencyId == row.CurrencyId, token))
                    return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, chosen.BankAccountId, row.CurrencyId, row.AmountText,
                    chosen.TransactionOn, FinanceBankDirectionV1.Incoming, kind, row.Id),
                    FinanceAction.CollectCustomerInstrument, FinanceAction.CollectCustomerInstrument)];
            }
            case FinanceBankSourceV1.GivenInstrumentPayment:
            {
                var row = await db.GivenInstruments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is null) return null;
                if (requested is not { } chosen) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, row.BankAccountId, row.CurrencyId, row.AmountText,
                    chosen.TransactionOn, FinanceBankDirectionV1.Outgoing, kind, row.Id),
                    FinanceAction.PayGivenInstrument, FinanceAction.PayGivenInstrument)];
            }
            case FinanceBankSourceV1.EmployeeAdvanceMovement:
            {
                // FNS-D258 (S02 virman pattern): the movement id is chosen before the record; a recorded bank movement's leg is its
                // own, before the record the leg is the one the confirmation names (amount and direction on a bank account in that
                // account's currency); the record then claims it (payment outgoing, refund incoming).
                var row = await db.EmployeeAdvanceMovements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is not null)
                {
                    // FNS-D249: a receivable opening moved no money; it has no bank leg.
                    if (row.SourceKind != ExpensePaymentSourceKinds.Bank || row.Kind == FinanceEmployeeAdvanceMovementKinds.Receivable) return [];
                    return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, row.TreasuryAccountId, row.CurrencyId,
                        row.AmountText, row.OccurredOn, row.Kind == FinanceEmployeeAdvanceMovementKinds.Payment
                            ? FinanceBankDirectionV1.Outgoing : FinanceBankDirectionV1.Incoming, kind, row.Id),
                        FinanceAction.RecordExpensePayment, FinanceAction.ApproveExpensePayment)];
                }
                if (requested is not { Amount: { } advanceAmount, Direction: { } advanceDirection } advanceLeg
                    || !FinanceExactDecimalText.TryParseNonNegative(advanceAmount, out var advanceExact) || advanceExact.Unscaled.Sign <= 0)
                    return [];
                var advanceAccount = await db.BankAccounts.AsNoTracking().Where(x => x.Id == advanceLeg.BankAccountId)
                    .Select(x => (Guid?)x.CurrencyId).SingleOrDefaultAsync(token);
                if (advanceAccount is not { } advanceCurrency) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, advanceLeg.BankAccountId, advanceCurrency,
                    advanceAmount, advanceLeg.TransactionOn, advanceDirection, kind, sourceId),
                    FinanceAction.RecordExpensePayment, FinanceAction.ApproveExpensePayment)];
            }
            case FinanceBankSourceV1.TreasuryTransfer:
            {
                // S02 (A): a recorded virman's legs are its own; before the commit the leg is the one the confirmation names (the
                // client chose the virman id), on a bank account in that account's currency, so each number is confirmed first.
                var row = await db.CashTransfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == sourceId, token);
                if (row is not null)
                {
                    var legs = new List<FinanceBankLegV1>();
                    if (row.SourceKind == CashTransferAccountKinds.Bank)
                        legs.Add(new(new(companyId, row.SourceAccountId, row.SourceCurrencyId, row.SourceAmountText, row.OccurredOn,
                            FinanceBankDirectionV1.Outgoing, kind, row.Id), FinanceAction.CommitCashTransfer, FinanceAction.CommitCashTransfer));
                    if (row.TargetKind == CashTransferAccountKinds.Bank)
                        legs.Add(new(new(companyId, row.TargetAccountId, row.TargetCurrencyId, row.TargetAmountText, row.OccurredOn,
                            FinanceBankDirectionV1.Incoming, kind, row.Id), FinanceAction.CommitCashTransfer, FinanceAction.CommitCashTransfer));
                    return legs;
                }
                if (requested is not { Amount: { } amount, Direction: { } direction } chosen
                    || !FinanceExactDecimalText.TryParseNonNegative(amount, out var exact) || exact.Unscaled.Sign <= 0)
                    return [];
                var account = await db.BankAccounts.AsNoTracking().Where(x => x.Id == chosen.BankAccountId)
                    .Select(x => (Guid?)x.CurrencyId).SingleOrDefaultAsync(token);
                if (account is not { } currency) return [];
                return [new FinanceBankLegV1(new FinanceBankTransactionRequestV1(companyId, chosen.BankAccountId, currency, amount,
                    chosen.TransactionOn, direction, kind, sourceId), FinanceAction.CommitCashTransfer, FinanceAction.CommitCashTransfer)];
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// inceleme / P2-B: who prepared or recorded the source a
    /// bank number proves; none of them confirms, rejects, reopens or revokes the number, and the number's confirmer never finalises
    /// it (the claim reads this list again). A cheque/note's receiver or issuer and its last editor count; the person collecting or
    /// paying it is the one finalising it. A virman not yet committed has nobody here apart from the one who enters the number.
    /// inceleme-N1 (FNS-D118): every person whose draft save succeeded counts too — the payments' revisers
    /// (<see cref="FinanceDraftRevisers"/>) and every saver of a receipt draft (its stored save commands), not only its creator
    /// and last editor. Null when a stored save answer cannot be read: the caller then refuses as unavailable (fail closed).
    /// </summary>
    internal static async Task<IReadOnlyList<string>?> PeopleAsync(FinanceDbContext db, Guid companyId, FinanceBankSourceV1 kind,
        Guid sourceId, CancellationToken token)
    {
        IReadOnlyList<string>? revisers = kind switch
        {
            FinanceBankSourceV1.Receipt => await ReceiptSaversAsync(db, companyId, sourceId, token),
            FinanceBankSourceV1.ManualPayment => Flatten(await FinanceDraftRevisers.ManualBankPaymentsAsync(db, companyId, [sourceId], token), sourceId),
            FinanceBankSourceV1.ExpensePayment => Flatten(await FinanceDraftRevisers.ExpensePaymentsAsync(db, companyId, [sourceId], token), sourceId),
            // FNS-D258 inceleme: everyone whose save of the advance draft succeeded is on its preparer side (FNS-D118).
            FinanceBankSourceV1.EmployeeAdvanceMovement => await db.EmployeeAdvanceMovements.AsNoTracking().Where(x => x.Id == sourceId)
                    .Select(x => (Guid?)x.AdvanceId).SingleOrDefaultAsync(token) is { } advanceId
                ? await AdvanceSaversAsync(db, companyId, advanceId, token)
                : [],
            _ => [],
        };
        if (revisers is null) return null;
        IEnumerable<string?> people = kind switch
        {
            FinanceBankSourceV1.Receipt => await db.ReceiptDrafts.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.CreatedBy, x.UpdatedBy, x.RecordedBy }).SingleOrDefaultAsync(token) ?? [],
            FinanceBankSourceV1.ManualPayment => await db.ManualBankPayments.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.PreparedBy, x.RecordedBy }).SingleOrDefaultAsync(token) ?? [],
            FinanceBankSourceV1.ExpensePayment => await db.ExpensePayments.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.PreparedBy, x.RecordedBy }).SingleOrDefaultAsync(token) ?? [],
            FinanceBankSourceV1.CreditMovement => await db.CreditMovements.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.ProposedBy }).SingleOrDefaultAsync(token) ?? [],
            FinanceBankSourceV1.TreasuryTransfer => await db.CashTransfers.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.RecordedBy }).SingleOrDefaultAsync(token) ?? [],
            FinanceBankSourceV1.InstrumentCollection => await db.CustomerInstruments.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.ReceivedBy, x.UpdatedBy }).SingleOrDefaultAsync(token) ?? [],
            FinanceBankSourceV1.GivenInstrumentPayment => await db.GivenInstruments.AsNoTracking().Where(x => x.Id == sourceId)
                .Select(x => new[] { x.IssuedBy, x.UpdatedBy }).SingleOrDefaultAsync(token) ?? [],
            // FNS-D258: the movement's recorder and the advance's preparer, approver and employee (as user); none before the record
            // (the record itself refuses a confirmer from the advance's side, the claim the recorder).
            FinanceBankSourceV1.EmployeeAdvanceMovement => await (from movement in db.EmployeeAdvanceMovements.AsNoTracking()
                    join advance in db.EmployeeAdvances.AsNoTracking() on movement.AdvanceId equals advance.Id
                    where movement.Id == sourceId
                    select new[] { movement.RecordedBy, advance.PreparedBy, advance.ApprovedBy,
                        advance.EmployeeUserId == null ? null : advance.EmployeeUserId.ToString() })
                .SingleOrDefaultAsync(token) ?? [],
            _ => [],
        };
        return [.. people.Concat(revisers).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct(StringComparer.Ordinal)];
    }

    private static IReadOnlyList<string>? Flatten(IReadOnlyDictionary<Guid, IReadOnlyList<string>>? map, Guid sourceId) =>
        map is null ? null : map.TryGetValue(sourceId, out var actors) ? actors : [];

    /// <summary>Every actor whose save of the receipt draft succeeded (its stored command answers); null when one cannot be read.</summary>
    /// <summary>
    /// FNS-D258 inceleme: the actors whose save of the employee advance draft succeeded (its command receipts); null when a
    /// stored answer cannot be read (fail closed).
    /// </summary>
    internal static async Task<IReadOnlyList<string>?> AdvanceSaversAsync(FinanceDbContext db, Guid companyId, Guid advanceId,
        CancellationToken token) =>
        SucceededActors(await db.EmployeeAdvanceCommands.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CommandName == FinanceEmployeeAdvanceServiceV1.SaveCommand && x.AdvanceId == advanceId)
            .Select(x => new ValueTuple<string, string>(x.ActorId, x.ResultJson)).ToListAsync(token));

    private static async Task<IReadOnlyList<string>?> ReceiptSaversAsync(FinanceDbContext db, Guid companyId, Guid draftId, CancellationToken token) =>
        SucceededActors(await db.Commands.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CommandName == ReceiptDraftService.SaveDraftCommand && x.DraftId == draftId)
            .Select(x => new ValueTuple<string, string>(x.ActorId, x.ResultJson)).ToListAsync(token));

    private static IReadOnlyList<string>? SucceededActors(IReadOnlyList<(string ActorId, string ResultJson)> rows)
    {
        var actors = new List<string>();
        foreach (var row in rows)
        {
            bool succeeded;
            try
            {
                using var json = JsonDocument.Parse(row.ResultJson);
                if (!json.RootElement.TryGetProperty("outcome", out var outcome)) return null;
                succeeded = outcome.ValueKind == JsonValueKind.String
                    ? outcome.GetString() == nameof(CommandOutcome.Succeeded)
                    : outcome.ValueKind == JsonValueKind.Number && outcome.GetInt32() == (int)CommandOutcome.Succeeded;
            }
            catch (JsonException)
            {
                return null;
            }

            if (succeeded && !string.IsNullOrWhiteSpace(row.ActorId)) actors.Add(row.ActorId);
        }

        return actors;
    }

    /// <summary>
    /// S02: whether a source still stands as a money fact. A rejected or reversed source no longer holds
    /// its bank number for the bank's reuse; every other source (pending, recorded, or a kind without a reversal here) is live, so
    /// one number is never bound to two live records.
    /// </summary>
    internal static async Task<bool> IsLiveAsync(FinanceDbContext db, FinanceBankSourceV1 kind, Guid sourceId, CancellationToken token) => kind switch
    {
        FinanceBankSourceV1.Receipt => !await db.ReceiptRejections.AsNoTracking().AnyAsync(x => x.OriginalSourceId == sourceId, token)
            && !await db.ReversalProposals.AsNoTracking().AnyAsync(x => x.OriginalSourceId == sourceId
                && x.Status == ReversalProposalStatuses.Approved, token),
        FinanceBankSourceV1.ManualPayment => !await db.OutgoingMoneyEventReversals.AsNoTracking().AnyAsync(x => x.PaymentId == sourceId, token),
        // FNS-D249: a payment rejected into its payee's receivable still left the bank; only a reversal frees its number.
        FinanceBankSourceV1.ExpensePayment => !await db.ExpensePaymentRejections.AsNoTracking().AnyAsync(x => x.PaymentId == sourceId
            && x.Disposition == ExpensePaymentRejectionDispositions.Reversal, token),
        FinanceBankSourceV1.CreditMovement => !await db.CreditMovements.AsNoTracking().AnyAsync(x => x.Id == sourceId
            && (x.ReversedByMovementId != null || x.Status == 3), token),
        // A virman stands until its rejection reverses it.
        FinanceBankSourceV1.TreasuryTransfer => !await db.CashTransferDecisions.AsNoTracking().AnyAsync(x => x.TransferId == sourceId
            && x.Decision == CashTransferDecisions.Rejected, token),
        // FNS-D258: a bank advance movement stands until its rejection reverses it.
        FinanceBankSourceV1.EmployeeAdvanceMovement => !await db.EmployeeAdvanceMovements.AsNoTracking().AnyAsync(x => x.Id == sourceId
            && x.Status == FinanceEmployeeAdvanceMovementStatuses.Rejected, token),
        _ => true,
    };
}
