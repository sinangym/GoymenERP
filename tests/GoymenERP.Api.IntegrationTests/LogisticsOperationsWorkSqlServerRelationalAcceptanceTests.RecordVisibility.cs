using System.Reflection;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain.WeighingDifferences;
using GoymenERP.Modules.Logistics.Infrastructure.WorkInbox;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Host = GoymenERP.Api.IntegrationTests.RecordVisibilityTestHost;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-006 (Q-14, ROL-D60) on REAL SQL and the real host composition, as if "logistics.records.all.read" were catalogued: a loading
/// instruction and what is made from it follow the Sales order, whoever prepared them; the warehouse sees everything only with
/// Logistics's own "all" name and otherwise what it prepared itself. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class LogisticsOperationsWorkSqlServerRelationalAcceptanceTests
{
    private const string Loader = "0a1b2c3d-0000-4000-8000-000000000011";
    private const string OtherLoader = "0a1b2c3d-0000-4000-8000-000000000012";

    [SqlServerFact]
    public async Task Of_forty_instructions_the_representative_sees_fifteen_the_all_holder_forty_and_a_loader_only_its_own_on_real_sql()
    {
        await using var run = await Run.StartAsync(Host.BindPerson);
        var first = await run.ApprovedDraftAsync(CompanyA, "vis-1", "6", Host.FirstRep);
        var second = await run.ApprovedDraftAsync(CompanyA, "vis-2", "6", Host.SecondRep);
        var foreign = await run.ApprovedDraftAsync(CompanyB, "vis-b", "6", Host.FirstRep);
        var purchase = await run.PurchaseOrderAsync(CompanyA, "vis-p1", 10m, approve: true, Host.FirstRep);
        var otherPurchase = await run.PurchaseOrderAsync(CompanyA, "vis-p2", 20m, approve: true, Host.SecondRep);
        for (var n = 0; n < 40; n++)
            await run.InstructionAsync(CompanyA, n % 8 < 3 ? first : second, "vis-i" + n, n % 8 is 3 && n < 24 ? Loader : OtherLoader);
        await run.InstructionAsync(CompanyB, foreign, "vis-ib", Host.FirstRep);
        var before = await run.EffectsAsync();

        // "The all holder" is the warehouse person with Logistics's own name; it is asked of Logistics only.
        foreach (var (actor, instructions, sales, purchases) in new[]
                 {
                     (Host.FirstRep, 15, new[] { first.Id }, new[] { purchase.OrderId }),
                     (Host.SecondRep, 25, [second.Id], [otherPurchase.OrderId]),
                     (Host.Manager, 40, [first.Id, second.Id], [purchase.OrderId, otherPurchase.OrderId]),
                     (Loader, 3, [], []),
                     ("0a1b2c3d-0000-4000-8000-000000000019", 0, [], []),
                 })
        {
            await using var scope = Person(run, CompanyA, actor);
            var service = scope.ServiceProvider.GetRequiredService<ILogisticsInstructionService>();
            var seen = new List<Guid>();
            string? cursor = null;
            do
            {
                var page = await service.GetInstructionListAsync(new LoadingInstructionListQuery(7, cursor));
                Assert.True(page.NextCursor is null || page.Items.Count == 7, $"{actor}: {page.Items.Count}");
                Assert.All(page.Items, item => Assert.Equal(CompanyA, item.CompanyId));
                seen.AddRange(page.Items.Select(item => item.Id));
                cursor = page.NextCursor;
            }
            while (cursor is not null);
            Assert.Equal((instructions, instructions), (seen.Count, seen.Distinct().Count()));

            var work = scope.ServiceProvider.GetRequiredService<ILogisticsOperationsWorkService>();
            Assert.Equal(sales.Order(), (await work.GetSalesWorkAsync(new(50))).Items.Select(item => item.OrderId).Order());
            Assert.Equal(purchases.Order(), (await work.GetPurchaseWorkAsync(new(50))).Items.Select(item => item.OrderId).Order());
            Assert.Equal(sales.Order(), (await service.GetApprovedOrderLinesAsync(new(50))).Items.Select(item => item.OrderId).Order());
        }

        Assert.Equal(before, await run.EffectsAsync());
    }

    [SqlServerFact]
    public async Task Every_operation_on_a_hidden_instruction_answers_a_missing_one_and_writes_nothing_on_real_sql()
    {
        await using var run = await Run.StartAsync(Host.BindPerson);
        var order = await run.ApprovedDraftAsync(CompanyA, "vis-h", "6", Host.FirstRep);
        var (instruction, note) = await run.DispatchNoteInstructionAsync(CompanyA, order, "vis-h", Loader);
        var before = await run.EffectsAsync();
        var wrong = new List<string>();
        var count = 0;
        foreach (var type in new[]
                 {
                     typeof(ILogisticsInstructionService), typeof(ILogisticsRealizationServiceV1), typeof(ILogisticsPlanExcessServiceV1),
                     typeof(ILogisticsSubcontractDeliveryHostV1), typeof(ILogisticsSubcontractPlanExcessReservationHostV1),
                     typeof(ILogisticsCustomerReturnServiceV1), typeof(ILogisticsWeighingDifferenceServiceV1),
                 })
        foreach (var method in type.GetMethods().Where(method => method.GetParameters() is [{ ParameterType: var parameter }, ..] && parameter == typeof(Guid)))
        {
            // An order is not an instruction: its notes and returns are a list, answered empty below.
            var name = method.GetParameters()[0].Name;
            if (name is "salesOrderId") continue;
            count++;
            var hidden = await OutcomeAsync(run, Host.SecondRep, type, method, name is "dispatchNoteId" ? note : instruction);
            var missing = await OutcomeAsync(run, Host.SecondRep, type, method, Guid.NewGuid());
            if (hidden != missing || !(hidden.StartsWith("404 ", StringComparison.Ordinal) || hidden == "nothing")) wrong.Add($"{type.Name}.{method.Name}: {hidden} / {missing}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.True(count >= 20, $"{count}");
        Assert.Equal(before, await run.EffectsAsync());

        // The follow-up cycle recorded the waiting note as an approval nobody may decide.
        await using (var work = Person(run, CompanyA, Host.Manager))
        {
            var database = work.ServiceProvider.GetRequiredService<WorkDbContext>();
            database.ApprovalFollowUps.Add(new WorkApprovalFollowUpRow
            {
                CompanyId = CompanyA, Id = Guid.NewGuid(), Kind = LogisticsDispatchNoteWorkInboxSourceV1.KindName, ItemId = note,
                CycleStartedAtUtc = DateTimeOffset.UtcNow.AddDays(-2), Step = (int)WorkApprovalFollowUpStepV1.Orphaned,
                DocumentLabel = "SENTETIK irsaliye etiketi", Link = "/lojistik/yukleme-talimatlari/" + note.ToString("D"),
                ApproverPermission = "logistics.dispatch-notes.approve", RuleVersion = "SENTETIK:0", RecordedAtUtc = DateTimeOffset.UtcNow,
                CorrelationId = run.Correlation,
            });
            await database.SaveChangesAsync();
        }

        // The representative of the order sees the note its loader prepared, and may be offered its approval; the other one is not.
        foreach (var (actor, sees) in new[] { (Host.FirstRep, true), (Loader, true), (Host.Manager, true), (Host.SecondRep, false) })
        {
            await using var scope = Person(run, CompanyA, actor);
            var service = scope.ServiceProvider.GetRequiredService<ILogisticsInstructionService>();
            Assert.Equal(sees ? [note] : [], (await service.GetSalesOrderDispatchNotesAsync(order.Id)).Items.Select(item => item.DispatchNoteId));
            Assert.Equal(sees, await scope.ServiceProvider.GetRequiredService<LogisticsRecordVisibilityV1>().SeesDispatchNoteAsync(CompanyA, actor, note, default));
            var context = new WorkInboxSourceContextV1(CompanyA, actor, run.Correlation, null);
            var source = (IWorkApprovalDecisionSourceV1)scope.ServiceProvider.GetServices<IWorkInboxSourceV1>().Single(item => item is LogisticsDispatchNoteWorkInboxSourceV1);
            Assert.Equal(sees ? [note] : [], (await source.ListPendingAsync(context, 5, default)).Items!.Select(item => item.ItemId));
            Assert.Equal(sees, await source.ReadDecisionAsync(context, note, default) is not null);
            // The follow-up view names the record only to who may see it; the others learn that one waits, and nothing else.
            var orphans = await scope.ServiceProvider.GetRequiredService<IWorkApprovalFollowUpReadV1>().ListAsync(WorkApprovalFollowUpViewsV1.Orphaned);
            Assert.Equal(sees ? [note] : [], orphans.Items.Select(item => item.ItemId));
            Assert.Equal(sees ? [] : [new WorkApprovalFollowUpHiddenV1(LogisticsDispatchNoteWorkInboxSourceV1.KindName, 1)], orphans.Hidden);
            var answer = System.Text.Json.JsonSerializer.Serialize(orphans);
            Assert.Equal(sees, answer.Contains(note.ToString("D"), StringComparison.OrdinalIgnoreCase));
            Assert.Equal(sees, answer.Contains("SENTETIK irsaliye etiketi", StringComparison.Ordinal));
            // The follow-up cycle has no caller: it asks for the same person by name (the "all" holder is known from the directory).
            if (actor != Host.Manager)
                Assert.Equal(sees ? [note] : [], (await ((IWorkInboxFollowUpVisibilitySourceV1)source).OwnItemsAsync(CompanyA, Guid.Parse(actor), [note], default))!);
        }
    }

    [SqlServerFact]
    public async Task A_stored_weighing_difference_of_a_hidden_instruction_answers_a_missing_one_and_is_not_waiting_for_the_stranger_on_real_sql()
    {
        await using var run = await Run.StartAsync(Host.BindPerson);
        var order = await run.ApprovedDraftAsync(CompanyA, "vis-w", "6", Host.FirstRep);
        var (_, note) = await run.DispatchNoteInstructionAsync(CompanyA, order, "vis-w", Loader);
        WeighingDifferenceRecord record;
        await using (var scope = Person(run, CompanyA, Loader))
        {
            var store = scope.ServiceProvider.GetRequiredService<ILogisticsWeighingDifferenceStoreV1>();
            var source = (await store.ReadSourceAsync(note))!;
            var product = Assert.Single(source.Lines).ProductId;
            // One gram above the note with nothing free in the stock: the record waits for an approval.
            var evaluation = WeighingDifferenceCalculator.Evaluate([.. source.Lines.Select(line => new WeighingDifferenceNoteLine(
                line.LineNo, line.ShipmentId, line.ProductId, Kg(line.Quantity)))], [new(product, Kg(5.001m), Kg(0m))], WeighingDifferencePolicy.Unreadable);
            var allocation = DispatchKilogramSnapshot.Theoretical([.. source.Lines.Select(line => new DispatchKilogramSourceLine(
                line.LineNo, line.ShipmentId, line.ProductId, line.Quantity))], [new(product, 5.001m)]);
            record = WeighingDifferenceRecord.Create(CompanyA, Guid.NewGuid(), note, source.InstructionId, evaluation, source.EnteredBy,
                source.EnteredByComplete, Loader, T0, allocation);
            Assert.Equal(WeighingDifferenceRecordStatus.PendingApproval, record.Status);
            await store.StoreAsync(run.LogisticsEnvelope("vis-w-record", Loader), Hash("vis-w-record"), record, source, _ => Task.CompletedTask);
        }

        var before = await run.EffectsAsync();
        foreach (var (actor, sees) in new[] { (Host.FirstRep, true), (Loader, true), (Host.Manager, true), (Host.SecondRep, false), (OtherLoader, false) })
        {
            await using var scope = Person(run, CompanyA, actor);
            Assert.Equal(sees, await scope.ServiceProvider.GetRequiredService<LogisticsRecordVisibilityV1>().SeesWeighingDifferenceAsync(CompanyA, actor, record.RecordId, default));
            var context = new WorkInboxSourceContextV1(CompanyA, actor, run.Correlation, null);
            var source = (IWorkApprovalDecisionSourceV1)scope.ServiceProvider.GetServices<IWorkInboxSourceV1>().Single(item => item is LogisticsWeighingDifferenceWorkInboxSourceV1);
            Assert.Equal(sees ? [record.RecordId] : [], (await source.ListPendingAsync(context, 5, default)).Items!.Select(item => item.ItemId));
            Assert.Equal(sees, await source.ReadDecisionAsync(context, record.RecordId, default) is not null);

            // A stale version tells a real record from a missing one; who may not see it is not even told that. The right one changes nothing.
            var service = scope.ServiceProvider.GetRequiredService<ILogisticsWeighingDifferenceServiceV1>();
            var stale = await Refusal(service, record.RecordId, 7);
            Assert.Equal(sees, stale.Status == 409);
            if (!sees)
            {
                Assert.Equal(await Refusal(service, Guid.NewGuid(), 7), stale);
                Assert.Equal(stale, await Refusal(service, record.RecordId, record.Version));
                Assert.Equal(404, stale.Status);
            }
        }

        Assert.Equal(before, await run.EffectsAsync());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.WeighingDifferenceAttempts WHERE RecordId=@id", ("@id", record.RecordId)));

        async Task<(int Status, string Code)> Refusal(ILogisticsWeighingDifferenceServiceV1 service, Guid id, int version)
        {
            var refused = await Assert.ThrowsAsync<LogisticsWeighingDifferenceServiceException>(() => service.ApproveAsync(id,
                new ApproveWeighingDifferenceV1(version), new LogisticsCommandMetadata("vis-w-" + Guid.NewGuid().ToString("N"), run.Correlation, null, T0)));
            return (refused.Status, refused.Code);
        }
    }

    private static AsyncServiceScope Person(Run run, Guid company, string actor)
    {
        var scope = Host.Person(run.Factory.Services, company, actor, run.Correlation);
        _ = Host.Bound(scope.ServiceProvider.GetRequiredService<LogisticsRecordVisibilityV1>());
        return scope;
    }

    private static async Task<string> OutcomeAsync(Run run, string actor, Type type, MethodInfo method, Guid id)
    {
        await using var scope = Person(run, CompanyA, actor);
        var arguments = method.GetParameters().Select((parameter, index) => index == 0 ? id : Host.Sample(parameter.ParameterType, Day,
            wanted => wanted == typeof(LogisticsCommandMetadata) ? new LogisticsCommandMetadata("vis-" + Guid.NewGuid().ToString("N"), run.Correlation, null, T0)
                // Requests whose own form check wants more than plain text; a malformed one is refused as malformed whatever it names.
                : wanted == typeof(RecordLoadRequest) ? new RecordLoadRequest("1", Guid.NewGuid(), "1", "Measured")
                : wanted == typeof(RecordWeighingRequest) ? new RecordWeighingRequest("1", Guid.NewGuid(), "TareFirst", "1000", "1500")
                : wanted == typeof(RecordUnloadWeighingRequest) ? new RecordUnloadWeighingRequest("1", Guid.NewGuid(), "GrossFirst", "1500", "1000")
                : wanted == typeof(SetEDispatchNumberRequest) ? new SetEDispatchNumberRequest("1", "GYM2026000000001") : null)).ToArray();
        try
        {
            var task = (Task)method.Invoke(scope.ServiceProvider.GetRequiredService(type), BindingFlags.DoNotWrapExceptions, null, arguments, null)!;
            await task;
            return task.GetType().GetProperty("Result")?.GetValue(task) is null ? "nothing" : "answered";
        }
        catch (LogisticsInstructionServiceException refused) { return $"{refused.Status} {refused.Code}"; }
        catch (LogisticsCustomerReturnServiceException refused) { return $"{refused.Status} {refused.Code}"; }
        catch (LogisticsWeighingDifferenceServiceException refused) { return $"{refused.Status} {refused.Code}"; }
    }

    private sealed partial class Run
    {
        private static readonly LogisticsMutationAudit Noted = new("logistics.loading-instruction.dispatch-note-created.v1", "CreateDispatchNote", "SENTETIK irsaliye taslağı");

        /// <summary>A Draft instruction of the order's one line, prepared by the actor.</summary>
        public async Task<LoadingInstruction> InstructionAsync(Guid company, SalesOrderDraft draft, string keyPrefix, string actor)
        {
            var orderLine = Assert.Single(draft.Lines);
            await using var scope = LogisticsStore(company);
            return (await scope.Store.StoreInstructionAsync(LogisticsEnvelope(keyPrefix, actor), Hash(keyPrefix), Day, () =>
            {
                var instruction = LoadingInstruction.Create(Guid.NewGuid(), company, draft.Header.PartyId, draft.Header.CompanyAccountId, T0);
                instruction.AddLine(instruction.Version, Guid.NewGuid(), new SourceOrderLineRef(draft.Id, orderLine.Id, draft.Revision),
                    orderLine.Product.ProductId, KgUnit, null, Kg(6m), T0);
                return instruction;
            })).Instruction.Instruction;
        }

        /// <summary>An instruction prepared by the actor: issued, loaded, shipped, with a draft dispatch note waiting for approval.</summary>
        public async Task<(Guid Instruction, Guid Note)> DispatchNoteInstructionAsync(Guid company, SalesOrderDraft draft, string keyPrefix, string actor)
        {
            var stored = await InstructionAsync(company, draft, keyPrefix + "-create", actor);
            var (line, shipment, note) = (Assert.Single(stored.Lines).Id, Guid.NewGuid(), Guid.NewGuid());
            await using var scope = LogisticsStore(company);
            await Step("issue", LogisticsCommands.IssueV1, (instruction, now) => instruction.Issue(2, now), Issued);
            await Step("load", LogisticsCommands.RecordLoadV1, (instruction, now) => instruction.RecordLoad(3, Guid.NewGuid(), line, Kg(5m), MeasurementKind.Measured, now), Loaded);
            await Step("ship", LogisticsCommands.RecordShipmentV1, (instruction, now) => instruction.MarkShipped(4, shipment, line, Kg(5m), now), Shipped);
            await Step("note", LogisticsCommands.CreateDispatchNoteV1, (instruction, now) => instruction.CreateDispatchNoteDraft(5, note, [shipment], actor, now), Noted);
            return (stored.Id, note);

            Task Step(string name, string command, Action<LoadingInstruction, DateTimeOffset> act, LogisticsMutationAudit audit) =>
                scope.Store.MutateInstructionAsync(LogisticsEnvelope($"{keyPrefix}-{name}", actor), Hash($"{keyPrefix}-{name}"), command, stored.Id, act, audit);
        }
    }
}
