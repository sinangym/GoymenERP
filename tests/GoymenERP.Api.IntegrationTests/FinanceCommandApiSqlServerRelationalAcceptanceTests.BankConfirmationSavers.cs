using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 inceleme (P3-1/S3, mutation-proven gap): the bank number of a receipt is never confirmed by a person who saved its draft
/// IN BETWEEN — not its creator, not its last saver, but someone whose save the creator then saved over. Only the receipt's
/// command receipts know that person; the people rule reads them. SENTETIK.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_person_who_saved_the_receipt_draft_in_between_never_confirms_its_bank_number()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(ThirdUser, CompanyA, [.. SaverGrants, FinancePermissionNames.ReceiptApprove]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        using var middle = run.Client(ThirdUser, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        // Proposer saves, ThirdUser saves over it, Proposer saves again: ThirdUser is neither the creator nor the last saver.
        var receipt = await ReceiptDraftAsync(recorder, bank, "s02-sv-1");
        string version;
        using (var revised = await middle.SendAsync(Post(FinanceEndpoints.DraftsPath, "s02-sv-2", Guid.NewGuid().ToString("N"),
                   Save(bank, Party, receipt.Id, receipt.Version))))
        {
            Assert.Equal(HttpStatusCode.OK, revised.StatusCode);
            version = (await Json(revised)).GetProperty("resource").GetProperty("source").GetProperty("version").GetString()!;
        }
        using (var again = await recorder.SendAsync(Post(FinanceEndpoints.DraftsPath, "s02-sv-3", Guid.NewGuid().ToString("N"),
                   Save(bank, Party, receipt.Id, version))))
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ReceiptDrafts WHERE Id = @id AND CreatedBy <> @m AND UpdatedBy <> @m", ("@id", receipt.Id), ("@m", ThirdUser)));

        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, "SV-1", null,
            new DateOnly(2026, 9, 18)), "s02-sv-n", HttpStatusCode.OK);
        await DecisionAsync(middle, confirmation, "1", true, null, "s02-sv-c-middle", HttpStatusCode.UnprocessableEntity,
            FinanceBankConfirmationCodesV1.ActorExcluded);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @c AND Status = 1",
            ("@c", confirmation)));
        // inceleme S02 P3-a: the same people list refuses the in-between saver's opening of a reuse. The row is turned into a
        // requested reuse past the service (SENTETIK) only to reach the people check, which comes before the reuse rules, and is
        // turned back before the control below.
        const string AskReuse = "UPDATE finance.BankConfirmations SET ReuseRequested = @r, UseSequence = @u WHERE Id = @c; SELECT @@ROWCOUNT;";
        Assert.Equal(1, await run.ScalarAsync<int>(AskReuse, ("@r", true), ("@u", 1), ("@c", confirmation)));
        using (var reopen = await middle.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{confirmation:D}/reuse-opening", "s02-sv-open",
                   Guid.NewGuid().ToString("N"), new ReopenFinanceBankConfirmationForReuseV1(confirmation, "1", "SENTETIK yeniden kullanım"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, reopen.StatusCode);
            Assert.Equal(FinanceBankConfirmationCodesV1.ActorExcluded, (await Json(reopen)).GetProperty("code").GetString());
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @c AND ReuseOpened = 1",
            ("@c", confirmation)));
        Assert.Equal(1, await run.ScalarAsync<int>(AskReuse, ("@r", false), ("@u", 0), ("@c", confirmation)));
        // Control: a person with no save of the draft confirms the same number.
        await DecisionAsync(checker, confirmation, "1", true, null, "s02-sv-c", HttpStatusCode.OK);

        // inceleme S02 P3-a: the same people list refuses the in-between saver's revocation of the confirmed number.
        using (var revoke = await middle.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{confirmation:D}/revocation", "s02-sv-rv",
                   Guid.NewGuid().ToString("N"), new RevokeFinanceBankConfirmationV1(confirmation, "2", "SENTETIK geri al"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, revoke.StatusCode);
            Assert.Equal(FinanceBankConfirmationCodesV1.ActorExcluded, (await Json(revoke)).GetProperty("code").GetString());
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @c AND Status = 2",
            ("@c", confirmation)));
    }

    [SqlServerFact]
    public async Task A_person_who_revised_the_manual_bank_payment_draft_never_confirms_its_bank_number()
    {
        // S02 delta (a): a reviser of the payment draft is on its preparer side (FNS-D118) — the number's confirmation is refused
        // as the two-person rule's (422, actor excluded), and a person with no part in the draft confirms it.
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        // Recording a manual payment's number needs the payment's decision permission; the preparer holds both here.
        await run.GrantAsync(Proposer, CompanyA, [.. ManualPaymentPreparerGrants, .. ManualPaymentDeciderGrants]);
        await run.GrantAsync(ThirdUser, CompanyA, [.. ManualPaymentPreparerGrants, .. ManualPaymentDeciderGrants]);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var preparer = run.Client(Proposer, CompanyA);
        using var reviser = run.Client(ThirdUser, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var payment = await PaymentDraftAsync(preparer, bank, "s02-mp-rv");
        using (var revised = await reviser.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "s02-mp-rv-e", Guid.NewGuid().ToString("N"),
                   PaymentSave(bank, null) with { PaymentId = payment, ExpectedVersion = "1" })))
            Assert.Equal(HttpStatusCode.OK, revised.StatusCode);

        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(preparer, new(confirmation, FinanceBankSourceV1.ManualPayment, payment, bank, "MP-RV-1", null,
            new DateOnly(2026, 9, 18)), "s02-mp-rv-n", HttpStatusCode.OK);
        await DecisionAsync(reviser, confirmation, "1", true, null, "s02-mp-rv-c1", HttpStatusCode.UnprocessableEntity,
            FinanceBankConfirmationCodesV1.ActorExcluded);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @c AND Status = 1",
            ("@c", confirmation)));
        await DecisionAsync(checker, confirmation, "1", true, null, "s02-mp-rv-c2", HttpStatusCode.OK);
    }

    [SqlServerFact]
    public async Task A_receipt_whose_savers_cannot_be_read_makes_the_decision_unavailable_and_writes_nothing()
    {
        // S02 delta (b) and review P3-2: a stored save answer without its outcome (as one written before outcomes were stored
        // would be) leaves the receipt's people unknown; the decision answers 503 — never "actor excluded" for a person who is
        // not — and nothing changes.
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var receipt = await ReceiptDraftAsync(recorder, bank, "s02-un-1");
        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, "UN-1", null,
            new DateOnly(2026, 9, 18)), "s02-un-n", HttpStatusCode.OK);
        Assert.Equal(1, await run.ScalarAsync<int>("UPDATE finance.Commands SET ResultJson = N'{}' WHERE DraftId = @id AND CommandName = @n; "
            + "SELECT @@ROWCOUNT;", ("@id", receipt.Id), ("@n", GoymenERP.Modules.Finance.Infrastructure.ReceiptDraftService.SaveDraftCommand)));

        using (var unknown = await checker.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{confirmation:D}/decision", "s02-un-c",
                   Guid.NewGuid().ToString("N"), new DecideFinanceBankConfirmationV1(confirmation, "1", true, null))))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unknown.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @c AND Status = 1 AND Version = 1",
            ("@c", confirmation)));
    }
}
