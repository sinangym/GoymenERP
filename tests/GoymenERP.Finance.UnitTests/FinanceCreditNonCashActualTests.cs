using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

// Reuse the existing native synthetic protocol fixture; these are not SQL/transaction acceptance claims.
public sealed partial class FinanceCreditAccountTests
{
    [Theory]
    [InlineData(CreditNonCashFundingV1.BankOwnFunds, null, null, "100")]
    [InlineData(CreditNonCashFundingV1.CompanyDirectDebit, "0.00", "8.00", "100")]
    [InlineData(CreditNonCashFundingV1.CompanyDirectDebit, "40.000", "48.00", "60")]
    [InlineData(CreditNonCashFundingV1.CompanyDirectDebit, "100.00", "108.00", "0")]
    public async Task Noncash_opening_creates_no_money_and_compensation_keeps_explicit_funding_and_remaining_principal(
        CreditNonCashFundingV1 funding, string? settled, string? bankAmount, string remaining)
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "noncash-account");
        await using (var initial = run.Memory(CompanyA))
        { Assert.Empty(await initial.CreditMovements.ToArrayAsync()); Assert.Empty(await initial.MoneyEvents.ToArrayAsync()); }
        var source = NonCashCompensation(account, "partial-1", funding, settled, bankAmount);
        var approved = await NonCashApprove(run, source, "compensation");
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        Assert.True(FinanceCreditNonCashActualPolicyV1.TryDebtDelta(source, source.NonCashActual, out var delta));
        Assert.True(FinanceExactDecimalText.Equal(remaining, delta.Text));
        await using var db = run.Memory(CompanyA);
        var row = Assert.Single(await db.CreditMovements.ToArrayAsync());
        Assert.Equal(JsonSerializer.Serialize(source, FinanceJson.CreateOptions()), row.SourceJson);
        var message = Assert.Single(await db.OutboxMessages.ToArrayAsync());
        var payload = JsonSerializer.Deserialize<FinanceCreditMovementRecordedV1>(message.PayloadJson, FinanceJson.CreateOptions())!;
        Assert.Equal(source.NonCashActual, payload.NonCashActual); Assert.Equal(source.BankEffect, payload.BankEffect);
        Assert.Equal(new[] { "principal", "interest", "commission", "fee" }, payload.Components.Select(x => x.Kind));
        Assert.Null(payload.Components[0].FunctionalAmount);
        Assert.Empty(await db.MoneyEvents.ToArrayAsync()); Assert.Empty(await db.OutgoingMoneyEvents.ToArrayAsync());
    }

    [Fact]
    public async Task Partial_repayments_bind_the_original_debt_and_replay_does_not_consume_current_remainder_again()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "partial-account");
        var original = (await NonCashApprove(run, NonCashCompensation(account, "claim-1"), "original")).Resource!;
        foreach (var (principal, bank) in new[] { ("100.00", "1.00"), ("40.00000000000000000001", "40.00") })
        {
            var unbacked = NonCashRepayment(account, original.Id, "unbacked-" + principal, principal) with
                { BankEffect = new(NonCashBank, bank, "SENTETIK-unbacked-" + principal) };
            Assert.False(FinanceCreditNonCashActualPolicyV1.TryDebtDelta(unbacked, unbacked.NonCashActual, out _));
            var refusal = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker),
                new("unbacked-" + principal), unbacked, default));
            Assert.Equal(CommandOutcome.ValidationFailed, refusal.Outcome);
            Assert.Contains(refusal.Issues, issue => issue.Field == "components"
                && issue.Code == FinanceCreditNonCashActualPolicyV1.InvalidSettlementCode);
        }
        await using (var unchanged = run.Memory(CompanyA))
        {
            Assert.Single(await unchanged.CreditMovements.ToArrayAsync());
            Assert.Single(await unchanged.OutboxMessages.ToArrayAsync());
            Assert.Empty(await unchanged.MoneyEvents.ToArrayAsync());
            Assert.Empty(await unchanged.OutgoingMoneyEvents.ToArrayAsync());
        }
        // Equality is sufficient even when other documented components exist: no new component-total rule.
        var first = NonCashRepayment(account, original.Id, "pay-1", "40.000") with
            { BankEffect = new(NonCashBank, "40.00", "SENTETIK-pay-1") };
        Assert.Empty(FinanceCreditNonCashActualPolicyV1.ValidateRepayment(first, first.NonCashActual));
        var paid = await NonCashApprove(run, first, "first-payment"); Assert.Equal(CommandOutcome.Succeeded, paid.Outcome);
        var second = await NonCashApprove(run, NonCashRepayment(account, original.Id, "pay-2", "60.00"), "second-payment");
        Assert.Equal(CommandOutcome.Succeeded, second.Outcome);
        var replay = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new("first-payment-a"),
            new(paid.Resource!.Id, "1", true, null), default));
        Assert.True(replay.IsReplay); Assert.Equal(paid.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(JsonSerializer.Serialize(paid.Resource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
        var refused = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("overpayment"),
            NonCashRepayment(account, original.Id, "pay-3", "0.01"), default));
        Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        Assert.Equal("credit_non_cash_repayment_exceeds_remaining_principal", Assert.Single(refused.Issues).Code);
        await using var db = run.Memory(CompanyA);
        Assert.Equal(3, await db.CreditMovements.CountAsync()); Assert.Equal(3, await db.OutboxMessages.CountAsync());
        Assert.Equal(2, (await db.CreditMovements.SingleAsync(x => x.Id == original.Id)).Version);
    }

    [Fact]
    public async Task Direct_debit_settled_principal_is_not_payable_a_second_time_and_interest_only_payment_does_not_reduce_principal()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "direct-account");
        var original = (await NonCashApprove(run, NonCashCompensation(account, "direct", CreditNonCashFundingV1.CompanyDirectDebit,
            "40.00", "48.00"), "direct")).Resource!;
        var fee = NonCashRepayment(account, original.Id, "interest-only", "0") with
        { Components = [new("interest", "2.50", null)], BankEffect = new(NonCashBank, "2.50", "SENTETIK-interest-only") };
        Assert.True(FinanceCreditNonCashActualPolicyV1.TryDebtDelta(fee, fee.NonCashActual, out var noPrincipal));
        Assert.True(noPrincipal.IsZero);
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, fee, "interest-only")).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, NonCashRepayment(account, original.Id, "rest", "60.00"), "rest")).Outcome);
        var over = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("again"),
            NonCashRepayment(account, original.Id, "again", "1"), default));
        Assert.Equal("credit_non_cash_repayment_exceeds_remaining_principal", Assert.Single(over.Issues).Code);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unknown-funding")]
    [InlineData("bank-own-bank-leg")]
    [InlineData("bank-own-settled")]
    [InlineData("direct-missing-bank")]
    [InlineData("direct-missing-settled")]
    [InlineData("settled-over-principal")]
    [InlineData("settled-over-bank")]
    [InlineData("origin-on-compensation")]
    [InlineData("occurrence-whitespace")]
    [InlineData("opening-alias")]
    public void Malformed_noncash_compensation_source_cannot_be_admitted(string fault)
    {
        var source = NonCashCompensation(null, "case"); var actual = source.NonCashActual!;
        switch (fault)
        {
            case "missing": actual = null!; break;
            case "unknown-funding": actual = actual with { Funding = (CreditNonCashFundingV1)99 }; break;
            case "bank-own-bank-leg": source = source with { BankEffect = new(Guid.NewGuid(), "1", "bank") }; break;
            case "bank-own-settled": actual = actual with { PrincipalSettledAtCompensation = "0" }; break;
            case "direct-missing-bank": actual = actual with { Funding = CreditNonCashFundingV1.CompanyDirectDebit, PrincipalSettledAtCompensation = "0" }; break;
            case "direct-missing-settled": source = source with { BankEffect = new(Guid.NewGuid(), "100", "bank") }; actual = actual with { Funding = CreditNonCashFundingV1.CompanyDirectDebit }; break;
            case "settled-over-principal": source = source with { BankEffect = new(Guid.NewGuid(), "101", "bank") }; actual = actual with { Funding = CreditNonCashFundingV1.CompanyDirectDebit, PrincipalSettledAtCompensation = "100.01" }; break;
            case "settled-over-bank": source = source with { BankEffect = new(Guid.NewGuid(), "1", "bank") }; actual = actual with { Funding = CreditNonCashFundingV1.CompanyDirectDebit, PrincipalSettledAtCompensation = "2" }; break;
            case "origin-on-compensation": actual = actual with { OriginalDebt = new(Guid.NewGuid(), "2") }; break;
            case "occurrence-whitespace": actual = actual with { OccurrenceReference = " case" }; break;
            case "opening-alias": source = source with { ReplacesOpeningMovementId = Guid.NewGuid(), ExpectedOpeningMovementVersion = "2" }; break;
        }
        Assert.NotEmpty(FinanceCreditNonCashActualPolicyV1.ValidateCompensation(source, actual));
        Assert.False(FinanceCreditNonCashActualPolicyV1.TryDebtDelta(source, actual, out _));
    }

    [Theory]
    [InlineData("missing-origin")]
    [InlineData("bad-version")]
    [InlineData("funding-on-repayment")]
    [InlineData("settled-on-repayment")]
    [InlineData("missing-bank")]
    [InlineData("principal-over-bank")]
    public void Malformed_noncash_repayment_source_has_no_principal_delta(string fault)
    {
        var source = NonCashRepayment(null, Guid.NewGuid(), "pay", "1"); var actual = source.NonCashActual!;
        switch (fault)
        {
            case "missing-origin": actual = actual with { OriginalDebt = null }; break;
            case "bad-version": actual = actual with { OriginalDebt = actual.OriginalDebt! with { ExpectedCompensationVersion = "02" } }; break;
            case "funding-on-repayment": actual = actual with { Funding = CreditNonCashFundingV1.BankOwnFunds }; break;
            case "settled-on-repayment": actual = actual with { PrincipalSettledAtCompensation = "0" }; break;
            case "missing-bank": source = source with { BankEffect = null }; break;
            case "principal-over-bank": source = source with { BankEffect = source.BankEffect! with { Amount = "0.99" } }; break;
        }
        Assert.NotEmpty(FinanceCreditNonCashActualPolicyV1.ValidateRepayment(source, actual));
        Assert.False(FinanceCreditNonCashActualPolicyV1.TryDebtDelta(source, actual, out _));
    }

    [Fact]
    public void Noncash_occurrence_and_bank_keys_do_not_change_with_credit_kind_revision_or_amount_but_keep_owner_scope()
    {
        var source = NonCashCompensation(null, "line-1"); var actual = source.NonCashActual!;
        var lender = Guid.NewGuid();
        var original = FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(CompanyA, lender, source, actual);
        var alternate = source with { Kind = CreditMovementKindV1.NonCashRepayment, CreditAccountId = Guid.NewGuid(),
            SourceDocument = source.SourceDocument with { Revision = "2" } };
        Assert.Equal(original, FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(CompanyA, lender, alternate, actual));
        Assert.NotEqual(original, FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(CompanyB, lender, source, actual));
        Assert.NotEqual(original, FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(CompanyA, Guid.NewGuid(), source, actual));
        Assert.NotEqual(original, FinanceCreditNonCashActualPolicyV1.OccurrenceIdentityHash(CompanyA, lender, source, actual with { OccurrenceReference = "line-2" }));
        var bank = new CreditBankEffectV1(Guid.NewGuid(), "1.00", "actual-bank-line");
        var hash = FinanceCreditNonCashActualPolicyV1.BankPaymentIdentityHash(CompanyA, bank);
        Assert.Equal(hash, FinanceCreditNonCashActualPolicyV1.BankPaymentIdentityHash(CompanyA, bank with { Amount = "999" }));
        Assert.NotEqual(hash, FinanceCreditNonCashActualPolicyV1.BankPaymentIdentityHash(CompanyB, bank));
        Assert.NotEqual(hash, FinanceCreditNonCashActualPolicyV1.BankPaymentIdentityHash(CompanyA, bank with { BankAccountId = Guid.NewGuid() }));
    }

    [Theory]
    [InlineData("wrong-version")]
    [InlineData("other-credit")]
    [InlineData("missing-debt")]
    public async Task Repayment_cannot_relabel_a_foreign_or_stale_original_debt(string fault)
    {
        await using var run = new Run(); var a = await NonCashAccount(run, "A"); var b = await NonCashAccount(run, "B");
        var original = (await NonCashApprove(run, NonCashCompensation(a, "original"), "original")).Resource!;
        var source = NonCashRepayment(fault == "other-credit" ? b : a, fault == "missing-debt" ? Guid.NewGuid() : original.Id, "pay", "1");
        if (fault == "wrong-version") source = source with { NonCashActual = source.NonCashActual! with { OriginalDebt = new(original.Id, "9") } };
        var answer = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("bad-origin"), source, default));
        Assert.Equal(fault == "missing-debt" ? CommandOutcome.ValidationFailed : CommandOutcome.VersionConflict, answer.Outcome);
        await using var db = run.Memory(CompanyA); Assert.Single(await db.CreditMovements.ToArrayAsync()); Assert.Single(await db.OutboxMessages.ToArrayAsync());
    }

    [Fact]
    public async Task Native_maker_and_company_refusals_remain_in_force_for_the_new_actuals()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "authority"); var source = NonCashCompensation(account, "claim");
        var proposed = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("authority-p"), source, default));
        var own = await run.Movement(Maker, service => service.DecideAsync(Ctx(Maker), new("authority-self"), new(proposed.Resource!.Id, "1", true, null), default));
        Assert.Equal(CommandOutcome.ValidationFailed, own.Outcome); Assert.Equal("credit_movement_maker_cannot_approve", Assert.Single(own.Issues).Code);
        var foreign = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker) with { CompanyId = CompanyB }, new("authority-foreign"), new(proposed.Resource!.Id, "1", true, null), default));
        Assert.Equal(CommandOutcome.Denied, foreign.Outcome);
        await using var db = run.Memory(CompanyA); Assert.Empty(await db.OutboxMessages.ToArrayAsync());
    }

    [Fact]
    public void Legacy_movement_JSON_and_propose_hash_keep_the_exact_pre_carrier_shape()
    {
        var source = NonCashCompensation(null, "legacy") with { Kind = CreditMovementKindV1.Drawdown, NonCashActual = null };
        var legacy = new { source.CreditAccountId, source.ExpectedCreditVersion, source.Kind, source.SourceDocument,
            source.TransactionDate, source.AccountingDate, source.Components, source.BankEffect,
            source.ReplacesOpeningMovementId, source.ExpectedOpeningMovementVersion, source.Reason };
        Assert.Equal(JsonSerializer.Serialize(legacy, FinanceJson.CreateOptions()), JsonSerializer.Serialize(source, FinanceJson.CreateOptions()));
        Assert.Equal(FinanceCreditAccountService.PayloadHash(FinanceCreditMovementServiceV1.ProposeCommand, legacy),
            FinanceCreditAccountService.PayloadHash(FinanceCreditMovementServiceV1.ProposeCommand, source));
        Assert.DoesNotContain("nonCashActual", JsonSerializer.Serialize(source, FinanceJson.CreateOptions()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CreditMovementKindV1.Drawdown, false, "credit_non_cash_actual_kind_required")]
    [InlineData(CreditMovementKindV1.Repayment, false, "credit_non_cash_actual_kind_required")]
    [InlineData(CreditMovementKindV1.Drawdown, true, "credit_non_cash_has_no_bank_effect")]
    public async Task Legacy_cash_kinds_cannot_bypass_the_explicit_noncash_actual_channel(
        CreditMovementKindV1 kind, bool bank, string code)
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "legacy-bypass");
        var source = NonCashCompensation(account, "legacy-bypass") with
        { Kind = kind, NonCashActual = null, BankEffect = bank ? new(NonCashBank, "100", "legacy-bank") : null };
        var answer = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("legacy-bypass"), source, default));
        Assert.Equal(CommandOutcome.ValidationFailed, answer.Outcome); Assert.Contains(answer.Issues, x => x.Code == code);
        await using var db = run.Memory(CompanyA);
        Assert.Empty(await db.CreditMovements.ToArrayAsync()); Assert.Empty(await db.OutboxMessages.ToArrayAsync());
    }

    [Fact]
    public async Task Malformed_retained_actual_source_is_unavailable_without_history_repair_or_new_proposal()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "corrupt-history");
        var id = Guid.NewGuid();
        await using (var db = run.Memory(CompanyA))
        {
            db.CreditMovements.Add(new FinanceCreditMovementRow { CompanyId = CompanyA, Id = id, CreditAccountId = account.Id,
                CurrencyId = Currency, Kind = (int)CreditMovementKindV1.NonCashCompensation, Version = 2, Status = 2,
                SourceJson = "{", SourceIdentityHash = new string('A', 64), MoneyProfileJson = "{}", ProposedBy = Maker,
                ProposedAtUtc = At, DecidedBy = Checker, DecidedAtUtc = At });
            await db.SaveChangesAsync();
        }
        var answer = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("corrupt-candidate"), NonCashCompensation(account, "new"), default));
        Assert.Equal(CommandOutcome.Unavailable, answer.Outcome);
        await using var check = run.Memory(CompanyA);
        Assert.Equal("{", (await check.CreditMovements.SingleAsync()).SourceJson);
        Assert.Empty(await check.CreditMovementCommands.ToArrayAsync()); Assert.Empty(await check.OutboxMessages.ToArrayAsync());
    }

    [Theory]
    [InlineData(CreditMovementKindV1.Drawdown, CreditMovementKindV1.NonCashCompensation, true)]
    [InlineData(CreditMovementKindV1.Repayment, CreditMovementKindV1.NonCashCompensation, true)]
    [InlineData(CreditMovementKindV1.Drawdown, CreditMovementKindV1.NonCashCompensation, false)]
    [InlineData(CreditMovementKindV1.Repayment, CreditMovementKindV1.NonCashCompensation, false)]
    [InlineData(CreditMovementKindV1.Drawdown, CreditMovementKindV1.NonCashRepayment, true)]
    [InlineData(CreditMovementKindV1.Repayment, CreditMovementKindV1.NonCashRepayment, true)]
    [InlineData(CreditMovementKindV1.Drawdown, CreditMovementKindV1.NonCashRepayment, false)]
    [InlineData(CreditMovementKindV1.Repayment, CreditMovementKindV1.NonCashRepayment, false)]
    public async Task Actual_bank_identity_is_reserved_between_legacy_and_noncash_in_both_directions_without_relabelling_replay(
        CreditMovementKindV1 legacyKind, CreditMovementKindV1 actualKind, bool legacyFirst)
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "cross-noncash");
        var cash = await NonCashLegacyAccount(run, "cross-cash");
        var actual = NonCashCompensation(account, "cross-actual", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48");
        if (actualKind == CreditMovementKindV1.NonCashRepayment)
        {
            var debt = await NonCashApprove(run, NonCashCompensation(account, "cross-original"), "cross-original");
            actual = NonCashRepayment(account, debt.Resource!.Id, "cross-actual", "40");
        }
        var legacy = NonCashLegacySource(cash, legacyKind, "cross-legacy", actual.BankEffect!);
        var firstSource = legacyFirst ? legacy : actual; var candidate = legacyFirst ? actual : legacy;
        var first = await NonCashApprove(run, firstSource, "cross-first"); Assert.Equal(CommandOutcome.Succeeded, first.Outcome);
        var refused = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("cross-other"), candidate, default));
        Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        Assert.Contains(refused.Issues, x => x.Code == "credit_non_cash_bank_payment_already_recorded");
        var replay = await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new("cross-first-a"), new(first.Resource!.Id, "1", true, null), default));
        Assert.True(replay.IsReplay); Assert.Equal(first.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(JsonSerializer.Serialize(first.Resource, FinanceJson.CreateOptions()), JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
        var expected = actualKind == CreditMovementKindV1.NonCashRepayment ? 2 : 1;
        await using var db = run.Memory(CompanyA); Assert.Equal(expected, await db.CreditMovements.CountAsync()); Assert.Equal(expected, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task Same_reference_on_a_different_bank_is_not_the_same_actual_payment()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "bank-scope"); var cash = await NonCashLegacyAccount(run, "bank-scope-cash");
        var otherBank = Guid.NewGuid();
        await using (var seed = run.Memory(CompanyA))
        {
            seed.BankAccounts.Add(new BankAccountRow { CompanyId = CompanyA, Id = otherBank, CurrencyId = Currency, Version = 2, Status = 2,
                DisplayName = "SENTETIK other bank", ProposedBy = Maker, ProposedAtUtc = At, ApprovedBy = Checker, ApprovedAtUtc = At,
                MoneyMovementEligible = true, Iban = "TR330006100519786457841326" });
            await seed.SaveChangesAsync();
        }
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run,
            NonCashLegacySource(cash, CreditMovementKindV1.Repayment, "different-bank-legacy", new(NonCashBank, "48", "same-reference")), "different-bank-legacy")).Outcome);
        var actual = NonCashCompensation(account, "different-bank-actual", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48")
            with { BankEffect = new(otherBank, "48", "same-reference") };
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, actual, "different-bank-actual")).Outcome);
        await using var check = run.Memory(CompanyA); Assert.Equal(2, await check.CreditMovements.CountAsync()); Assert.Equal(2, await check.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task Foreign_company_legacy_history_does_not_reserve_this_companys_bank_reference()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "company-scope");
        var foreign = await run.ProposeAsync(Maker, Request() with { ContractReference = "foreign-history" }, company: CompanyB);
        var approved = await run.ApproveAsync(Checker, new(foreign.Resource!.Id, "1"), company: CompanyB);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        await using (var seed = run.Memory(CompanyB))
        {
            // Deliberately unreadable foreign facts must never enter this company's validation loop.
            seed.CreditMovements.Add(new FinanceCreditMovementRow { CompanyId = CompanyB, Id = Guid.NewGuid(), CreditAccountId = approved.Resource!.Id,
                CurrencyId = Currency, Kind = (int)CreditMovementKindV1.Repayment, Status = 1, Version = 1,
                BankAccountId = NonCashBank, BankAmountText = "48", SourceJson = "{", SourceIdentityHash = new string('A', 64), MoneyProfileJson = "{}",
                ProposedBy = Maker, ProposedAtUtc = At });
            await seed.SaveChangesAsync();
        }
        var actual = NonCashCompensation(account, "company-scope", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48");
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, actual, "company-scope")).Outcome);
        await using var foreignCheck = run.Memory(CompanyB); Assert.Equal("{", (await foreignCheck.CreditMovements.SingleAsync()).SourceJson);
    }

    [Fact]
    public async Task Bank_own_funds_ignores_unrelated_legacy_history_but_actual_bank_admission_fails_closed_on_unreadable_retained_source()
    {
        await using var run = new Run(); var account = await NonCashAccount(run, "unreadable-bank-history");
        var cash = await NonCashLegacyAccount(run, "unreadable-bank-history-cash");
        await using (var seed = run.Memory(CompanyA))
        {
            seed.CreditMovements.Add(new FinanceCreditMovementRow { CompanyId = CompanyA, Id = Guid.NewGuid(), CreditAccountId = cash.Id,
                CurrencyId = Currency, Kind = (int)CreditMovementKindV1.Repayment, Status = 1, Version = 1,
                BankAccountId = NonCashBank, BankAmountText = "48", SourceJson = "{", SourceIdentityHash = new string('A', 64), MoneyProfileJson = "{}",
                ProposedBy = Maker, ProposedAtUtc = At });
            await seed.SaveChangesAsync();
        }
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, NonCashCompensation(account, "unrelated-bank-own"), "unrelated-bank-own")).Outcome);
        var denied = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new("unreadable-actual"),
            NonCashCompensation(account, "unreadable-actual", CreditNonCashFundingV1.CompanyDirectDebit, "40", "48"), default));
        Assert.Equal(CommandOutcome.Unavailable, denied.Outcome);
        Assert.Contains(denied.Issues, x => x.Code == "credit_non_cash_retained_source_unavailable");
        await using var check = run.Memory(CompanyA); Assert.Equal(2, await check.CreditMovements.CountAsync()); Assert.Single(await check.OutboxMessages.ToArrayAsync());
    }

    [Fact]
    public async Task Legacy_to_legacy_bank_reference_behavior_is_unchanged()
    {
        await using var run = new Run(); var a = await NonCashLegacyAccount(run, "legacy-A"); var b = await NonCashLegacyAccount(run, "legacy-B");
        var bank = new CreditBankEffectV1(NonCashBank, "48", "SENTETIK legacy reference");
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, NonCashLegacySource(a, CreditMovementKindV1.Drawdown, "legacy-A", bank), "legacy-A")).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await NonCashApprove(run, NonCashLegacySource(b, CreditMovementKindV1.Repayment, "legacy-B", bank), "legacy-B")).Outcome);
        await using var check = run.Memory(CompanyA); Assert.Equal(2, await check.OutboxMessages.CountAsync());
    }

    private static async Task<CreditAccountView> NonCashLegacyAccount(Run run, string reference)
    {
        var proposed = await run.ProposeAsync(Maker, Request() with { ContractReference = reference });
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        var approved = await run.ApproveAsync(Checker, new(proposed.Resource!.Id, "1"));
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome); await NonCashSeedBank(run); return approved.Resource!;
    }
    private static CreditMovementProposeV1 NonCashLegacySource(CreditAccountView account, CreditMovementKindV1 kind, string document, CreditBankEffectV1 bank) =>
        NonCashCompensation(account, document) with { Kind = kind, SourceDocument = new(document, Start, "1"), NonCashActual = null, BankEffect = bank };

    private static async Task<CreditAccountView> NonCashAccount(Run run, string reference)
    {
        var proposed = await run.ProposeAsync(Maker, Request() with { Group = CreditAccountGroup.NonCash,
            ContractReference = reference, Profile = Profile(CreditAccountGroup.NonCash), Installments = [] });
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        var approved = await run.ApproveAsync(Checker, new(proposed.Resource!.Id, "1"));
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome); await NonCashSeedBank(run); return approved.Resource!;
    }
    private static CreditMovementProposeV1 NonCashCompensation(CreditAccountView? account, string occurrence,
        CreditNonCashFundingV1 funding = CreditNonCashFundingV1.BankOwnFunds, string? settled = null, string? bankAmount = null) =>
        new(account?.Id ?? Guid.NewGuid(), account?.Version ?? "2", CreditMovementKindV1.NonCashCompensation,
            new("SENTETIK-COMPENSATION", Start, "1"), Start, Start,
            [new("principal", "100.00", null), new("interest", "5.00", null), new("commission", "2.00", null), new("fee", "1.00", null)],
            bankAmount is null ? null : new(NonCashBank, bankAmount, "SENTETIK-" + occurrence), null, null, "SENTETIK source")
        { NonCashActual = new(occurrence, funding, null, settled) };
    private static readonly Guid NonCashBank = Guid.Parse("f4750000-0000-4000-8000-000000000001");
    private static CreditMovementProposeV1 NonCashRepayment(CreditAccountView? account, Guid original, string occurrence, string principal) =>
        NonCashCompensation(account, occurrence) with { Kind = CreditMovementKindV1.NonCashRepayment,
            Components = [new("principal", principal, null), new("interest", "1.00", null)],
            BankEffect = new(NonCashBank, "101.00", "SENTETIK-" + occurrence),
            NonCashActual = new(occurrence, null, new(original, "2"), null) };
    private static async Task<CreditMovementResultV1> NonCashApprove(Run run, CreditMovementProposeV1 source, string key)
    {
        var proposed = await run.Movement(Maker, service => service.ProposeAsync(Ctx(Maker), new(key + "-p"), source, default));
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        return await run.Movement(Checker, service => service.DecideAsync(Ctx(Checker), new(key + "-a"), new(proposed.Resource!.Id, "1", true, null), default));
    }
    private static async Task NonCashSeedBank(Run run)
    {
        await using var db = run.Memory(CompanyA);
        if (!await db.BankAccounts.AnyAsync(x => x.Id == NonCashBank))
        {
            db.BankAccounts.Add(new BankAccountRow { CompanyId = CompanyA, Id = NonCashBank, CurrencyId = Currency,
                Version = 2, Status = 2, DisplayName = "SENTETIK bank", ProposedBy = Maker, ProposedAtUtc = At,
                ApprovedBy = Checker, ApprovedAtUtc = At, MoneyMovementEligible = true, Iban = "TR330006100519786457841326" });
            await db.SaveChangesAsync();
        }
    }
}
