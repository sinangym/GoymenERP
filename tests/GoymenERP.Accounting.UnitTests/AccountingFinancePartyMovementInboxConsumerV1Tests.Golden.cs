using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// What Accounting does with the exact bytes Finance's own outbox writers store. The files are copies of
/// <c>tests/GoymenERP.Finance.UnitTests/Golden/AccountingEvents</c> and are never edited by hand: a difference is a changed contract. All data is SENTETIK.
/// </summary>
public sealed partial class AccountingFinancePartyMovementInboxConsumerV1Tests
{
    private static readonly Guid GoldenCompany = Guid.Parse("c1500000-0000-4000-8000-000000000001");
    private const string Offset = AccountingFinancePartyMovementEventV1.OffsetApproved;

    /// <summary>"key:side:amount" per line (side 1 is debit) for a draft, "?reason" for a visible wait, "-" when the movement has another path.</summary>
    [Theory]
    [InlineData("advance-allocation-applied.customer-advance", AccountingAdvanceAllocationEventV1.Applied, "8ce8877d", "customer-advance:1:600.00 customer-receivable:2:600.00")]
    [InlineData("advance-allocation-released.customer-advance", AccountingAdvanceAllocationEventV1.Released, "aa7eb4b5", "customer-receivable:1:600.00 customer-advance:2:600.00")]
    [InlineData("advance-allocation-applied.supplier-advance", AccountingAdvanceAllocationEventV1.Applied, "47364e9b", "supplier-payable:1:750.00 supplier-advance:2:750.00")]
    [InlineData("advance-allocation-released.supplier-advance", AccountingAdvanceAllocationEventV1.Released, "77d7f61f", "supplier-advance:1:750.00 supplier-payable:2:750.00")]
    [InlineData("advance-allocation-applied.advance-refund-excess", AccountingAdvanceAllocationEventV1.Applied, "4bf79763", "?advance_refund_excess_pending")]
    [InlineData("advance-allocation-released.advance-refund-excess", AccountingAdvanceAllocationEventV1.Released, "f6394208", "?advance_refund_excess_pending")]
    [InlineData("advance-allocation-applied.offset-advance-side-receivable", AccountingAdvanceAllocationEventV1.Applied, "33463e0e", "supplier-payable:1:250.00 supplier-advance:2:250.00")]
    [InlineData("advance-allocation-applied.offset-advance-side-payable", AccountingAdvanceAllocationEventV1.Applied, "f3404629", "customer-advance:1:250.00 customer-receivable:2:250.00")]
    [InlineData("party-receipt-recorded.customer-receipt", Receipt, "8909f863", "?advance_rule_pending")]
    [InlineData("party-receipt-recorded.supplier-advance-refund", Receipt, "0c647c8b", "?advance_rule_pending")]
    [InlineData("party-receipt-recorded.receipt-under-review", Receipt, "8d3863c9", "?advance_rule_pending")]
    [InlineData("party-payment-recorded.supplier-advance", Payment, "dbfd1a69", "bank:2:750.00 supplier-advance:1:750.00")]
    [InlineData("party-offset-approved.no-advance-side", Offset, "2d80cbea", "finance-debit:1:250.00 finance-credit:2:250.00")]
    [InlineData("party-offset-approved.advance-side-receivable", Offset, "b196b740", "-")]
    [InlineData("party-offset-approved.advance-side-payable", Offset, "edbbadae", "-")]
    [InlineData("party-offset-approved.advance-side-both", Offset, "41e06050", "?advance_offset_pending")]
    [InlineData("advance-allocation-released.offset-reversal-advance-side-receivable", AccountingAdvanceAllocationEventV1.Released, "e6d50ffa", "supplier-advance:1:250.00 supplier-payable:2:250.00")]
    [InlineData("advance-allocation-released.offset-reversal-advance-side-payable", AccountingAdvanceAllocationEventV1.Released, "3170ec30", "customer-receivable:1:250.00 customer-advance:2:250.00")]
    [InlineData("party-offset-reversal-approved.no-advance-side", AccountingFinancePartyMovementEventV1.OffsetReversalApproved, "982a836a", "?finance_reversal_pending")]
    [InlineData("party-offset-reversal-approved.advance-side-receivable", AccountingFinancePartyMovementEventV1.OffsetReversalApproved, "e12d6a54", "?finance_reversal_pending")]
    [InlineData("party-offset-reversal-approved.advance-side-payable", AccountingFinancePartyMovementEventV1.OffsetReversalApproved, "53a50d91", "?finance_reversal_pending")]
    public async Task Finances_own_payload_is_read_as_it_is_written(string file, string type, string sha256, string expected)
    {
        var bytes = await File.ReadAllBytesAsync(GoldenPath("GoymenERP.Accounting.UnitTests", "FinanceEvents", file));
        Assert.StartsWith(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)), StringComparison.Ordinal);
        // The producer's own copy is compared when both modules are in one tree.
        var produced = GoldenPath("GoymenERP.Finance.UnitTests", "AccountingEvents", file);
        if (File.Exists(produced)) Assert.Equal(await File.ReadAllBytesAsync(produced), bytes);

        var json = Encoding.UTF8.GetString(bytes);
        using var parsed = JsonDocument.Parse(json);
        var rig = new Rig(new AccountingFinanceAccountAnswerV1(3, [Debit, Credit]), companyId: GoldenCompany);
        await rig.Consumer.HandleAsync(new WorkInboxEventV1(AccountingFinancePartyMovementEventV1.SourceName, parsed.RootElement.GetProperty("eventId").GetGuid(),
            GoldenCompany, type, 1, json, DateTimeOffset.UnixEpoch, "SENTETIK-corr", null), CancellationToken.None);

        Assert.Equal(expected, rig.Writes.Count == 0 ? "-" : Assert.Single(rig.Writes) is { Draft: { } draft }
            ? string.Join(' ', draft.Lines.Select(line => FormattableString.Invariant($"{line.MappingKey}:{line.Side}:{line.Amount:0.00}")))
            : "?" + rig.Writes[0].ReasonCode);
        Assert.All(rig.Writes, write => Assert.Equal((parsed.RootElement.GetProperty("economicDay").GetString(),
                parsed.RootElement.GetProperty("money").GetProperty("amount").GetString()),
            (write.Request.DocumentDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), write.Request.DocumentTotals.Payable)));
    }

    /// <summary>No file lies unread next to the ones above.</summary>
    [Fact]
    public void Every_golden_payload_of_Finance_is_consumed() => Assert.Equal(
        typeof(AccountingFinancePartyMovementInboxConsumerV1Tests).GetMethod(nameof(Finances_own_payload_is_read_as_it_is_written))!
            .GetCustomAttributes(typeof(InlineDataAttribute), false).Length,
        Directory.GetFiles(Path.GetDirectoryName(GoldenPath("GoymenERP.Accounting.UnitTests", "FinanceEvents", "x"))!, "*.json").Length);

    private static string GoldenPath(string project, string folder, string file)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        return Path.Combine(root!.FullName, "tests", project, "Golden", folder, file + ".json");
    }
}
