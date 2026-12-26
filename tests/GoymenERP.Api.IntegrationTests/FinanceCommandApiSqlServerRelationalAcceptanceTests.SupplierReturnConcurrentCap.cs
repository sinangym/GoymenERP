using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P1 over HTTP and real SQL (SENTETIK, cash payments): with 480,000.00 payable
/// and 42,000.00 of returned goods pending, the recorded supplier payments not yet settled against an invoice use the usable
/// payable, measured again at the record under the supplier account lock. Approved but unrecorded payments are not deducted.
/// Two payments recorded one after the other, or at the same time, never exceed 438,000.00 together.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task P1_recorded_supplier_payments_together_never_exceed_the_payable_less_the_pending_return()
    {
        await using var cap = await CapRun.StartAsync();
        // 438,000.01 is refused at the approval; 200,000.00 then 238,000.01 is refused and 238,000.00 passes.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cap.ApproveAsync(await cap.SaveAsync("438000.01"))).Status);
        Assert.Equal(HttpStatusCode.OK, (await cap.PayAsync("200000.00")).Status);
        var over = await cap.PayAsync("238000.01");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, FinanceSupplierReturnPaymentCap.ExceedsCode), (over.Status, over.Code));
        Assert.Equal(HttpStatusCode.OK, (await cap.PayAsync("238000.00")).Status);

        // 200,000.00 + 238,000.00 are recorded; 238,000.01 was refused at its approval (the recorded 200,000.00 is already
        // deducted there), so it stays a draft and moved nothing.
        Assert.Equal(2, await cap.Run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Status = 2 AND AmountText IN ('200000.00', '238000.00')"));
        Assert.Equal(1, await cap.Run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Status = 0 AND AmountText = '238000.01'"));
        Assert.Equal(2, await cap.Run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
    }

    [SqlServerFact]
    public async Task P1_two_approved_supplier_payments_one_after_the_other_and_at_the_same_time_record_only_one()
    {
        await using var cap = await CapRun.StartAsync();
        var first = await cap.SaveAsync("438000.00");
        var second = await cap.SaveAsync("438000.00");
        // Approved but unrecorded payments are not deducted: both approvals pass.
        Assert.Equal(HttpStatusCode.OK, (await cap.ApproveAsync(first)).Status);
        Assert.Equal(HttpStatusCode.OK, (await cap.ApproveAsync(second)).Status);

        // At the same time: the supplier account lock measures them in turn; exactly one is recorded.
        var both = await Task.WhenAll(cap.RecordAsync(first), cap.RecordAsync(second));
        Assert.Single(both, x => x.Status == HttpStatusCode.OK);
        Assert.Single(both, x => x.Status != HttpStatusCode.OK);
        Assert.Equal(1, await cap.Run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Status = 2"));
        Assert.Equal(1, await cap.Run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));

        // One after the other: the one left approved is refused at its record with the cap code.
        var left = both[0].Status == HttpStatusCode.OK ? second : first;
        var again = await cap.RecordAsync(left, "again");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, FinanceSupplierReturnPaymentCap.ExceedsCode), (again.Status, again.Code));
        Assert.Equal(1, await cap.Run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));

        // Without a pending return nothing changes: the same payment records.
        cap.Pending.Set(cap.Invoice, "0");
        Assert.Equal(HttpStatusCode.OK, (await cap.RecordAsync(left, "no-return")).Status);
    }

    /// <summary>SENTETIK fixture: 480,000.00 purchase payable of <see cref="Party"/>, 42,000.00 pending return, a cash account.</summary>
    private sealed class CapRun : IAsyncDisposable
    {
        private HttpClient preparer = null!;
        private HttpClient decider = null!;
        private Guid cash;
        public Run Run { get; private init; } = null!;
        public MutablePendingReturns Pending { get; } = new();
        public Guid Invoice { get; } = Guid.NewGuid();

        public static async Task<CapRun> StartAsync()
        {
            var pending = new MutablePendingReturns();
            var run = await Run.StartAsync(services =>
            {
                services.RemoveAll<IFinancePartyAccountPort>();
                services.AddSingleton<SyntheticGate>();
                services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
                services.RemoveAll<IFinanceRecordPeriodRule>();
                services.AddScoped<IFinanceRecordPeriodRule, SyntheticOpenPeriodRule>();
                services.RemoveAll<IFinanceTreasuryBalanceGuard>();
                services.AddScoped<IFinanceTreasuryBalanceGuard, SyntheticSufficientBankBalance>();
                services.AddSingleton<IFinanceSupplierReturnPendingPortV1>(pending);
            });
            var cap = new CapRun { Run = run };
            cap.Pending.Set(cap.Invoice, "42000.00");
            pending.Use(cap.Pending);
            cap.cash = Guid.NewGuid();
            var batch = Guid.NewGuid();
            var checksum = new string('a', 64);
            await using (var context = run.Context(CompanyA))
            {
                context.CashAccounts.Add(new CashAccountRow
                {
                    Id = cap.cash, CompanyId = CompanyA, CurrencyId = Lira, DisplayName = "SENTETIK kasa", Status = 2, Version = 2,
                    ProposedBy = "SENTETIK-cash-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                    DecidedBy = "SENTETIK-cash-checker", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
                });
                context.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
                {
                    Id = batch, CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                    SourceVersion = "1", SourceChecksum = checksum, IdempotencyKeyHash = new string('b', 64),
                    PayloadHash = new string('c', 64), ActorId = "SENTETIK-p1", ResultJson = "{}",
                    CorrelationId = "SENTETIK-p1", AdmittedAtUtc = DateTimeOffset.UtcNow,
                });
                context.OpenItems.Add(new FinanceOpenItemRow
                {
                    Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                    SourceId = cap.Invoice, SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = batch,
                    SourceBatchVersion = "1", SourceBatchChecksum = checksum, Direction = FinanceOpenItemDirectionCodes.Payable,
                    PartyId = Party, CompanyAccountId = PartyAccount, CurrencyId = Lira, OriginalAmountText = "480000.00",
                    OutstandingAmountText = "480000.00", Status = FinanceOpenItemStatuses.Open, Version = 1,
                    EconomicDate = new DateOnly(2026, 9, 1), CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK",
                    CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
                });
                await context.SaveChangesAsync();
            }
            await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
            await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
            cap.preparer = run.Client(Proposer, CompanyA);
            cap.decider = run.Client(Approver, CompanyA);
            return cap;
        }

        public async Task<Guid> SaveAsync(string amount)
        {
            var request = new ManualBankPaymentDraftSaveRequest(null, null, new ManualBankPaymentPreparation(Party, PartyAccount, cash,
                new MoneyText(amount, Lira),
                new ProfileReference(ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.ProfileId.ToString("D"),
                    ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new DateOnly(2026, 9, 18), null, null, null, ManualBankPaymentPurpose.SupplierPayment, FinanceTreasuryAccountKindV1.Cash), null);
            using var saved = await preparer.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, $"SENTETIK-p1-save-{Guid.NewGuid():N}",
                Guid.NewGuid().ToString("N"), request));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }

        public async Task<(HttpStatusCode Status, string? Code)> ApproveAsync(Guid payment)
        {
            using var answer = await decider.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{payment:D}/approval",
                $"SENTETIK-p1-approve-{payment:N}", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(payment, "1")));
            return (answer.StatusCode, answer.StatusCode == HttpStatusCode.UnprocessableEntity ? Issue(await Json(answer)) : null);
        }

        public async Task<(HttpStatusCode Status, string? Code)> RecordAsync(Guid payment, string attempt = "first")
        {
            // Each attempt has its own client: two concurrent records are two independent requests.
            using var client = Run.Client(Approver, CompanyA);
            using var answer = await client.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{payment:D}/record",
                $"SENTETIK-p1-record-{attempt}-{payment:N}", Guid.NewGuid().ToString("N"),
                new RecordManualBankPaymentRequest(payment, "2", BankResultConfirmed: true)));
            return (answer.StatusCode, answer.StatusCode == HttpStatusCode.UnprocessableEntity ? Issue(await Json(answer)) : null);
        }

        public async Task<(HttpStatusCode Status, string? Code)> PayAsync(string amount)
        {
            var payment = await SaveAsync(amount);
            var approved = await ApproveAsync(payment);
            return approved.Status == HttpStatusCode.OK ? await RecordAsync(payment) : approved;
        }

        public async ValueTask DisposeAsync()
        {
            preparer.Dispose();
            decider.Dispose();
            await Run.DisposeAsync();
        }
    }
}
