using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// İP-15 (Sinan, 20 December, "Taslağa döndür") on real SQL: a waiting claim returns to Draft by its owner or a manager,
/// its approval starts over under the matrix of its new submission, and its history and receipts stay. SENTETIK data only.
/// </summary>
public sealed partial class FinanceExpenseClaimSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_waiting_claim_returns_to_draft_starts_the_approval_over_and_keeps_its_history_and_receipts()
    {
        await using var run = await Run.StartAsync();
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "10"));
        var claimId = await SubmittedOwnClaimAsync(run, "return");
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await first.Service.DecideAsync(first.Context,
                new("SENTETIK-rt-1"), new(claimId, "2", true, null), default)).Resource!.Status);

        // The recorded matrix is re-versioned: the second step waits (8fc071c) until the claim returns to draft.
        run.Matrix = Matrix(4, null, ("SENTETIK-MUDUR", 2, "10"));
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
            Assert.Equal(FinanceExpenseClaimCodesV1.SecondStepUnverifiable, (await manager.Service.DecideAsync(manager.Context,
                new("SENTETIK-rt-2"), new(claimId, "3", true, null), default)).Code);

        // Only the owner or a manager returns it, against its version, with a reason.
        await using (var stranger = run.Open(OtherUser, Own))
            Assert.NotEqual(CommandOutcome.Succeeded, (await stranger.Service.ReturnToDraftAsync(stranger.Context,
                new("SENTETIK-rt-3"), new(claimId, "3", "SENTETIK"), default)).Outcome);
        await using (var approverOnly = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Denied, (await approverOnly.Service.ReturnToDraftAsync(approverOnly.Context,
                new("SENTETIK-rt-4"), new(claimId, "3", "SENTETIK"), default)).Outcome);
        const string events = "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.expense-claim.returned-to-draft.v1'";
        var lines = await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimLines WHERE ClaimId = '{claimId}'");
        var hash = await run.ScalarAsync<string>($"SELECT TOP 1 ReceiptSha256 FROM finance.ExpenseClaimLines WHERE ClaimId = '{claimId}'");
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.VersionConflict, (await clerk.Service.ReturnToDraftAsync(clerk.Context,
                new("SENTETIK-rt-5"), new(claimId, "2", "SENTETIK"), default)).Outcome);
            Assert.Equal(FinanceExpenseClaimCodesV1.RequestInvalid, (await clerk.Service.ReturnToDraftAsync(clerk.Context,
                new("SENTETIK-rt-6"), new(claimId, "3", " "), default)).Code);
            Assert.Equal(0, await run.ScalarAsync<int>(events));

            var returned = await clerk.Service.ReturnToDraftAsync(clerk.Context, new("SENTETIK-rt-7"),
                new(claimId, "3", "SENTETIK matris değişti"), default);
            Assert.Equal((CommandOutcome.Succeeded, FinanceExpenseClaimStatusV1.Draft, "4"),
                (returned.Outcome, returned.Resource!.Status, returned.Resource.Version));
            var replay = await clerk.Service.ReturnToDraftAsync(clerk.Context with { CorrelationId = "SENTETIK-rt-retry" },
                new("SENTETIK-rt-7"), new(claimId, "3", "SENTETIK matris değişti"), default);
            Assert.True(replay.Replayed);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(events));
        Assert.Equal(1, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaims WHERE Id = '{claimId}' AND Status = 0 "
            + "AND SubmittedBy IS NULL AND FirstApprovedBy IS NULL AND ApprovalPolicyId IS NULL AND ApprovalPolicyVersion IS NULL"));
        Assert.Equal(lines, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimLines WHERE ClaimId = '{claimId}'"));

        // The receipt stays on the claim: another claim still cannot use the same content.
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            var draft = Draft(Guid.NewGuid(), null, receipt: true) with { EmployeeId = Colleague };
            draft = draft with { Lines = [draft.Lines[0] with { Receipt = draft.Lines[0].Receipt! with { Sha256 = hash } }] };
            Assert.Equal(FinanceExpenseClaimCodesV1.ReceiptReused,
                (await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-rt-8"), draft, default)).Code);
        }

        // Resubmitted, the approval starts over under the current matrix: the former first approver may decide again.
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SubmitAsync(clerk.Context, new("SENTETIK-rt-9"),
                new(claimId, "4", "SENTETIK yeniden gönder"), default)).Outcome);
        await using (var first = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await first.Service.DecideAsync(first.Context,
                new("SENTETIK-rt-10"), new(claimId, "5", true, null), default)).Resource!.Status);
        Assert.Equal(4L, await run.ScalarAsync<long>($"SELECT ApprovalPolicyVersion FROM finance.ExpenseClaims WHERE Id = '{claimId}'"));
        await using (var manager = run.Open(ManagerUser, [Approve], ["SENTETIK-MUDUR"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await manager.Service.DecideAsync(manager.Context,
                new("SENTETIK-rt-11"), new(claimId, "6", true, null), default)).Resource!.Status);

        // A decided claim does not return to draft.
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(FinanceExpenseClaimCodesV1.StatusInvalid, (await clerk.Service.ReturnToDraftAsync(clerk.Context,
                new("SENTETIK-rt-12"), new(claimId, "7", "SENTETIK"), default)).Code);
    }

    [SqlServerFact]
    public async Task A_submitter_of_an_earlier_round_stays_excluded_after_a_return_to_draft_in_the_command_and_the_inbox()
    {
        await using var run = await Run.StartAsync();
        var claimId = Guid.NewGuid();
        await using (var clerk = run.Open(ClerkUser, Own))
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-hx-1"),
                Draft(claimId, null, receipt: true), default)).Outcome);
        // M holds manage and approve and submits on the employee's behalf (M never saved the draft).
        await using (var manager = run.Open(FinanceUser, [Manage, Approve], ["SENTETIK"]))
            Assert.Equal(CommandOutcome.Succeeded, (await manager.Service.SubmitAsync(manager.Context, new("SENTETIK-hx-2"),
                new(claimId, "1", "SENTETIK gönder"), default)).Outcome);
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ReturnToDraftAsync(clerk.Context, new("SENTETIK-hx-3"),
                new(claimId, "2", "SENTETIK düzelt"), default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SubmitAsync(clerk.Context, new("SENTETIK-hx-4"),
                new(claimId, "3", "SENTETIK yeniden"), default)).Outcome);
        }
        await using (var manager = run.Open(FinanceUser, [Manage, Approve], ["SENTETIK"]))
        {
            var answer = await manager.Service.DecideAsync(manager.Context, new("SENTETIK-hx-5"), new(claimId, "4", true, null), default);
            Assert.Equal((CommandOutcome.Denied, FinanceExpenseClaimCodesV1.DeciderExcluded), (answer.Outcome, answer.Code));
            var inbox = new GoymenERP.BuildingBlocks.Work.WorkInboxSourceContextV1(Company, FinanceUser.ToString("D"), "SENTETIK-inbox", null);
            Assert.True(Assert.Single((await manager.Inbox.ListPendingAsync(inbox, 10, default)).Items!).Excludes(FinanceUser.ToString("D")));
        }
        // The returner of an earlier round is excluded as well; an uninvolved holder decides.
        await using (var other = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Approved, (await other.Service.DecideAsync(other.Context, new("SENTETIK-hx-6"),
                new(claimId, "4", true, null), default)).Resource!.Status);
    }

    [SqlServerFact]
    public async Task A_receipt_dropped_by_a_later_revision_stays_bound_to_its_claim()
    {
        await using var run = await Run.StartAsync();
        var claimId = await SubmittedOwnClaimAsync(run, "bound");
        var hash = await run.ScalarAsync<string>($"SELECT TOP 1 ReceiptSha256 FROM finance.ExpenseClaimLines WHERE ClaimId = '{claimId}'");
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ReturnToDraftAsync(clerk.Context, new("SENTETIK-bd-1"),
                new(claimId, "2", "SENTETIK fiş değişti"), default)).Outcome);
            // The new revision carries another receipt; the first one is no longer on the claim's current lines.
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-bd-2"),
                Draft(claimId, "3", receipt: true), default)).Outcome);
        }
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM finance.ExpenseClaimLines l JOIN finance.ExpenseClaims c "
            + $"ON c.Id = l.ClaimId AND c.LinesRevision = l.Revision WHERE c.Id = '{claimId}' AND l.ReceiptSha256 = '{hash}'"));
        await using (var finance = run.Open(FinanceUser, Manage))
        {
            var draft = Draft(Guid.NewGuid(), null, receipt: true) with { EmployeeId = Colleague };
            draft = draft with { Lines = [draft.Lines[0] with { Receipt = draft.Lines[0].Receipt! with { Sha256 = hash } }] };
            Assert.Equal(FinanceExpenseClaimCodesV1.ReceiptReused,
                (await finance.Service.SaveDraftAsync(finance.Context, new("SENTETIK-bd-3"), draft, default)).Code);
        }
        // The claim itself may take its own receipt back.
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            var back = Draft(claimId, "4", receipt: true);
            back = back with { Lines = [back.Lines[0] with { Receipt = back.Lines[0].Receipt! with { Sha256 = hash } }] };
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-bd-4"), back, default)).Outcome);
        }
    }

    [SqlServerFact]
    public async Task Only_a_waiting_claim_returns_and_a_raised_amount_is_decided_under_the_current_matrix()
    {
        await using var run = await Run.StartAsync();
        // A draft, a rejected and a withdrawn claim do not return to draft.
        var draftId = Guid.NewGuid();
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-st-1"),
                Draft(draftId, null, receipt: true), default)).Outcome);
            Assert.Equal(FinanceExpenseClaimCodesV1.StatusInvalid, (await clerk.Service.ReturnToDraftAsync(clerk.Context,
                new("SENTETIK-st-2"), new(draftId, "1", "SENTETIK"), default)).Code);
        }
        var rejectedId = await SubmittedOwnClaimAsync(run, "st-rejected");
        await using (var approver = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.Rejected, (await approver.Service.DecideAsync(approver.Context,
                new("SENTETIK-st-3"), new(rejectedId, "2", false, "SENTETIK ret"), default)).Resource!.Status);
        var withdrawnId = await SubmittedOwnClaimAsync(run, "st-withdrawn");
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.WithdrawAsync(clerk.Context, new("SENTETIK-st-4"),
                new(withdrawnId, "2", "SENTETIK"), default)).Outcome);
            foreach (var (id, version) in new[] { (rejectedId, "3"), (withdrawnId, "3") })
                Assert.Equal(FinanceExpenseClaimCodesV1.StatusInvalid, (await clerk.Service.ReturnToDraftAsync(clerk.Context,
                    new($"SENTETIK-st-{id:N}"), new(id, version, "SENTETIK"), default)).Code);
        }

        // Below the step-2 threshold the claim is one step; returned and raised above it, the resubmission asks for two.
        run.Matrix = Matrix(("SENTETIK-MUDUR", 2, "20"));
        var raisedId = await SubmittedOwnClaimAsync(run, "raised");
        await using (var clerk = run.Open(ClerkUser, Own))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.ReturnToDraftAsync(clerk.Context, new("SENTETIK-rs-1"),
                new(raisedId, "2", "SENTETIK tutar eksik"), default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SaveDraftAsync(clerk.Context, new("SENTETIK-rs-2"),
                Draft(raisedId, "3", receipt: true, amounts: ["25"]), default)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await clerk.Service.SubmitAsync(clerk.Context, new("SENTETIK-rs-3"),
                new(raisedId, "4", "SENTETIK yeniden"), default)).Outcome);
        }
        await using (var approver = run.Open(ApproverA, [Approve], ["SENTETIK"]))
            Assert.Equal(FinanceExpenseClaimStatusV1.FirstApproved, (await approver.Service.DecideAsync(approver.Context,
                new("SENTETIK-rs-4"), new(raisedId, "5", true, null), default)).Resource!.Status);
    }

    [SqlServerFact]
    public async Task A_return_racing_an_approval_stores_exactly_one_of_them()
    {
        await using var run = await Run.StartAsync();
        var claimId = await SubmittedOwnClaimAsync(run, "race-return");
        await using var clerk = run.Open(ClerkUser, Own);
        await using var approver = run.Open(ApproverA, [Approve], ["SENTETIK"]);
        var answers = await Task.WhenAll(
            Task.Run(() => clerk.Service.ReturnToDraftAsync(clerk.Context, new("SENTETIK-rr-1"), new(claimId, "2", "SENTETIK"), default)),
            Task.Run(() => approver.Service.DecideAsync(approver.Context, new("SENTETIK-rr-2"), new(claimId, "2", true, null), default)));
        Assert.Single(answers, answer => answer.Outcome == CommandOutcome.Succeeded);
        Assert.All(answers.Where(answer => answer.Outcome != CommandOutcome.Succeeded),
            answer => Assert.Contains(answer.Outcome, new[] { CommandOutcome.VersionConflict, CommandOutcome.Unavailable }));
        Assert.Equal(3L, await run.ScalarAsync<long>($"SELECT Version FROM finance.ExpenseClaims WHERE Id = '{claimId}'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpenseClaimCommands "
            + "WHERE CommandName IN (N'finance.expense-claim.return-to-draft.v1', N'finance.expense-claim.decide.v1')"));
    }
}
