using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 / Q-06 over HTTP and real SQL (SENTETIK): a supplier payment names an account, not an
/// invoice, so at its approval and again right before its record the account's usable payable (open purchase invoice payable
/// less pending supplier returns) caps it. A return that becomes pending after the approval refuses the record; the payment
/// stays approved and nothing moves.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG080_a_supplier_payment_is_capped_by_the_pending_return_at_approval_and_again_right_before_its_record()
    {
        var pending = new MutablePendingReturns();
        await using var run = await Run.StartAsync(services =>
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
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        var invoice = Guid.NewGuid();
        var batch = Guid.NewGuid();
        var checksum = new string('a', 64);
        await using (var context = run.Context(CompanyA))
        {
            context.OpenItemSourceBatches.Add(new FinanceOpenItemSourceBatchRow
            {
                Id = batch, CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                SourceVersion = "1", SourceChecksum = checksum, IdempotencyKeyHash = new string('b', 64),
                PayloadHash = new string('c', 64), ActorId = "SENTETIK-ag080", ResultJson = "{}",
                CorrelationId = "SENTETIK-ag080", AdmittedAtUtc = DateTimeOffset.UtcNow,
            });
            context.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment,
                SourceId = invoice, SourceLineId = Guid.NewGuid(), SourceVersion = "1", SourceBatchId = batch,
                SourceBatchVersion = "1", SourceBatchChecksum = checksum, Direction = FinanceOpenItemDirectionCodes.Payable,
                PartyId = Party, CompanyAccountId = PartyAccount, CurrencyId = Lira, OriginalAmountText = "1000.00",
                OutstandingAmountText = "1000.00", Status = FinanceOpenItemStatuses.Open, Version = 1,
                EconomicDate = new DateOnly(2026, 9, 1), CreatedBy = "SENTETIK", UpdatedBy = "SENTETIK",
                CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();
        }
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var preparer = run.Client(Proposer, CompanyA);
        using var decider = run.Client(Approver, CompanyA);

        async Task<Guid> SaveAsync(string key)
        {
            using var saved = await preparer.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath, key, Guid.NewGuid().ToString("N"),
                PaymentSave(bank, linkedDocument: null)));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await Json(saved)).GetProperty("resource").GetProperty("id").GetGuid();
        }

        // 1,000.00 open, 600.00 pending: usable 400.00, so the 1,000.00 payment is refused at its approval.
        pending.Set(invoice, "600.00");
        var refused = await SaveAsync("SENTETIK-ag080-cap-save-1");
        using (var approval = await decider.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{refused:D}/approval",
                   "SENTETIK-ag080-cap-approve-1", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(refused, "1"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, approval.StatusCode);
            Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, Issue(await Json(approval)));
        }

        // No pending return: approved as before. A 0.01 return pending afterwards refuses the record; it stays approved.
        pending.Set(invoice, "0");
        var late = await SaveAsync("SENTETIK-ag080-cap-save-2");
        using (var approval = await decider.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{late:D}/approval",
                   "SENTETIK-ag080-cap-approve-2", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(late, "1"))))
        {
            Assert.Equal(HttpStatusCode.OK, approval.StatusCode);
        }
        pending.Set(invoice, "0.01");
        using (var record = await decider.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{late:D}/record",
                   "SENTETIK-ag080-cap-record-2", Guid.NewGuid().ToString("N"),
                   new RecordManualBankPaymentRequest(late, "2", BankResultConfirmed: true))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, record.StatusCode);
            Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, Issue(await Json(record)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id = @p AND Status = 1", ("@p", late)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE EventType LIKE 'finance.party-payment.%'"));
    }

    /// <summary>SENTETIK: Purchasing's pending return read, set by the test (a test input, not a Purchasing figure).</summary>
    private sealed class MutablePendingReturns : IFinanceSupplierReturnPendingPortV1
    {
        private readonly Dictionary<Guid, string> pending = [];
        private MutablePendingReturns? shared;

        /// <summary>Answers from another instance (a fixture built after the host keeps its own handle).</summary>
        public void Use(MutablePendingReturns other) => shared = other;

        public void Set(Guid invoice, string amount)
        {
            lock (pending) pending[invoice] = amount;
        }

        public Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken)
        {
            if (shared is not null) return shared.ReadAsync(companyId, invoiceIds, cancellationToken);
            lock (pending)
                return Task.FromResult(new FinanceSupplierReturnPendingResultV1(true, invoiceIds.Select(id =>
                    new FinanceSupplierReturnPendingV1(id, Lira, pending.TryGetValue(id, out var value) ? value : "0", "1")).ToArray()));
        }
    }
}
