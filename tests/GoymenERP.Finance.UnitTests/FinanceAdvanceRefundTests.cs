using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D263: the pure amounts of a marked advance refund and of money that waits for review, the receipt columns and the
/// migration's Down guard (THROW 52700). SENTETIK figures; the real-SQL proof is
/// <c>FinancePaymentAllocationSqlServerRelationalAcceptanceTests.ReceiptAdvanceRefunds</c>.
/// </summary>
public sealed class FinanceAdvanceRefundTests
{
    private const int Refund = (int)ManualReceiptPurposeV1.SupplierAdvanceRefund;

    [Theory]
    // Advance 200,000.00 and an unmarked 300,000.00 receipt: 200,000.00 waits, 100,000.00 is free (FNS-D263's own figures).
    [InlineData("300000.00", "300000.00", "200000.00", "100000.00")]
    // The whole receipt may be the refund: nothing is free.
    [InlineData("150000.00", "150000.00", "200000.00", "0")]
    // Two receipts of 150,000.00: 100,000.00 is free between them, never 100,000.00 for each beyond the total.
    [InlineData("150000.00", "300000.00", "200000.00", "100000.00")]
    // No open advance: everything is free.
    [InlineData("300000.00", "300000.00", "0", "300000.00")]
    public void An_unmarked_receipt_gives_only_what_no_open_advance_may_claim(string own, string account, string advances, string free) =>
        Assert.Equal(0, FinanceAdvanceRefundsV1.Free(Amount(own), Amount(account), Amount(advances)).CompareTo(Amount(free)));

    [Theory]
    [InlineData(null, null, "300.00", "300.00", "0")]
    // Chosen on purpose: the customer's own money, never under review.
    [InlineData((int)ManualReceiptPurposeV1.CustomerReceipt, null, "300.00", "0", "0")]
    // A marked receipt of 300.00 whose advance had 200.00 left: 200.00 is the refund, 100.00 nobody has explained.
    [InlineData(Refund, "200.00", "300.00", "100.00", "200.00")]
    [InlineData(Refund, "200.00", "200.00", "0", "200.00")]
    public void The_refund_part_of_a_marked_receipt_is_no_customer_money(int? purpose, string? part, string unallocated,
        string unmarked, string refund)
    {
        Assert.Equal(0, FinanceAdvanceRefundsV1.Unmarked(purpose, part, unallocated)!.Value.CompareTo(Amount(unmarked)));
        Assert.Equal(0, FinanceAdvanceRefundsV1.RefundPart(purpose, part)!.Value.CompareTo(Amount(refund)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-number")]
    public void A_marked_receipt_whose_refund_part_is_unreadable_gives_no_amount(string? part)
    {
        Assert.Null(FinanceAdvanceRefundsV1.Unmarked(Refund, part, "300.00"));
        Assert.Null(FinanceAdvanceRefundsV1.RefundPart(Refund, part));
    }

    [Fact]
    public void A_receipt_without_a_purpose_keeps_its_older_payload()
    {
        var older = new ReceiptPreparation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new MoneyText("10.00", Guid.NewGuid()),
            new ProfileReference("p", "1"), new DateOnly(2026, 12, 23), null, null, null);
        var options = FinanceJson.CreateOptions();
        var json = JsonSerializer.Serialize(older, options);
        Assert.DoesNotContain("purpose", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refundsAdvanceId", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"purpose\":\"SupplierAdvanceRefund\"", JsonSerializer.Serialize(older with
        {
            Purpose = ManualReceiptPurposeV1.SupplierAdvanceRefund, RefundsAdvanceId = Guid.NewGuid(),
        }, options), StringComparison.Ordinal);
    }

    [Fact]
    public void The_receipt_purpose_migration_adds_nullable_columns_and_its_Down_is_one_THROW_52700_guard_first()
    {
        var migration = new AddReceiptPurposeAndAdvanceRefund();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var added = migration.UpOperations.OfType<AddColumnOperation>().ToList();
        Assert.All(added, column => Assert.True(column.IsNullable));
        Assert.Equal(["ReceiptDrafts.ConfirmedOpenAdvanceText", "ReceiptDrafts.Purpose", "ReceiptDrafts.PurposeChosenBy",
            "ReceiptDrafts.RefundsAdvanceId"], added.Select(x => $"{x.Table}.{x.Name}").Order(StringComparer.Ordinal));
        // The present text is AddSupplierReturnRefund's (FNS-D312, its own test).
        Assert.Contains("[Purpose] = 2 AND [RefundsAdvanceId] IS NOT NULL",
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql, StringComparison.Ordinal);
        // The advance is a payment of the SAME company: the key pairs CompanyId with the payment.
        Assert.Equal(["CompanyId", "RefundsAdvanceId"],
            Assert.Single(migration.UpOperations.OfType<AddForeignKeyOperation>()).Columns);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("[Purpose] IS NOT NULL OR [RefundsAdvanceId] IS NOT NULL", guard, StringComparison.Ordinal);
        Assert.Contains("THROW 52700", guard, StringComparison.Ordinal);
        // FNS-D263 review P3-1 (in FNS-D262): the guard holds what it read until the drops, as 52689's.
        Assert.Contains("[finance].[ReceiptDrafts] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    [Fact]
    public void The_supplier_return_refund_migration_adds_one_nullable_column_and_its_Down_is_one_THROW_52798_guard_first()
    {
        var migration = new AddSupplierReturnRefund();
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        var added = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("ReceiptDrafts", "RefundsReturnId", true), (added.Table, added.Name, added.IsNullable));
        Assert.Equal(FinanceDbContext.ReceiptPurposeCheck,
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        // The return is one of the SAME company.
        Assert.Equal(["CompanyId", "RefundsReturnId"],
            Assert.Single(migration.UpOperations.OfType<AddForeignKeyOperation>()).Columns);
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE [RefundsReturnId] IS NOT NULL OR [Purpose] = 3", guard, StringComparison.Ordinal);
        Assert.Contains("THROW 52798", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        // Down puts back the text the previous migration wrote.
        Assert.Equal(Assert.Single(new AddReceiptPurposeAndAdvanceRefund().UpOperations.OfType<AddCheckConstraintOperation>()).Sql,
            Assert.Single(migration.DownOperations.OfType<AddCheckConstraintOperation>()).Sql);
    }

    private static FinanceExactDecimalText Amount(string text) =>
        FinanceExactDecimalText.TryParseNonNegative(text, out var amount) ? amount : throw new FormatException(text);
}
