using System.Data;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D143 / S-22 on real SQL Server: the report centre's dispatch period read translates on SQL and answers only the context
/// company's APPROVED, unreleased dispatch-note lines of a SALE instruction whose approval time is in [from, to) — a draft is not
/// issued, a cancelled note's released lines no longer count, an approved subcontract delivery's note (fason teslim, the counterparty's
/// own goods) is not a sale, another company's approved note is never read — and it writes nothing. SENTETIK.
/// </summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Dispatch_period_quantities_read_only_the_context_companys_approved_unreleased_lines_of_the_approval_window_on_SQL()
    {
        await using var run = await Run.StartAsync();
        var approvedA = await PeriodNoteAsync(run, CompanyA, "period-a", 3m, approve: true);
        var draftA = await PeriodNoteAsync(run, CompanyA, "period-a-draft", 4.5m, approve: false);
        var approvedB = await PeriodNoteAsync(run, CompanyB, "period-b", 7m, approve: true);
        // #1482 review: an approved note of a subcontract delivery (fason teslim) in the same window is not a sales dispatch note.
        var subcontractA = await SubcontractPeriodNoteAsync(run, "period-a-subcontract");
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM logistics.DispatchNotes note JOIN logistics.LoadingInstructions instruction"
            + " ON instruction.CompanyId = note.CompanyId AND instruction.Id = note.InstructionId"
            + " WHERE note.DispatchNoteId = @note AND note.Status = 2 AND instruction.ShipmentKind = 2", ("@note", subcontractA)));
        var before = await run.CountsAsync(approvedA.Instruction);

        LogisticsDispatchPeriodQuantityLineV1 line;
        await using (var reader = run.LogisticsContext(CompanyA))
        {
            var port = PeriodPort(reader);
            var wide = await port.ReadAsync(CompanyA, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Found, CompanyA), (wide.Outcome, wide.CompanyId));
            // Only the approved sales note of company A: not its draft, not its approved subcontract note, never company B's approved note.
            line = Assert.Single(wide.Lines);
            Assert.Equal((approvedA.Note, 1, approvedA.Product, KgUnit, 3m, (decimal?)null, "IRS-000001"),
                (line.DispatchNoteId, line.LineNo, line.ProductId, line.UnitId, line.Quantity, line.QuantityKg, line.SystemNumber));
            Assert.DoesNotContain(wide.Lines, candidate => candidate.DispatchNoteId == draftA.Note || candidate.DispatchNoteId == approvedB.Note
                || candidate.DispatchNoteId == subcontractA);

            // The approval instant is the window's inclusive start and outside a window that ends there (exclusive end).
            Assert.Single((await port.ReadAsync(CompanyA, line.ApprovedAtUtc, line.ApprovedAtUtc.AddHours(1))).Lines);
            Assert.Empty((await port.ReadAsync(CompanyA, line.ApprovedAtUtc.AddHours(-1), line.ApprovedAtUtc)).Lines);
            // Asking for another company under A's context is refused before any read.
            Assert.Equal(LogisticsDispatchPeriodQuantityOutcomeV1.Denied,
                (await port.ReadAsync(CompanyB, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1))).Outcome);
        }

        await using (var reader = run.LogisticsContext(CompanyB))
        {
            var foreign = await PeriodPort(reader).ReadAsync(CompanyB, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            Assert.Equal(new[] { approvedB.Note }, foreign.Lines.Select(candidate => candidate.DispatchNoteId).ToArray());
        }

        // The read wrote nothing.
        Assert.Equal(before, await run.CountsAsync(approvedA.Instruction));

        // The report centre's composed source on the real host: the business day of the approval holds the note's line in kg, with
        // Purchasing (no receipt in this database) and Settings (unit codes) answering through the same composition.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(line.ApprovedAtUtc, zone).DateTime);
            var composed = await scope.ServiceProvider.GetRequiredService<IReportingDispatchDifferenceSourceV1>().ReadAsync(CompanyA, day, day);
            Assert.Equal((ReportingSourceOutcomeV1.Found, CompanyA, false), (composed.Outcome, composed.CompanyId, composed.TooManyLines));
            Assert.Equal(new[] { new ReportingDispatchDifferenceFactV1("Sales", approvedA.Note, 1, day, KgUnit, "3", null) }, composed.Facts.ToArray());
            Assert.Equal(new[] { (SettingsUnitIdentitiesV1.Kilogram, "Kilogram"), (SettingsUnitIdentitiesV1.Piece, "Piece"), (SettingsUnitIdentitiesV1.Metre, "Metre") },
                composed.Units.Select(unit => (unit.UnitId, unit.Kind)).ToArray());
        }

        // A cancelled note's lines are released: no longer issued.
        await using (var canceller = run.Store(CompanyA))
        {
            var stored = await canceller.Store.FindInstructionAsync(approvedA.Instruction);
            await canceller.Store.MutateInstructionAsync(run.Envelope("period-a-cancel"), Hash("period-a-cancel"), LogisticsCommands.CancelDispatchNoteV1,
                approvedA.Instruction,
                (value, now) => value.CancelDispatchNote(stored!.Instruction.Version, approvedA.Note, run.Actor, "SENTETIK yanlış araç", now), Cancelled);
        }

        await using (var reader = run.LogisticsContext(CompanyA))
        {
            Assert.Empty((await PeriodPort(reader).ReadAsync(CompanyA, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1))).Lines);
        }
    }

    /// <summary>
    /// #1189 7874171352 on real SQL Server: the approved customer returns of a window translate on SQL and answer only the context
    /// company's APPROVED returns by their approval (decision) time, inclusive start and exclusive end — a pending or rejected request
    /// is never a fact, a return of a contract-processing (fason) delivery is not a sales return, another company's approved return is
    /// never read — with each return's own unit and quantity; nothing is
    /// written; the report centre's composed source on the real host carries them as their own facts. SENTETIK.
    /// </summary>
    [SqlServerFact]
    public async Task Customer_return_period_quantities_read_only_the_context_companys_approved_returns_of_the_approval_window_on_SQL()
    {
        await using var run = await Run.StartAsync();
        var noteA = await PeriodNoteAsync(run, CompanyA, "return-period-a", 3m, approve: true);
        var noteB = await PeriodNoteAsync(run, CompanyB, "return-period-b", 3m, approve: true);
        // A contract-processing (fason) delivery of company A: its approved return is not a sales return.
        var fason = await PeriodNoteAsync(run, CompanyA, "return-period-fason", 3m, approve: false);
        await run.ExecuteAsync("UPDATE logistics.LoadingInstructions SET ShipmentKind = 2 WHERE CompanyId = @company AND Id = @id",
            ("@company", CompanyA), ("@id", fason.Instruction));
        var decidedAt = new DateTimeOffset(2026, 1, 15, 9, 0, 0, TimeSpan.Zero);
        var approvedA = Guid.NewGuid();
        var laterA = Guid.NewGuid();
        await using (var writer = run.LogisticsContext(CompanyA))
        {
            writer.DbContext.CustomerReturns.AddRange(
                PeriodReturn(CompanyA, noteA.Instruction, approvedA, 2, decidedAt, SettingsUnitIdentitiesV1.Piece, 4m),
                // A pending request and a rejected one inside the window; an approved return just after it.
                PeriodReturn(CompanyA, noteA.Instruction, Guid.NewGuid(), 1, null, KgUnit, 1m),
                PeriodReturn(CompanyA, noteA.Instruction, Guid.NewGuid(), 3, decidedAt, KgUnit, 1m),
                PeriodReturn(CompanyA, noteA.Instruction, laterA, 2, decidedAt.AddHours(1), KgUnit, 1.5m),
                PeriodReturn(CompanyA, fason.Instruction, Guid.NewGuid(), 2, decidedAt, KgUnit, 2.5m));
            await writer.DbContext.SaveChangesAsync();
        }

        var approvedB = Guid.NewGuid();
        await using (var writer = run.LogisticsContext(CompanyB))
        {
            writer.DbContext.CustomerReturns.Add(PeriodReturn(CompanyB, noteB.Instruction, approvedB, 2, decidedAt, KgUnit, 2m));
            await writer.DbContext.SaveChangesAsync();
        }

        var before = await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.CustomerReturns");
        await using (var reader = run.LogisticsContext(CompanyA))
        {
            var port = PeriodPort(reader);
            var answer = await port.ReadApprovedCustomerReturnsAsync(CompanyA, decidedAt, decidedAt.AddHours(1));
            Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Found, CompanyA), (answer.Outcome, answer.CompanyId));
            var line = Assert.Single(answer.Lines);
            Assert.Equal((approvedA, decidedAt, SettingsUnitIdentitiesV1.Piece, 4m), (line.CustomerReturnId, line.ApprovedAtUtc, line.UnitId, line.Quantity));
            // Exclusive end: a window ending at the approval instant does not hold it; the next window holds the later approval only.
            Assert.Empty((await port.ReadApprovedCustomerReturnsAsync(CompanyA, decidedAt.AddHours(-1), decidedAt)).Lines);
            Assert.Equal(new[] { 1.5m }, (await port.ReadApprovedCustomerReturnsAsync(CompanyA, decidedAt.AddHours(1), decidedAt.AddHours(2))).Lines
                .Select(candidate => candidate.Quantity).ToArray());
            Assert.DoesNotContain((await port.ReadApprovedCustomerReturnsAsync(CompanyA, decidedAt.AddDays(-1), decidedAt.AddDays(1))).Lines,
                candidate => candidate.CustomerReturnId == approvedB);
            Assert.Equal(LogisticsDispatchPeriodQuantityOutcomeV1.Denied,
                (await port.ReadApprovedCustomerReturnsAsync(CompanyB, decidedAt.AddDays(-1), decidedAt.AddDays(1))).Outcome);
        }

        await using (var reader = run.LogisticsContext(CompanyB))
        {
            var foreign = await PeriodPort(reader).ReadApprovedCustomerReturnsAsync(CompanyB, decidedAt.AddDays(-1), decidedAt.AddDays(1));
            Assert.Equal(new[] { approvedB }, foreign.Lines.Select(candidate => candidate.CustomerReturnId).ToArray());
        }

        Assert.Equal(before, await run.ScalarAsync<int>("SELECT COUNT(*) FROM logistics.CustomerReturns"));

        // The composed source on the real host: the approval's business day holds the return as its own fact, in its own unit.
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var day = new DateOnly(2026, 1, 15);
            var composed = await scope.ServiceProvider.GetRequiredService<IReportingDispatchDifferenceSourceV1>().ReadAsync(CompanyA, day, day);
            Assert.Equal((ReportingSourceOutcomeV1.Found, CompanyA), (composed.Outcome, composed.CompanyId));
            Assert.Equal(new[]
            {
                new ReportingDispatchDifferenceFactV1("CustomerReturn", approvedA, 1, day, SettingsUnitIdentitiesV1.Piece, "4", null),
                new ReportingDispatchDifferenceFactV1("CustomerReturn", laterA, 1, day, KgUnit, "1.5", null),
            }, composed.Facts.Where(fact => fact.Side is "CustomerReturn" or "SupplierReturn").ToArray());
        }
    }

    /// <summary>One customer return row of <paramref name="company"/> on the instruction, in the decided state the owner's checks allow.</summary>
    private static CustomerReturnRow PeriodReturn(Guid company, Guid instruction, Guid id, int status, DateTimeOffset? decidedAt, Guid unit,
        decimal quantity) => new()
    {
        CompanyId = company, CustomerReturnId = id, LoadingInstructionId = instruction, LoadingInstructionLineId = Guid.NewGuid(),
        SourceDeliveryId = Guid.NewGuid(), SourceShipmentId = Guid.NewGuid(), SourceOrderId = Guid.NewGuid(), SourceOrderLineId = Guid.NewGuid(),
        UnitId = unit, QuantityUnit = unit == KgUnit ? 1 : 2, Quantity = quantity, SourceDeliveredQuantity = 10m, Reason = "SENTETIK iade",
        RequestedBy = "SENTETIK-maker", OccurredAtUtc = T0, RequestedAtUtc = T0, Status = status, Version = status == 1 ? 1 : 2,
        DecidedBy = status == 1 ? null : "SENTETIK-checker", DecidedAtUtc = status == 1 ? null : decidedAt,
        InventoryMovementId = status == 2 ? Guid.NewGuid() : null, OriginalLabelId = status == 2 ? Guid.NewGuid() : null,
        OriginalShipmentMovementId = status == 2 ? Guid.NewGuid() : null,
    };

    private static LogisticsDispatchPeriodQuantityReadPort PeriodPort(ReadScope reader) => new(reader.DbContext, reader.Company);

    /// <summary>
    /// One subcontract delivery (fason teslim) instruction of company A through the owner's own path — created with its sources, issued,
    /// loaded, weighed and shipped as a whole — whose dispatch note is then drafted and APPROVED; returns the note.
    /// </summary>
    private static async Task<Guid> SubcontractPeriodNoteAsync(Run run, string key)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var collector = new AuditEventCollector();
        await using var db = new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
        var store = new LogisticsStore(db, company, collector, TimeProvider.System);
        var (instruction, sources) = SyntheticSubcontract();
        var id = instruction.Id;
        var line = Assert.Single(instruction.Lines);
        var shipment = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.StoreSubcontractInstructionAsync(run.Envelope($"{key}-create"), Hash($"{key}-create"), Day, () => instruction, sources);
            await tx.CommitAsync();
        }

        await store.MutateInstructionAsync(run.Envelope($"{key}-issue"), Hash($"{key}-issue"), LogisticsCommands.IssueV1, id,
            (value, now) => value.Issue(2, now), Issued);
        await store.MutateInstructionAsync(run.Envelope($"{key}-load"), Hash($"{key}-load"), LogisticsCommands.RecordLoadV1, id,
            (value, now) => value.RecordLoad(3, Guid.NewGuid(), line.Id, Kg(6), MeasurementKind.Measured, now), Loaded);
        await store.MutateInstructionAsync(run.Envelope($"{key}-weigh"), Hash($"{key}-weigh"), LogisticsCommands.RecordWeighingV1, id,
            (value, now) => value.RecordWeighing(4, Guid.NewGuid(), WeighingDirection.TareFirst, Kg(100), Kg(106), run.Actor, now), Weighed);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await store.ShipSubcontractInstructionAsync(run.Envelope($"{key}-ship"), Hash($"{key}-ship"), id, 5, new Dictionary<Guid, Guid> { [line.Id] = shipment },
                [new(shipment, line.Source.OrderId, id, "within", null, "none", null, SalesShipmentRiskGateContractV1.Version)], T0.AddMinutes(3));
            await tx.CommitAsync();
        }

        await store.MutateInstructionAsync(run.Envelope($"{key}-draft"), Hash($"{key}-draft"), LogisticsCommands.CreateDispatchNoteV1, id,
            (value, now) => value.CreateDispatchNoteDraft(6, noteId, [shipment], run.Actor, now), Drafted);
        await store.MutateInstructionAsync(run.Envelope($"{key}-approve", actor: "SENTETIK-dispatch-note-approver"), Hash($"{key}-approve"),
            LogisticsCommands.ApproveDispatchNoteV1, id,
            (value, now) => value.ApproveDispatchNote(7, noteId, "SENTETIK-dispatch-note-approver", now), Approved);
        return noteId;
    }

    /// <summary>One instruction of <paramref name="company"/> with one kg line loaded, shipped and put on a dispatch note (approved or a draft).</summary>
    private static async Task<(Guid Instruction, Guid Note, Guid Product)> PeriodNoteAsync(Run run, Guid company, string key, decimal quantity, bool approve)
    {
        var owners = Owners.For(company);
        var product = Guid.NewGuid();
        var instructionLine = Guid.NewGuid();
        var shipment = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var instruction = LoadingInstruction.Create(Guid.NewGuid(), company, owners.Party, owners.Account, T0);
        instruction.AddLine(instruction.Version, instructionLine, new SourceOrderLineRef(owners.Order, Guid.NewGuid(), 0), product, KgUnit, null,
            Kg(quantity * 2), T0);

        await using var writer = run.Store(company);
        var stored = (await writer.Store.StoreInstructionAsync(run.Envelope($"{key}-create"), Hash($"{key}-create"), Day, () => instruction)).Instruction;
        stored = (await writer.Store.MutateInstructionAsync(run.Envelope($"{key}-issue"), Hash($"{key}-issue"), LogisticsCommands.IssueV1, instruction.Id,
            (value, now) => value.Issue(stored.Instruction.Version, now), Issued))!.Instruction;
        stored = (await writer.Store.MutateInstructionAsync(run.Envelope($"{key}-load"), Hash($"{key}-load"), LogisticsCommands.RecordLoadV1, instruction.Id,
            (value, now) => value.RecordLoad(stored.Instruction.Version, Guid.NewGuid(), instructionLine, Kg(quantity), MeasurementKind.Measured, now),
            Loaded))!.Instruction;
        stored = (await writer.Store.MutateInstructionAsync(run.Envelope($"{key}-ship"), Hash($"{key}-ship"), LogisticsCommands.RecordShipmentV1,
            instruction.Id, (value, now) => value.MarkShipped(stored.Instruction.Version, shipment, instructionLine, Kg(quantity), now), Shipped))!.Instruction;
        stored = (await writer.Store.MutateInstructionAsync(run.Envelope($"{key}-draft"), Hash($"{key}-draft"), LogisticsCommands.CreateDispatchNoteV1,
            instruction.Id, (value, now) => value.CreateDispatchNoteDraft(stored.Instruction.Version, noteId, [shipment], run.Actor, now), Drafted))!.Instruction;
        if (approve)
        {
            await writer.Store.MutateInstructionAsync(run.Envelope($"{key}-approve", actor: "SENTETIK-dispatch-note-approver"), Hash($"{key}-approve"),
                LogisticsCommands.ApproveDispatchNoteV1, instruction.Id,
                (value, now) => value.ApproveDispatchNote(stored.Instruction.Version, noteId, "SENTETIK-dispatch-note-approver", now), Approved);
        }

        return (instruction.Id, noteId, product);
    }
}
