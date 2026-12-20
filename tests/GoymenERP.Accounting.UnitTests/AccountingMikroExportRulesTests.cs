using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>İP-17 / K1: the pure Mikro export rules. Every account, code and amount is SENTETIK.</summary>
public sealed class AccountingMikroExportRulesTests
{
    private static readonly Guid Company = Guid.Parse("a1700000-0000-4000-8000-000000000001");
    private static readonly Guid Receivable = Guid.Parse("a1700000-0000-4000-8000-000000000120");
    private static readonly Guid Revenue = Guid.Parse("a1700000-0000-4000-8000-000000000600");
    private static readonly Guid Party = Guid.Parse("a1700000-0000-4000-8000-0000000000aa");
    private static readonly DateOnly Date = new(2026, 12, 10);

    private static readonly AccountingMikroExportOwnerFactV1 ErpOwner = new(AccountingMikroExportOwnerKindV1.Erp, new(2026, 12, 1));

    [Fact]
    public void A_journal_with_an_erp_owner_mapped_accounts_and_a_cari_code_is_ready()
    {
        var evaluation = AccountingMikroExportRulesV1.Evaluate(Facts(), ErpOwner, Code, "SENTETIK-C-001");
        Assert.Equal(AccountingMikroExportRowStatusV1.Ready, evaluation.Status);
        Assert.Null(evaluation.QueueReason);
    }

    [Fact]
    public void An_unclassified_source_or_an_undefined_owner_queues_and_is_never_guessed()
    {
        Assert.Equal(AccountingMikroExportQueueReasonsV1.SourceKindUnclassified,
            AccountingMikroExportRulesV1.Evaluate(Facts() with { SourceKind = null }, ErpOwner, Code, "SENTETIK-C-001").QueueReason);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerUndefined,
            AccountingMikroExportRulesV1.Evaluate(Facts(), null, Code, "SENTETIK-C-001").QueueReason);
    }

    [Fact]
    public void A_mikro_owned_kind_or_a_journal_before_the_owner_date_is_not_exported_twice()
    {
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerIsMikro, AccountingMikroExportRulesV1.Evaluate(Facts(),
            new(AccountingMikroExportOwnerKindV1.Mikro, new(2026, 1, 1)), Code, "SENTETIK-C-001").QueueReason);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerNotEffective, AccountingMikroExportRulesV1.Evaluate(Facts(),
            new(AccountingMikroExportOwnerKindV1.Erp, Date.AddDays(1)), Code, "SENTETIK-C-001").QueueReason);
    }

    [Fact]
    public void A_missing_plan_or_an_unmapped_account_queues_the_row()
    {
        Assert.Equal(AccountingMikroExportQueueReasonsV1.AccountPlanMissing,
            AccountingMikroExportRulesV1.Evaluate(Facts(), ErpOwner, null, "SENTETIK-C-001").QueueReason);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.AccountUnmapped, AccountingMikroExportRulesV1.Evaluate(Facts(), ErpOwner,
            id => id == Receivable ? "120.01" : null, "SENTETIK-C-001").QueueReason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_cari_code_queues_the_row(string? code)
    {
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing,
            AccountingMikroExportRulesV1.Evaluate(Facts(), ErpOwner, Code, code).QueueReason);
    }

    [Fact]
    public void A_journal_without_a_cari_line_needs_no_cari_code()
    {
        var facts = Facts() with { PartyId = null, Lines = [Line(1, Receivable, 10, 0, false), Line(2, Revenue, 0, 10, false)] };
        Assert.Equal(AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRulesV1.Evaluate(facts, ErpOwner, Code, null).Status);
    }

    [Theory]
    [InlineData(AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRowStatusV1.InFile, true)]
    [InlineData(AccountingMikroExportRowStatusV1.InFile, AccountingMikroExportRowStatusV1.InMikro, true)]
    [InlineData(AccountingMikroExportRowStatusV1.InFile, AccountingMikroExportRowStatusV1.Rejected, true)]
    [InlineData(AccountingMikroExportRowStatusV1.Rejected, AccountingMikroExportRowStatusV1.Ready, true)]
    [InlineData(AccountingMikroExportRowStatusV1.Rejected, AccountingMikroExportRowStatusV1.Queued, true)]
    [InlineData(AccountingMikroExportRowStatusV1.Queued, AccountingMikroExportRowStatusV1.Ready, true)]
    [InlineData(AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRowStatusV1.Queued, true)]
    [InlineData(AccountingMikroExportRowStatusV1.InMikro, AccountingMikroExportRowStatusV1.InMikro, true)]
    [InlineData(AccountingMikroExportRowStatusV1.Ready, AccountingMikroExportRowStatusV1.InMikro, false)]
    [InlineData(AccountingMikroExportRowStatusV1.Queued, AccountingMikroExportRowStatusV1.InFile, false)]
    [InlineData(AccountingMikroExportRowStatusV1.InMikro, AccountingMikroExportRowStatusV1.Rejected, false)]
    [InlineData(AccountingMikroExportRowStatusV1.InMikro, AccountingMikroExportRowStatusV1.Ready, false)]
    [InlineData(AccountingMikroExportRowStatusV1.InFile, AccountingMikroExportRowStatusV1.Ready, false)]
    [InlineData(AccountingMikroExportRowStatusV1.Rejected, AccountingMikroExportRowStatusV1.InFile, false)]
    public void Only_the_named_state_steps_are_allowed(AccountingMikroExportRowStatusV1 from, AccountingMikroExportRowStatusV1 to,
        bool allowed) => Assert.Equal(allowed, AccountingMikroExportRulesV1.CanMove(from, to));

    [Theory]
    [InlineData("invoice-source", "sales-invoice", "sales-invoice")]
    [InlineData("invoice-source", "purchase-invoice", "purchase-invoice")]
    [InlineData("invoice-source", null, null)]
    [InlineData("invoice-source", "other", null)]
    [InlineData("sales-invoice-line-cogs:a1700000-0000-4000-8000-000000000009:3", null, "sales-invoice-line-cogs")]
    [InlineData("finance.cash-exchange", null, "finance.cash-exchange")]
    [InlineData("", null, null)]
    public void The_source_kind_is_the_fact_of_where_the_journal_came_from(string purpose, string? documentKind, string? expected) =>
        Assert.Equal(expected, AccountingMikroExportSourceKindsV1.Classify(purpose, documentKind));

    [Fact]
    public void The_canonical_document_is_deterministic_and_a_reversal_is_its_own_entry()
    {
        var original = Facts();
        var reversal = Facts() with
        {
            JournalId = Guid.Parse("a1700000-0000-4000-8000-000000000b02"), JournalKind = 2,
            LinkedJournalId = original.JournalId, Lines = [Line(1, Receivable, 0, 1440, true), Line(2, Revenue, 1440, 0, false)],
        };
        var batch = Guid.Parse("a1700000-0000-4000-8000-0000000000bb");
        var entries = new[] { reversal, original }.Select(x => AccountingMikroExportRulesV1.Entry(x, Code, "SENTETIK-C-001")).ToArray();
        var first = AccountingMikroExportRulesV1.Document(Company, batch, entries);
        var second = AccountingMikroExportRulesV1.Document(Company, batch, entries.Reverse());
        var json = AccountingMikroExportRulesV1.CanonicalJson(first);

        Assert.Equal(json, AccountingMikroExportRulesV1.CanonicalJson(second));
        Assert.Equal(64, AccountingMikroExportRulesV1.Sha256(json).Length);
        Assert.Equal(AccountingMikroExportRulesV1.ContractVersion, first.ContractVersion);
        Assert.Equal(2, first.Entries.Count);
        var stored = Assert.Single(first.Entries, x => x.VoucherKind == "Reversal");
        Assert.Equal(original.JournalId, stored.LinkedJournalId);
        Assert.Single(first.Entries, x => x.VoucherKind == "Original" && x.LinkedJournalId is null);
        var line = original.Lines[0];
        var canonical = first.Entries.Single(x => x.JournalId == original.JournalId).Lines[0];
        Assert.Equal(("120.01", "1440", "0", "SENTETIK-C-001"), (canonical.AccountCode, canonical.Debit, canonical.Credit,
            canonical.CounterpartyMikroCode));
        Assert.True(line.IsCounterpartyLine);
        Assert.Null(first.Entries.Single(x => x.JournalId == original.JournalId).Lines[1].CounterpartyMikroCode);
        Assert.Equal("SENTETIK-INV-1", first.Entries[0].SourceDocumentNo);
        Assert.Equal(AccountingMikroExportRulesV1.FlatColumns.Count, Assert.Single(AccountingMikroExportRulesV1.FlatRows(
            first with { Entries = [first.Entries[0] with { Lines = [first.Entries[0].Lines[0]] }] })).Count);
    }

    [Fact]
    public void A_canonical_entry_refuses_an_unmapped_account_or_an_empty_cari_code()
    {
        Assert.Equal(AccountingMikroExportCodesV1.RowNotReady, Assert.Throws<AccountingMikroExportRefusalException>(() =>
            AccountingMikroExportRulesV1.Entry(Facts(), _ => null, "SENTETIK-C-001")).Code);
        Assert.Equal(AccountingMikroExportCodesV1.RowNotReady, Assert.Throws<AccountingMikroExportRefusalException>(() =>
            AccountingMikroExportRulesV1.Entry(Facts(), Code, " ")).Code);
    }

    [Theory]
    [InlineData("MAH-2026-000123", true)]
    [InlineData("1", true)]
    [InlineData(" MAH-1", false)]
    [InlineData("MAH-1 ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("MAH\n1", false)]
    public void A_mikro_voucher_number_is_kept_exactly_as_typed_and_must_be_clean(string? number, bool valid) =>
        Assert.Equal(valid, AccountingMikroExportRulesV1.IsValidMikroVoucherNo(number));

    [Theory]
    [InlineData("1", false, true)]
    [InlineData("0", true, true)]
    [InlineData("0", false, false)]
    [InlineData("01", false, false)]
    [InlineData("-1", true, false)]
    [InlineData("", true, false)]
    public void An_expected_version_is_canonical_decimal_text(string text, bool allowZero, bool valid) =>
        Assert.Equal(valid, AccountingMikroExportRulesV1.TryParseVersion(text, allowZero, out _));

    private static string? Code(Guid id) => id == Receivable ? "120.01" : id == Revenue ? "600.01" : null;

    private static AccountingMikroExportJournalLineV1 Line(int number, Guid account, decimal debit, decimal credit, bool party) =>
        new(number, account, debit, credit, party);

    private static AccountingMikroExportJournalFactsV1 Facts() => new(Company, Guid.Parse("a1700000-0000-4000-8000-000000000b01"), 1,
        null, AccountingMikroExportSourceKindsV1.SalesInvoice, Date, Date, Guid.Parse("a1700000-0000-4000-8000-0000000000cc"), null,
        null, "SENTETIK-INV-1", Party, AccountingMikroExportRulesV1.SalesPartyRole,
        [Line(1, Receivable, 1440, 0, true), Line(2, Revenue, 0, 1440, false)]);

    [Fact]
    public void The_owner_on_a_date_is_the_highest_version_in_force_so_an_erp_to_mikro_change_keeps_earlier_journals_on_the_erp()
    {
        AccountingMikroExportOwnerVersionFactV1[] versions =
        [
            new(1, AccountingMikroExportOwnerKindV1.Erp, new(2026, 1, 1)),
            new(2, AccountingMikroExportOwnerKindV1.Mikro, new(2026, 12, 1)),
        ];
        Assert.Equal(AccountingMikroExportOwnerKindV1.Erp, AccountingMikroExportRulesV1.OwnerOn(versions, new(2026, 11, 30))!.Owner);
        Assert.Equal(AccountingMikroExportOwnerKindV1.Mikro, AccountingMikroExportRulesV1.OwnerOn(versions, new(2026, 12, 1))!.Owner);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerNotEffective, AccountingMikroExportRulesV1.Evaluate(
            Facts() with { AccountingDate = new(2025, 12, 31) }, AccountingMikroExportRulesV1.OwnerOn(versions, new(2025, 12, 31)), Code,
            "SENTETIK-C-001").QueueReason);
        Assert.Null(AccountingMikroExportRulesV1.OwnerOn([], Date));

        // A later version that moves the ERP's start forward governs only from its own date; the earlier one stays in force.
        AccountingMikroExportOwnerVersionFactV1[] narrowed = [.. versions, new(3, AccountingMikroExportOwnerKindV1.Erp, new(2027, 1, 1))];
        Assert.Equal((AccountingMikroExportOwnerKindV1.Mikro, new DateOnly(2026, 12, 1)),
            (AccountingMikroExportRulesV1.OwnerOn(narrowed, new(2026, 12, 15))!.Owner, AccountingMikroExportRulesV1.OwnerOn(narrowed, new(2026, 12, 15))!.EffectiveFrom));
        // A Mikro owner's effectiveFrom is applied as well: before it no owner is in force.
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerNotEffective, AccountingMikroExportRulesV1.Evaluate(Facts(),
            new(AccountingMikroExportOwnerKindV1.Mikro, Date.AddDays(1)), Code, "SENTETIK-C-001").QueueReason);
    }

    [Fact]
    public void A_reversal_or_correction_waits_until_its_linked_journal_is_in_mikro()
    {
        var reversal = Facts() with { JournalKind = 2, LinkedJournalId = Guid.Parse("a1700000-0000-4000-8000-000000000b00") };
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro, AccountingMikroExportRulesV1.Evaluate(
            reversal with { LinkedInMikro = false }, ErpOwner, Code, "SENTETIK-C-001").QueueReason);
        Assert.Equal(AccountingMikroExportRowStatusV1.Ready,
            AccountingMikroExportRulesV1.Evaluate(reversal, ErpOwner, Code, "SENTETIK-C-001").Status);
        // An owner that keeps the kind in Mikro still says so first.
        Assert.Equal(AccountingMikroExportQueueReasonsV1.OwnerIsMikro, AccountingMikroExportRulesV1.Evaluate(
            reversal with { LinkedInMikro = false }, new(AccountingMikroExportOwnerKindV1.Mikro, new(2026, 1, 1)), Code, null).QueueReason);
    }

    [Fact]
    public void A_cari_line_without_a_known_source_party_waits_unresolved_and_never_goes_out_without_its_code()
    {
        var unresolved = Facts() with { PartyId = null };
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved,
            AccountingMikroExportRulesV1.Evaluate(unresolved, ErpOwner, Code, "SENTETIK-C-001").QueueReason);
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved,
            AccountingMikroExportRulesV1.Evaluate(Facts() with { PartyRole = null }, ErpOwner, Code, "SENTETIK-C-001").QueueReason);
        Assert.Equal(AccountingMikroExportCodesV1.RowNotReady, Assert.Throws<AccountingMikroExportRefusalException>(() =>
            AccountingMikroExportRulesV1.Entry(unresolved, Code, "SENTETIK-C-001")).Code);
        Assert.Contains(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved, AccountingMikroExportQueueReasonsV1.All);
        Assert.Contains(AccountingMikroExportQueueReasonsV1.OriginalNotInMikro, AccountingMikroExportQueueReasonsV1.All);
    }

    [Fact]
    public void A_journal_that_needs_a_cari_but_has_no_recognized_cari_line_never_looks_ready()
    {
        // The source has a Cari (a receipt) but no line carries the Cari role: unresolved, not Ready and not code-missing.
        var noCariLine = Facts() with { Lines = [Line(1, Receivable, 1440, 0, false), Line(2, Revenue, 0, 1440, false)] };
        var evaluation = AccountingMikroExportRulesV1.Evaluate(noCariLine, ErpOwner, Code, "SENTETIK-C-001");
        Assert.Equal((AccountingMikroExportRowStatusV1.Queued, AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved),
            (evaluation.Status, evaluation.QueueReason));
        // A Cari line whose party cannot be read is unresolved even when a code would be at hand.
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved,
            AccountingMikroExportRulesV1.Evaluate(Facts() with { PartyId = null, PartyRole = null }, ErpOwner, Code, "SENTETIK-C-001").QueueReason);
        // Only a known party with an empty code is code-missing.
        Assert.Equal(AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing,
            AccountingMikroExportRulesV1.Evaluate(Facts(), ErpOwner, Code, null).QueueReason);
        // The canonical entry refuses a Cari line without a party or code, so nothing codeless reaches a file.
        Assert.Equal(AccountingMikroExportCodesV1.RowNotReady, Assert.Throws<AccountingMikroExportRefusalException>(() =>
            AccountingMikroExportRulesV1.Entry(Facts() with { PartyRole = null }, Code, "SENTETIK-C-001")).Code);
        Assert.Equal(AccountingMikroExportCodesV1.RowNotReady, Assert.Throws<AccountingMikroExportRefusalException>(() =>
            AccountingMikroExportRulesV1.Entry(Facts(), Code, null)).Code);
    }

    [Theory]
    [InlineData(2026, 12, 31, 2026)]
    [InlineData(2027, 1, 1, 2027)]
    public void The_mikro_number_year_is_the_accounting_dates_year(int year, int month, int day, int expected) =>
        Assert.Equal(expected, AccountingMikroExportRulesV1.MikroVoucherYear(new(year, month, day)));

    [Fact]
    public void The_invoice_source_purpose_is_the_accounting_owner_constant() =>
        Assert.Equal("invoice-source", AccountingSourceDocumentPostingPurposesV1.InvoiceSource);
}
