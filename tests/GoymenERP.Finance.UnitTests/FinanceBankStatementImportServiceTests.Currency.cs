using System.Security.Cryptography;
using System.Text;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceBankStatementImportServiceTests
{
    private static async Task<FinanceBankStatementCommandResultV1> ParseCurrencyAsync(Run run, string code)
    {
        await run.Service.ReserveAsync(run.Context, new("SENTETIK-currency-reserve"),
            new(run.ImportId, run.BankAccount, FinanceBankStatementFormatV1.Mt940, null), default);
        run.Documents.Format = FinanceBankStatementFormatV1.Mt940;
        return await run.ParseAsync("SENTETIK-currency-parse", ":20:S\n:25:" + OwnIban
            + "\n:60F:C261116" + code + "0,00\n:61:2611171117C7,00NTRFREF\n:86:SENTETIK\n");
    }

    [Fact]
    public async Task Explicit_foreign_currency_cannot_create_lines_for_the_same_nominal_account_amount()
    {
        await using var run = new Run();
        var parsed = await ParseCurrencyAsync(run, "USD");
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankStatementCodesV1.AccountMismatch), (parsed.Outcome, parsed.Code));
        Assert.Empty(await run.Db.BankStatementLines.ToListAsync());
        Assert.Single(await run.Db.BankStatementCommands.ToListAsync());
        Assert.Single(run.Audit.Events);
    }

    [Fact]
    public async Task Account_currency_is_the_actual_settings_identity_code_not_a_fixed_lira_default()
    {
        await using var run = new Run();
        run.Currencies.Items = [new(run.CurrencyId, "USD", "SENTETIK USD")];
        Assert.Equal(CommandOutcome.Succeeded, (await ParseCurrencyAsync(run, "USD")).Outcome);
        var line = Assert.Single(await run.Db.BankStatementLines.ToListAsync());
        Assert.Equal("USD", line.CurrencyText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Missing_or_unavailable_explicit_currency_proof_creates_no_lines(bool unavailable)
    {
        await using var run = new Run();
        run.Currencies.Unavailable = unavailable;
        run.Currencies.Items = [];
        Assert.Equal(CommandOutcome.Unavailable, (await ParseCurrencyAsync(run, "TRY")).Outcome);
        Assert.Empty(await run.Db.BankStatementLines.ToListAsync());
    }

    [Fact]
    public async Task Existing_mismatched_line_is_neither_suggested_nor_confirmable_and_does_not_create_money()
    {
        await using var run = new Run();
        // A pre-fix import is inserted in its original retained state. Never mutate an immutable
        // admitted line through the current writer (its write guard must continue rejecting that).
        var content = Encoding.UTF8.GetBytes(":20:S\n:25:" + OwnIban
            + "\n:60F:C261116USD0,00\n:61:2611171117C7,00NTRFREF\n:86:SENTETIK\n");
        var parsed = FinanceBankStatementParser.ParseMt940(content);
        Assert.True(parsed.IsValid);
        var original = Assert.Single(parsed.Lines);
        var recordedAt = DateTimeOffset.UnixEpoch;
        run.Db.BankStatementImports.Add(new FinanceBankStatementImportRow
        {
            CompanyId = run.Company, Id = run.ImportId, BankAccountId = run.BankAccount, Version = 2,
            Format = (int)FinanceBankStatementFormatV1.Mt940, State = FinanceBankStatementImportStates.Parsed,
            DocumentId = Guid.NewGuid(), DocumentVersion = 1, DocumentSha256 = Convert.ToHexString(SHA256.HashData(content)),
            LineCount = 1, FirstTransactionOn = original.TransactionOn, LastTransactionOn = original.TransactionOn,
            ReservedBy = run.Context.ActorId, ReservedAtUtc = recordedAt, ParsedBy = run.Context.ActorId, ParsedAtUtc = recordedAt,
        });
        var line = new FinanceBankStatementLineRow
        {
            CompanyId = run.Company, Id = Guid.NewGuid(), ImportId = run.ImportId, BankAccountId = run.BankAccount,
            LineNumber = original.LineNumber, Fingerprint = FinanceBankStatementLinePolicy.Fingerprint(original), Occurrence = 1,
            TransactionOn = original.TransactionOn, ValueOn = original.ValueOn, Direction = (int)original.Direction,
            AmountText = original.Amount, BalanceText = original.Balance, CurrencyText = original.CurrencyText,
            Reference = original.Reference, Description = original.Description,
        };
        run.Db.BankStatementLines.Add(line);
        await run.Db.SaveChangesAsync();
        run.Db.ChangeTracker.Clear();
        var movement = await run.SeedTransferInAsync("7", new DateOnly(2026, 11, 17));
        var read = await run.Service.GetAuthorizedAsync(run.Context, run.ImportId, default);
        Assert.Equal(ReadOutcome.Unavailable, read.Outcome);
        Assert.Null(read.Detail);
        var confirmed = await run.Service.ConfirmMatchAsync(run.Context, new("SENTETIK-currency-confirm"), run.ImportId,
            new(Guid.NewGuid(), line.Id, FinanceBankStatementCandidateKindV1.Transfer, movement), default);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankStatementCodesV1.RecordNotEligible),
            (confirmed.Outcome, confirmed.Code));
        Assert.Empty(await run.Db.BankStatementMatches.ToListAsync());
        Assert.Empty(await run.Db.MoneyEvents.ToListAsync());
    }

    [Fact]
    public async Task Lost_currency_proof_prevents_both_suggestion_release_and_new_confirmation()
    {
        await using var run = new Run();
        Assert.Equal(CommandOutcome.Succeeded, (await ParseCurrencyAsync(run, "TRY")).Outcome);
        var line = Assert.Single(await run.Db.BankStatementLines.ToListAsync());
        var movement = await run.SeedTransferInAsync("7", new DateOnly(2026, 11, 17));
        run.Currencies.Unavailable = true;
        Assert.Equal(ReadOutcome.Unavailable,
            (await run.Service.GetAuthorizedAsync(run.Context, run.ImportId, default)).Outcome);
        var result = await run.Service.ConfirmMatchAsync(run.Context, new("SENTETIK-unavailable"), run.ImportId,
            new(Guid.NewGuid(), line.Id, FinanceBankStatementCandidateKindV1.Transfer, movement), default);
        Assert.Equal(CommandOutcome.Unavailable, result.Outcome);
        Assert.Empty(await run.Db.BankStatementMatches.ToListAsync());
    }

    [Fact]
    public async Task Account_currency_changed_during_settings_read_refuses_the_original_proof()
    {
        await using var run = new Run();
        run.Currencies.OnRead = () =>
        {
            var account = run.Db.BankAccounts.Single(x => x.Id == run.BankAccount);
            account.CurrencyId = Guid.NewGuid();
            account.Version++;
            run.Db.SaveChanges();
            run.Db.ChangeTracker.Clear();
            run.Currencies.OnRead = null;
        };
        Assert.Equal(CommandOutcome.Unavailable, (await ParseCurrencyAsync(run, "TRY")).Outcome);
        Assert.Empty(await run.Db.BankStatementLines.ToListAsync());
    }

    [Fact]
    public async Task Currency_less_legacy_CSV_keeps_valid_approved_account_context_without_a_currency_guess()
    {
        await using var run = new Run();
        run.Currencies.Unavailable = true;
        await run.ReserveAsync("SENTETIK-legacy-r");
        Assert.Equal(CommandOutcome.Succeeded, (await run.ParseAsync("SENTETIK-legacy-p", Csv)).Outcome);
        Assert.All(await run.Db.BankStatementLines.ToListAsync(), x => Assert.Null(x.CurrencyText));
        var detail = await run.Service.GetAuthorizedAsync(run.Context, run.ImportId, default);
        Assert.Equal(ReadOutcome.Found, detail.Outcome);
        Assert.NotNull(detail.Detail);
    }

    [Fact]
    public async Task Settings_read_losing_native_authority_is_denied_before_currency_result_release()
    {
        await using var run = new Run();
        run.Currencies.OnRead = () => run.Permissions.Decision = PermissionDecision.Denied;
        Assert.Equal(CommandOutcome.Denied, (await ParseCurrencyAsync(run, "USD")).Outcome);
        Assert.Empty(await run.Db.BankStatementLines.ToListAsync());
    }
}
