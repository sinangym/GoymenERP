namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// The opening gate of the normal draft approval. It runs at the Accounting Manager's approval and again, on the current facts, inside
/// the General Manager's own transaction, because that decision is the one that writes the opening journal.
/// </summary>
public sealed partial class NormalJournalDraftServiceV1
{
    /// <summary>
    /// Q-19 Şekil B: an opening draft is approved only when its gate is clear: the approved
    /// opening row still exists, no opening journal is posted in its currency, Inventory has no non-opening
    /// movement and every control-account scope of its currency is Equal (trial balance + draft ↔ sub-ledger,
    /// tolerance 0). A refusal is a 409 that records neither a journal nor a command; a host without the gate
    /// or an unreadable Inventory cannot approve one (503). It runs after the policy check, inside the owned approval
    /// boundary.
    /// Null = not an opening draft, or its gate is clear and the fences are held until the caller's transaction ends.
    /// </summary>
    private async Task<AccountingApiResult<NormalJournalDraftViewV1>?> OpeningRefusalAsync(NormalJournalDraftRecordV1 snapshot,
        string permission, Guid actor, Guid company, ApprovalHold stockFence, CancellationToken cancellationToken)
    {
        if (!AccountingOpeningJournalV1.IsOpeningPurpose(snapshot.Request.Source.PostingPurpose))
        {
            return null;
        }

        // ROL-D14 (locked) is held by the store before any posting; an opening draft's preparer is refused
        // here already with the same 403, so the gate never reads sub-ledger figures for them.
        if (snapshot.PreparedByUserId == actor)
        {
            return Denied<NormalJournalDraftViewV1>();
        }

        if (openingGate is null)
        {
            return OpeningUnavailable();
        }

        // ASSUMPTION-YOLD259-2: until this transaction ends no opening record of Finance commits between the gate's reads and the
        // journal; the writer waits and then reads the opening as released. It is taken before this transaction reads the
        // ledger, so a second approval waits here and then meets the posted journal instead of deadlocking with it.
        if (openingRelease is null || !await openingRelease.HoldAsync(company, cancellationToken))
        {
            return OpeningUnavailable();
        }

        var opening = await openingGate.CheckAsync(company, snapshot, cancellationToken);
        await FenceAsync(permission, actor, cancellationToken, company);
        // YOL-D151 proje rule (1): whoever chose or changed a Mikro code's purpose does not approve the
        // opening (the same 403 as ROL-D14's preparer; nothing is recorded).
        if (opening.StockPurposeChooserIds.Contains(actor))
        {
            return Denied<NormalJournalDraftViewV1>();
        }

        if (!opening.CanApprove)
        {
            return await OpeningRefusedAsync(permission, company, opening, actor, cancellationToken);
        }

        // Q-19 v2.4: the gate's Inventory reads and this approval's save are
        // separate steps, so the approval holds Inventory's stock fence (no stock write of the company commits
        // while it is held) and re-reads, under it, the non-opening movements and the stock value. A new
        // movement or any change of the compared stock value stops it (409, nothing recorded); a fence that
        // cannot be held or read answers 503. A host without the fence cannot approve an opening draft (503).
        if (openingStockFence is null)
        {
            return OpeningUnavailable();
        }

        await stockFence.DisposeAsync();
        var held = await openingStockFence.EnterAsync(company, cancellationToken);
        stockFence.Held = held;
        await FenceAsync(permission, actor, cancellationToken, company);
        if (AccountingOpeningStockFenceRuleV1.Refusal(opening, held.Answer) is { } changed)
        {
            return await OpeningRefusedAsync(permission, company, changed, actor, cancellationToken);
        }

        // The total can stay the same while its split over the stock accounts moved (a cost decision without a movement), and
        // Finance may have committed since the first read: so the whole gate is read once more, right before the save.
        var again = await openingGate.CheckAsync(company, snapshot, cancellationToken);
        await FenceAsync(permission, actor, cancellationToken, company);
        if (again.StockPurposeChooserIds.Contains(actor))
        {
            return Denied<NormalJournalDraftViewV1>();
        }

        if (AccountingOpeningStockFenceRuleV1.Changed(opening, again) is { } moved)
        {
            return await OpeningRefusedAsync(permission, company, moved, actor, cancellationToken);
        }

        return null;
    }

    private async Task<AccountingApiResult<NormalJournalDraftViewV1>> OpeningRefusedAsync(string permission, Guid company,
        AccountingOpeningJournalCheckV1 opening, Guid actor, CancellationToken cancellationToken)
    {
        // Q-19 v2: Inventory could not be read (not migrated, schema missing, read failed, fence not held): retry later
        // (503), never a 500 and never a guessed "no movement". YOL-D151: the same for the per-code split.
        if (opening.Refusals.Contains(AccountingOpeningJournalCodesV1.StockMovementUnavailable)
            || opening.Refusals.Contains(AccountingOpeningJournalCodesV1.StockGroupUnavailable)
            || opening.Refusals.Contains(AccountingOpeningJournalCodesV1.CutoffUnavailable)
            || opening.Refusals.Contains(AccountingOpeningJournalCodesV1.ForeignItemsUnavailable)
            || opening.Refusals.Contains(AccountingOpeningJournalCodesV1.BatchLinesUnavailable))
        {
            return OpeningUnavailable();
        }

        // The approver sees what stops it on the 409 itself; the scopes and amounts only with the separate
        // reconciliation read name, otherwise only each item's kind and status.
        var figures = await HasPermissionAsync(AccountingSubledgerReconciliationPermissionNamesV1.Read, actor,
                          cancellationToken)
                      && companyContext.CompanyId == company;
        await FenceAsync(permission, actor, cancellationToken, company);
        return new AccountingApiResult<NormalJournalDraftViewV1>(AccountingApiStatus.Conflict, null, false,
            opening.Refusals[0])
        {
            OpeningRefusal = AccountingOpeningJournalRefusalV1.Of(opening, figures),
        };
    }

    private static AccountingApiResult<NormalJournalDraftViewV1> OpeningUnavailable() =>
        new(AccountingApiStatus.Unavailable, null, false, null);

    /// <summary>
    /// Null when the draft may be approved; its source then stays held until this approval's transaction has ended.
    /// </summary>
    private async Task<AccountingApiResult<NormalJournalDraftViewV1>?> SourceRefusalAsync(NormalJournalDraftRecordV1 draft, ApprovalHold hold,
        CancellationToken cancellationToken)
    {
        await hold.DisposeAsync();
        var held = await sources.HoldAsync(draft, cancellationToken);
        hold.Held = held;
        return NormalJournalDraftApprovalSourceV1.Refusal(held);
    }

    /// <summary>
    /// What one approval holds in another module (an opening draft Inventory's stock fence, any other sourced draft its source); released
    /// only after the approval's transaction has ended.
    /// </summary>
    private sealed class ApprovalHold : IAsyncDisposable
    {
        public IAsyncDisposable? Held { get; set; }

        public async Task<AccountingApiResult<T>> WhileHeldAsync<T>(Task<AccountingApiResult<T>> approval) where T : class
        {
            try
            {
                return await approval;
            }
            finally
            {
                await DisposeAsync();
            }
        }

        public async ValueTask DisposeAsync()
        {
            var held = Held;
            Held = null;
            if (held is not null)
            {
                await held.DisposeAsync();
            }
        }
    }

    /// <summary>Leaves the General Manager's transaction with the gate's answer; nothing of the decision is stored.</summary>
    private sealed class OpeningRefusedException(AccountingApiResult<NormalJournalDraftViewV1> answer) : Exception
    {
        public AccountingApiResult<NormalJournalDraftViewV1> Answer { get; } = answer;
    }
}
