using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceCreditAccountTests
{
    // Native service protocol over the existing synthetic InMemory fixture; SQL locking is tested separately.
    [Theory]
    [InlineData(CreditInstrumentKindV1.ChequeCollateral)]
    [InlineData(CreditInstrumentKindV1.NoteCollateral)]
    [InlineData(CreditInstrumentKindV1.Factoring)]
    public async Task One_retained_instrument_cannot_back_a_second_credit_even_under_another_credit_subtype(
        CreditInstrumentKindV1 secondKind)
    {
        await using var run = new Run();
        var instrument = await BindingInstrument(run);
        var first = await run.ProposeAsync(Maker, BindingRequest("binding-A", [instrument]));
        var second = await run.ProposeAsync(Maker, BindingRequest("binding-B", [instrument], secondKind));
        Assert.Equal(CommandOutcome.Succeeded, first.Outcome);
        Assert.Equal(CommandOutcome.Succeeded, second.Outcome); // Drafts do not reserve the instrument.
        var firstId = first.Resource!.Id; var secondId = second.Resource!.Id;
        var key = Key();
        var approved = await run.ApproveAsync(Checker, new(firstId, "1"), key: key);
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        var stored = (await run.RowAsync(firstId)).SourceProfileJson;

        AssertIssue(await run.ApproveAsync(Checker, new(secondId, "1")),
            CommandOutcome.ValidationFailed, "profile.instrumentAndFactoring.instrumentIds", "credit_instrument_already_bound");
        Assert.Equal(1, (await run.RowAsync(secondId)).Version);
        Assert.Single(await run.AuditsAsync(secondId));
        Assert.Equal(3, (await run.CommandsAsync()).Count); // Two proposals, exactly one approval.
        var replay = await run.ApproveAsync(Checker, new(firstId, "1"), key: key);
        Assert.True(replay.IsReplay);
        Assert.Equal(JsonSerializer.Serialize(approved.Resource, FinanceJson.CreateOptions()),
            JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
        Assert.Equal(approved.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.Equal(stored, (await run.RowAsync(firstId)).SourceProfileJson);
    }

    [Fact]
    public async Task Rejected_credit_does_not_reserve_an_instrument_and_duplicate_binding_does_not_block_rejection()
    {
        await using var run = new Run();
        var instrument = await BindingInstrument(run);
        var a = (await run.ProposeAsync(Maker, BindingRequest("rejected-A", [instrument]))).Resource!;
        Assert.Equal(CommandOutcome.Succeeded, (await run.RejectAsync(Checker, new(a.Id, "1", Reason))).Outcome);
        var b = (await run.ProposeAsync(Maker, BindingRequest("approved-B", [instrument]))).Resource!;
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApproveAsync(Checker, new(b.Id, "1"))).Outcome);
        var c = (await run.ProposeAsync(Maker, BindingRequest("reject-C", [instrument]))).Resource!;
        Assert.Equal(CommandOutcome.Succeeded, (await run.RejectAsync(Checker, new(c.Id, "1", Reason))).Outcome);
        Assert.Equal(FinanceCreditAccountService.Approved, (await run.RowAsync(b.Id)).Status);
        Assert.Equal(FinanceCreditAccountService.Rejected, (await run.RowAsync(c.Id)).Status);
    }

    [Fact]
    public async Task Different_instruments_are_independent_but_a_partial_overlap_is_refused()
    {
        await using var run = new Run();
        var a = await BindingInstrument(run); var b = await BindingInstrument(run); var c = await BindingInstrument(run);
        var first = (await run.ProposeAsync(Maker, BindingRequest("set-A", [a, b]))).Resource!;
        var separate = (await run.ProposeAsync(Maker, BindingRequest("set-B", [c]))).Resource!;
        var overlap = (await run.ProposeAsync(Maker, BindingRequest("set-C", [b, c]))).Resource!;
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApproveAsync(Checker, new(first.Id, "1"))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApproveAsync(Checker, new(separate.Id, "1"))).Outcome);
        AssertIssue(await run.ApproveAsync(Checker, new(overlap.Id, "1")), CommandOutcome.ValidationFailed,
            "profile.instrumentAndFactoring.instrumentIds", "credit_instrument_already_bound");
    }

    [Fact]
    public async Task Foreign_company_retained_source_identity_cannot_block_this_companys_binding()
    {
        await using var run = new Run();
        var instrument = await BindingInstrument(run);
        // Historical fixture with the same opaque source id, not a claim of a cross-company native portfolio journey.
        await run.SeedAsync(BindingHistory(CompanyB, BindingRequest("foreign-history", [instrument]).Profile));
        var own = (await run.ProposeAsync(Maker, BindingRequest("own-binding", [instrument]))).Resource!;
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApproveAsync(Checker, new(own.Id, "1"))).Outcome);
    }

    [Fact]
    public async Task A_portfolio_return_does_not_implicitly_release_an_approved_credit_binding()
    {
        await using var run = new Run();
        var instrument = await BindingInstrument(run);
        var first = (await run.ProposeAsync(Maker, BindingRequest("retained", [instrument]))).Resource!;
        Assert.Equal(CommandOutcome.Succeeded, (await run.ApproveAsync(Checker, new(first.Id, "1"))).Outcome);
        await using (var db = run.Memory(CompanyA))
        {
            var row = await db.CustomerInstruments.SingleAsync(x => x.Id == instrument);
            row.Status = (int)CustomerInstrumentStatus.ReturnedToCustomer;
            row.Version++; row.UpdatedBy = Checker; row.UpdatedAtUtc = At.AddMinutes(1);
            await db.SaveChangesAsync(); // Existing allowed portfolio status step, not a credit-release command.
        }
        var second = (await run.ProposeAsync(Maker, BindingRequest("after-return", [instrument]))).Resource!;
        AssertIssue(await run.ApproveAsync(Checker, new(second.Id, "1")), CommandOutcome.ValidationFailed,
            "profile.instrumentAndFactoring.instrumentIds", "credit_instrument_already_bound");
        Assert.Equal(FinanceCreditAccountService.Approved, (await run.RowAsync(first.Id)).Status);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("json")]
    [InlineData("duplicate-ids")]
    [InlineData("ambiguous-profile")]
    public async Task Unprovable_retained_approval_fails_closed_without_repairing_history(string fault)
    {
        await using var run = new Run();
        var instrument = await BindingInstrument(run);
        var profile = BindingRequest("history", [instrument]).Profile!;
        if (fault == "duplicate-ids") profile = profile with
        { InstrumentAndFactoring = profile.InstrumentAndFactoring! with { InstrumentIds = [instrument, instrument] } };
        if (fault == "ambiguous-profile") profile = profile with { Cash = new(CreditCashKindV1.Installment, Start.AddYears(1)) };
        var history = BindingHistory(CompanyA, profile);
        if (fault == "missing") history.SourceProfileJson = null;
        if (fault == "json") history.SourceProfileJson = "{"; // InMemory-only malformed legacy source.
        var original = history.SourceProfileJson;
        await run.SeedAsync(history);
        var candidate = (await run.ProposeAsync(Maker, BindingRequest("candidate", [instrument]))).Resource!;
        AssertIssue(await run.ApproveAsync(Checker, new(candidate.Id, "1")), CommandOutcome.Unavailable,
            "profile.instrumentAndFactoring.instrumentIds", "credit_instrument_binding_source_unavailable");
        Assert.Equal(original, (await run.RowAsync(history.Id)).SourceProfileJson);
        Assert.Equal(1, (await run.RowAsync(candidate.Id)).Version);
        Assert.Single(await run.CommandsAsync());
        Assert.Empty(await run.AuditsAsync(history.Id));
    }

    [Fact]
    public async Task Historical_duplicate_is_not_rewritten_and_does_not_replace_an_original_successful_key()
    {
        await using var run = new Run();
        var instrument = await BindingInstrument(run);
        var first = (await run.ProposeAsync(Maker, BindingRequest("original", [instrument]))).Resource!;
        var key = Key(); var approved = await run.ApproveAsync(Checker, new(first.Id, "1"), key: key);
        var history = BindingHistory(CompanyA, BindingRequest("legacy", [instrument]).Profile);
        await run.SeedAsync(history);
        var candidate = (await run.ProposeAsync(Maker, BindingRequest("new", [instrument]))).Resource!;
        AssertIssue(await run.ApproveAsync(Checker, new(candidate.Id, "1")), CommandOutcome.ValidationFailed,
            "profile.instrumentAndFactoring.instrumentIds", "credit_instrument_already_bound");
        var replay = await run.ApproveAsync(Checker, new(first.Id, "1"), key: key);
        Assert.True(replay.IsReplay);
        Assert.Equal(JsonSerializer.Serialize(approved.Resource, FinanceJson.CreateOptions()),
            JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
        Assert.Equal(2, (await run.RowAsync(history.Id)).Version);
        Assert.Equal(history.SourceProfileJson, (await run.RowAsync(history.Id)).SourceProfileJson);
    }

    private static CreditAccountProposeRequest BindingRequest(string reference, IReadOnlyList<Guid> ids,
        CreditInstrumentKindV1 kind = CreditInstrumentKindV1.ChequeCollateral)
    {
        var profile = Profile(CreditAccountGroup.InstrumentAndFactoring);
        return Request() with { Group = CreditAccountGroup.InstrumentAndFactoring, ContractReference = reference,
            Profile = profile with { InstrumentAndFactoring = profile.InstrumentAndFactoring! with { Kind = kind, InstrumentIds = ids } } };
    }

    private static CreditAccountRow BindingHistory(Guid company, CreditAccountProfileV1? profile)
    {
        var row = Account(FinanceCreditAccountService.Approved);
        row.CompanyId = company; row.CreditGroup = FinanceCreditAccountService.InstrumentAndFactoringGroup;
        row.ContractReference = "SENTETIK-history-" + row.Id.ToString("N");
        row.SourceProfileJson = profile is null ? null : JsonSerializer.Serialize(profile, FinanceJson.CreateOptions());
        return row;
    }

    private static async Task<Guid> BindingInstrument(Run run)
    {
        var id = Guid.NewGuid();
        await using var db = run.Memory(CompanyA);
        db.CustomerInstruments.Add(new CustomerInstrumentRow
        {
            CompanyId = CompanyA, Id = id, Version = 1, Kind = 1, Status = 1,
            PartyId = Guid.NewGuid(), CompanyAccountId = Guid.NewGuid(), CurrencyId = Currency,
            SerialNumber = id.ToString("N"), Drawer = "SENTETIK drawer", BankName = Lender,
            DueOn = Start.AddMonths(1), ReceivedOn = Start, StatusChangedOn = Start, AmountText = "1000.00",
            ProfileId = Guid.NewGuid().ToString("D"), ProfileVersion = "1", ReceivedBy = Maker,
            ReceivedAtUtc = At, UpdatedBy = Maker, UpdatedAtUtc = At
        });
        await db.SaveChangesAsync(); return id;
    }
}
