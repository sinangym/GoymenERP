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
}
