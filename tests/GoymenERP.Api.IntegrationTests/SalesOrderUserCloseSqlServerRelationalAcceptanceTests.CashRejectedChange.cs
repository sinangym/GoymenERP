using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D550 on a REAL SQL Server: an approved order (Rev.0, 12 000 kg at
/// 25 TL + 20 % VAT = 360 000) gets a price change to 30 TL (Rev.1, it would be 432 000) that is REJECTED. The user converts the order
/// to cash on its last approved revision; the payment gate values the vehicle from Rev.0 — 360 000 paid covers it — and Rev.1's
/// price is used nowhere. Restored from the database the conversion names Rev.0 and the order still shows the rejected change.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit Rejected = new("sales.order-draft.rejected.v1", "Reject", "SENTETIK reddedildi");

    [SqlServerFact]
    public async Task SAT_D550_a_rejected_price_change_is_converted_on_rev0_and_the_vehicle_is_valued_at_rev0_on_real_sql()
    {
        await using var run = await Run.StartAsync(readySeam: true);
        var (party, account) = await CreatePhysicalClosureCustomer(run);
        await WorkingTermsAsync(run, party, account, cash: false);
        await CashCapAsync(run);
        var order = await CashOrder(run, party, account, "12000", "25", "r550");

        await using (var scope = run.SalesStore(CompanyA))
        {
            var line = order.Lines[0];
            var revised = await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope("r550x-rev"), Hash("r550x-rev"),
                SalesDraftCommands.ReviseCommercialV1, order.Id, (draft, now) => draft.ReviseCommercial(order.Version,
                    [new LineCommercialInput(line.Id, SalesOrderDraft.WithDiscountLimitCheck(new("30", KgUnit, null), SalesDiscountLimit.Undefined,
                        run.Actor, now))], run.Actor, now),
                new("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK"), _ => Task.CompletedTask);
            var exceptions = new List<LineDiscountExceptionApprovalInput> { new(line.Id, "SENTETIK fiyat") };
            var checkedPrice = await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope("r550x-price", "SENTETIK-price-checker"),
                Hash("r550x-price"), SalesDraftCommands.ApproveDiscountExceptionsV1, order.Id, (draft, now) =>
                { draft.ApproveDiscountExceptions(revised!.Draft.Version, exceptions, "SENTETIK-price-checker", now); return null; },
                new("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"), _ => Task.CompletedTask,
                default, SalesRiskCheckSqlServerRelationalAcceptanceTests.SecondShipmentReplayProjection);
            var submitted = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("r550x-submit"), Hash("r550x-submit"),
                SalesDraftCommands.SubmitV1, order.Id, (value, now) => value.Submit(checkedPrice!.Draft.Version, run.Actor, now), Submitted);
            var rejected = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("r550x-reject", "SENTETIK-order-checker"), Hash("r550x-reject"),
                SalesDraftCommands.RejectV1, order.Id, (value, now) => value.Reject(submitted!.Draft.Version, "SENTETIK-order-checker",
                    "SENTETIK fiyat reddi", now), Rejected);
            Assert.Equal((InternalApprovalState.Rejected, 1), (rejected!.Draft.ApprovalState, rejected.Draft.Revision));

            await scope.Store.ConvertDraftToCashAsync(run.SalesEnvelope("r550x-cash"), Hash("r550x-cash"), SalesDraftCommands.ConvertToCashV1,
                order.Id, (draft, now) => draft.ConvertToCash(rejected.Draft.Version, run.Actor, "SENTETIK ödeme gecikti", now), ConvertedToCash,
                (_, _) => Task.CompletedTask);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT Revision FROM sales.DraftCashConversions WHERE DraftId = @d", ("@d", order.Id)));
        await using (var reader = run.SalesStore(CompanyA))
        {
            var stored = (await reader.Store.FindDraftAsync(order.Id))!;
            Assert.Equal((InternalApprovalState.Rejected, 0), (stored.ApprovalState, stored.CashConversion!.Revision));
        }

        // Valued at Rev.0 (360 000), never Rev.1 (432 000): the 360 000 paid covers the vehicle exactly.
        await CashReceipt(run, order, "360000.00");
        var vehicle = await CashStageAsync(run, Vehicle(order, "12000"));
        Assert.Equal((SalesShipmentPaymentResultV1.Covered, SalesPaymentTermsV1.Cash), (vehicle.Result, vehicle.Terms));
        Assert.Equal(360000m, await run.ScalarAsync<decimal>("SELECT SUM(CoveredAmount) FROM sales.ShipmentCashUses"));
    }
}
