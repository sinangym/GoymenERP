using Microsoft.EntityFrameworkCore;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// inceleme / P2-1 (S02): the bank number rules. White space of any kind (NBSP, thin space) is removed; only ASCII letters,
/// digits and - / . _ are a number, and any other character (Cyrillic look-alikes, full-width digits, Turkish ı/İ) makes it
/// unusable BEFORE case folding, so no culture maps two typed numbers onto one. The loose key ignores separators and leading
/// zeros (look-alike warning only). SENTETIK numbers.
/// </summary>
public sealed class FinanceBankConfirmationNumberRulesTests
{
    [Theory]
    [InlineData(" dek-500 ", "DEK-500")]
    [InlineData("dek\u00A0500", "DEK500")]
    [InlineData("DEK\u2009-\u2009500", "DEK-500")]
    [InlineData("toplu/9.a_b", "TOPLU/9.A_B")]
    public void A_typed_number_is_stored_without_white_space_in_upper_case(string typed, string stored) =>
        Assert.Equal(stored, FinanceBankConfirmationServiceV1.NormalizeReference(typed));

    [Theory]
    [InlineData("\u0414\u0415\u041A-500")] // Cyrillic ДЕК
    [InlineData("DEK-\uFF15\uFF10\uFF10")] // full-width 500
    [InlineData("dek-\u0131")] // dotless ı
    [InlineData("DEK-\u0130")] // dotted İ
    [InlineData("DEK#500")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void A_number_with_any_other_character_is_unusable(string? typed) =>
        Assert.Null(FinanceBankConfirmationServiceV1.NormalizeReference(typed));

    [Fact]
    public void A_number_longer_than_64_characters_is_unusable() =>
        Assert.Null(FinanceBankConfirmationServiceV1.NormalizeReference(new string('9', 65)));

    [Theory]
    [InlineData("DEK-500", "DEK500")]
    [InlineData("DEK500", "DEK500")]
    [InlineData("0DEK-500", "DEK500")]
    [InlineData("000", "0")]
    [InlineData("0/0.0", "0")]
    public void The_loose_key_ignores_separators_and_leading_zeros(string stored, string loose) =>
        Assert.Equal(loose, FinanceBankConfirmationServiceV1.LooseKeyOf(stored));
}

/// <summary>
/// inceleme/P3-2 (S02): the number's decision table and the claim's two-person rule in examples. SENTETIK.
/// </summary>
public sealed class FinanceBankConfirmationDecisionTableTests
{
    private const int Recorded = 1, Confirmed = 2;

    public static TheoryData<int?[], int[], int?, bool, string?> Table => new()
    {
        // standing lines, their statuses, the new line, at confirmation, expected
        { [], [], null, false, null },
        { [null], [Recorded], null, false, "finance_bank_confirmation_number_used" },
        { [null], [Recorded], 1, false, "finance_bank_confirmation_line_mismatch" },
        { [1], [Confirmed], null, false, "finance_bank_confirmation_line_mismatch" },
        { [1], [Confirmed], 1, false, "finance_bank_confirmation_number_used" },
        { [1], [Confirmed], 2, false, null },
        { [1, 2], [Recorded, Confirmed], 3, false, null },
        // At confirmation a still-recorded other record does not block; a confirmed one does.
        { [null], [Recorded], null, true, null },
        { [null], [Confirmed], null, true, "finance_bank_confirmation_number_used" },
        { [1], [Recorded], null, true, null },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void The_number_decision_follows_its_table(int?[] lines, int[] statuses, int? lineNo, bool atConfirmation, string? expected) =>
        Assert.Equal(expected, FinanceBankConfirmationServiceV1.NumberDecision(
            [.. lines.Zip(statuses, (line, status) => (line, status))], lineNo, atConfirmation));

    [Theory]
    [InlineData(null, "SENTETIK-finaliser", "Unavailable")]
    [InlineData(" ", "SENTETIK-finaliser", "Unavailable")]
    [InlineData("SENTETIK-finaliser", "SENTETIK-finaliser", "ConfirmerExcluded")]
    [InlineData("SENTETIK-other", "SENTETIK-finaliser", "Staged")]
    public async Task The_claim_refuses_a_proof_without_a_confirmer_and_a_finalisation_by_the_confirmer(string? confirmer, string actor,
        string expected)
    {
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext(); company.Set(Guid.NewGuid());
        await using var db = new GoymenERP.Modules.Finance.Infrastructure.Persistence.FinanceDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<GoymenERP.Modules.Finance.Infrastructure.Persistence.FinanceDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
        var facts = new GoymenERP.Modules.Finance.Contracts.FinanceBankTransactionRequestV1(company.CompanyId, Guid.NewGuid(), Guid.NewGuid(), "125.00",
            new DateOnly(2026, 11, 28), GoymenERP.Modules.Finance.Contracts.FinanceBankDirectionV1.Outgoing,
            GoymenERP.Modules.Finance.Contracts.FinanceBankSourceV1.CreditMovement, Guid.NewGuid());
        var context = new GoymenERP.Modules.Finance.Contracts.FinanceContext(company.CompanyId, actor, "SENTETIK", null);
        var outcome = await FinanceBankTransactionClaimV1.VerifyAndStageAsync(db, new FixedIssuer(confirmer), context, facts, () => Task.FromResult(true), default);
        Assert.Equal(expected, outcome.ToString());
    }

    private sealed class FixedIssuer(string? confirmer) : GoymenERP.Modules.Finance.Contracts.IFinanceBankTransactionEvidenceV1
    {
        public Task<GoymenERP.Modules.Finance.Contracts.FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(
            GoymenERP.Modules.Finance.Contracts.FinanceContext context, GoymenERP.Modules.Finance.Contracts.FinanceBankTransactionRequestV1 request,
            CancellationToken token) =>
            Task.FromResult<GoymenERP.Modules.Finance.Contracts.FinanceVerifiedBankTransactionV1?>(
                new(request, "SENTETIK-bank-transaction", Guid.Parse("11111111-1111-4111-8111-111111111111"), "1", confirmer));
    }
}

/// <summary>
/// inceleme (S02): day reconciliation matches a statement line to ONE standing record; a bulk receipt's lines need one statement line
/// each, and a wrong amount is listed once (as unmatched), never again as missing. SENTETIK.
/// </summary>
public sealed class FinanceBankReconciliationMatchTests
{
    private static readonly DateOnly Day = new(2026, 9, 18);
    private const int Incoming = 1;

    private static FinanceBankConfirmationRow Row(string reference, int? line, string amount, int status = FinanceBankConfirmationStatuses.Confirmed,
        DateOnly? on = null) => new()
    {
        Id = Guid.NewGuid(), ReferenceNo = reference, LineNo = line, AmountText = amount, TransactionOn = on ?? Day,
        Direction = Incoming, Status = status, RecordedBy = "SENTETIK-r",
    };

    private static (FinanceBankStatementLineRow, string) Line(string reference, string amount, int number) =>
        (new FinanceBankStatementLineRow { Id = Guid.NewGuid(), LineNumber = number, TransactionOn = Day, Direction = Incoming,
            AmountText = amount, Reference = reference }, reference);

    private static (List<FinanceBankReconciliationUnmatchedV1> Unmatched, List<FinanceBankReconciliationMissingV1> Missing) Match(
        FinanceBankConfirmationRow[] rows, params (FinanceBankStatementLineRow, string)[] lines)
    {
        var (unmatched, missing, _) = FinanceBankConfirmationServiceV1.Match(rows, lines, Day, Day);
        return (unmatched, missing);
    }

    [Fact]
    public void Two_bulk_lines_of_one_number_need_two_statement_lines()
    {
        var first = Row("TOPLU-9", 1, "100");
        var second = Row("TOPLU-9", 2, "100.00");
        var (unmatched, missing) = Match([second, first], Line("TOPLU-9", "100", 1));
        // Line 1 takes the only statement line; line 2 has none left.
        var lost = Assert.Single(unmatched);
        Assert.Equal(second.Id, lost.ConfirmationId);
        Assert.Equal(FinanceBankReconciliationReasonV1.NotOnStatement, lost.Reason);
        Assert.Null(lost.StatementLine);
        Assert.Empty(missing);

        (unmatched, missing) = Match([first, second], Line("TOPLU-9", "100", 1), Line("TOPLU-9", "100", 2));
        Assert.Empty(unmatched);
        Assert.Empty(missing);
    }

    [Fact]
    public void A_statement_line_left_over_is_missing_and_a_wrong_amount_is_listed_once()
    {
        var one = Row("DEK-1", null, "100");
        var (unmatched, missing) = Match([one], Line("DEK-1", "100", 1), Line("DEK-1", "100", 2));
        Assert.Empty(unmatched);
        Assert.Equal(2, Assert.Single(missing).LineNumber);

        (unmatched, missing) = Match([Row("DEK-2", null, "90")], Line("DEK-2", "100", 1));
        Assert.Equal(FinanceBankReconciliationReasonV1.FactsDiffer, Assert.Single(unmatched).Reason);
        Assert.Equal("100", unmatched[0].StatementLine?.Amount);
        Assert.Empty(missing);

        (unmatched, missing) = Match([], Line("DEK-3", "100", 1));
        Assert.Empty(unmatched);
        Assert.Equal("DEK-3", Assert.Single(missing).Reference);
    }

    [Fact]
    public void A_record_waiting_for_confirmation_or_confirmed_on_another_day_explains_its_line_and_is_never_unmatched()
    {
        var (unmatched, missing) = Match([Row("DEK-4", null, "100", FinanceBankConfirmationStatuses.Recorded)], Line("DEK-4", "100", 1));
        Assert.Empty(unmatched);
        Assert.Empty(missing);

        (unmatched, missing) = Match([Row("DEK-5", null, "100", on: Day.AddDays(-1))], Line("DEK-5", "100", 1));
        Assert.Empty(unmatched);
        Assert.Empty(missing);
    }

    [Fact]
    public void A_line_answered_by_a_number_confirmed_for_another_day_is_listed_apart_with_both_dates()
    {
        // inceleme S02 P3-3: the line is neither missing nor silently matched; one record takes one line, the same amount first.
        var before = Row("DEK-6", null, "100", on: Day.AddDays(-1));
        var (unmatched, missing, otherDay) = FinanceBankConfirmationServiceV1.Match([before],
            [Line("DEK-6", "90", 1), Line("DEK-6", "100", 2), Line("DEK-7", "50", 3)], Day, Day);
        Assert.Empty(unmatched);
        var listed = Assert.Single(otherDay);
        Assert.Equal((2, Day, before.Id, Day.AddDays(-1), "100"), (listed.LineNumber, listed.TransactionOn, listed.ConfirmationId,
            listed.ConfirmedOn, listed.ConfirmedAmount));
        Assert.Equal(["DEK-6", "DEK-7"], missing.Select(x => x.Reference).Order(StringComparer.Ordinal));

        // inceleme S02 P3-c: a record of another day whose amount or direction differs is a difference (unmatched, facts differ),
        // never silently the line's owner; its line is explained once (not missing), as on the record's own day.
        var other = Row("DEK-8", null, "80", on: Day.AddDays(1));
        (unmatched, missing, otherDay) = FinanceBankConfirmationServiceV1.Match([other], [Line("DEK-8", "100", 1)], Day, Day);
        Assert.Equal((other.Id, FinanceBankReconciliationReasonV1.FactsDiffer), (Assert.Single(unmatched).ConfirmationId, unmatched[0].Reason));
        // proje kuralı (S02 P3-c review): the line the difference explains is shown with the record, with its own facts.
        var shown = Assert.IsType<FinanceBankReconciliationStatementLineV1>(unmatched[0].StatementLine);
        Assert.Equal((1, Day, "100", FinanceBankDirectionV1.Incoming), (shown.LineNumber, shown.TransactionOn, shown.Amount, shown.Direction));
        Assert.Empty(missing);
        Assert.Empty(otherDay);
        var outgoing = Row("DEK-9", null, "80", on: Day.AddDays(-2));
        outgoing.Direction = 2;
        (unmatched, missing, otherDay) = FinanceBankConfirmationServiceV1.Match([outgoing], [Line("DEK-9", "80", 1), Line("DEK-9", "80", 2)], Day, Day);
        Assert.Equal(FinanceBankReconciliationReasonV1.FactsDiffer, Assert.Single(unmatched).Reason);
        Assert.Equal(1, unmatched[0].StatementLine?.LineNumber);
        Assert.Equal(2, Assert.Single(missing).LineNumber);
        Assert.Empty(otherDay);
    }

    [Fact]
    public void A_waiting_record_shows_the_line_it_holds_and_says_whether_its_facts_differ()
    {
        // inceleme S02 P3-c (DEK-10): a waiting record of 80 and a statement line of 100 — the line is held beside the waiting record
        // with "facts differ", never hidden; a waiting record of the same facts holds its line with "facts differ" false.
        var waiting = Row("DEK-10", null, "80", FinanceBankConfirmationStatuses.Recorded);
        var line = Line("DEK-10", "100", 1);
        var match = FinanceBankConfirmationServiceV1.Match([waiting], [line], Day, Day);
        Assert.Empty(match.Unmatched);
        Assert.Empty(match.Missing);
        Assert.Empty(match.OtherDay);
        Assert.Equal((line.Item1.Id, true), (match.Waiting[waiting.Id].Line.Id, match.Waiting[waiting.Id].FactsDiffer));

        var same = Row("DEK-11", null, "100", FinanceBankConfirmationStatuses.Recorded);
        var sameLine = Line("DEK-11", "100.00", 1);
        match = FinanceBankConfirmationServiceV1.Match([same], [sameLine], Day, Day);
        Assert.Equal((sameLine.Item1.Id, false), (match.Waiting[same.Id].Line.Id, match.Waiting[same.Id].FactsDiffer));
    }

    [Fact]
    public void Of_two_confirmed_records_of_one_number_and_one_line_the_one_left_without_a_line_is_not_on_the_statement()
    {
        // proje kuralı (S02 P3-c review, 2): B cannot take or hide the line A took, and it is never "facts differ" without a line.
        var a = Row("DEK-12", null, "100");
        var b = Row("DEK-12", null, "80");
        var line = Line("DEK-12", "100", 1);
        var match = FinanceBankConfirmationServiceV1.Match([b, a], [line], Day, Day);
        Assert.Equal([(a.Id, line.Item1.Id)], match.Matched);
        var lost = Assert.Single(match.Unmatched);
        Assert.Equal((b.Id, FinanceBankReconciliationReasonV1.NotOnStatement, null), (lost.ConfirmationId, lost.Reason, lost.StatementLine));

        // Two differing records, one line: the first in order explains it, the second is not on the statement.
        var c = Row("DEK-13", null, "70");
        var d = Row("DEK-13", null, "80");
        var other = Line("DEK-13", "100", 1);
        match = FinanceBankConfirmationServiceV1.Match([c, d], [other], Day, Day);
        Assert.Equal(1, match.Unmatched.Count(x => x.Reason == FinanceBankReconciliationReasonV1.FactsDiffer && x.StatementLine?.StatementLineId == other.Item1.Id));
        Assert.Equal(1, match.Unmatched.Count(x => x.Reason == FinanceBankReconciliationReasonV1.NotOnStatement && x.StatementLine is null));
        Assert.Empty(match.Missing);
    }

    /// <summary>
    /// proje kuralı (S02 P3-c review, 3; P3 follow-up): the invariant over every small case of one number — zero to two statement
    /// lines (amount 100, 100.00 or 80; in or out) and zero to two records (confirmed of the day, waiting of the day, waiting of another
    /// day, confirmed of another day; amount 100, 100.00 or 80; in or out) — beside a second number that always has one differing
    /// waiting record and one line. Every line is in exactly one place (matched, beside a waiting record, beside a differing record,
    /// other day, missing); every confirmed record of the day is matched or unmatched exactly once; "facts differ" always shows a line
    /// and "not on the statement" never does; a matched pair and a same-facts waiting pair have the same facts (100 and 100.00 are the
    /// same amount); the pending list (service filter) shows every waiting record of the day and every waiting record that holds a
    /// line, and no other. Bringing back the old dropping of a line by count makes this red.
    /// </summary>
    [Fact]
    public void Every_statement_line_is_shown_exactly_once_and_every_confirmed_record_of_the_day_exactly_once()
    {
        var amounts = new[] { "100", "100.00", "80" };
        var lineKinds = (from amount in amounts from direction in new[] { 1, 2 } select (amount, direction)).ToList();
        var recordKinds = (from status in new[] { "day", "waiting", "waiting-other", "other" } from amount in amounts
                           from direction in new[] { 1, 2 } select (status, amount, direction)).ToList();
        IEnumerable<List<T>> UpToTwo<T>(List<T> kinds) =>
            new[] { new List<T>() }.Concat(kinds.Select(x => new List<T> { x })).Concat(from x in kinds from y in kinds select new List<T> { x, y });
        static bool Same(string left, string right) =>
            decimal.Parse(left, System.Globalization.CultureInfo.InvariantCulture) == decimal.Parse(right, System.Globalization.CultureInfo.InvariantCulture);
        var cases = 0;
        foreach (var lineSet in UpToTwo(lineKinds))
        foreach (var recordSet in UpToTwo(recordKinds))
        {
            cases++;
            var lines = lineSet.Select((x, i) => (new FinanceBankStatementLineRow { Id = Guid.NewGuid(), LineNumber = i + 1, TransactionOn = Day,
                Direction = x.direction, AmountText = x.amount, Reference = "INV-1" }, "INV-1")).ToList();
            var records = recordSet.Select(x => new FinanceBankConfirmationRow
            {
                Id = Guid.NewGuid(), ReferenceNo = "INV-1", AmountText = x.amount, Direction = x.direction, RecordedBy = "SENTETIK-r",
                Status = x.status.StartsWith("waiting", StringComparison.Ordinal) ? FinanceBankConfirmationStatuses.Recorded
                    : FinanceBankConfirmationStatuses.Confirmed,
                TransactionOn = x.status is "other" or "waiting-other" ? Day.AddDays(-1) : Day,
            }).ToList();
            // The second number: one waiting record of 50 and one line of 60 (never touched by INV-1).
            var foreignRecord = Row("INV-2", null, "50", FinanceBankConfirmationStatuses.Recorded);
            records.Add(foreignRecord);
            lines.Add((new FinanceBankStatementLineRow { Id = Guid.NewGuid(), LineNumber = 9, TransactionOn = Day, Direction = 1,
                AmountText = "60", Reference = "INV-2" }, "INV-2"));

            var match = FinanceBankConfirmationServiceV1.Match(records, lines, Day, Day);
            var shown = match.Matched.Select(x => x.LineId)
                .Concat(match.Waiting.Values.Select(x => x.Line.Id))
                .Concat(match.Unmatched.Where(x => x.StatementLine is not null).Select(x => x.StatementLine!.StatementLineId))
                .Concat(match.OtherDay.Select(x => x.StatementLineId))
                .Concat(match.Missing.Select(x => x.StatementLineId)).ToList();
            var label = $"lines {string.Join(",", lineSet)} records {string.Join(",", recordSet)}";
            Assert.True(shown.Order().SequenceEqual(lines.Select(x => x.Item1.Id).Order()), label);
            Assert.True(match.Waiting.TryGetValue(foreignRecord.Id, out var foreign) && foreign.FactsDiffer && foreign.Line.LineNumber == 9, label);
            var ofDay = records.Where(x => x.Status == FinanceBankConfirmationStatuses.Confirmed && x.TransactionOn == Day).Select(x => x.Id);
            Assert.True(match.Matched.Select(x => x.RecordId).Concat(match.Unmatched.Where(x => x.TransactionOn == Day).Select(x => x.ConfirmationId))
                .Order().SequenceEqual(ofDay.Order()), label);
            Assert.All(match.Unmatched, x => Assert.Equal(x.Reason == FinanceBankReconciliationReasonV1.FactsDiffer, x.StatementLine is not null));
            var byId = lines.ToDictionary(x => x.Item1.Id, x => x.Item1);
            var recordById = records.ToDictionary(x => x.Id);
            Assert.All(match.Matched, x => Assert.True(recordById[x.RecordId].Direction == byId[x.LineId].Direction
                && Same(recordById[x.RecordId].AmountText, byId[x.LineId].AmountText), label));
            // "Facts differ" for a waiting record: its date, amount or direction is not the line's (a waiting record of another day
            // that holds a line always differs by date).
            Assert.All(match.Waiting, x => Assert.Equal(!x.Value.FactsDiffer, recordById[x.Key].TransactionOn == x.Value.Line.TransactionOn
                && recordById[x.Key].Direction == x.Value.Line.Direction && Same(recordById[x.Key].AmountText, x.Value.Line.AmountText)));

            var pending = FinanceBankConfirmationServiceV1.PendingRows(records, match, Day, Day);
            var expected = records.Where(x => x.Status == FinanceBankConfirmationStatuses.Recorded
                && (x.TransactionOn == Day || match.Waiting.ContainsKey(x.Id))).Select(x => x.Id);
            Assert.True(pending.Select(x => x.ConfirmationId).Order().SequenceEqual(expected.Order()), label);
            Assert.All(pending, x => Assert.Equal(match.Waiting.ContainsKey(x.ConfirmationId), x.StatementLine is not null));
            Assert.All(pending, x => Assert.True(!x.FactsDiffer || x.StatementLine is not null, label));
        }
        Assert.Equal(43 * 601, cases);
    }
}
