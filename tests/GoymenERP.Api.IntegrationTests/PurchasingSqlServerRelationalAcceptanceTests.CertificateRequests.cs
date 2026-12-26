using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Requests;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D169 on real SQL Server: the certificate a request or an order line asks for is stored with the line, audited, rebuilt for the
/// line it belongs to and kept through the approval; the check takes exactly the shared codes; a row written without the column reads
/// NotSpecified; and the migration's Down refuses (52761) while any line asks for something. SENTETIK owners.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Each_line_keeps_the_certificate_it_asks_for_through_its_approval_and_the_check_takes_only_the_shared_codes()
    {
        await using Run run = await Run.StartAsync();
        Owners owners = Owners.For(CompanyA);
        PurchaseRequest request = PurchaseRequest.Create(Guid.NewGuid(), owners.Company, run.Actor, T0);
        request.AddLine(request.Version, Guid.NewGuid(), Product, KgUnit, Kg(5m), T0, null, MaterialCertificateRequestsV1.Type32);
        request.AddLine(request.Version, Guid.NewGuid(), Product, KgUnit, Kg(5m), T0);
        PurchaseOrder order = PurchaseOrder.Create(Guid.NewGuid(), owners.Company, owners.Party, T0, run.Actor);
        foreach (var code in MaterialCertificateRequestsV1.All)
        {
            order.AddLine(order.Version, Guid.NewGuid(), Product, KgUnit, Kg(5m), null, null, false, T0, code);
        }

        await using (StoreScope a = run.Store(CompanyA))
        {
            await a.Store.StoreRequestAsync(run.Envelope("k-cert-req"), Hash("cert-req"), Day, () => request, VersionsOf(request));
            await a.Store.StoreOrderAsync(run.Envelope("k-cert-ord"), Hash("cert-ord"), owners.Account, Day, () => order, VersionsOf(order));
        }

        await using (StoreScope a = run.Store(CompanyA))
        {
            Assert.Equal(["Type32", "NotSpecified"], (await a.Store.FindRequestAsync(request.Id))!.Request.Lines.Select(line => line.CertificateRequest));
            var version = order.Version;
            var approved = await a.Store.MutateOrderAsync(run.Envelope("k-cert-approve"), Hash("cert-approve"), PurchasingCommands.OrderApproveV1, order.Id,
                (stored, now) => stored.Approve(version, "SENTETIK-approver", now), Approved);
            Assert.Equal(MaterialCertificateRequestsV1.All, approved!.Order.Order.Lines.Select(line => line.CertificateRequest));
        }

        await using (StoreScope a = run.Store(CompanyA))
        {
            Assert.Equal(MaterialCertificateRequestsV1.All, (await a.Store.FindOrderAsync(order.Id))!.Order.Lines.Select(line => line.CertificateRequest));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'purchasing.purchase-request.created.v1' "
            + "AND EntityId = @id AND AfterJson LIKE N'%\"certificateRequest\":\"Type32\"%\"certificateRequest\":\"NotSpecified\"%'", ("@id", request.Id.ToString("D"))));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'purchasing.purchase-order.created.v1' "
            + "AND EntityId = @id AND AfterJson LIKE N'%\"certificateRequest\":\"Type31\"%'", ("@id", order.Id.ToString("D"))));

        // A choice taken from the request line is stored as that, and only where it can be true.
        PurchaseOrder sourced = PurchaseOrder.CreateForRequest(Guid.NewGuid(), owners.Company, owners.Party, request.Id, T0, run.Actor);
        await using (StoreScope a = run.Store(CompanyA))
        {
            var version = request.Version;
            await a.Store.MutateRequestAsync(run.Envelope("k-cert-submit"), Hash("cert-submit"), PurchasingCommands.RequestSubmitV1, request.Id,
                (stored, _, now) => stored.Submit(version, run.Actor, now), Submitted);
            await a.Store.MutateRequestAsync(run.Envelope("k-cert-ok"), Hash("cert-ok"), PurchasingCommands.RequestApproveV1, request.Id,
                (stored, _, now) => stored.Approve(version + 1, "SENTETIK-approver", now), RequestApproved);
            sourced.AddLine(sourced.Version, Guid.NewGuid(), Product, KgUnit, Kg(2m), request.Lines[0].Id, null, false, T0, "Type32", certificateFromRequest: true);
            sourced.AddLine(sourced.Version, Guid.NewGuid(), Product, KgUnit, Kg(2m), request.Lines[1].Id, null, false, T0, "Type31");
            await a.Store.StoreOrderAsync(run.Envelope("k-cert-src"), Hash("cert-src"), owners.Account, Day, () => sourced, VersionsOf(sourced));
        }

        await using (StoreScope a = run.Store(CompanyA))
        {
            Assert.Equal([true, false], (await a.Store.FindOrderAsync(sourced.Id))!.Order.Lines.Select(line => line.CertificateFromRequest));
        }

        foreach (var wrong in new[] { "CertificateRequest = N'NotSpecified'", "SourceRequestLineId = NULL" })
        {
            var untrue = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                $"UPDATE purchasing.PurchaseOrderLines SET {wrong} WHERE OrderId = @id AND CertificateFromRequest = 1", ("@id", sourced.Id)));
            Assert.Contains("CK_PurchaseOrderLines_CertificateFromRequest", untrue.Message, StringComparison.Ordinal);
        }

        foreach (var (table, key, id) in new[] { ("PurchaseRequestLines", "RequestId", request.Id), ("PurchaseOrderLines", "OrderId", order.Id) })
        {
            foreach (var loose in new[] { "3.1", "type31", "", "Type22" })
            {
                var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                    $"UPDATE purchasing.{table} SET CertificateRequest = @code WHERE {key} = @id", ("@code", loose), ("@id", id)));
                Assert.Equal(547, refused.Number);
                Assert.Contains($"CK_{table}_CertificateRequest", refused.Message, StringComparison.Ordinal);
            }

            // A row written before the column existed gets the column's default.
            await run.ExecuteAsync($"UPDATE purchasing.{table} SET CertificateRequest = DEFAULT WHERE {key} = @id", ("@id", id));
            Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM purchasing.{table} WHERE {key} = @id AND CertificateRequest <> N'NotSpecified'", ("@id", id)));
        }
    }

    [SqlServerFact]
    public async Task The_certificate_migrations_Down_passes_while_no_line_asks_and_refuses_while_a_request_or_an_order_line_does()
    {
        string guard = Assert.IsType<SqlOperation>(new AddPurchaseCertificateRequests().DownOperations[0]).Sql;
        foreach (var onRequest in new[] { true, false })
        {
            await using Run run = await Run.StartAsync();
            Owners owners = Owners.For(CompanyA);
            PurchaseRequest request = PurchaseRequest.Create(Guid.NewGuid(), owners.Company, run.Actor, T0);
            request.AddLine(request.Version, Guid.NewGuid(), Product, KgUnit, Kg(5m), T0, null,
                onRequest ? MaterialCertificateRequestsV1.NotRequired : MaterialCertificateRequestsV1.NotSpecified);
            PurchaseOrder order = PurchaseOrder.Create(Guid.NewGuid(), owners.Company, owners.Party, T0, run.Actor);
            order.AddLine(order.Version, Guid.NewGuid(), Product, KgUnit, Kg(5m), null, null, false, T0,
                onRequest ? MaterialCertificateRequestsV1.NotSpecified : MaterialCertificateRequestsV1.Type31);
            await using (StoreScope a = run.Store(CompanyA))
            {
                // The silent record first: nothing would be lost yet.
                if (onRequest) await a.Store.StoreOrderAsync(run.Envelope("k-cert-o"), Hash("cert-o"), owners.Account, Day, () => order, VersionsOf(order));
                else await a.Store.StoreRequestAsync(run.Envelope("k-cert-r"), Hash("cert-r"), Day, () => request, VersionsOf(request));
            }

            await run.ExecuteAsync(guard);
            await using (StoreScope a = run.Store(CompanyA))
            {
                if (onRequest) await a.Store.StoreRequestAsync(run.Envelope("k-cert-r"), Hash("cert-r"), Day, () => request, VersionsOf(request));
                else await a.Store.StoreOrderAsync(run.Envelope("k-cert-o"), Hash("cert-o"), owners.Account, Day, () => order, VersionsOf(order));
            }

            Assert.Equal(52761, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        }
    }
}
