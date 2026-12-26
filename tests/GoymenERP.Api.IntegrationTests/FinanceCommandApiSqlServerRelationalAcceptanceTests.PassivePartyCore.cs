using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Pasif cari çekirdeği over HTTP and real SQL (SENTETIK data only): a passive party account takes receipts up to what it
/// owes and is paid up to what the company owes it, measured by the Cari ekstre's own balance; approved payments waiting
/// for their record use the same balance once; a receipt reversal still works on the passive account; an unreadable
/// balance refuses with its own reason and writes nothing.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Passive_party_takes_money_up_to_its_open_balance_and_waiting_payments_use_it_once_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, FinancePermissionNames.ReversePropose, "finance.bank-account.read");
        await run.GrantAsync(Approver, CompanyA,
            FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead, FinancePermissionNames.ReverseApprove);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        // Soru 9: no open balance yet — a receipt from the passive account is still saved; the answer warns
        // "pasif cariden fazla tahsilat".
        using (var none = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-passive-none",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "100.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, none.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(none)));
        }

        // The party owes 1,500.00: 1,000.00 and 500.00 are taken without a warning, 0.01 more is taken with it.
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "1500.00");
        var first = await RecordReceiptAsync(maker, bank, "1000.00", "first");
        await RecordReceiptAsync(maker, bank, "500.00", "second");
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-passive-over",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "0.01"))))
        {
            Assert.Equal(HttpStatusCode.OK, over.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(over)));
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE PartyId = @p AND Kind = 1",
            ("@p", Party)));

        // A draft saved within the balance is measured again at its record: a receipt recorded meanwhile used it, so the
        // record warns — and records (Soru 9: the money is in the bank; the excess is the party's refundable credit).
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "300.00");
        var (lateId, lateVersion) = await SaveReceiptAsync(maker, bank, "300.00", "late");
        await RecordReceiptAsync(maker, bank, "300.00", "meanwhile");
        using (var late = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{lateId:D}/record",
                   "SENTETIK-passive-late-record", Guid.NewGuid().ToString("N"), new RecordRequest(lateId, lateVersion))))
        {
            Assert.Equal(HttpStatusCode.OK, late.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(late)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE SourceId = @s", ("@s", lateId)));

        // The old receipt's reversal still works on the passive account (and gives its 1,000.00 back to the balance).
        Guid proposalId;
        string proposalVersion;
        using (var proposed = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{first.Id:D}/reversal-proposals",
                   "SENTETIK-passive-reverse", Guid.NewGuid().ToString("N"),
                   new ProposeReversalRequest(first.Id, first.Version, new DateOnly(2026, 9, 19), "SENTETIK-yanlis-tahsilat"))))
        {
            Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
            var resource = (await Json(proposed)).GetProperty("resource");
            proposalId = resource.GetProperty("id").GetGuid();
            proposalVersion = resource.GetProperty("version").GetString()!;
        }
        using (var approved = await checker.SendAsync(Post($"{FinanceEndpoints.ReversalProposalsPath}/{proposalId:D}/approval",
                   "SENTETIK-passive-reverse-approve", Guid.NewGuid().ToString("N"), new ApproveReversalRequest(proposalId, proposalVersion))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        }
        await RecordReceiptAsync(maker, bank, "1000.00", "after-reversal");

        // Outgoing: the company owes 2,500.00 (receivable side settled to zero). Two approved payments of 1,000.00 wait
        // against it; a third is refused at approval (2,000.00 + 1,000.00 > 2,500.00); each waiting one records.
        // (An opening payable: an incoming invoice would also ask the supplier-return cap, which is not under test here.)
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.OpeningPayableInvoice, "2500.00");
        var paymentA = await SavePaymentAsync(maker, bank, "a");
        var paymentB = await SavePaymentAsync(maker, bank, "b");
        var paymentC = await SavePaymentAsync(maker, bank, "c");
        await ApprovePaymentAsync(checker, paymentA, "a", HttpStatusCode.OK);
        await ApprovePaymentAsync(checker, paymentB, "b", HttpStatusCode.OK);
        await ApprovePaymentAsync(checker, paymentC, "c", HttpStatusCode.UnprocessableEntity);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id = @p AND Status = 0",
            ("@p", paymentC)));
        foreach (var payment in new[] { paymentA, paymentB })
        {
            using var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{payment:D}/record",
                $"SENTETIK-passive-pay-record-{payment:N}", Guid.NewGuid().ToString("N"),
                new RecordManualBankPaymentRequest(payment, "2", BankResultConfirmed: true)));
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p",
            ("@p", Party)));
        // 500.00 is left: the refused draft is still refused (1,000.00; outgoing stays refused, Soru 9), and a receipt has no
        // debit side to use — it is saved with the warning.
        using (var again = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{paymentC:D}/approval",
                   "SENTETIK-passive-pay-approve-c2", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(paymentC, "1"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
            Assert.Equal(FinancePassivePartyGate.ExceedsCode, Issue(await Json(again)));
        }
        using (var wrongSide = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-passive-wrong-side",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "100.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, wrongSide.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(wrongSide)));
        }

        // An unreadable balance is never guessed: Soru 9 still saves the receipt, and the answer says the excess is unknown.
        var drafts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptDrafts");
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "not-a-number");
        using (var unreadable = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-passive-unreadable",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "1.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, unreadable.StatusCode);
            Assert.Equal(FinancePassivePartyGate.UnavailableCode, Issue(await Json(unreadable)));
        }
        Assert.Equal(drafts + 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptDrafts"));
    }

    [SqlServerFact]
    public async Task Passive_party_two_receipts_and_two_payment_approvals_racing_for_one_balance_pass_once_each_round()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, "finance.bank-account.read");
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var other = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        using var secondChecker = run.Client(Approver, CompanyA);

        for (var round = 1; round <= 3; round++)
        {
            // Each round the party owes 1,500.00 more: two 1,000.00 receipts saved within it, recorded at once.
            await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
                FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "1500.00");
            var a = await SaveReceiptAsync(maker, bank, "1000.00", $"race-a-{round}");
            var b = await SaveReceiptAsync(other, bank, "1000.00", $"race-b-{round}");
            var recordA = maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{a.Id:D}/record",
                $"SENTETIK-passive-race-a-{round}", Guid.NewGuid().ToString("N"), new RecordRequest(a.Id, a.Version)));
            var recordB = other.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{b.Id:D}/record",
                $"SENTETIK-passive-race-b-{round}", Guid.NewGuid().ToString("N"), new RecordRequest(b.Id, b.Version)));
            var receipts = await Task.WhenAll(recordA, recordB);
            // Soru 9: both record; measured in turn under the account lock, exactly the second one warns (500.00 left).
            Assert.All(receipts, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            var warned = 0;
            foreach (var response in receipts)
            {
                if ((await Json(response)).GetProperty("issues").EnumerateArray()
                    .Any(x => x.GetProperty("code").GetString() == FinancePassivePartyGate.IncomingExcessCode)) warned++;
                response.Dispose();
            }
            Assert.Equal(1, warned);
            // The 500.00 over is the party's credit: the next round's seed of 1,500.00 leaves 1,000.00 to take.
            await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
                FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "500.00");
        }
        Assert.Equal(6, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE PartyId = @p AND Kind = 1",
            ("@p", Party)));

        // Outgoing: the company owes 1,500.00; two 1,000.00 payments approved at once — one waits, the other is refused.
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.OpeningPayableInvoice, "1500.00");
        var p1 = await SavePaymentAsync(maker, bank, "race-1");
        var p2 = await SavePaymentAsync(maker, bank, "race-2");
        var approvals = await Task.WhenAll(
            checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{p1:D}/approval", "SENTETIK-passive-race-p1",
                Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(p1, "1"))),
            secondChecker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{p2:D}/approval", "SENTETIK-passive-race-p2",
                Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(p2, "1"))));
        Assert.Equal(1, approvals.Count(response => response.StatusCode == HttpStatusCode.OK));
        var refusedApproval = Assert.Single(approvals, response => response.StatusCode != HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refusedApproval.StatusCode);
        Assert.Equal(FinancePassivePartyGate.ExceedsCode, Issue(await Json(refusedApproval)));
        foreach (var response in approvals) response.Dispose();
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p AND Status = 1", ("@p", Party)));
    }

    [SqlServerFact]
    public async Task Passive_dual_role_party_owed_100000_and_owing_60000_takes_100000_and_is_paid_60000_never_netted()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, "finance.bank-account.read");
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        // The party owes 100,000.00 on a receivable item; the company owes it 60,000.00 on a payable item (net 40,000.00).
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Receivable,
            FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, "100000.00");
        await SeedPassiveOpenItemAsync(run, FinanceOpenItemDirectionCodes.Payable,
            FinanceOpenItemSourceKinds.OpeningPayableInvoice, "60000.00");

        // Each side on its own: 100,000.01 in is saved with the Soru 9 warning; 60,000.01 out is refused, nothing written.
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-dual-in-over",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "100000.01"))))
        {
            Assert.Equal(HttpStatusCode.OK, over.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(over)));
        }
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-dual-out-over",
                   Guid.NewGuid().ToString("N"), Payment(bank, "60000.01"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, over.StatusCode);
            Assert.Equal(FinancePassivePartyGate.ExceedsCode, Issue(await Json(over)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ReceiptDrafts"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments"));

        // 100,000.00 is taken and 60,000.00 is paid; netting would have cut both to 40,000.00.
        await RecordReceiptAsync(maker, bank, "100000.00", "dual-in");
        Guid payment;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-dual-out",
                   Guid.NewGuid().ToString("N"), Payment(bank, "60000.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            payment = (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }
        await ApprovePaymentAsync(checker, payment, "dual", HttpStatusCode.OK);
        using (var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{payment:D}/record",
                   "SENTETIK-dual-out-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(payment, "2", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE PartyId = @p", ("@p", Party)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PartyId = @p",
            ("@p", Party)));
    }

    [SqlServerFact]
    public async Task Passive_customer_receipt_over_its_debt_is_recorded_with_the_warning_and_its_excess_is_refunded_to_the_kurus_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
            // S10 / FNS-D270: a SENTETIK cash-use owner holding 0.00 (no cash-use owner composed, a refund waits 503).
            UseCashUses(services, new SyntheticShippedUse { Amount = "0" });
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, "finance.bank-account.read");
        await run.GrantAsync(Proposer, CompanyA, [.. ManualPaymentPreparerGrants, FinancePermissionNames.PaymentReversePropose]);
        await run.GrantAsync(Approver, CompanyA, [.. ManualPaymentDeciderGrants, FinancePermissionNames.PaymentReverseApprove]);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        // Soru 9: the passive customer owes nothing, yet 500.00 from it is recorded; both the save and the record answer
        // warn "pasif cariden fazla tahsilat". Nothing is allocated, so the whole 500.00 is the excess left as its credit.
        Guid receiptId;
        string receiptVersion;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-passive-excess-save",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "500.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var answer = await Json(saved);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(answer));
            var source = answer.GetProperty("resource").GetProperty("source");
            (receiptId, receiptVersion) = (source.GetProperty("id").GetGuid(), source.GetProperty("version").GetString()!);
        }
        using (var recorded = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{receiptId:D}/record",
                   "SENTETIK-passive-excess-record", Guid.NewGuid().ToString("N"), new RecordRequest(receiptId, receiptVersion))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
            Assert.Equal(FinancePassivePartyGate.IncomingExcessCode, Issue(await Json(recorded)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents WHERE SourceId = @s",
            ("@s", receiptId)));

        // The refund (OutgoingRefund: up to the party's own unallocated receipts): one kuruş past the excess is refused and
        // writes nothing; exactly the excess is saved, approved and recorded.
        using (var over = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-passive-refund-over",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(over)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));
        Guid refundId;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-passive-refund",
                   Guid.NewGuid().ToString("N"), Refund(bank, "500.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var answer = await Json(saved);
            Assert.Empty(answer.GetProperty("issues").EnumerateArray());
            refundId = answer.GetProperty("resource").GetProperty("id").GetGuid();
        }
        await ApprovePaymentAsync(checker, refundId, "refund", HttpStatusCode.OK);
        // While it waits for its record, the approved refund already uses the excess: one kuruş more is refused.
        using (var waiting = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, "SENTETIK-passive-refund-waiting",
                   Guid.NewGuid().ToString("N"), Refund(bank, "0.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, waiting.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(waiting)));
        }
        using (var recorded = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/record",
                   "SENTETIK-passive-refund-record", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(refundId, "2", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @p AND PartyId = @party",
            ("@p", refundId), ("@party", Party)));
        // Recorded, the refund keeps using the excess (money given back, no longer "approved and waiting", counted once):
        // one kuruş more is still refused and writes nothing, so the same excess is never refunded twice.
        using (var afterRecord = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-passive-refund-after-record", Guid.NewGuid().ToString("N"), Refund(bank, "0.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, afterRecord.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(afterRecord)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));

        // An approved reversal of the recorded refund gave nothing back: the excess is refundable again, to the kuruş.
        Guid proposalId;
        string proposalVersion;
        using (var proposed = await maker.SendAsync(Post(
                   $"{FinanceEndpoints.ManualBankPaymentsPath}/{refundId:D}/reversal-proposals",
                   "SENTETIK-passive-refund-reverse", Guid.NewGuid().ToString("N"),
                   new ProposePaymentReversalRequest(refundId, "3", new DateOnly(2026, 9, 18), "SENTETIK iade geri alindi"))))
        {
            Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
            var resource = (await Json(proposed)).GetProperty("resource");
            (proposalId, proposalVersion) = (resource.GetProperty("id").GetGuid(), resource.GetProperty("version").GetString()!);
        }
        using (var reversed = await checker.SendAsync(Post(
                   $"{FinanceEndpoints.PaymentReversalProposalsPath}/{proposalId:D}/approval",
                   "SENTETIK-passive-refund-reverse-approve", Guid.NewGuid().ToString("N"),
                   new ApprovePaymentReversalRequest(proposalId, proposalVersion))))
        {
            Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
        }
        using (var overAgain = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-passive-refund-after-reversal-over", Guid.NewGuid().ToString("N"), Refund(bank, "500.01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, overAgain.StatusCode);
            Assert.Equal(FinanceCustomerRefundCashUseGuard.ExceedsCode, Issue(await Json(overAgain)));
        }
        using (var again = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-passive-refund-after-reversal", Guid.NewGuid().ToString("N"), Refund(bank, "500.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p",
            ("@p", Party)));
    }

    [SqlServerFact]
    public async Task Two_passive_refund_requests_of_the_whole_excess_saved_at_the_same_moment_let_exactly_one_pass_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticPassiveParties>();
            services.RemoveAll<IFinanceRecordPeriodRule>();
            services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
            services.RemoveAll<IFinanceTreasuryBalanceGuard>();
            services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
            // S10 / FNS-D270: a SENTETIK cash-use owner holding 0.00 (no cash-use owner composed, a refund waits 503).
            UseCashUses(services, new SyntheticShippedUse { Amount = "0" });
        });
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA,
            FinancePermissionNames.DraftSave, FinancePermissionNames.DraftRead, FinancePermissionNames.AmountRead,
            FinancePermissionNames.Record, "finance.bank-account.read");
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        // The passive customer's 500.00 receipt is recorded with the Soru 9 warning: 500.00 is its refundable excess.
        Guid receiptId;
        string receiptVersion;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, "SENTETIK-passive-race-save",
                   Guid.NewGuid().ToString("N"), Receipt(bank, "500.00"))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
            (receiptId, receiptVersion) = (source.GetProperty("id").GetGuid(), source.GetProperty("version").GetString()!);
        }
        using (var recorded = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{receiptId:D}/record",
                   "SENTETIK-passive-race-record", Guid.NewGuid().ToString("N"), new RecordRequest(receiptId, receiptVersion))))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }

        // FNS-D270 (the one measure): a refund request reserves its amount from its draft save. Two requests of the whole
        // excess saved at the same moment: the locks (passive party account, then customer account) order them, the later one
        // measures the earlier one's reservation and is refused (409); nothing of it is written.
        using var start = new Barrier(2);
        var saves = new[] { "first", "second" }.Select(label => Task.Run(async () =>
        {
            start.SignalAndWait(TimeSpan.FromSeconds(30));
            using var response = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                $"SENTETIK-passive-race-refund-{label}", Guid.NewGuid().ToString("N"), Refund(bank, "500.00")));
            if (response.StatusCode == HttpStatusCode.OK) return (response.StatusCode, Code: (string?)null);
            var body = await Json(response);
            return (response.StatusCode, Code: response.StatusCode == HttpStatusCode.ServiceUnavailable
                ? body.GetProperty("code").GetString() : Issue(body));
        })).ToArray();
        var answers = await Task.WhenAll(saves);
        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        // The later one is refused, writing nothing: it measured the earlier reservation (409), or — when both draft saves
        // had already read their idempotency ranges before the locks and SQL Server picked it as the deadlock victim — the
        // draft save's own definite coded refusal (503 finance_customer_refund_cash_use_unavailable, rolled back).
        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Conflict
            && answer.Code == FinanceCustomerRefundCashUseGuard.ExceedsCode
            || answer.StatusCode == HttpStatusCode.ServiceUnavailable
            && answer.Code == FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p AND Status = 0", ("@p", Party)));
        var reserved = await run.ScalarAsync<Guid>("SELECT Id FROM finance.ManualBankPayments WHERE PartyId = @p", ("@p", Party));
        // The reserved request is approved: it never reserves against itself.
        await ApprovePaymentAsync(checker, reserved, "race", HttpStatusCode.OK);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE PartyId = @p AND Status = 1", ("@p", Party)));
    }

    private static ManualBankPaymentDraftSaveRequest Refund(Guid bank, string amount)
    {
        var request = Payment(bank, amount);
        return request with { Preparation = request.Preparation with { Purpose = ManualBankPaymentPurpose.CustomerAdvanceRefund } };
    }

    private static ManualBankPaymentDraftSaveRequest Payment(Guid bank, string amount)
    {
        var request = PaymentSave(bank, linkedDocument: null);
        return request with { Preparation = request.Preparation with { Money = new MoneyText(amount, Lira) } };
    }

    private static DraftSaveRequest Receipt(Guid bank, string amount)
    {
        var request = Save(bank, Party, draftId: null, expectedVersion: null);
        return request with { Preparation = request.Preparation with { Money = new MoneyText(amount, Lira) } };
    }

    private static async Task<(Guid Id, string Version)> SaveReceiptAsync(HttpClient maker, Guid bank, string amount, string label)
    {
        using var saved = await maker.SendAsync(Post(FinanceEndpoints.DraftsPath, $"SENTETIK-passive-save-{label}",
            Guid.NewGuid().ToString("N"), Receipt(bank, amount)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var source = (await Json(saved)).GetProperty("resource").GetProperty("source");
        return (source.GetProperty("id").GetGuid(), source.GetProperty("version").GetString()!);
    }

    private static async Task<(Guid Id, string Version)> RecordReceiptAsync(HttpClient maker, Guid bank, string amount,
        string label)
    {
        var (id, version) = await SaveReceiptAsync(maker, bank, amount, label);
        using var recorded = await maker.SendAsync(Post($"{FinanceEndpoints.ManualReceiptsPath}/{id:D}/record",
            $"SENTETIK-passive-record-{label}", Guid.NewGuid().ToString("N"), new RecordRequest(id, version)));
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        return (id, (await Json(recorded)).GetProperty("resource").GetProperty("source").GetProperty("version").GetString()!);
    }

    private static async Task<Guid> SavePaymentAsync(HttpClient maker, Guid bank, string label)
    {
        using var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, $"SENTETIK-passive-pay-{label}",
            Guid.NewGuid().ToString("N"), PaymentSave(bank, linkedDocument: null)));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
    }

    private static async Task ApprovePaymentAsync(HttpClient checker, Guid id, string label, HttpStatusCode expected)
    {
        using var approved = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/approval",
            $"SENTETIK-passive-pay-approve-{label}", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(id, "1")));
        Assert.Equal(expected, approved.StatusCode);
        if (expected != HttpStatusCode.OK) Assert.Equal(FinancePassivePartyGate.ExceedsCode, Issue(await Json(approved)));
    }

    private static async Task SeedPassiveOpenItemAsync(Run run, int direction, string sourceKind, string amount)
    {
        var batch = Guid.NewGuid();
        var checksum = new string('a', 64);
        // Every opening kind carries its ledger day and cut-off (CK_OpenItems_LedgerDay).
        DateOnly? openingDay = sourceKind.StartsWith("opening.", StringComparison.Ordinal) ? new DateOnly(2026, 9, 30) : null;
        await using var context = run.Context(CompanyA);
        context.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
        {
            Id = batch, CompanyId = CompanyA, SourceKind = sourceKind, SourceVersion = "1", SourceChecksum = checksum,
            IdempotencyKeyHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            PayloadHash = new string('c', 64), ActorId = "SENTETIK-passive", ResultJson = "{}",
            CorrelationId = "SENTETIK-passive", AdmittedAtUtc = DateTimeOffset.UtcNow,
        });
        context.OpenItems.Add(new FinanceOpenItemRow
        {
            Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = sourceKind, SourceId = Guid.NewGuid(),
            SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = batch, SourceBatchVersion = "1",
            SourceBatchChecksum = checksum, Direction = direction, PartyId = Party, CompanyAccountId = PartyAccount,
            CurrencyId = Lira, OriginalAmountText = amount, OutstandingAmountText = amount,
            Status = FinanceOpenItemStatuses.Open, Version = 1, EconomicDate = new DateOnly(2026, 9, 1),
            LedgerOn = openingDay, OpeningCutoffOn = openingDay, CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK", CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>SENTETIK: the test party's account is found, of company A, and passive (the account was deactivated).</summary>
    private sealed class SyntheticPassiveParties : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == Party && companyAccountId == PartyAccount && context.CompanyId == CompanyA
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(partyId, companyAccountId, CompanyA, IsActive: false, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }
}
