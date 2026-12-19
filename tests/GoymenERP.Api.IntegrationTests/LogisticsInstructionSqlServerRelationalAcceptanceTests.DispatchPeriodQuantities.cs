using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D143 / S-22 on real SQL Server: the report centre's dispatch period read translates on SQL and answers only the context
/// company's APPROVED, unreleased dispatch-note lines whose approval time is in [from, to) — a draft is not issued, a cancelled note's
/// released lines no longer count, another company's approved note is never read — and it writes nothing. SENTETIK.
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
        var before = await run.CountsAsync(approvedA.Instruction);

        LogisticsDispatchPeriodQuantityLineV1 line;
        await using (var reader = run.LogisticsContext(CompanyA))
        {
            var port = PeriodPort(reader);
            var wide = await port.ReadAsync(CompanyA, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            Assert.Equal((LogisticsDispatchPeriodQuantityOutcomeV1.Found, CompanyA), (wide.Outcome, wide.CompanyId));
            // Only the approved note of company A: not its draft, never company B's approved note.
            line = Assert.Single(wide.Lines);
            Assert.Equal((approvedA.Note, 1, approvedA.Product, KgUnit, 3m, (decimal?)null, "IRS-000001"),
                (line.DispatchNoteId, line.LineNo, line.ProductId, line.UnitId, line.Quantity, line.QuantityKg, line.SystemNumber));
            Assert.DoesNotContain(wide.Lines, candidate => candidate.DispatchNoteId == draftA.Note || candidate.DispatchNoteId == approvedB.Note);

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

    private static LogisticsDispatchPeriodQuantityReadPort PeriodPort(ReadScope reader) => new(reader.DbContext, reader.Company);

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
