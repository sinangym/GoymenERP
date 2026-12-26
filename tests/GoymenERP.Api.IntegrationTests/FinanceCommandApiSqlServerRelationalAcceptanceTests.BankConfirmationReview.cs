using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// inceleme of S02 (7c0c5e0a) on SQL Server with the production bank evidence issuer. P1-1: the reuse exception no longer pierces
/// the number's uniqueness (a reuse needs an earlier confirmed use; a reused number stands for its plain form; one standing use per
/// number, line and use sequence in the database). P2-1: look-alike numbers are shown to the confirmer, never refused. P2-3: the
/// confirmer is neither the number's recorder nor the source's preparer, in the service and in the database. P2-4: a confirmed
/// number whose source took no bank effect is revoked by another person with a reason. Every identity, number and amount is SENTETIK.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    private const int UniqueIndexViolation = 2601;
    private const int CheckViolation = 547;

    [SqlServerFact]
    public async Task A_reuse_needs_an_earlier_confirmed_use_and_a_number_stands_once_whatever_its_case_in_the_service_and_the_database()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        var first = await ReceiptDraftAsync(recorder, bank, "s02-c1-a");
        var second = await ReceiptDraftAsync(recorder, bank, "s02-c1-b");

        // R1: a "reuse" of a number never used before is refused and stores nothing (the review's hole: FRESH-1 by reuse, then
        // fresh-1 plainly, gave two live receipts).
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, first.Id, bank, "FRESH-1", null, day, RequestReuse: true),
            "s02-c1-reuse", HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.ReuseNotNeeded);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations"));
        // Entered plainly it stands; the same number in another case is the same number and is refused for the second receipt.
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, first.Id, bank, "FRESH-1", null, day), "s02-c1-plain",
            HttpStatusCode.OK);
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, second.Id, bank, "fresh-1", null, day), "s02-c1-lower",
            HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberUsed);
        // Its reuse is refused too while the first receipt still stands.
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, second.Id, bank, "fresh-1", null, day, RequestReuse: true),
            "s02-c1-live", HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberLive);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo = N'FRESH-1' AND UseSequence = 0"));

        // The database alone: a second standing record of the same number, line and use is refused by UX_BankConfirmations_StandingUse
        // (a NULL line counts as one line); a reuse has its own use sequence; a second record of that use is refused as well.
        const string Copy = """
            INSERT INTO finance.BankConfirmations (Id, CompanyId, Version, SourceKind, SourceId, BankAccountId, CurrencyId, AmountText, TransactionOn,
                Direction, ReferenceNo, [LineNo], Status, ReuseRequested, ReuseOpened, RecordedBy, RecordedAtUtc, UseSequence, LooseKey)
            SELECT NEWID(), CompanyId, 1, SourceKind, @source, BankAccountId, CurrencyId, AmountText, TransactionOn, Direction, ReferenceNo, [LineNo],
                1, @reuse, 0, RecordedBy, RecordedAtUtc, @use, LooseKey
            FROM finance.BankConfirmations WHERE ReferenceNo = N'FRESH-1' AND UseSequence = 0;
            SELECT @@ROWCOUNT;
            """;
        var plain = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(Copy, ("@source", second.Id), ("@reuse", false), ("@use", 0)));
        Assert.Equal(UniqueIndexViolation, plain.Number);
        Assert.Contains("UX_BankConfirmations_StandingUse", plain.Message, StringComparison.Ordinal);
        Assert.Equal(1, await run.ScalarAsync<int>(Copy, ("@source", second.Id), ("@reuse", true), ("@use", 1)));
        var again = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(Copy, ("@source", Guid.NewGuid()), ("@reuse", true), ("@use", 1)));
        Assert.Equal(UniqueIndexViolation, again.Number);
        // A plain record carries use 0, a reuse a positive one (CK_BankConfirmations_Reuse).
        var mixed = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(Copy, ("@source", Guid.NewGuid()), ("@reuse", false), ("@use", 2)));
        Assert.Equal(CheckViolation, mixed.Number);
    }

    [SqlServerFact]
    public async Task A_reuse_whose_earlier_confirmed_use_is_gone_is_neither_opened_nor_confirmed()
    {
        // inceleme-c: the opening and the confirmation of a reuse read the earlier confirmed use again; when it is gone (the rows
        // below are turned into reuses past the service, with no earlier use on the account) both refuse with reuse_not_needed and
        // the confirmation is rejected openly, never left standing.
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        var opened = Guid.NewGuid();
        var asked = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(opened, FinanceBankSourceV1.Receipt, (await ReceiptDraftAsync(recorder, bank, "s02-p3c-a")).Id, bank,
            "REU-1", null, day), "s02-p3c-na", HttpStatusCode.OK);
        await ConfirmationAsync(recorder, new(asked, FinanceBankSourceV1.Receipt, (await ReceiptDraftAsync(recorder, bank, "s02-p3c-b")).Id, bank,
            "REU-2", null, day), "s02-p3c-nb", HttpStatusCode.OK);
        await run.ScalarAsync<int>("""
            UPDATE finance.BankConfirmations SET ReuseRequested = 1, UseSequence = 1,
                ReuseOpened = CASE WHEN Id = @opened THEN 1 ELSE 0 END,
                ReuseReason = CASE WHEN Id = @opened THEN N'SENTETIK' END,
                ReuseOpenedBy = CASE WHEN Id = @opened THEN N'SENTETIK-opener' END
            WHERE Id IN (@opened, @asked);
            SELECT @@ROWCOUNT;
            """, ("@opened", opened), ("@asked", asked));

        await DecisionAsync(checker, opened, "1", true, null, "s02-p3c-confirm", HttpStatusCode.UnprocessableEntity,
            FinanceBankConfirmationCodesV1.ReuseNotNeeded);
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT Status FROM finance.BankConfirmations WHERE Id = @id", ("@id", opened)));
        using (var reopen = await checker.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{asked:D}/reuse-opening", "s02-p3c-open",
                   Guid.NewGuid().ToString("N"), new ReopenFinanceBankConfirmationForReuseV1(asked, "1", "SENTETIK yeniden kullanım"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, reopen.StatusCode);
            Assert.Equal(FinanceBankConfirmationCodesV1.ReuseNotNeeded, (await Json(reopen)).GetProperty("code").GetString());
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @id AND ReuseOpened = 1", ("@id", asked)));
    }

    [SqlServerFact]
    public async Task The_confirmer_is_neither_the_number_recorder_nor_the_source_preparer_and_the_database_refuses_both()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        // inceleme: the recorder and the preparer both hold the deciding permission, so each refusal below comes from the rule itself.
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record, FinancePermissionNames.ReceiptApprove]);
        await run.GrantAsync(Approver, CompanyA, [.. SaverGrants, FinancePermissionNames.Record, FinancePermissionNames.ReceiptApprove,
            FinancePermissionNames.DraftRead]);
        await run.GrantAsync(ThirdUser, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        using var preparer = run.Client(Approver, CompanyA);
        using var third = run.Client(ThirdUser, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        // The receipt is prepared by one person; another enters its bank number; the preparer may not confirm it.
        var receipt = await ReceiptDraftAsync(preparer, bank, "s02-c3-draft");
        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, "KISI-1", null, day), "s02-c3-n", HttpStatusCode.OK);
        // The rule's refusal is 422 with its own code (a missing permission keeps the platform 403 "forbidden").
        await DecisionAsync(preparer, confirmation, "1", true, null, "s02-c3-prep-ok", HttpStatusCode.UnprocessableEntity,
            FinanceBankConfirmationCodesV1.ActorExcluded);
        await DecisionAsync(preparer, confirmation, "1", false, "SENTETIK ret", "s02-c3-prep-no", HttpStatusCode.UnprocessableEntity,
            FinanceBankConfirmationCodesV1.ActorExcluded);
        await DecisionAsync(recorder, confirmation, "1", true, null, "s02-c3-self", HttpStatusCode.UnprocessableEntity,
            FinanceBankConfirmationCodesV1.ActorExcluded);
        // The same two people, with the same permissions, decide numbers they are not excluded from: the 403s above are the rule's,
        // never a missing permission.
        var recorderOwn = await ReceiptDraftAsync(recorder, bank, "s02-c3-control-a");
        var controlA = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(controlA, FinanceBankSourceV1.Receipt, recorderOwn.Id, bank, "KISI-2", null, day), "s02-c3-control-an",
            HttpStatusCode.OK);
        await DecisionAsync(preparer, controlA, "1", true, null, "s02-c3-control-ac", HttpStatusCode.OK);
        var preparerOwn = await ReceiptDraftAsync(preparer, bank, "s02-c3-control-b");
        var controlB = Guid.NewGuid();
        await ConfirmationAsync(preparer, new(controlB, FinanceBankSourceV1.Receipt, preparerOwn.Id, bank, "KISI-3", null, day), "s02-c3-control-bn",
            HttpStatusCode.OK);
        await DecisionAsync(recorder, controlB, "1", true, null, "s02-c3-control-bc", HttpStatusCode.OK);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id = @id AND Status = 1", ("@id", confirmation)));

        // Around the service: CK_BankConfirmations_People refuses the recorder as the confirmer, CK_BankConfirmations_Reuse as the opener.
        var self = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.BankConfirmations SET Status = 2, Version = 2, DecidedBy = RecordedBy, DecidedAtUtc = SYSDATETIMEOFFSET() WHERE Id = @id; SELECT @@ROWCOUNT;",
            ("@id", confirmation)));
        Assert.Equal(CheckViolation, self.Number);
        Assert.Contains("CK_BankConfirmations_People", self.Message, StringComparison.Ordinal);
        var opener = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.BankConfirmations SET ReuseRequested = 1, UseSequence = 1, ReuseOpened = 1, ReuseReason = N'SENTETIK', ReuseOpenedBy = RecordedBy WHERE Id = @id; SELECT @@ROWCOUNT;",
            ("@id", confirmation)));
        Assert.Equal(CheckViolation, opener.Number);
        Assert.Contains("CK_BankConfirmations_Reuse", opener.Message, StringComparison.Ordinal);

        // A third person confirms it.
        await DecisionAsync(third, confirmation, "1", true, null, "s02-c3-third", HttpStatusCode.OK);
    }

    [SqlServerFact]
    public async Task Look_alike_numbers_are_shown_to_the_confirmer_and_a_confirmation_without_effect_is_revoked_by_another_person()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        await run.GrantAsync(ThirdUser, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var third = run.Client(ThirdUser, CompanyA);
        var day = new DateOnly(2026, 9, 18);

        // P2-1: DEK-500, DEK500 and 0DEK-500 are three numbers (never refused on the look-alike alone) and each shows the other two.
        // FNS-D291: the receipts carry the same amount and direction, so the second and third look-alike need the recorder's
        // reason (409 without one, nothing written); the confirmer sees it beside the earlier record.
        var ids = new List<Guid>();
        var receipts = new List<DraftRef>();
        foreach (var (number, key) in new[] { ("DEK-500", "a"), ("DEK500", "b"), ("0DEK-500", "c") })
        {
            var receipt = await ReceiptDraftAsync(recorder, bank, "s02-c2-" + key);
            var id = Guid.NewGuid();
            RecordFinanceBankConfirmationV1 body = new(id, FinanceBankSourceV1.Receipt, receipt.Id, bank, number, null, day);
            if (key != "a")
            {
                var before = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations");
                await ConfirmationAsync(recorder, body, "s02-c2-bare-" + key, HttpStatusCode.UnprocessableEntity,
                    FinanceBankConfirmationCodesV1.SimilarReasonRequired);
                Assert.Equal(before, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations"));
                body = body with { SimilarReason = " SENTETIK bankada ayrı işlem " + key + " " };
            }
            await ConfirmationAsync(recorder, body, "s02-c2-n-" + key, HttpStatusCode.OK);
            ids.Add(id);
            receipts.Add(receipt);
        }
        using (var list = await checker.GetAsync($"{FinanceEndpoints.BankConfirmationsPath}?sourceKind=Receipt"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var views = (await Json(list)).EnumerateArray().ToList();
            var view = views.Single(x => x.GetProperty("id").GetGuid() == ids[0]);
            Assert.Equal(["0DEK-500", "DEK500"], view.GetProperty("similarUses").EnumerateArray()
                .Select(x => x.GetProperty("referenceNo").GetString()).OrderBy(x => x, StringComparer.Ordinal).ToList());
            Assert.Equal(JsonValueKind.Null, view.GetProperty("similarReason").ValueKind);
            var second = views.Single(x => x.GetProperty("id").GetGuid() == ids[1]);
            Assert.Equal("SENTETIK bankada ayrı işlem b", second.GetProperty("similarReason").GetString());
            Assert.Contains("DEK-500", second.GetProperty("similarUses").EnumerateArray().Select(x => x.GetProperty("referenceNo").GetString()));
        }
        Assert.Equal("SENTETIK bankada ayrı işlem c",
            await run.ScalarAsync<string>($"SELECT SimilarReason FROM finance.BankConfirmations WHERE Id = '{ids[2]:D}'"));

        // P2-4: a confirmed number whose receipt was never recorded is revoked by another person than its recorder, with a reason.
        await DecisionAsync(checker, ids[0], "1", true, null, "s02-c2-confirm", HttpStatusCode.OK);
        var revoke = $"{FinanceEndpoints.BankConfirmationsPath}/{ids[0]:D}/revocation";
        using (var self = await recorder.SendAsync(Post(revoke, "s02-c2-rv-self", Guid.NewGuid().ToString("N"),
                   new RevokeFinanceBankConfirmationV1(ids[0], "2", "SENTETIK geri al"))))
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        using (var blank = await third.SendAsync(Post(revoke, "s02-c2-rv-blank", Guid.NewGuid().ToString("N"),
                   new RevokeFinanceBankConfirmationV1(ids[0], "2", " "))))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, blank.StatusCode);
        using (var done = await third.SendAsync(Post(revoke, "s02-c2-rv", Guid.NewGuid().ToString("N"),
                   new RevokeFinanceBankConfirmationV1(ids[0], "2", "SENTETIK virman tamamlanmadı"))))
        {
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
            var resource = (await Json(done)).GetProperty("resource");
            Assert.Equal("Rejected", resource.GetProperty("status").GetString());
            // The confirmer stays on the record; who revoked it is kept beside it.
            var (decidedBy, revokedBy) = (resource.GetProperty("decidedBy").GetString(), resource.GetProperty("revokedBy").GetString());
            Assert.False(string.IsNullOrEmpty(decidedBy));
            Assert.False(string.IsNullOrEmpty(revokedBy));
            Assert.NotEqual(decidedBy, revokedBy);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-confirmation.revoked.v1'"));
        // The number is free again for its right record.
        var fresh = await ReceiptDraftAsync(recorder, bank, "s02-c2-d");
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, fresh.Id, bank, "DEK-500", null, day,
            SimilarReason: "SENTETIK doğru kayıt"), "s02-c2-again", HttpStatusCode.OK);

        // A confirmation whose source took its bank effect (the receipt was recorded with it) is not revoked.
        await DecisionAsync(checker, ids[1], "1", true, null, "s02-c2-confirm-b", HttpStatusCode.OK);
        var recorded = receipts[1];
        using (var record = await recorder.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{recorded.Id:D}/record", "s02-c2-record",
                   Guid.NewGuid().ToString("N"), new RecordRequest(recorded.Id, recorded.Version))))
            Assert.Equal(HttpStatusCode.OK, record.StatusCode);
        using (var final = await third.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{ids[1]:D}/revocation", "s02-c2-rv-final",
                   Guid.NewGuid().ToString("N"), new RevokeFinanceBankConfirmationV1(ids[1], "2", "SENTETIK"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, final.StatusCode);
            Assert.Equal(FinanceBankConfirmationCodesV1.RevokeFinal, (await Json(final)).GetProperty("code").GetString());
        }
    }

    [SqlServerFact]
    public async Task The_number_confirmer_never_records_the_receipt_even_when_both_people_record_it_at_once()
    {
        // inceleme-A: the two-person rule holds when the receipt is finalised, in the
        // same transaction as the bank claim: the person who confirmed the number may not record it; another person does.
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, [.. SaverGrants, FinancePermissionNames.Record, FinancePermissionNames.ReceiptApprove]);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        var receipt = await ReceiptDraftAsync(recorder, bank, "s02-p2a-d");
        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, "P2A-1", null, day), "s02-p2a-n", HttpStatusCode.OK);
        await DecisionAsync(checker, confirmation, "1", true, null, "s02-p2a-c", HttpStatusCode.OK);
        var record = $"{FinanceEndpoints.ManualReceiptsPath}/{receipt.Id:D}/record";

        // The confirmer alone: refused openly (422 with the code), nothing moves.
        using (var own = await checker.SendAsync(Post(record, "s02-p2a-own", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, own.StatusCode);
            Assert.Contains("bank_transaction_confirmer_excluded", (await Json(own)).GetRawText(), StringComparison.Ordinal);
        }
        Assert.Equal(0, await Effects(run, receipt.Id));

        // Both at once: the confirmer never wins; the other person's record is the only effect.
        var both = await Task.WhenAll(
            checker.SendAsync(Post(record, "s02-p2a-race-c", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))),
            recorder.SendAsync(Post(record, "s02-p2a-race-r", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))));
        Assert.NotEqual(HttpStatusCode.OK, both[0].StatusCode);
        foreach (var response in both) response.Dispose();
        if (both[1].StatusCode != HttpStatusCode.OK)
        {
            using var again = await recorder.SendAsync(Post(record, "s02-p2a-again", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version)));
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }
        Assert.Equal(2, await Effects(run, receipt.Id));
        Assert.Equal(1, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM finance.ReceiptDrafts r JOIN finance.BankConfirmations c ON c.SourceId = r.Id
            WHERE r.Id = @id AND c.Id = @c AND r.RecordedBy IS NOT NULL AND r.RecordedBy COLLATE Latin1_General_100_BIN2 <> c.DecidedBy
            """, ("@id", receipt.Id), ("@c", confirmation)));
    }
}
