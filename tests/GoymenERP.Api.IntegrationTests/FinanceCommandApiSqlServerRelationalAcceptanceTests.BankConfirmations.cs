using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 over HTTP on SQL Server with the PRODUCTION bank evidence issuer (the synthetic one is removed):
/// a bank leg has no financial effect until ANOTHER person confirms the bank number the recorder entered; the number belongs
/// to the bank account whatever the date, amount, direction or module; a bulk slip passes only line by line; a rejection frees
/// the number; the bank's reuse is opened by a second person with a reason; a changed source is no longer proven; two records
/// of one number never both stand. Every identity, number and amount is SENTETIK.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    private const string ThirdUser = TestUsers.NoAssignment;

    private static Task<Run> ProductionEvidenceRun() => Run.StartAsync(services =>
    {
        services.RemoveAll<IFinancePartyAccountPort>();
        services.AddSingleton<SyntheticGate>();
        services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
        services.RemoveAll<IFinanceRecordPeriodRule>();
        services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
        services.RemoveAll<IFinanceTreasuryBalanceGuard>();
        services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        // The production issuer, not SyntheticFinanceBankEvidence.
        services.RemoveAll<IFinanceBankTransactionEvidenceV1>();
        services.AddScoped<IFinanceBankTransactionEvidenceV1, FinanceBankTransactionEvidenceIssuerV1>();
    });

    [SqlServerFact]
    public async Task A_POS_receipt_proves_its_net_bank_leg_and_takes_effect_once_only_after_the_number_is_confirmed()
    {
        // inceleme-C: the bank sees a POS collection net of the company's commission; the number proves that net leg (974.50 of
        // 1000.00), nothing moves before another person confirms it, the record then takes it once and the number is never reused.
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var body = Save(bank, Party, null, null);
        body = body with { Preparation = body.Preparation with { Pos = new PosCollectionInput("25.50", PosCommissionBearer.Company) } };
        DraftRef receipt;
        using (var saved = await recorder.SendAsync(Post(FinanceEndpoints.DraftsPath, "s02-pos-save", Guid.NewGuid().ToString("N"), body)))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
            receipt = new(source.GetProperty("id").GetGuid(), source.GetProperty("version").GetString()!);
        }
        var record = $"{FinanceEndpoints.ManualReceiptsPath}/{receipt.Id:D}/record";
        var confirmation = Guid.NewGuid();
        var entered = await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, "POS-1", null,
            new DateOnly(2026, 9, 18)), "s02-pos-n", HttpStatusCode.OK);
        Assert.Equal("974.50", entered.GetProperty("resource").GetProperty("amount").GetString());
        using (var waiting = await recorder.SendAsync(Post(record, "s02-pos-r1", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, waiting.StatusCode);
        Assert.Equal(0, await Effects(run, receipt.Id));

        await DecisionAsync(checker, confirmation, "1", true, null, "s02-pos-c", HttpStatusCode.OK);
        using (var recorded = await recorder.SendAsync(Post(record, "s02-pos-r2", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c AND AmountText=N'974.50'",
            ("@id", receipt.Id), ("@c", confirmation)));
        var other = await ReceiptDraftAsync(recorder, bank, "s02-pos-other");
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, other.Id, bank, "POS-1", null, new DateOnly(2026, 9, 18)),
            "s02-pos-again", HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberUsed);
    }

    [SqlServerFact]
    public async Task A_bank_receipt_has_no_effect_until_another_person_confirms_its_bank_number_then_it_is_recorded_once()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        // inceleme: the recorder holds the deciding permission too (its refusal below is the rule's, with its own code).
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record, FinancePermissionNames.ReceiptApprove]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead, "finance.bank-account.read");
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var receipt = await ReceiptDraftAsync(recorder, bank, "s02-receipt-1");
        var record = $"{FinanceEndpoints.ManualReceiptsPath}/{receipt.Id:D}/record";

        // No confirmation: unavailable, the draft stays, no money event and no claim.
        using (var early = await recorder.SendAsync(Post(record, "s02-r1-record", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, early.StatusCode);
        Assert.Equal(0, await Effects(run, receipt.Id));

        // The recorder enters the bank number; still no effect while nobody confirmed it.
        var confirmation = Guid.NewGuid();
        var entered = await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, " sent 001 ", null,
            new DateOnly(2026, 9, 18)), "s02-r1-number", HttpStatusCode.OK);
        Assert.Equal("SENT001", entered.GetProperty("resource").GetProperty("referenceNo").GetString());
        Assert.Equal("1000.00", entered.GetProperty("resource").GetProperty("amount").GetString());
        using (var waiting = await recorder.SendAsync(Post(record, "s02-r1-record-2", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, waiting.StatusCode);
        Assert.Equal(0, await Effects(run, receipt.Id));

        // The recorder cannot confirm their own number.
        using (var own = await recorder.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{confirmation:D}/decision", "s02-r1-own",
                   Guid.NewGuid().ToString("N"), new DecideFinanceBankConfirmationV1(confirmation, "1", true, null))))
        {
            // The rule's refusal (not a missing permission, which stays 403): 422 with the result and its code.
            Assert.Equal(HttpStatusCode.UnprocessableEntity, own.StatusCode);
            var refusal = await Json(own);
            Assert.Equal(("Denied", FinanceBankConfirmationCodesV1.ActorExcluded),
                (refusal.GetProperty("outcome").GetString(), refusal.GetProperty("code").GetString()));
        }

        // Another person confirms "seen on the bank account"; the record then claims it once; a replay adds nothing.
        await DecisionAsync(checker, confirmation, "1", true, null, "s02-r1-confirm", HttpStatusCode.OK);
        var correlation = Guid.NewGuid().ToString("N");
        using (var recorded = await recorder.SendAsync(Post(record, "s02-r1-record-3", correlation, new RecordRequest(receipt.Id, receipt.Version))))
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        using (var replay = await recorder.SendAsync(Post(record, "s02-r1-record-3", Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            AssertReplayOf(replay, correlation);
        }
        Assert.Equal(2, await Effects(run, receipt.Id));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c",
            ("@id", receipt.Id), ("@c", confirmation)));

        // A source already final takes no new confirmation.
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, receipt.Id, bank, "SENT-OTHER", null,
            new DateOnly(2026, 9, 18)), "s02-r1-after", HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.SourceFinal);
    }

    [SqlServerFact]
    public async Task A_bank_number_belongs_to_its_account_across_dates_amounts_kinds_and_lines_and_no_reuse_is_asked_while_it_is_live()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record, .. ManualPaymentPreparerGrants]);
        await run.GrantAsync(Approver, CompanyA, [FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead, .. ManualPaymentDeciderGrants]);
        await run.GrantAsync(ThirdUser, CompanyA, [FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead, .. ManualPaymentDeciderGrants]);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var third = run.Client(ThirdUser, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        var first = await ReceiptDraftAsync(recorder, bank, "s02-n-1");
        var second = await ReceiptDraftAsync(recorder, bank, "s02-n-2");
        var payment = await PaymentDraftAsync(recorder, bank, "s02-n-pay");

        var used = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(used, FinanceBankSourceV1.Receipt, first.Id, bank, "DEK-500", null, day), "s02-n-a", HttpStatusCode.OK);
        // The same number on another source, another module (an outgoing payment) or with a line: refused.
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, second.Id, bank, "dek-500", null, day), "s02-n-b",
            HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberUsed);
        await ConfirmationAsync(checker, new(Guid.NewGuid(), FinanceBankSourceV1.ManualPayment, payment, bank, "DEK-500", null, day), "s02-n-c",
            HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberUsed);
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, second.Id, bank, "DEK-500", 1, day), "s02-n-d",
            HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.LineMismatch);
        // A date other than the source's own is refused (the facts are the source's).
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, second.Id, bank, "DEK-777", null, day.AddDays(1)),
            "s02-n-e", HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.DateMismatch);

        // A bulk slip: other lines pass, the slip without a line is refused, the same line is refused.
        var bulkA = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(bulkA, FinanceBankSourceV1.Receipt, second.Id, bank, "TOPLU-9", 1, day), "s02-n-f", HttpStatusCode.OK);
        await ConfirmationAsync(checker, new(Guid.NewGuid(), FinanceBankSourceV1.ManualPayment, payment, bank, "TOPLU-9", null, day), "s02-n-g",
            HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.LineMismatch);
        await ConfirmationAsync(checker, new(Guid.NewGuid(), FinanceBankSourceV1.ManualPayment, payment, bank, "TOPLU-9", 1, day), "s02-n-h",
            HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberUsed);
        var bulkB = Guid.NewGuid();
        await ConfirmationAsync(checker, new(bulkB, FinanceBankSourceV1.ManualPayment, payment, bank, "TOPLU-9", 2, day), "s02-n-i", HttpStatusCode.OK);

        // A rejection with a reason frees the number for the right record.
        await DecisionAsync(checker, bulkA, "1", false, "SENTETIK yanlış satır", "s02-n-reject", HttpStatusCode.OK);
        var bulkA2 = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(bulkA2, FinanceBankSourceV1.Receipt, second.Id, bank, "TOPLU-9", 1, day), "s02-n-j", HttpStatusCode.OK);

        // The bank's reuse is never asked while another record of the number still has a live source (item 3): DEK-500 is still
        // pending on the first receipt, so the reuse request is refused and stores nothing. The whole reuse path after a rejected
        // source is proven on the expense payment (FinanceExpensePaymentSqlServerRelationalAcceptanceTests).
        await DecisionAsync(third, bulkA2, "1", false, "SENTETIK yeniden kullanım denemesi için boşalt", "s02-n-free", HttpStatusCode.OK);
        await ConfirmationAsync(recorder, new(Guid.NewGuid(), FinanceBankSourceV1.Receipt, second.Id, bank, "DEK-500", null, day, RequestReuse: true),
            "s02-n-reuse", HttpStatusCode.UnprocessableEntity, FinanceBankConfirmationCodesV1.NumberLive);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo = N'DEK-500'"));
    }

    [SqlServerFact]
    public async Task A_changed_source_is_no_longer_proven_and_two_records_of_one_number_at_once_leave_one()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, [.. SaverGrants, FinancePermissionNames.Record, FinancePermissionNames.ReceiptApprove]);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        var receipt = await ReceiptDraftAsync(recorder, bank, "s02-s-1");
        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(recorder, new(confirmation, FinanceBankSourceV1.Receipt, receipt.Id, bank, "DEK-900", null, day), "s02-s-a", HttpStatusCode.OK);
        await DecisionAsync(checker, confirmation, "1", true, null, "s02-s-confirm", HttpStatusCode.OK);

        // The source changes after the confirmation (another amount): the old confirmation proves nothing any more.
        Assert.Equal(1, await run.ScalarAsync<int>("UPDATE finance.ReceiptDrafts SET AmountText = N'999.00' WHERE Id = @id; SELECT @@ROWCOUNT;",
            ("@id", receipt.Id)));
        using (var stale = await recorder.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{receipt.Id:D}/record", "s02-s-record",
                   Guid.NewGuid().ToString("N"), new RecordRequest(receipt.Id, receipt.Version))))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, stale.StatusCode);
        Assert.Equal(0, await Effects(run, receipt.Id));
        using (var list = await checker.GetAsync($"{FinanceEndpoints.BankConfirmationsPath}?sourceKind=Receipt&sourceId={receipt.Id:D}"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.True(Assert.Single((await Json(list)).EnumerateArray()).GetProperty("stale").GetBoolean());
        }

        // Two people enter the same number for two sources at the same moment: exactly one record stands, the other is refused.
        var a = await ReceiptDraftAsync(recorder, bank, "s02-s-2");
        var b = await ReceiptDraftAsync(checker, bank, "s02-s-3");
        var both = await Task.WhenAll(
            recorder.SendAsync(Post(FinanceEndpoints.BankConfirmationsPath, "s02-s-race-a", Guid.NewGuid().ToString("N"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.Receipt, a.Id, bank, "YARIS-1", null, day))),
            checker.SendAsync(Post(FinanceEndpoints.BankConfirmationsPath, "s02-s-race-b", Guid.NewGuid().ToString("N"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.Receipt, b.Id, bank, "YARIS-1", null, day))));
        Assert.Equal(1, both.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.All(both.Where(x => x.StatusCode != HttpStatusCode.OK), x => Assert.Contains(x.StatusCode,
            new[] { HttpStatusCode.UnprocessableEntity, HttpStatusCode.Conflict, HttpStatusCode.ServiceUnavailable }));
        foreach (var response in both) response.Dispose();
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo = N'YARIS-1'"));
    }

    [SqlServerFact]
    public async Task A_bank_payment_has_no_effect_until_a_person_other_than_the_number_recorder_confirms_it_and_approval_is_no_confirmation()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        await run.GrantAsync(ThirdUser, CompanyA, ManualPaymentDeciderGrants);
        using var preparer = run.Client(Proposer, CompanyA);
        using var decider = run.Client(Approver, CompanyA);
        using var third = run.Client(ThirdUser, CompanyA);
        var payment = await PaymentDraftAsync(preparer, bank, "s02-p");
        var paymentPath = $"{FinanceEndpoints.ManualBankPaymentsPath}/{payment:D}";
        // The payment instruction's approval is not a bank confirmation.
        using (var approved = await decider.SendAsync(Post($"{paymentPath}/approval", "s02-p-approve", Guid.NewGuid().ToString("N"),
                   new ApproveManualBankPaymentRequest(payment, "1"))))
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        using (var early = await decider.SendAsync(Post($"{paymentPath}/record", "s02-p-record-1", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(payment, "2", BankResultConfirmed: true))))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, early.StatusCode);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id", ("@id", payment)));

        var confirmation = Guid.NewGuid();
        await ConfirmationAsync(decider, new(confirmation, FinanceBankSourceV1.ManualPayment, payment, bank, "EFT-42", null, new DateOnly(2026, 9, 18)),
            "s02-p-number", HttpStatusCode.OK);
        using (var own = await decider.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{confirmation:D}/decision", "s02-p-own",
                   Guid.NewGuid().ToString("N"), new DecideFinanceBankConfirmationV1(confirmation, "1", true, null))))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, own.StatusCode);
        await DecisionAsync(third, confirmation, "1", true, null, "s02-p-confirm", HttpStatusCode.OK);
        using (var recorded = await decider.SendAsync(Post($"{paymentPath}/record", "s02-p-record-2", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(payment, "2", BankResultConfirmed: true))))
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id", ("@id", payment)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", payment)));
    }

    [SqlServerFact]
    public async Task The_intraday_reconciliation_lists_unmatched_missing_and_duplicate_bank_numbers_of_one_account()
    {
        await using var run = await ProductionEvidenceRun();
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, [.. SaverGrants, FinancePermissionNames.Record]);
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ReceiptApprove, FinancePermissionNames.DraftRead);
        await run.GrantAsync(ThirdUser, CompanyA, FinanceBankStatementPermissionsV1.Read);
        using var recorder = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var reader = run.Client(ThirdUser, CompanyA);
        var day = new DateOnly(2026, 9, 18);
        var confirmed = new Dictionary<string, Guid>();
        foreach (var reference in new[] { "DEK-1", "DEK-2", "DEK-3" })
        {
            var receipt = await ReceiptDraftAsync(recorder, bank, "s02-rc-" + reference);
            var id = Guid.NewGuid();
            await ConfirmationAsync(recorder, new(id, FinanceBankSourceV1.Receipt, receipt.Id, bank, reference, null, day), "s02-rc-n-" + reference, HttpStatusCode.OK);
            await DecisionAsync(checker, id, "1", true, null, "s02-rc-c-" + reference, HttpStatusCode.OK);
            confirmed[reference] = id;
        }
        // S02 condition 4 report: DEK-5 is entered and waits for the second person; DEK-6 was rejected (it is no longer anyone's).
        var waiting = Guid.NewGuid();
        var waitingReceipt = await ReceiptDraftAsync(recorder, bank, "s02-rc-DEK-5");
        await ConfirmationAsync(recorder, new(waiting, FinanceBankSourceV1.Receipt, waitingReceipt.Id, bank, "DEK-5", null, day), "s02-rc-n-DEK-5",
            HttpStatusCode.OK);
        var rejected = Guid.NewGuid();
        var rejectedReceipt = await ReceiptDraftAsync(recorder, bank, "s02-rc-DEK-6");
        await ConfirmationAsync(recorder, new(rejected, FinanceBankSourceV1.Receipt, rejectedReceipt.Id, bank, "DEK-6", null, day), "s02-rc-n-DEK-6",
            HttpStatusCode.OK);
        await DecisionAsync(checker, rejected, "1", false, "SENTETIK yanlış numara", "s02-rc-c-DEK-6", HttpStatusCode.OK);

        // A parsed statement of the day (SENTETIK): DEK-1 as recorded, DEK-2 with another amount, DEK-9 never entered, DEK-7 twice,
        // and a line without a reference (it cannot be judged and is left out).
        var import = Guid.NewGuid();
        await run.ScalarAsync<int>($"""
            INSERT INTO finance.BankStatementImports (Id, CompanyId, Version, BankAccountId, Format, BankKey, State, DocumentId, DocumentVersion,
                DocumentSha256, LineCount, DuplicateLineCount, FirstTransactionOn, LastTransactionOn, ReservedBy, ReservedAtUtc, ParsedBy, ParsedAtUtc)
            VALUES (@i, @c, 1, @b, 2, NULL, 2, NEWID(), 1, REPLICATE('A', 64), 7, 0, '2026-09-18', '2026-09-18', N'SENTETIK', SYSDATETIMEOFFSET(),
                N'SENTETIK', SYSDATETIMEOFFSET());
            SELECT @@ROWCOUNT;
            """, ("@i", import), ("@c", CompanyA), ("@b", bank));
        var number = 0;
        // inceleme adds a line whose reference the number rules cannot read (Cyrillic look-alike letters).
        foreach (var (reference, amount) in new (string?, string)[] { ("dek-1", "1000.00"), ("DEK-2", "999.00"), ("DEK-9", "50"), ("DEK-7", "10"),
                     ("DEK-7", "10"), (null, "5"), ("\u0414\u0415\u041A-1", "6") })
        {
            number++;
            Assert.Equal(1, await run.ScalarAsync<int>("""
                INSERT INTO finance.BankStatementLines (CompanyId, Id, ImportId, BankAccountId, LineNumber, Fingerprint, Occurrence, TransactionOn,
                    Direction, AmountText, Reference, Description)
                VALUES (@c, NEWID(), @i, @b, @n, CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), NEWID())), 2), 1, '2026-09-18', 1, @a,
                    @r, N'SENTETIK satır');
                SELECT @@ROWCOUNT;
                """, ("@c", CompanyA), ("@i", import), ("@b", bank), ("@n", number), ("@a", amount), ("@r", (object?)reference ?? DBNull.Value)));
        }

        var path = $"{FinanceEndpoints.BankConfirmationsPath}/reconciliation?bankAccountId={bank:D}&from=2026-09-18&to=2026-09-18";
        using (var denied = await recorder.GetAsync(path)) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var wide = await reader.GetAsync($"{FinanceEndpoints.BankConfirmationsPath}/reconciliation?bankAccountId={bank:D}&from=2026-08-01&to=2026-09-18"))
            Assert.Equal(HttpStatusCode.NotFound, wide.StatusCode);
        using var response = await reader.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lists = await Json(response);
        var unmatched = lists.GetProperty("unmatched").EnumerateArray()
            .Select(x => (x.GetProperty("referenceNo").GetString(), x.GetProperty("reason").GetString(), x.GetProperty("confirmationId").GetGuid())).ToList();
        Assert.Equal([("DEK-2", "FactsDiffer", confirmed["DEK-2"]), ("DEK-3", "NotOnStatement", confirmed["DEK-3"])], unmatched);
        // S02 P3-c review: the difference shows its statement line (line 2, 999.00 incoming on 18 September); none beside "not on it".
        var rows = lists.GetProperty("unmatched").EnumerateArray().ToList();
        var shown = rows[0].GetProperty("statementLine");
        Assert.Equal((2, "2026-09-18", "999.00", "Incoming"), (shown.GetProperty("lineNumber").GetInt32(), shown.GetProperty("transactionOn").GetString(),
            shown.GetProperty("amount").GetString(), shown.GetProperty("direction").GetString()));
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("statementLine").ValueKind);
        Assert.Equal(["DEK-9", "DEK-7", "DEK-7"], lists.GetProperty("missing").EnumerateArray().Select(x => x.GetProperty("reference").GetString()).ToList());
        var duplicate = Assert.Single(lists.GetProperty("duplicates").EnumerateArray());
        Assert.Equal(("DEK-7", 2, 0), (duplicate.GetProperty("referenceNo").GetString(), duplicate.GetProperty("statementLineCount").GetInt32(),
            duplicate.GetProperty("confirmationCount").GetInt32()));
        var pending = Assert.Single(lists.GetProperty("pending").EnumerateArray());
        var recordedBy = await run.ScalarAsync<string>("SELECT RecordedBy FROM finance.BankConfirmations WHERE Id=@id", ("@id", waiting));
        Assert.Equal(("DEK-5", waiting, waitingReceipt.Id, recordedBy), (pending.GetProperty("referenceNo").GetString(),
            pending.GetProperty("confirmationId").GetGuid(), pending.GetProperty("sourceId").GetGuid(), pending.GetProperty("recordedBy").GetString()));
        // S02 P3-c review: DEK-5 has no statement line, so the waiting row holds none and nothing differs.
        Assert.Equal((JsonValueKind.Null, false), (pending.GetProperty("statementLine").ValueKind, pending.GetProperty("factsDiffer").GetBoolean()));
        // inceleme: the line without a reference and the unreadable one are listed and counted, never silently left out.
        Assert.Equal(2, lists.GetProperty("uncheckedCount").GetInt32());
        Assert.Equal(["NoReference", "InvalidReference"], lists.GetProperty("unchecked").EnumerateArray()
            .Select(x => x.GetProperty("reason").GetString()).ToList());
        // inceleme: the same statement loaded again stores no second copy of a line (one line per account, fingerprint and
        // occurrence), so the lists do not change and no false "mükerrer" appears.
        var copy = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ScalarAsync<int>("""
            INSERT INTO finance.BankStatementLines (CompanyId, Id, ImportId, BankAccountId, LineNumber, Fingerprint, Occurrence, TransactionOn,
                Direction, AmountText, Reference, Description)
            SELECT CompanyId, NEWID(), ImportId, BankAccountId, LineNumber + 100, Fingerprint, Occurrence, TransactionOn, Direction, AmountText, Reference,
                Description FROM finance.BankStatementLines WHERE ImportId = @i AND LineNumber = 3;
            SELECT @@ROWCOUNT;
            """, ("@i", import)));
        Assert.Equal(2601, copy.Number);
        using (var again = await reader.GetAsync(path))
            Assert.Single((await Json(again)).GetProperty("duplicates").EnumerateArray());
        Assert.Empty(lists.GetProperty("otherDay").EnumerateArray());

        // inceleme S02 P3-3: the bank books DEK-3 (confirmed for 18 September) on the 19th. The 19th lists it apart with both dates,
        // neither missing nor matched; the 18th still lists DEK-3 as not on its statement.
        var nextImport = Guid.NewGuid();
        Assert.Equal(2, await run.ScalarAsync<int>("""
            INSERT INTO finance.BankStatementImports (Id, CompanyId, Version, BankAccountId, Format, BankKey, State, DocumentId, DocumentVersion,
                DocumentSha256, LineCount, DuplicateLineCount, FirstTransactionOn, LastTransactionOn, ReservedBy, ReservedAtUtc, ParsedBy, ParsedAtUtc)
            VALUES (@i, @c, 1, @b, 2, NULL, 2, NEWID(), 1, REPLICATE('B', 64), 2, 0, '2026-09-19', '2026-09-19', N'SENTETIK', SYSDATETIMEOFFSET(),
                N'SENTETIK', SYSDATETIMEOFFSET());
            INSERT INTO finance.BankStatementLines (CompanyId, Id, ImportId, BankAccountId, LineNumber, Fingerprint, Occurrence, TransactionOn,
                Direction, AmountText, Reference, Description)
            VALUES (@c, NEWID(), @i, @b, 1, CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), NEWID())), 2), 1, '2026-09-19', 1, '1000.00',
                N'DEK-3', N'SENTETIK satır'),
                (@c, NEWID(), @i, @b, 2, CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), NEWID())), 2), 1, '2026-09-19', 1, '1000.00',
                N'DEK-5', N'SENTETIK satır');
            SELECT 2;
            """, ("@i", nextImport), ("@c", CompanyA), ("@b", bank)));
        using (var next = await reader.GetAsync($"{FinanceEndpoints.BankConfirmationsPath}/reconciliation?bankAccountId={bank:D}&from=2026-09-19&to=2026-09-19"))
        {
            Assert.Equal(HttpStatusCode.OK, next.StatusCode);
            var nextLists = await Json(next);
            var otherDay = Assert.Single(nextLists.GetProperty("otherDay").EnumerateArray());
            Assert.Equal(("DEK-3", "2026-09-19", confirmed["DEK-3"], "2026-09-18"), (otherDay.GetProperty("reference").GetString(),
                otherDay.GetProperty("transactionOn").GetString(), otherDay.GetProperty("confirmationId").GetGuid(),
                otherDay.GetProperty("confirmedOn").GetString()));
            Assert.Empty(nextLists.GetProperty("missing").EnumerateArray());
            Assert.Empty(nextLists.GetProperty("unmatched").EnumerateArray());
            // inceleme R4 (S02 P3-c, "no difference is hidden"): DEK-5 waits for confirmation on the 18th, outside this range; the bank
            // books it on the 19th. The waiting record is listed under pending with that line beside it and "facts differ" (the day).
            var held = Assert.Single(nextLists.GetProperty("pending").EnumerateArray());
            Assert.Equal((waiting, "DEK-5", "2026-09-18", true), (held.GetProperty("confirmationId").GetGuid(), held.GetProperty("referenceNo").GetString(),
                held.GetProperty("transactionOn").GetString(), held.GetProperty("factsDiffer").GetBoolean()));
            var heldLine = held.GetProperty("statementLine");
            Assert.Equal(("2026-09-19", "1000.00", "Incoming"), (heldLine.GetProperty("transactionOn").GetString(),
                heldLine.GetProperty("amount").GetString(), heldLine.GetProperty("direction").GetString()));
        }
        using (var same = await reader.GetAsync(path))
            Assert.Contains((await Json(same)).GetProperty("unmatched").EnumerateArray(),
                x => x.GetProperty("referenceNo").GetString() == "DEK-3" && x.GetProperty("reason").GetString() == "NotOnStatement");

        // kural (S02 condition 4, 24 December 2026) / inceleme-c: the bank books DEK-3 on another day with ANOTHER amount (900.00 on
        // the 20th) or ANOTHER direction (outgoing 1000.00 on the 21st). Neither is taken as DEK-3's line: each day lists DEK-3 as a
        // difference beside its own statement line (date, amount, direction), and the line is never hidden — not missing, not other day.
        foreach (var (bookedOn, direction, amount, label) in new[] { ("2026-09-20", 1, "900.00", "C"), ("2026-09-21", 2, "1000.00", "D") })
        {
            Assert.Equal(2, await run.ScalarAsync<int>($"""
                INSERT INTO finance.BankStatementImports (Id, CompanyId, Version, BankAccountId, Format, BankKey, State, DocumentId, DocumentVersion,
                    DocumentSha256, LineCount, DuplicateLineCount, FirstTransactionOn, LastTransactionOn, ReservedBy, ReservedAtUtc, ParsedBy, ParsedAtUtc)
                VALUES (@i, @c, 1, @b, 2, NULL, 2, NEWID(), 1, REPLICATE('{label}', 64), 1, 0, @d, @d, N'SENTETIK', SYSDATETIMEOFFSET(),
                    N'SENTETIK', SYSDATETIMEOFFSET());
                INSERT INTO finance.BankStatementLines (CompanyId, Id, ImportId, BankAccountId, LineNumber, Fingerprint, Occurrence, TransactionOn,
                    Direction, AmountText, Reference, Description)
                VALUES (@c, NEWID(), @i, @b, 1, CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), NEWID())), 2), 1, @d, @dir, @a,
                    N'DEK-3', N'SENTETIK satır');
                SELECT 2;
                """, ("@i", Guid.NewGuid()), ("@c", CompanyA), ("@b", bank), ("@d", bookedOn), ("@dir", direction), ("@a", amount)));
            using var differ = await reader.GetAsync($"{FinanceEndpoints.BankConfirmationsPath}/reconciliation?bankAccountId={bank:D}&from={bookedOn}&to={bookedOn}");
            Assert.Equal(HttpStatusCode.OK, differ.StatusCode);
            var differLists = await Json(differ);
            Assert.Empty(differLists.GetProperty("otherDay").EnumerateArray());
            Assert.Empty(differLists.GetProperty("missing").EnumerateArray());
            var differRow = Assert.Single(differLists.GetProperty("unmatched").EnumerateArray());
            Assert.Equal(("DEK-3", "FactsDiffer", confirmed["DEK-3"], "2026-09-18"), (differRow.GetProperty("referenceNo").GetString(),
                differRow.GetProperty("reason").GetString(), differRow.GetProperty("confirmationId").GetGuid(), differRow.GetProperty("transactionOn").GetString()));
            var bookedLine = differRow.GetProperty("statementLine");
            Assert.Equal((bookedOn, amount, direction == 1 ? "Incoming" : "Outgoing"), (bookedLine.GetProperty("transactionOn").GetString(),
                bookedLine.GetProperty("amount").GetString(), bookedLine.GetProperty("direction").GetString()));
        }
        // Read only: nothing was matched or recorded.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementMatches"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------------

    private sealed record DraftRef(Guid Id, string Version);

    private static async Task<DraftRef> ReceiptDraftAsync(HttpClient client, Guid bank, string key)
    {
        using var saved = await client.SendAsync(Post(FinanceEndpoints.DraftsPath, key, Guid.NewGuid().ToString("N"), Save(bank, Party, null, null)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
        return new(source.GetProperty("id").GetGuid(), source.GetProperty("version").GetString()!);
    }

    private static async Task<Guid> PaymentDraftAsync(HttpClient client, Guid bank, string key)
    {
        using var saved = await client.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, key, Guid.NewGuid().ToString("N"), PaymentSave(bank, null)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ConfirmationAsync(HttpClient client, RecordFinanceBankConfirmationV1 body, string key,
        HttpStatusCode expected, string? code = null)
    {
        using var response = await client.SendAsync(Post(FinanceEndpoints.BankConfirmationsPath, key, Guid.NewGuid().ToString("N"), body));
        var json = await Json(response);
        Assert.True(expected == response.StatusCode, $"{key}: {(int)response.StatusCode} {json}");
        if (code is not null) Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    private static async Task<JsonElement> DecisionAsync(HttpClient client, Guid confirmation, string version, bool confirm, string? reason,
        string key, HttpStatusCode expected, string? code = null)
    {
        using var response = await client.SendAsync(Post($"{FinanceEndpoints.BankConfirmationsPath}/{confirmation:D}/decision", key,
            Guid.NewGuid().ToString("N"), new DecideFinanceBankConfirmationV1(confirmation, version, confirm, reason)));
        var json = await Json(response);
        Assert.True(expected == response.StatusCode, $"{key}: {(int)response.StatusCode} {json}");
        if (code is not null) Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    /// <summary>The receipt's money events plus its bank claims (0 before the record; 2 after it: one event, one claim).</summary>
    private static async Task<int> Effects(Run run, Guid sourceId) =>
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE SourceId=@id", ("@id", sourceId))
        + await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", sourceId));
}
