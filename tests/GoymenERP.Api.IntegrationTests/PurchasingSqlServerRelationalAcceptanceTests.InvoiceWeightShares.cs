using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D162 on real SQL Server: the kilograms of a partly invoiced piece receipt come from an answer or from a documented figure another
/// person approved; until then no ratio is used. SENTETIK goods: four coils, 12,000 kg on one weighing.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private const string WeightApprover = "SENTETIK-weight-approver";

    [SqlServerFact]
    public async Task Different_coils_wait_for_a_documented_weight_and_another_person_and_the_last_invoice_takes_the_rest()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var first = await PartialAsync(run, receipt, 2m, 341_000m, hour: 1, sameWeight: false);
        var last = await PartialAsync(run, receipt, 2m, 259_000m, hour: 2, sameWeight: false);
        var returned = await StoreRecordedReturnAsync(run, receipt, 1m, 3_000m);
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await PortAsync(first.Id));
        Assert.Equal((PurchaseInvoiceWeightBasis.RemainingWeight, null, 0), await PortAsync(last.Id));
        Assert.Null(await BilledPriceAsync(run, receipt));
        // No ratio is guessed for the return: the whole billed line stays held.
        Assert.Contains(PurchaseSupplierReturnHoldReasonsV1.PriceUndecided, (await PendingAsync(run, first.Id)).HoldReasons!);
        Assert.Equal(341_000m, (await PendingAsync(run, first.Id)).PendingPayable);

        await AnswerAsync(first, "0", new(false));
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await PortAsync(first.Id));
        var entered = await AnswerAsync(first, "1", new(false, 6_820m, 6_815m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK irsaliye"));
        var share = Assert.Single(entered.Weights.Shares);
        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), false, true, "6000"),
            (share.State, share.CanDecide, share.Steps[^1].HasDifference, share.EqualShareKg));
        Assert.Equal(0, await EventsAsync(first.Id));

        // Never by the person who entered it; the refusal is kept and a repeated key gives the same one.
        foreach (var replayed in new[] { false, true })
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => WeighAsync(run, run.Actor, service => service.DecideWeightAsync(first.Id,
                new("2", first.Lines[0].Id, receipt.Match.AcceptanceId, true), Key("own"))));
            Assert.Equal((409, PurchaseIncomingInvoice.MakerChecker, replayed), (refused.Status, refused.Code, refused.IsReplay));
        }

        var approved = await DecideAsync(first, "2", "approve");
        Assert.Equal((nameof(PurchaseInvoiceWeightState.Decided), "6820"), (approved.Weights.Shares[0].State, approved.Weights.Shares[0].ShareKg));
        Assert.True((await DecideAsync(first, "2", "approve")).IsReplay);
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 6_820m, 1), await PortAsync(first.Id));
        Assert.Equal((PurchaseInvoiceWeightBasis.RemainingWeight, null, 0), await PortAsync(last.Id));
        Assert.Equal((3, 1), (await StepsAsync(first.Id), await EventsAsync(first.Id)));
        // 341,000 ÷ 6,820 = 259,000 ÷ 5,180 = 50.00: the ratio (6,000 kg each) would give two other prices.
        Assert.Equal(50m, await BilledPriceAsync(run, receipt));
        Assert.Equal(150_000m, await BilledAsync(run, first, returned, 3_000m));

        using var payload = JsonDocument.Parse(await run.ScalarAsync<string>("SELECT PayloadJson FROM purchasing.OutboxMessages WHERE EventType=@type AND AggregateId=@id",
            ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType), ("@id", first.Id)));
        Assert.Equal(["companyId", "invoiceId", "invoiceVersion", "sequence", "decidedAtUtc", "shares"], payload.RootElement.EnumerateObject().Select(item => item.Name));
        var decided = Assert.Single(payload.RootElement.GetProperty("shares").EnumerateArray());
        Assert.Equal((nameof(PurchaseInvoiceWeightBasis.DocumentedWeight), 6_820m, 1, 6_820m), (decided.GetProperty("basis").GetString(),
            decided.GetProperty("quantityKg").GetDecimal(), decided.GetProperty("decisionNo").GetInt32(), decided.GetProperty("shareKg").GetDecimal()));
        // The later invoice takes the rest: it is told by its own event, with 5,180 kg and not the ratio's 6,000.
        Assert.Equal((1, "5180.000"), (await EventsAsync(last.Id), await ToldKgAsync(run, last.Id)));
        Assert.Equal((6_820m, 5_180m), (await ShareKgAsync(run, first.Id), await ShareKgAsync(run, last.Id)));

        // All that was left is never asked; another company sees nothing.
        Assert.Equal(PurchaseInvoiceWeightLedger.NotAsked, (await Assert.ThrowsAsync<PurchasingServiceException>(() => AnswerAsync(last, "0", new(true)))).Code);
        await using var other = run.Store(CompanyB);
        Assert.Null(await ((IPurchaseInvoiceWeightShareStoreV1)other.Store).ReadWeightSharesAsync(first.Id));

        Task<PurchaseInvoiceWeightShareCommandResponseV1> AnswerAsync(PurchaseIncomingInvoice invoice, string version, PurchaseInvoiceWeightAnswer answer) =>
            AnswerWeightAsync(run, invoice, receipt.Match.AcceptanceId, version, answer);
        Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideAsync(PurchaseIncomingInvoice invoice, string version, string key) =>
            WeighAsync(run, WeightApprover, service => service.DecideWeightAsync(invoice.Id, new(version, invoice.Lines[0].Id, receipt.Match.AcceptanceId, true), Key(key)));
        PurchasingCommandMetadata Key(string key) => new("SENTETIK-weight-" + key, run.Correlation, null, AcceptanceTime);
        Task<(PurchaseInvoiceWeightBasis, decimal?, int)> PortAsync(Guid invoice) => WeightPortAsync(run, invoice);
        Task<int> StepsAsync(Guid invoice) => run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceWeightSteps WHERE InvoiceId=@id", ("@id", invoice));
        Task<int> EventsAsync(Guid invoice) => WeightEventsAsync(run, invoice);
    }

    [SqlServerFact]
    public async Task A_correction_keeps_the_old_weight_until_it_is_approved_and_stops_while_an_approved_return_invoice_uses_it()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var invoice = await PartialAsync(run, receipt, 2m, 300_000m, hour: 1); // Declared equal: 6,000 kg.
        var acceptance = receipt.Match.AcceptanceId;
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, null, 1), await WeightPortAsync(run, invoice.Id));
        Assert.Equal(1, await WeightEventsAsync(run, invoice.Id));

        // More than the receipt can have left for two more coils.
        var impossible = await Assert.ThrowsAsync<PurchasingServiceException>(() => AnswerWeightAsync(run, invoice, acceptance, "1",
            new(false, 12_000m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK")));
        Assert.Equal((409, PurchaseInvoiceWeightLedger.ExceedsReceipt), (impossible.Status, impossible.Code));

        var correction = new PurchaseInvoiceWeightAnswer(false, ScaleKg: 6_250m, Source: PurchaseInvoiceWeightSource.Scale, Reason: "SENTETIK kantar fişi");
        await AnswerWeightAsync(run, invoice, acceptance, "1", correction);
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, null, 1), await WeightPortAsync(run, invoice.Id));
        Assert.Equal(1, await WeightEventsAsync(run, invoice.Id));

        // A return invoice at 50.00 per kg (300,000 ÷ 6,000) is approved meanwhile: the weight it was priced with stays.
        var returned = await StoreRecordedReturnAsync(run, receipt, 1m, 600m);
        var document = await ReturnDocumentAsync(run, invoice, returned, 600m);
        Assert.Equal(30_000m, Assert.Single(document.LineAmounts!).Amounts.Net);
        await ChangeReturnInvoiceAsync(document.Id, PurchaseSupplierReturnInvoiceCommandsV1.Approve, (value, now) => value.Approve(value.Version, WeightApprover, now));
        Assert.Equal(PurchaseInvoiceWeightLedger.UsedByReturnInvoice, (await Assert.ThrowsAsync<PurchasingServiceException>(() => ApproveAsync("used"))).Code);
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, null, 1), await WeightPortAsync(run, invoice.Id));
        Assert.Equal((invoice.Id, PurchaseInvoiceWeightLedger.UsedByReturnInvoice, true), await WaitingAsync(run.Actor));

        // The way out: the return invoice is cancelled, then the correction is approved; the first decision stays on record.
        await ChangeReturnInvoiceAsync(document.Id, PurchaseSupplierReturnInvoiceCommandsV1.Cancel, (value, now) => value.Cancel(value.Version, run.Actor, "SENTETIK", now));
        Assert.Equal((invoice.Id, null, false), await WaitingAsync(WeightApprover));
        var corrected = await ApproveAsync("free");
        Assert.Empty((await WeighAsync(run, run.Actor, service => service.ReadPendingWeightsAsync())).Items);
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 6_250m, 2), await WeightPortAsync(run, invoice.Id));
        Assert.Equal([(1, true), (2, false)], corrected.Weights.Shares[0].Steps.Where(step => step.SameWeight is not null).Select(step => (step.DecisionNo, step.SameWeight!.Value)));
        var sequences = await SequencesAsync();
        Assert.Equal([1, 2], sequences);
        // 300,000 ÷ 6,250 = 48.00: the same return is priced with the corrected weight.
        Assert.Equal(28_800m, (await PendingAsync(run, invoice.Id)).PendingPayable);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=N'purchasing.incoming-invoice.weight-decision.recorded.v1'",
            ("@id", invoice.Id.ToString())));

        // A final return invoice has no cancellation: a correction entered afterwards is kept, waits and says so.
        var final = (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), invoice.Id, new(Guid.NewGuid(), 1, invoice.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 1m, 600m)]), "final-" + returned.ReturnId.ToString("N"))).Invoice!;
        await ChangeReturnInvoiceAsync(final.Id, PurchaseSupplierReturnInvoiceCommandsV1.Approve, (value, now) => value.Approve(value.Version, WeightApprover, now));
        await ChangeReturnInvoiceAsync(final.Id, PurchaseSupplierReturnInvoiceCommandsV1.Finalize, (value, now) => value.Finalize(value.Version,
            new("SENTETIK-IADE-KILO", new(2026, 12, 23), null), [new(value.Lines[0].Id, value.Lines[0].Quantity, value.LineAmounts![0].Amounts)], WeightApprover, now));
        var late = Assert.Single((await AnswerWeightAsync(run, invoice, acceptance, "3", correction with { ScaleKg = 6_300m })).Weights.Shares);
        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), PurchaseInvoiceWeightLedger.UsedByFinalReturnInvoice), (late.State, late.BlockedCode));
        Assert.Equal(PurchaseInvoiceWeightLedger.UsedByFinalReturnInvoice, (await Assert.ThrowsAsync<PurchasingServiceException>(() => ApproveAsync("final", "4"))).Code);
        Assert.Equal((invoice.Id, PurchaseInvoiceWeightLedger.UsedByFinalReturnInvoice, false), await WaitingAsync(WeightApprover));
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 6_250m, 2), await WeightPortAsync(run, invoice.Id));
        await using (var other = run.Store(CompanyB))
            Assert.Empty((await ((IPurchaseInvoiceWeightShareStoreV1)other.Store).ReadPendingWeightsAsync(run.Actor, GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All)).Items);

        async Task<(Guid, string?, bool)> WaitingAsync(string reader)
        {
            var item = Assert.Single((await WeighAsync(run, reader, service => service.ReadPendingWeightsAsync())).Items);
            return (item.InvoiceId, item.BlockedCode, item.OwnEntry);
        }

        Task<PurchaseInvoiceWeightShareCommandResponseV1> ApproveAsync(string key, string version = "2") => WeighAsync(run, WeightApprover, service => service.DecideWeightAsync(invoice.Id,
            new(version, invoice.Lines[0].Id, acceptance, true), new("SENTETIK-weight-" + key, run.Correlation, null, AcceptanceTime)));

        async Task ChangeReturnInvoiceAsync(Guid id, string command, Action<PurchaseSupplierReturnInvoice, DateTimeOffset> change)
        {
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(id, command, run.Envelope(command + id, actor: WeightApprover),
                Hash(command + id), change, _ => Task.CompletedTask);
        }

        async Task<int[]> SequencesAsync()
        {
            var count = await WeightEventsAsync(run, invoice.Id);
            var sequences = new List<int>();
            for (var index = 1; index <= count; index++)
                sequences.Add((int)await run.ScalarAsync<long>("SELECT CAST(Sequence AS bigint) FROM purchasing.OutboxMessages WHERE EventType=@type AND AggregateId=@id AND Sequence=@no",
                    ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType), ("@id", invoice.Id), ("@no", index)));
            return [.. sequences];
        }
    }

    /// <summary>Four coils, 12,000 kg: the first invoice waits, so the second one's equal share is not known when its answer names 5,000 kg.</summary>
    [SqlServerFact]
    public async Task An_equal_answer_with_a_weight_waits_while_the_equal_share_is_unknown_and_is_checked_again_when_it_is_known()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var acceptance = receipt.Match.AcceptanceId;
        var first = await PartialAsync(run, receipt, 1m, 150_000m, hour: 1, sameWeight: false);
        var second = await PartialAsync(run, receipt, 1m, 150_000m, hour: 2, sameWeight: false);
        var same = new PurchaseInvoiceWeightAnswer(true, 5_000m, Reason: "SENTETIK irsaliye");

        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), PurchaseInvoiceWeightLedger.EqualShareUnknown, null), await AnswerAsync(second, "0", same));
        Assert.Equal(PurchaseInvoiceWeightLedger.EqualShareUnknown, await WaitingAsync());
        Assert.Equal(PurchaseInvoiceWeightLedger.EqualShareUnknown, await RefusedAsync(second, "1", "unknown"));
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await WeightPortAsync(run, second.Id));

        await AnswerWeightAsync(run, first, acceptance, "0", new(true)); // 3,000 kg each: now the entry is seen to contradict.
        Assert.Equal(PurchaseInvoiceWeightLedger.ContradictsEqualShare, await WaitingAsync());
        Assert.Equal(PurchaseInvoiceWeightLedger.ContradictsEqualShare, await RefusedAsync(second, "1", "contradicts"));
        // Leaving the figure out does not settle it alone.
        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), null, "3000"), await AnswerAsync(second, "1", new(true, Reason: "SENTETIK")));
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await WeightPortAsync(run, second.Id));
        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), null, "3000"), await AnswerAsync(second, "2", same with { DocumentKg = 3_000m }));
        Assert.Equal(0, await WeightEventsAsync(run, second.Id));
        await DecideAsync(second, "3", "agrees");
        Assert.Equal((PurchaseInvoiceWeightBasis.EqualWeight, null, 1), await WeightPortAsync(run, second.Id));
        Assert.Equal((1, "3000.000", 3_000m), (await WeightEventsAsync(run, second.Id), await ToldKgAsync(run, second.Id), await ShareKgAsync(run, second.Id)));

        // The first invoice is corrected: 8,400 kg are left for three coils, so 3,000 kg is not the equal share any more.
        await AnswerWeightAsync(run, first, acceptance, "1", new(false, 3_600m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK"));
        await DecideAsync(first, "2", "first");
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await WeightPortAsync(run, second.Id));
        Assert.Equal((2, null, null), (await WeightEventsAsync(run, second.Id), await ToldKgAsync(run, second.Id), await ShareKgAsync(run, second.Id))); // Its cost waits again.
        var again = Assert.Single((await WeighAsync(run, run.Actor, service => service.ReadWeightSharesAsync(second.Id))).Shares);
        Assert.Equal((nameof(PurchaseInvoiceWeightState.AnswerMissing), PurchaseInvoiceWeightLedger.ContradictsEqualShare, "2800", null),
            (again.State, again.BlockedCode, again.EqualShareKg, again.ShareKg));
        await AnswerAsync(second, "4", new(false, 2_950m, Source: PurchaseInvoiceWeightSource.Scale, ScaleKg: 2_900m, Reason: "SENTETIK"));
        await DecideAsync(second, "5", "second");
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 2_900m, 2), await WeightPortAsync(run, second.Id));
        Assert.Equal((2, 3), (await WeightEventsAsync(run, first.Id), await WeightEventsAsync(run, second.Id))); // The earlier invoice did not move.

        async Task<(string, string?, string?)> AnswerAsync(PurchaseIncomingInvoice invoice, string version, PurchaseInvoiceWeightAnswer answer) =>
            Assert.Single((await AnswerWeightAsync(run, invoice, acceptance, version, answer)).Weights.Shares) is var share ? (share.State, share.BlockedCode, share.EqualShareKg) : default;
        Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideAsync(PurchaseIncomingInvoice invoice, string version, string key) => WeighAsync(run, WeightApprover,
            service => service.DecideWeightAsync(invoice.Id, new(version, invoice.Lines[0].Id, acceptance, true), new("SENTETIK-weight-" + key, run.Correlation, null, AcceptanceTime)));
        async Task<string> RefusedAsync(PurchaseIncomingInvoice invoice, string version, string key) =>
            (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAsync(invoice, version, key))).Code!;
        async Task<string?> WaitingAsync() => Assert.Single((await WeighAsync(run, WeightApprover, service => service.ReadPendingWeightsAsync())).Items).BlockedCode;
    }

    [SqlServerFact]
    public async Task An_approved_weight_is_decided_only_with_the_variance_permission_and_one_equal_answer_does_not_undo_it()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var open = await StoreReturnCostInvoiceAsync(run, receipt, 1m, 150_000m, finalize: false, vat: 0m, withholding: 0m); // Not final: no other rule asks for a second person.
        await AnswerWeightAsync(run, open, receipt.Match.AcceptanceId, "0", new(false, 3_410m, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK"));

        // A second person who may match the invoice but not approve a difference.
        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAsync("denied", PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance));
        Assert.Equal((403, "forbidden"), (denied.Status, denied.Code));
        Assert.Equal((PurchaseInvoiceWeightBasis.Waiting, null, 0), await WeightPortAsync(run, open.Id));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceWeightSteps"));
        await DecideAsync("approved", PurchaseIncomingInvoicePermissionNamesV1.Match); // The approver need not be able to match.
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 3_410m, 1), await WeightPortAsync(run, open.Id));

        var undone = Assert.Single((await AnswerWeightAsync(run, open, receipt.Match.AcceptanceId, "2", new(true, Reason: "SENTETIK"))).Weights.Shares);
        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), "3410"), (undone.State, undone.ShareKg));
        Assert.Equal((PurchaseInvoiceWeightBasis.DocumentedWeight, 3_410m, 1), await WeightPortAsync(run, open.Id));

        Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideAsync(string key, string withheld) => WeighAsync(run, WeightApprover, service => service.DecideWeightAsync(open.Id,
            new("1", open.Lines[0].Id, receipt.Match.AcceptanceId, true), new("SENTETIK-weight-" + key, run.Correlation, null, AcceptanceTime)), withheld);
    }

    [SqlServerFact]
    public async Task A_final_invoice_sends_no_weight_event_while_another_of_its_shares_waits()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var other = await WeighedPiecesAsync(run, 9_000m, "8"); // Four of its eight pieces are on the same invoice line.
        var invoice = await StoreReturnCostInvoiceAsync(run, receipt, 1m, 150_000m, extraAcceptance: other, vat: 0m, withholding: 0m);

        await AnswerWeightAsync(run, invoice, receipt.Match.AcceptanceId, "0", new(true));
        Assert.Equal([nameof(PurchaseInvoiceWeightState.AnswerMissing), nameof(PurchaseInvoiceWeightState.Decided)],
            (await WeighAsync(run, run.Actor, service => service.ReadWeightSharesAsync(invoice.Id))).Shares.Select(share => share.State).Order());
        Assert.Equal(0, await WeightEventsAsync(run, invoice.Id));
        await AnswerWeightAsync(run, invoice, other.Match.AcceptanceId, "0", new(true));
        Assert.Equal(1, await WeightEventsAsync(run, invoice.Id));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages CROSS APPLY OPENJSON(PayloadJson,'$.shares') WHERE EventType=@type",
            ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType)));
    }

    [SqlServerFact]
    public async Task Two_people_answering_at_the_same_time_leave_one_answer_and_a_final_invoice_is_the_only_one_that_tells_the_stock_cost()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var open = await StoreReturnCostInvoiceAsync(run, receipt, 1m, 150_000m, finalize: false, vat: 0m, withholding: 0m);
        var outcomes = await Task.WhenAll(new[] { true, false }.Select(async same =>
        {
            try { return (await AnswerWeightAsync(run, open, receipt.Match.AcceptanceId, "0", new(same))).Weights.Shares[0].Version; }
            catch (PurchasingServiceException exception) { return exception.Code; }
        }));
        Assert.Contains("1", outcomes);
        Assert.Contains(outcomes, outcome => outcome is PurchasingProblemCodesV1.VersionConflict or PurchasingProblemCodesV1.ConcurrentChange or PurchasingProblemCodesV1.LineBusy);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceWeightSteps"));
        // The invoice is not final: its finalisation makes the stock cost read the port, so nothing is sent here, whichever answer was first.
        Assert.Equal(nameof(PurchaseInvoiceWeightState.Decided),
            (await AnswerWeightAsync(run, open, receipt.Match.AcceptanceId, "1", new(true, Reason: "SENTETIK"))).Weights.Shares[0].State);
        Assert.Equal(0, await WeightEventsAsync(run, open.Id));
    }

    [SqlServerFact]
    public async Task The_weight_step_migrations_Down_passes_while_empty_and_refuses_while_an_answer_exists_and_the_table_refuses_half_records()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddInvoiceWeightSteps().DownOperations[0]).Sql;
        var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
        var invoice = await PartialAsync(run, receipt, 1m, 150_000m, hour: 1, sameWeight: false);
        await run.ExecuteAsync(guard);

        await AnswerWeightAsync(run, invoice, receipt.Match.AcceptanceId, "0", new(true));
        Assert.Equal(52755, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceWeightSteps"));
        foreach (var half in new[] { "SameWeight = NULL", "SameWeight = 0, NeedsApproval = 1, DocumentKg = 5, Source = 2, Reason = 'x'", "NeedsApproval = 1", "DocumentKg = 0", "Kind = 3" })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE purchasing.InvoiceWeightSteps SET " + half));
            Assert.Contains("CK_InvoiceWeightSteps_Step", refused.Message, StringComparison.Ordinal);
        }

        // The event alone is enough: the stock cost may already have used the decision.
        await run.ExecuteAsync("DELETE FROM purchasing.InvoiceWeightSteps");
        Assert.Equal((0, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedWeightSteps"), await WeightEventsAsync(run, invoice.Id)));
        Assert.Equal(52755, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    [SqlServerFact]
    public async Task A_receipt_with_a_coil_number_suggests_different_weights_and_other_pieces_do_not()
    {
        await using var run = await Run.StartAsync();
        foreach (var coil in new[] { "SENTETIK-RULO", null })
        {
            var receipt = await WeighedPiecesAsync(run, 12_000m, "4");
            var invoice = await PartialAsync(run, receipt, 1m, 150_000m, hour: 1, sameWeight: false);
            var batch = new PurchaseGoodsReceiptBatchDraft(Guid.NewGuid(), receipt.Match.OrderId, receipt.Match.OrderLineId,
                AcceptanceProduct, "product-v1", AcceptanceUnit, Guid.NewGuid(), T0, PurchaseGoodsReceiptBatchStatus.Posted,
                12_000m, 12_000m, GoodsReceiptKgVarianceOutcome.WithinTolerance, 0.5m, false,
                [new(1, receipt.Match.AcceptanceId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SENTETIK-" + Guid.NewGuid().ToString("N")[..8],
                    GoodsReceiptLabelCodeSource.Entered, null, null, 12_000m, null, coil, 4)], 3_000m);
            await using var own = run.Factory.Services.CreateAsyncScope();
            own.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var key = "weight-batch-" + batch.BatchId.ToString("N");
            await own.ServiceProvider.GetRequiredService<IPurchaseGoodsReceiptBatchStore>().SaveNewAsync(batch, run.Envelope(key), Hash(key), PurchaseGoodsReceiptBatchCommandsV1.SubmitV1);

            var share = Assert.Single((await WeighAsync(run, run.Actor, service => service.ReadWeightSharesAsync(invoice.Id))).Shares);
            Assert.Equal((coil is not null, nameof(PurchaseInvoiceWeightState.AnswerMissing), null), (share.SuggestDifferent, share.State, share.ShareKg));
        }
    }

    /// <summary>ALS-D159: four pieces weigh 400 kg, one left without a recorded weight, the other three were invoiced for 8,400.</summary>
    [SqlServerFact]
    public async Task Goods_returned_before_the_invoice_without_a_weight_get_a_documented_one_from_two_people()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddReceiptAdjustmentWeights().DownOperations[0]).Sql;
        var gone = Guid.NewGuid();
        var receipt = await WeighedPiecesAsync(run, 400m, "4");
        receipt = receipt with { Match = receipt.Match with { ReceiptAdjustments = [new(gone, 1m, false)] } };
        var invoice = await PartialAsync(run, receipt, 3m, 8_400m, hour: 1);
        var returned = await StoreRecordedReturnAsync(run, receipt, 1m, 80m);
        var waiting = Assert.Single((await WeighAsync(run, run.Actor, service => service.ReadWeightSharesAsync(invoice.Id))).Shares);
        Assert.Equal((nameof(PurchaseInvoiceWeightBasis.RemainingWeight), null), (waiting.Basis, waiting.ShareKg));
        var asked = Assert.Single(waiting.Returns);
        Assert.Equal((gone, nameof(PurchaseInvoiceWeightState.AnswerMissing), "1", null), (asked.AdjustmentId, asked.State, asked.Quantity, asked.ReturnedKg));
        Assert.Equal(8_400m, (await PendingAsync(run, invoice.Id)).PendingPayable);
        await run.ExecuteAsync(guard);

        // The piece ratio, no figure, the whole receipt's weight and a return nobody asks about are all refused.
        Assert.Equal(400, (await RefusedAsync(new(true, Reason: "SENTETIK"))).Status);
        Assert.Equal(400, (await RefusedAsync(new(false, Reason: "SENTETIK"))).Status);
        Assert.Equal(PurchaseInvoiceWeightLedger.ExceedsReceipt, (await RefusedAsync(Figure(400m))).Code);
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => EnterAsync("0", Figure(120m), Guid.NewGuid()))).Status);

        var entered = Assert.Single((await EnterAsync("0", Figure(120m) with { ScaleKg = 118m })).Weights.Shares[0].Returns);
        Assert.Equal((nameof(PurchaseInvoiceWeightState.ApprovalPending), false, true), (entered.State, entered.CanDecide, entered.Steps[0].HasDifference));
        var listed = Assert.Single((await WeighAsync(run, WeightApprover, service => service.ReadPendingWeightsAsync())).Items);
        Assert.Equal((invoice.Id, (Guid?)gone, false, null), (listed.InvoiceId, listed.AdjustmentId, listed.OwnEntry, listed.BlockedCode));
        Assert.Equal(8_400m, (await PendingAsync(run, invoice.Id)).PendingPayable);
        Assert.Equal(PurchaseIncomingInvoice.MakerChecker, (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAsync("1", run.Actor))).Code);

        // 400 − 120 = 280 kg for 8,400: 30.00 per kg, so the 80 kg that went back later are 2,400. The stock's own weight is untouched.
        var approved = (await DecideAsync("1", WeightApprover)).Weights.Shares[0];
        Assert.Equal(("280", "120", nameof(PurchaseInvoiceWeightState.Decided)), (approved.ShareKg, approved.Returns[0].ReturnedKg, approved.Returns[0].State));
        Assert.Equal(2_400m, (await PendingAsync(run, invoice.Id)).PendingPayable);
        Assert.Equal((PurchaseInvoiceWeightBasis.RemainingWeight, null, 0), await WeightPortAsync(run, invoice.Id));
        Assert.Equal((1, "280.000"), (await WeightEventsAsync(run, invoice.Id), await ToldKgAsync(run, invoice.Id))); // The cost waited for this figure.
        Assert.Empty((await WeighAsync(run, run.Actor, service => service.ReadPendingWeightsAsync())).Items);

        // A return invoice priced with it: a correction is kept and its approval waits.
        var document = await ReturnDocumentAsync(run, invoice, returned, 80m);
        Assert.Equal(2_400m, Assert.Single(document.LineAmounts!).Amounts.Net);
        await ReturnDocumentStepAsync(run, document.Id, PurchaseSupplierReturnInvoiceCommandsV1.Approve, "return-weight-approve", WeightApprover,
            (value, now) => value.Approve(value.Version, WeightApprover, now));
        var correction = Assert.Single((await EnterAsync("2", Figure(110m))).Weights.Shares[0].Returns);
        Assert.Equal(("120", PurchaseInvoiceWeightLedger.UsedByReturnInvoice), (correction.ReturnedKg, correction.BlockedCode));
        Assert.Equal(PurchaseInvoiceWeightLedger.UsedByReturnInvoice, (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAsync("3", WeightApprover))).Code);

        Assert.Equal(52693, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.ReceiptAdjustmentWeightSteps"));
        Assert.Contains("CK_ReceiptAdjustmentWeightSteps_Figure", (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE purchasing.ReceiptAdjustmentWeightSteps SET Source=NULL, NeedsApproval=0, HasDifference=0, DocumentKg=NULL, ScaleKg=NULL WHERE Kind=1"))).Message, StringComparison.Ordinal);
        await using var other = run.Store(CompanyB);
        Assert.Empty((await ((IPurchaseInvoiceWeightShareStoreV1)other.Store).ReadPendingWeightsAsync(run.Actor, GoymenERP.BuildingBlocks.Security.RecordVisibilityV1.All)).Items);

        static PurchaseInvoiceWeightAnswer Figure(decimal kilograms) => new(false, kilograms, Source: PurchaseInvoiceWeightSource.Document, Reason: "SENTETIK irsaliye");
        Task<PurchasingServiceException> RefusedAsync(PurchaseInvoiceWeightAnswer answer) => Assert.ThrowsAsync<PurchasingServiceException>(() => EnterAsync("0", answer));
        Task<PurchaseInvoiceWeightShareCommandResponseV1> EnterAsync(string version, PurchaseInvoiceWeightAnswer answer, Guid? step = null) =>
            WeighAsync(run, run.Actor, service => service.AnswerWeightAsync(invoice.Id, new(version, invoice.Lines[0].Id, receipt.Match.AcceptanceId, answer.SameWeight,
                Text(answer.DocumentKg), Text(answer.ScaleKg), Text(answer.LabelKg), answer.Source?.ToString(), answer.Reason, AdjustmentId: step ?? gone), Key()));
        Task<PurchaseInvoiceWeightShareCommandResponseV1> DecideAsync(string version, string actor) => WeighAsync(run, actor, service => service.DecideWeightAsync(invoice.Id,
            new(version, invoice.Lines[0].Id, receipt.Match.AcceptanceId, true, AdjustmentId: gone), Key()));
        PurchasingCommandMetadata Key() => new("SENTETIK-return-weight-" + Guid.NewGuid().ToString("N"), run.Correlation, null, AcceptanceTime);
    }

    /// <summary>
    /// Ten pieces weigh 1,000 kg and two left without a recorded weight. The weight is entered and approved through an invoice that is not final;
    /// the final one of the same receipt, whichever way it takes its kilograms, tells the stock cost once for every approval.
    /// </summary>
    [SqlServerFact]
    public async Task A_returned_weight_approved_through_an_open_invoice_tells_the_final_one_once()
    {
        await using var run = await Run.StartAsync();
        foreach (var takesTheRest in new[] { true, false })
        {
            Guid gone = Guid.NewGuid(), later = Guid.NewGuid(); PurchaseInvoiceReceiptAdjustment first = new(gone, 2m, false);
            var receipt = await WeighedPiecesAsync(run, 1_000m);
            // The final invoice bills six pieces: all that is left after a second return, or six of the eight that are left.
            var final = await PartialAsync(run, receipt with { Match = receipt.Match with { ReceiptAdjustments = takesTheRest ? [first, new(later, 2m, false)] : [first] } },
                6m, 30_000m, hour: 1, sameWeight: !takesTheRest);
            var open = await StoreReturnCostInvoiceAsync(run, receipt with { Match = receipt.Match with { ReceiptAdjustments = [first] } }, 2m, 10_000m,
                finalize: false, vat: 0m, withholding: 0m);
            if (takesTheRest)
            {
                _ = await EnterAsync(final, later, "0", 200m);
                _ = await ApproveAsync(final, later, "1", Key());
            }

            var share = Assert.Single((await WeighAsync(run, run.Actor, service => service.ReadWeightSharesAsync(final.Id))).Shares);
            Assert.Equal((takesTheRest ? nameof(PurchaseInvoiceWeightBasis.RemainingWeight) : nameof(PurchaseInvoiceWeightBasis.EqualWeight), null), (share.Basis, share.ShareKg));
            Assert.Equal(0, await WeightEventsAsync(run, final.Id));

            _ = await EnterAsync(open, gone, "0", 200m);
            Assert.Equal((0, null), (await WeightEventsAsync(run, final.Id), await ShareKgAsync(run, final.Id)));
            var key = Key();
            Assert.False((await ApproveAsync(open, gone, "1", key)).IsReplay);
            Assert.Equal((1, "600.000", 600m), (await WeightEventsAsync(run, final.Id), await ToldKgAsync(run, final.Id), await ShareKgAsync(run, final.Id)));
            Assert.True((await ApproveAsync(open, gone, "1", key)).IsReplay);
            Assert.Equal(1, await WeightEventsAsync(run, final.Id));

            // A corrected weight moves the known share: 1,000 − 200 − 120 = 680, or 880 × 6 / 8 = 660.
            _ = await EnterAsync(open, gone, "2", 120m);
            Assert.Equal(1, await WeightEventsAsync(run, final.Id));
            key = Key();
            _ = await ApproveAsync(open, gone, "3", key);
            Assert.True((await ApproveAsync(open, gone, "3", key)).IsReplay);
            Assert.Equal((2, takesTheRest ? "680.000" : "660.000", takesTheRest ? 680m : 660m),
                (await WeightEventsAsync(run, final.Id), await ToldKgAsync(run, final.Id), await ShareKgAsync(run, final.Id)));
            Assert.Equal(0, await WeightEventsAsync(run, open.Id));

            Task<PurchaseInvoiceWeightShareCommandResponseV1> EnterAsync(PurchaseIncomingInvoice invoice, Guid step, string version, decimal kilograms) =>
                WeighAsync(run, run.Actor, service => service.AnswerWeightAsync(invoice.Id, new(version, invoice.Lines[0].Id, receipt.Match.AcceptanceId, false,
                    Text(kilograms), null, null, nameof(PurchaseInvoiceWeightSource.Document), "SENTETIK irsaliye", AdjustmentId: step), Key()));
            Task<PurchaseInvoiceWeightShareCommandResponseV1> ApproveAsync(PurchaseIncomingInvoice invoice, Guid step, string version, PurchasingCommandMetadata metadata) =>
                WeighAsync(run, WeightApprover, service => service.DecideWeightAsync(invoice.Id,
                    new(version, invoice.Lines[0].Id, receipt.Match.AcceptanceId, true, AdjustmentId: step), metadata));
        }

        PurchasingCommandMetadata Key() => new("SENTETIK-open-weight-" + Guid.NewGuid().ToString("N"), run.Correlation, null, AcceptanceTime);
    }

    private static Task<PurchaseInvoiceWeightShareCommandResponseV1> AnswerWeightAsync(Run run, PurchaseIncomingInvoice invoice, Guid acceptance, string version,
        PurchaseInvoiceWeightAnswer answer) => WeighAsync(run, run.Actor, service => service.AnswerWeightAsync(invoice.Id,
            new(version, invoice.Lines[0].Id, acceptance, answer.SameWeight, Text(answer.DocumentKg), Text(answer.ScaleKg), Text(answer.LabelKg), answer.Source?.ToString(), answer.Reason),
            new("SENTETIK-weight-answer-" + Guid.NewGuid().ToString("N"), run.Correlation, null, AcceptanceTime)));

    private static string? Text(decimal? kilograms) => kilograms is { } value ? PurchaseAcceptanceParticipantContractV1.FormatQuantity(value) : null;

    /// <summary>The real workflow and store with the given person; every call has its own database context.</summary>
    private static async Task<T> WeighAsync<T>(Run run, string actor, Func<PurchaseIncomingInvoiceWorkflow, Task<T>> act, string? withheld = null)
    {
        await using var scope = run.Store(CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var correlation = new CorrelationContext(); correlation.Set(run.Correlation, null, SourceChannels.Web, null, null);
        return await act(new(company, new NumberTestUser { UserId = actor }, new NumberTestAuthority(actor, CompanyA) { Withheld = withheld }, correlation,
            (IPurchasingIncomingInvoiceStoreV1)scope.Store, TimeProvider.System, new InvoiceWorkflowFinanceProbe(_ => Task.CompletedTask),
            weights: (IPurchaseInvoiceWeightShareStoreV1)scope.Store));
    }

    private static async Task<(PurchaseInvoiceWeightBasis, decimal?, int)> WeightPortAsync(Run run, Guid invoice)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var port = scope.ServiceProvider.GetRequiredService<IPurchaseInvoiceWeightShareReadPortV1>();
        Assert.Equal(PurchaseInvoiceWeightShareOutcomeV1.NotFound, (await port.ReadAsync(CompanyA, Guid.NewGuid())).Outcome);
        await Assert.ThrowsAsync<InvalidOperationException>(() => port.ReadAsync(CompanyB, invoice));
        var answer = await port.ReadAsync(CompanyA, invoice);
        Assert.Equal(PurchaseInvoiceWeightShareOutcomeV1.Found, answer.Outcome);
        return Assert.Single(answer.Shares) is var share ? (share.Basis, share.QuantityKg, share.DecisionNo) : default;
    }

    private static async Task<decimal?> ShareKgAsync(Run run, Guid invoice)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return Assert.Single((await scope.ServiceProvider.GetRequiredService<IPurchaseInvoiceWeightShareReadPortV1>().ReadAsync(CompanyA, invoice)).Shares).ShareKg;
    }

    /// <summary>The kilograms the latest event of the invoice tells, with three decimals.</summary>
    private static async Task<string?> ToldKgAsync(Run run, Guid invoice) => await run.ScalarAsync<string>(
        "SELECT TOP(1) ISNULL(CONVERT(varchar(40), CAST(JSON_VALUE(PayloadJson,'$.shares[0].shareKg') AS decimal(18,3))), '') FROM purchasing.OutboxMessages WHERE EventType=@type AND AggregateId=@id ORDER BY Sequence DESC",
        ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType), ("@id", invoice)) is { Length: > 0 } text ? text : null;

    private static Task<int> WeightEventsAsync(Run run, Guid invoice) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@type AND AggregateId=@id",
        ("@type", PurchaseInvoiceWeightShareDecidedEventV1.EventType), ("@id", invoice));
}
