using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-043 over HTTP and real SQL (SENTETIK data only): the supplier advance endpoints on the real host — the link reads the
/// purchase order through the composed port, replays by its key and refuses a second link; the pending list and the
/// decisions answer with their stated codes; without the needed grant a call is a 403.
/// </summary>
public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    private static readonly Guid AdvanceOrderHttp = Guid.Parse("f1000000-0000-4000-8000-0000000000a1");

    [SqlServerFact]
    public async Task AG043_the_supplier_advance_endpoints_link_list_and_refuse_with_stated_codes_over_HTTP()
    {
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePurchaseOrderReadPortV1>();
            services.AddSingleton<IFinancePurchaseOrderReadPortV1, SyntheticHttpOrders>();
        });
        var payment = Guid.NewGuid();
        await run.ScalarAsync<int>(
            "INSERT INTO finance.ManualBankPayments (Id, CompanyId, Version, PartyId, CompanyAccountId, TreasuryAccountId, CurrencyId, "
            + "AmountText, ProfileId, ProfileVersion, OccurredOn, Status, PreparedBy, PreparedAtUtc, ApprovedBy, ApprovedAtUtc, "
            + "BankResultConfirmed, Purpose) VALUES (@id, @c, 3, @party, @account, NEWID(), @cur, N'1000.00', N'SENTETIK', '1', "
            + "'2026-09-18', 1, N'SENTETIK-preparer', SYSDATETIMEOFFSET(), N'SENTETIK-approver', SYSDATETIMEOFFSET(), 0, 1); SELECT 1;",
            ("@id", payment), ("@c", CompanyA), ("@party", Party), ("@account", PartyAccount), ("@cur", Lira));
        using var nobody = run.Client(Approver, CompanyA);
        using (var denied = await nobody.SendAsync(Post(FinanceEndpoints.SupplierAdvancesPath, "SENTETIK-ag043-denied",
                   Guid.NewGuid().ToString("N"), new LinkFinanceSupplierAdvanceV1(payment, AdvanceOrderHttp))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        await run.GrantAsync(Proposer, CompanyA, FinanceSupplierAdvancePermissionsV1.Link, FinancePermissionNames.PartyLedgerRead,
            FinancePermissionNames.PartyLedgerAmountRead);
        await run.GrantAsync(Approver, CompanyA, FinanceSupplierAdvancePermissionsV1.ApproveOffset,
            FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead);
        using var linker = run.Client(Proposer, CompanyA);
        using var accountant = run.Client(Approver, CompanyA);
        var link = new LinkFinanceSupplierAdvanceV1(payment, AdvanceOrderHttp);
        var correlation = Guid.NewGuid().ToString("N");
        using (var linked = await linker.SendAsync(Post(FinanceEndpoints.SupplierAdvancesPath, "SENTETIK-ag043-link", correlation, link)))
        {
            Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
            Assert.Equal(AdvanceOrderHttp, (await Json(linked)).GetProperty("link").GetProperty("purchaseOrderId").GetGuid());
        }
        using (var replay = await linker.SendAsync(Post(FinanceEndpoints.SupplierAdvancesPath, "SENTETIK-ag043-link",
                   Guid.NewGuid().ToString("N"), link)))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        }
        using (var again = await linker.SendAsync(Post(FinanceEndpoints.SupplierAdvancesPath, "SENTETIK-ag043-link-again",
                   Guid.NewGuid().ToString("N"), link)))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Equal(FinanceSupplierAdvanceCodesV1.AlreadyLinked, (await Json(again)).GetProperty("code").GetString());
        }

        using (var pending = await accountant.GetAsync(FinanceEndpoints.SupplierAdvancesPath + "/offsets/pending"))
        {
            Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
            Assert.Empty((await Json(pending)).GetProperty("items").EnumerateArray());
        }
        var unknown = Guid.NewGuid();
        using (var missing = await accountant.SendAsync(Post($"{FinanceEndpoints.SupplierAdvancesPath}/offsets/{unknown:D}/approval",
                   "SENTETIK-ag043-approve-missing", Guid.NewGuid().ToString("N"), new DecideFinanceSupplierAdvanceOffsetV1("1"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
            Assert.Equal(FinanceSupplierAdvanceCodesV1.ProposalNotFound, (await Json(missing)).GetProperty("code").GetString());
        }
        using (var noReason = await accountant.SendAsync(Post($"{FinanceEndpoints.SupplierAdvancesPath}/offsets/{unknown:D}/rejection",
                   "SENTETIK-ag043-reject-no-reason", Guid.NewGuid().ToString("N"), new DecideFinanceSupplierAdvanceOffsetV1("1"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
            Assert.Equal(FinanceSupplierAdvanceCodesV1.RequestInvalid, (await Json(noReason)).GetProperty("code").GetString());
        }
    }

    /// <summary>SENTETIK: one open purchase order of the test supplier account, in lira.</summary>
    private sealed class SyntheticHttpOrders : IFinancePurchaseOrderReadPortV1
    {
        public Task<FinancePurchaseOrderReadResultV1> ReadAsync(Guid companyId, Guid purchaseOrderId,
            CancellationToken cancellationToken) =>
            Task.FromResult(companyId == CompanyA && purchaseOrderId == AdvanceOrderHttp
                ? new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.Found, new FinancePurchaseOrderV1(companyId,
                    purchaseOrderId, "1", "SENTETIK-SAS-HTTP", Party, PartyAccount, Lira, FinancePurchaseOrderStateV1.Open))
                : new FinancePurchaseOrderReadResultV1(FinancePurchaseOrderReadOutcomeV1.NotFound, null));
    }
}
