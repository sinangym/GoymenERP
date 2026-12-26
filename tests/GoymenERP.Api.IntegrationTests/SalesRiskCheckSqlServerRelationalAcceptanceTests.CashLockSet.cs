using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D550 inceleme on a REAL SQL Server with the REAL host, over HTTP: an approved order (Rev.0, line A) gets a change that
/// replaces A by line X (Rev.1) and is REJECTED — A comes back (SAT-D211) and shipments run on it, X stays as a removed line. The conversion takes the
/// F-017 lock of every line of the order and of its last approved revision (A and X, A first), so it meets a writer on either
/// line, in both orders:
/// <list type="bullet">
/// <item>shipment first: another transaction holds X's lock and commits an issued instruction under it; the conversion waits for
/// it and answers "araç yolda" (the old lock set — the active lines alone — took only A and would not have waited);</item>
/// <item>conversion first: the conversion already holds A's lock (it waits on X); a shipment asking A's lock is turned away
/// while the conversion runs and, once the conversion commits, sees the order converted.</item>
/// </list>
/// X's id is chosen so the conversion's fixed lock order is known: first in the shipment-first order (the conversion holds nothing
/// while it waits, so the instruction issue never waits on it), last in the conversion-first order.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit LinesRevisedForCash = new("sales.order-draft.lines-revised.v1", "ReviseLines", "SENTETIK satır");
    private static readonly Guid OtherProductForCash = Guid.Parse("6b7e0c11-5d2b-4c8e-9f10-2b3c4d5e6f15");
    private static readonly SalesDraftStateAudit RejectedForCash = new("sales.order-draft.rejected.v1", "Reject", "SENTETIK reddedildi");

    [SqlServerFact]
    public async Task SAT_D550_review_C_P2_the_conversion_of_a_rejected_change_meets_a_shipment_on_either_line_in_both_orders_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var editor = await run.GrantAsync(TestUsers.CompanyA, CompanyA, SalesPermissionManifestV1.DraftsRead,
            SalesPermissionManifestV1.OrdersHeaderWrite);
        using var client = run.Client(editor, CompanyA);

        // Shipment first (X sorts first): X's lock is held, an instruction is issued under it, then released. The conversion waited and loses.
        var (first, firstAdded) = await RejectedChangeAsync(run, "p2s", Guid.Parse("00000000-0000-4000-8000-00000000000a"));
        Assert.Equal(firstAdded, first.CashConversionLockLineIds[0]);
        var firstPath = $"{SalesEndpoints.DraftsPath}/{first.Id:D}/cash-conversion";
        await using (var holder = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await holder.OpenAsync();
            await using var holding = (SqlTransaction)await holder.BeginTransactionAsync();
            Assert.Equal(0, await AppLockAsync(holder, holding, firstAdded, timeoutMilliseconds: 0));

            var conversion = ConvertAsync(client, firstPath, "SENTETIK-p2s-1", first.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await Task.Delay(TimeSpan.FromSeconds(1));
            Assert.False(conversion.IsCompleted);
            await run.IssuedInstructionAsync(CompanyA, first, "p2s", 10m);
            await holding.CommitAsync();

            var answer = await conversion;
            Assert.Equal((HttpStatusCode.Conflict, "sales_cash_conversion_vehicle_in_transit"), (answer.Status, answer.Code));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[DraftCashConversions] WHERE [DraftId] = @d", ("@d", first.Id)));

        // Conversion first (X sorts last): X's lock is held so the conversion stops after taking A's. A shipment asking A's lock is turned away
        // while the conversion runs; once it commits the shipment takes A's lock and reads the order converted.
        var (second, secondAdded) = await RejectedChangeAsync(run, "p2c", Guid.Parse("ffffffff-ffff-4fff-bfff-ffffffffffff"));
        var approvedLine = Assert.Single(second.Lines).Id;
        Assert.Equal(secondAdded, second.CashConversionLockLineIds[^1]);
        var secondPath = $"{SalesEndpoints.DraftsPath}/{second.Id:D}/cash-conversion";
        await using var shipper = new SqlConnection(run.Factory.DatabaseConnectionString);
        await shipper.OpenAsync();
        await using var shipping = (SqlTransaction)await shipper.BeginTransactionAsync();
        await using (var holder = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await holder.OpenAsync();
            await using var holding = (SqlTransaction)await holder.BeginTransactionAsync();
            Assert.Equal(0, await AppLockAsync(holder, holding, secondAdded, timeoutMilliseconds: 0));

            var conversion = ConvertAsync(client, secondPath, "SENTETIK-p2c-1", second.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await Task.Delay(TimeSpan.FromSeconds(1));
            Assert.False(conversion.IsCompleted);
            // sp_getapplock: -1 = timed out — the conversion holds A's lock.
            Assert.Equal(-1, await AppLockAsync(shipper, shipping, approvedLine, timeoutMilliseconds: 0));
            await holding.CommitAsync();

            var answer = await conversion;
            Assert.Equal((HttpStatusCode.OK, (string?)null), (answer.Status, answer.Code));
        }

        Assert.Equal(0, await AppLockAsync(shipper, shipping, approvedLine, timeoutMilliseconds: 10_000));
        await using (var read = shipper.CreateCommand())
        {
            read.Transaction = shipping;
            read.CommandText = "SELECT [Revision] FROM [sales].[DraftCashConversions] WHERE [DraftId] = @d";
            read.Parameters.AddWithValue("@d", second.Id);
            Assert.Equal(0, (int)(await read.ExecuteScalarAsync())!);
        }

        await shipping.CommitAsync();
    }

    /// <summary>
    /// The approved Rev.0 (one line A), revised to replace A by line <paramref name="addedLineId"/> (priced, its exception approved),
    /// submitted and REJECTED through the real Sales store: A is back (SAT-D211), the replacement stays as a removed line.
    /// </summary>
    private static async Task<(SalesOrderDraft Draft, Guid AddedLineId)> RejectedChangeAsync(Run run, string keyPrefix, Guid addedLineId)
    {
        var approved = await run.ApprovedDraftAsync(CompanyA, new Customer(Guid.NewGuid(), Guid.NewGuid()), keyPrefix, "10");
        var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
        var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
        var added = new SalesDraftLineInput(addedLineId, new ProductSnapshot(OtherProductForCash, "7", "GDC-002", "Sentetik bant 2", Day, binding, binding, binding),
            unit, "5", 5m, Day.AddDays(3), Commercial: SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("12.50", KgUnit, null),
                SalesDiscountLimit.Undefined, "SENTETIK-preparer", T0));

        var lineA = Assert.Single(approved.Lines).Id;
        await using var scope = run.SalesStore(CompanyA);
        await scope.Store.ReviseDraftLinesAsync(run.SalesEnvelope($"{keyPrefix}-lines"), Hash($"{run.Correlation}-{keyPrefix}-lines"),
            SalesDraftCommands.ReviseLinesV1, approved.Id, (d, now) => d.ReviseLines(d.Version, [added], [new LineRemovalInput(lineA, addedLineId)],
                run.Actor, "SENTETIK ürün değişti", now, Day), LinesRevisedForCash, (_, _) => Task.CompletedTask);
        await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope($"{keyPrefix}-discount-1", actor: "SENTETIK-manager"),
            Hash($"{run.Correlation}-{keyPrefix}-discount-1"), SalesDraftCommands.ApproveDiscountExceptionsV1, approved.Id,
            (target, now) =>
            {
                target.ApproveDiscountExceptions(target.Version, [new LineDiscountExceptionApprovalInput(addedLineId, "SENTETIK liste dışı fiyat")],
                    "SENTETIK-manager", now);
                return null;
            }, new SalesDraftStateAudit("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"),
            _ => Task.CompletedTask, default, ReplayResult);
        await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{keyPrefix}-submit-1"), Hash($"{run.Correlation}-{keyPrefix}-submit-1"),
            SalesDraftCommands.SubmitV1, approved.Id, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
        var rejected = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{keyPrefix}-reject-1", actor: "SENTETIK-approver"),
            Hash($"{run.Correlation}-{keyPrefix}-reject-1"), SalesDraftCommands.RejectV1, approved.Id,
            (d, now) => d.Reject(d.Version, "SENTETIK-approver", "SENTETIK değişiklik reddi", now), RejectedForCash);

        var draft = rejected!.Draft;
        Assert.Equal((InternalApprovalState.Rejected, 1), (draft.ApprovalState, draft.Revision));
        // SAT-D211: the rejection brings A back and passivates X; the active lines alone are A only.
        Assert.Equal([lineA], draft.Lines.Select(line => line.Id));
        Assert.Equal([addedLineId], draft.RemovedLines.Select(line => line.Id));
        Assert.Equal(new[] { lineA, addedLineId }.Order(), draft.CashConversionLockLineIds);
        return (draft, addedLineId);
    }

    private static async Task<int> AppLockAsync(SqlConnection connection, SqlTransaction transaction, Guid lineId, int timeoutMilliseconds)
    {
        await using var acquire = connection.CreateCommand();
        acquire.Transaction = transaction;
        acquire.CommandTimeout = 30;
        acquire.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', "
            + "@LockOwner = N'Transaction', @LockTimeout = @timeout; SELECT @r;";
        acquire.Parameters.AddWithValue("@resource", SalesOrderLineSerializationLockContractV1.ResourceName(CompanyA, lineId));
        acquire.Parameters.AddWithValue("@timeout", timeoutMilliseconds);
        return (int)(await acquire.ExecuteScalarAsync())!;
    }
}
