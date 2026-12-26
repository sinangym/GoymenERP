using System.Text.Json;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Requests;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// ALS-D169: every request and order line names the certificate it asks for with the shared codes. The migration froze the codes and
/// the length as text, so these tests tie both to <see cref="MaterialCertificateRequestsV1"/>. SENTETIK / NOT_ENV.
/// </summary>
public sealed class PurchaseCertificateRequestTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid KgUnit = Guid.Parse("55555555-5555-4555-8555-555555555555");

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);

    [Fact]
    public void Two_lines_of_one_order_keep_their_own_request_and_a_technical_slice_has_its_general_lines()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Guid.NewGuid(), T0, "SENTETIK-preparer");
        var asked = order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(10), null, null, false, T0, MaterialCertificateRequestsV1.Type31);
        var silent = order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(10), T0);
        order.Approve(order.Version, "SENTETIK-approver", T0);
        var slice = order.BreakDown(order.Version, asked.Id, Guid.NewGuid(), Guid.NewGuid(), Kg(4), T0);

        Assert.Equal(("Type31", "NotSpecified", "Type31"), (asked.CertificateRequest, silent.CertificateRequest, slice.CertificateRequest));
    }

    [Fact]
    public void Only_a_choice_of_the_bound_request_line_comes_from_the_request_and_a_technical_slice_keeps_that()
    {
        var request = PurchaseRequest.Create(Guid.NewGuid(), Company, "SENTETIK-preparer", T0);
        var asked = request.AddLine(request.Version, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(10), T0, null, MaterialCertificateRequestsV1.Type31);
        request.AddLine(request.Version, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(10), T0);
        request.Submit(request.Version, "SENTETIK-preparer", T0);
        request.Approve(request.Version, "SENTETIK-approver", T0);
        var order = PurchaseOrder.FromRequest(Guid.NewGuid(), request, Guid.NewGuid(), Guid.NewGuid, T0);
        Assert.Equal([true, false], order.Lines.Select(line => line.CertificateFromRequest));

        var open = PurchaseOrder.CreateForRequest(Guid.NewGuid(), Company, Guid.NewGuid(), request.Id, null, T0, "SENTETIK-preparer");
        Assert.Throws<ArgumentException>(() => open.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(5), null, null, false, T0, "Type31", true));
        Assert.Throws<ArgumentException>(() => open.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(5), asked.Id, null, false, T0, "NotSpecified", true));
        var line = open.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(5), asked.Id, null, false, T0, "Type31", true);
        open.Approve(open.Version, "SENTETIK-approver", T0);
        Assert.True(open.BreakDown(open.Version, line.Id, Guid.NewGuid(), Guid.NewGuid(), Kg(4), T0).CertificateFromRequest);
    }

    [Theory]
    [InlineData("")]
    [InlineData("3.1")]
    [InlineData("type31")]
    [InlineData("Type22")]
    public void An_unknown_code_is_refused_and_never_read_as_not_specified(string code)
    {
        var request = PurchaseRequest.Create(Guid.NewGuid(), Company, "SENTETIK-preparer", T0);
        Assert.Throws<ArgumentException>(() => request.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(5), T0, null, code));
        Assert.Empty(request.Lines);
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Guid.NewGuid(), T0, "SENTETIK-preparer");
        Assert.Throws<ArgumentException>(() => order.AddLine(1, Guid.NewGuid(), Guid.NewGuid(), KgUnit, Kg(5), null, null, false, T0, code));
        Assert.Empty(order.Lines);
        Assert.Throws<JsonException>(() => PurchasingJson.ReadCreateRequest(RequestJson($",\"certificateRequest\":\"{code}\"")));
        Assert.Throws<JsonException>(() => PurchasingJson.ReadCreateOrder(OrderJson($",\"certificateRequest\":\"{code}\"")));
    }

    [Fact]
    public void The_wire_reads_the_four_codes_and_a_line_without_the_field_hashes_as_before_it_existed()
    {
        foreach (var code in MaterialCertificateRequestsV1.All)
        {
            Assert.Equal(code, PurchasingJson.ReadCreateRequest(RequestJson($",\"certificateRequest\":\"{code}\"")).Lines[0].CertificateRequest);
            Assert.Equal(code, PurchasingJson.ReadCreateOrder(OrderJson($",\"certificateRequest\":\"{code}\"")).Lines[0].CertificateRequest);
        }

        var request = PurchasingJson.ReadCreateRequest(RequestJson(string.Empty));
        var order = PurchasingJson.ReadCreateOrder(OrderJson(string.Empty));
        Assert.DoesNotContain("ertificate", JsonSerializer.Serialize(request), StringComparison.Ordinal);
        Assert.DoesNotContain("ertificate", JsonSerializer.Serialize(order), StringComparison.Ordinal);
        Assert.NotEqual(PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, order),
            PurchasingRequestHash.Compute(PurchasingCommands.OrderCreateV1, order with
            {
                Lines = [order.Lines[0] with { CertificateRequest = MaterialCertificateRequestsV1.Type32 }],
            }));
    }

    [Fact]
    public void The_columns_hold_every_shared_code_and_the_checks_list_exactly_them()
    {
        var migration = new AddPurchaseCertificateRequests();
        var fromRequest = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>(), column => column.Name == "CertificateFromRequest");
        Assert.Equal(("PurchaseOrderLines", false, "bit", false), (fromRequest.Table, fromRequest.IsNullable, fromRequest.ColumnType, fromRequest.DefaultValue));
        var columns = migration.UpOperations.OfType<AddColumnOperation>().Except([fromRequest]).ToArray();
        Assert.Equal(["PurchaseRequestLines", "PurchaseOrderLines"], columns.Select(column => column.Table));
        Assert.All(columns, column => Assert.Equal(("CertificateRequest", false, MaterialCertificateRequestsV1.MaxLength,
                $"nvarchar({MaterialCertificateRequestsV1.MaxLength})", MaterialCertificateRequestsV1.NotSpecified),
            (column.Name, column.IsNullable, column.MaxLength, column.ColumnType, column.DefaultValue)));

        var origin = Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>(), check => check.Name == "CK_PurchaseOrderLines_CertificateFromRequest");
        Assert.Equal(PurchasingDbContext.OrderLineCertificateFromRequestCheck, origin.Sql);
        var checks = migration.UpOperations.OfType<AddCheckConstraintOperation>().Except([origin]).ToArray();
        Assert.Equal(["CK_PurchaseRequestLines_CertificateRequest", "CK_PurchaseOrderLines_CertificateRequest"], checks.Select(check => check.Name));
        Assert.All(checks, check =>
        {
            Assert.Equal(PurchasingDbContext.LineCertificateRequestCheck, check.Sql);
            Assert.Equal(MaterialCertificateRequestsV1.All, Regex.Matches(check.Sql, "N'([^']*)'").Select(match => match.Groups[1].Value));
        });
        Assert.Contains("COLLATE Latin1_General_100_BIN2 IN", PurchasingDbContext.LineCertificateRequestCheck, StringComparison.Ordinal);
        Assert.Equal(6, migration.UpOperations.Count);
    }

    [Fact]
    public void The_migrations_Down_refuses_first_while_a_request_or_an_order_line_asks_for_something()
    {
        var migration = new AddPurchaseCertificateRequests();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52761", guard, StringComparison.Ordinal);
        Assert.Contains("[PurchaseRequestLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified'", guard, StringComparison.Ordinal);
        Assert.Contains("[PurchaseOrderLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified'", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    private static string RequestJson(string extra) =>
        $"{{\"effectiveOn\":\"2026-12-24\",\"lines\":[{{\"lineId\":\"{Company:D}\",\"productId\":\"{Company:D}\",\"expectedProductVersion\":\"7\",\"unitId\":\"{KgUnit:D}\",\"quantity\":\"6\"{extra}}}]}}";

    private static string OrderJson(string extra) =>
        $"{{\"supplierPartyId\":\"{Company:D}\",\"companyAccountId\":\"{Company:D}\",\"sourceRequestId\":null,\"effectiveOn\":\"2026-12-24\",\"lines\":[{{\"lineId\":\"{Company:D}\",\"productId\":\"{Company:D}\",\"expectedProductVersion\":\"7\",\"unitId\":\"{KgUnit:D}\",\"quantity\":\"6\",\"sourceRequestLineId\":null{extra}}}]}}";
}
