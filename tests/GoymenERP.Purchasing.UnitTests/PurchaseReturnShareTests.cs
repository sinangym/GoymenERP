using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>ALS-D170: both parts of a supplier return, written from its documents. SENTETIK.</summary>
public sealed class PurchaseReturnShareTests
{
    private static readonly Guid Return = Guid.NewGuid();
    private static readonly Guid Receipt = Guid.NewGuid();
    private static readonly PurchaseReturnShareInvoice Eight = new(Guid.NewGuid(), "SENTETIK-1", new(2026, 12, 1), 8m, false);

    [Theory]
    [InlineData("2", "0")]
    [InlineData("1", "1")]
    [InlineData("0", "2")]
    public void Ten_received_eight_invoiced_two_returned_allows_every_split_of_the_two(string invoiced, string uninvoiced)
    {
        var room = PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 0m, 0m);
        var claim = Claim(room, decimal.Parse(invoiced, null), decimal.Parse(uninvoiced, null));
        Assert.Equal((2m, 8m), (claim.Invoiced + claim.Uninvoiced, claim.FinalInvoiced));
        PurchaseReturnShares.RequireStill(claim, room, 0m);
    }

    [Theory]
    [InlineData(3, 0)] // more than went back
    [InlineData(1, 0)] // less than went back
    [InlineData(2, 1)]
    public void Parts_that_do_not_add_up_to_the_return_are_refused(int invoiced, int uninvoiced) =>
        Assert.Equal(PurchaseReturnShares.Exceeds, Code(() => Claim(PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 0m, 0m), invoiced, uninvoiced)));

    [Fact]
    public void Neither_part_exceeds_what_the_documents_other_returns_and_corrections_leave()
    {
        // 10 received, 1 of them never arrived, 8 invoiced: one is left without an invoice.
        Assert.Equal((2m, 1m), Bounds(PurchaseReturnShareRoom.Of(2m, 10m, 1m, [Eight], 0m, 0m)));
        // Another return already took 7 of the invoiced and the two others.
        Assert.Equal((1m, 0m), Bounds(PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 7m, 2m)));
        // An invoice that already left this return out billed other goods.
        Assert.Equal((0m, 2m), Bounds(PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight with { LeftReturnOut = true }], 0m, 0m)));
        var tight = PurchaseReturnShareRoom.Of(2m, 10m, 1m, [Eight], 0m, 0m);
        Assert.Equal(PurchaseReturnShares.Exceeds, Code(() => Claim(tight, 0m, 2m)));
        Assert.Equal(1m, Claim(tight, 1m, 1m).Uninvoiced);
        // The invoice named is large enough, but another return already took seven of its eight.
        var taken = PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 7m, 0m);
        Assert.Equal(PurchaseReturnShares.Exceeds, Code(() => Claim(taken, 2m, 0m))); Assert.Equal(1m, Claim(taken, 1m, 1m).Invoiced);

        static (decimal, decimal) Bounds(PurchaseReturnShareRoom room) => (room.MaximumInvoiced, room.MaximumUninvoiced);
    }

    [Fact]
    public void A_part_without_its_documents_is_not_evidence()
    {
        var room = PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 0m, 0m);
        Assert.Equal(PurchaseReturnShares.EvidenceMissing, Code(() => PurchaseReturnShares.Claim(Return, Receipt, room, 1m, 1m, " ", [Eight.InvoiceId])));
        Assert.Equal(PurchaseReturnShares.EvidenceMissing, Code(() => PurchaseReturnShares.Claim(Return, Receipt, room, 1m, 1m, "IRS", [])));
        Assert.Equal(PurchaseReturnShares.EvidenceMissing, Code(() => PurchaseReturnShares.Claim(Return, Receipt, room, 0m, 2m, "IRS", [Eight.InvoiceId])));
        Assert.Equal(PurchaseReturnShares.Exceeds, Code(() => PurchaseReturnShares.Claim(Return, Receipt, room, 1m, 1m, "IRS", [Guid.NewGuid()])));
        // An invoice that had already left this return out billed the goods that stayed; it says nothing about these.
        var other = new PurchaseReturnShareInvoice(Guid.NewGuid(), "SENTETIK-4", new(2026, 12, 4), 1m, true);
        Assert.Equal(PurchaseReturnShares.Exceeds, Code(() => PurchaseReturnShares.Claim(Return, Receipt,
            PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight, other], 0m, 0m), 1m, 1m, "IRS", [other.InvoiceId])));
        // One small invoice cannot carry more than it billed.
        var small = new PurchaseReturnShareInvoice(Guid.NewGuid(), "SENTETIK-2", new(2026, 12, 2), 1m, false);
        Assert.Equal(PurchaseReturnShares.Exceeds, Code(() => PurchaseReturnShares.Claim(Return, Receipt,
            PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight, small], 0m, 0m), 2m, 0m, "IRS", [small.InvoiceId])));
    }

    [Fact]
    public void A_later_invoice_another_return_or_a_return_invoice_for_more_stops_the_approval()
    {
        var room = PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 0m, 0m); var claim = Claim(room, 1m, 1m);
        var later = new PurchaseReturnShareInvoice(Guid.NewGuid(), "SENTETIK-3", new(2026, 12, 3), 1m, false);
        Assert.Equal(PurchaseReturnShares.Changed, Code(() => PurchaseReturnShares.RequireStill(claim, PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight, later], 0m, 0m), 0m)));
        Assert.Equal(PurchaseReturnShares.Changed, Code(() => PurchaseReturnShares.RequireStill(claim, PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight], 0m, 2m), 0m)));
        Assert.Equal(PurchaseReturnShares.ReturnInvoiced, Code(() => PurchaseReturnShares.RequireStill(claim, room, 2m)));
        PurchaseReturnShares.RequireStill(claim, room, 1m);
        // Approved already: the invoice of the goods that stayed takes nothing from it.
        Assert.True(PurchaseReturnShareRoom.Of(2m, 10m, 0m, [Eight, later], 0m, 0m).Allows(claim));
    }

    [Fact]
    public void Only_the_invoiced_part_waits_for_a_return_invoice_and_pieces_get_no_estimated_weight()
    {
        var portion = new PurchaseSupplierReturnPortion(Return, Guid.NewGuid(), Receipt, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 500m, 2m, null, MostQuantity: 2m);
        var pieces = portion.Declare(1m, lineIsKilogram: false);
        Assert.Equal((500m, 1m, 1m, true), (pieces.BilledKg, pieces.Quantity, pieces.MostQuantity, pieces.Declared));
        Assert.Equal((1m, 1m), (portion.Declare(1m, lineIsKilogram: true).BilledKg, portion.Declare(1m, lineIsKilogram: true).Quantity));
        Assert.Equal((0m, 0m), (portion.Declare(0m, lineIsKilogram: false).BilledKg, portion.Declare(0m, lineIsKilogram: false).Quantity));
    }

    [Fact]
    public void The_wire_refuses_a_missing_reason_a_signed_number_and_an_unknown_field()
    {
        string Body(string invoiced, string reason, string extra = "") => $$"""
            {"expectedVersion":"1","supplierReturnId":"{{Return}}","goodsAcceptanceId":"{{Receipt}}","invoicedQuantity":"{{invoiced}}","uninvoicedQuantity":"1","dispatchNo":"IRS","invoiceIds":[],"reason":"{{reason}}"{{extra}}}
            """;
        Assert.Equal("1.5", PurchaseReturnShareWireV1.ReadRequest(Body("1.5", "SENTETIK")).InvoicedQuantity);
        foreach (var body in new[] { Body("-1", "SENTETIK"), Body("1e2", "SENTETIK"), Body("1", " "), Body("1", "SENTETIK", ",\"other\":1") })
            Assert.ThrowsAny<JsonException>(() => PurchaseReturnShareWireV1.ReadRequest(body));
        Assert.True(PurchaseReturnShareWireV1.ReadDecision("""{"approved":true,"reason":null}""").Approved);
        Assert.Throws<JsonException>(() => PurchaseReturnShareWireV1.ReadDecision("""{"approved":false,"reason":null}"""));
    }

    [Fact]
    public void The_steps_table_refuses_the_writer_as_approver_and_its_Down_refuses_first()
    {
        using var db = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=SENTETIK").Options,
            new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext());
        var steps = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PurchaseReturnShareStepRow))!;
        Assert.Equal("SupplierReturnShareSteps", steps.GetTableName());
        Assert.Equal(PurchasingDbContext.ReturnShareStepCheck, Assert.Single(steps.GetCheckConstraints(), check => check.Name == "CK_SupplierReturnShareSteps_Step").Sql);
        Assert.Contains("[ActorId] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2", PurchasingDbContext.ReturnShareStepCheck, StringComparison.Ordinal);
        var migration = new AddSupplierReturnShares();
        Assert.Contains("THROW 52762", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>()); Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
    }

    private static PurchaseReturnShareClaim Claim(PurchaseReturnShareRoom room, decimal invoiced, decimal uninvoiced) =>
        PurchaseReturnShares.Claim(Return, Receipt, room, invoiced, uninvoiced, "SENTETIK-IRS", invoiced > 0m ? [Eight.InvoiceId] : []);

    private static string Code(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;
}
