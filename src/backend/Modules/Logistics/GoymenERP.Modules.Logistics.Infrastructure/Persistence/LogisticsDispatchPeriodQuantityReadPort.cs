using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

/// <summary>
/// YOL-D143 / S-22: the issued sales dispatch-note lines of an instant window over Logistics' OWN company-filtered tables (the
/// instruction header, the note header and its lines; every set carries the company query filter, the statement names the company
/// again and the joins keep it). Only APPROVED notes' unreleased lines of a SALE instruction count: a draft is not issued, a
/// cancelled note's lines are released and a subcontract delivery (fason teslim, LOJ-D1) returns the counterparty's own goods, so it
/// is not a sale. The window is the approval time. Untracked; nothing is created, audited or versioned; no other module's table is read. A stored line that
/// breaks the owner's own shape (an approved note without its number, a non-positive quantity or kilograms) fails the whole answer
/// closed; more than <see cref="LogisticsDispatchPeriodQuantityRulesV1.MaximumLines"/> lines is refused, never cut.
/// </summary>
internal sealed class LogisticsDispatchPeriodQuantityReadPort(LogisticsDbContext dbContext, ICompanyContext companyContext)
    : ILogisticsDispatchPeriodQuantityReadPortV1
{
    public async Task<LogisticsDispatchPeriodQuantityAnswerV1> ReadAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
        DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return new LogisticsDispatchPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.Denied, companyId, []);
        }

        if (toExclusiveUtc <= fromInclusiveUtc || toExclusiveUtc - fromInclusiveUtc > LogisticsDispatchPeriodQuantityRulesV1.MaximumWindow)
        {
            throw new ArgumentOutOfRangeException(nameof(toExclusiveUtc));
        }

        const int approved = (int)DispatchNoteStatus.Approved;
        const int sale = (int)LoadingInstructionShipmentKind.Sale;
        var rows = await (from note in dbContext.DispatchNotes.AsNoTracking()
                          join instruction in dbContext.Instructions.AsNoTracking()
                              on new { note.CompanyId, Id = note.InstructionId } equals new { instruction.CompanyId, instruction.Id }
                          join line in dbContext.DispatchNoteLines.AsNoTracking()
                              on new { note.CompanyId, note.InstructionId, note.DispatchNoteId }
                              equals new { line.CompanyId, line.InstructionId, line.DispatchNoteId }
                          where note.CompanyId == companyId && note.Status == approved && !line.Released && instruction.ShipmentKind == sale
                              && note.ApprovedAtUtc >= fromInclusiveUtc && note.ApprovedAtUtc < toExclusiveUtc
                          orderby note.ApprovedAtUtc, note.DispatchNoteId, line.LineNo
                          select new
                          {
                              note.DispatchNoteId,
                              note.SeriesCode,
                              note.SequenceNo,
                              note.ApprovedAtUtc,
                              line.LineNo,
                              line.ProductId,
                              line.UnitId,
                              line.Quantity,
                              line.QuantityKg,
                          })
            .Take(LogisticsDispatchPeriodQuantityRulesV1.MaximumLines + 1)
            .ToListAsync(cancellationToken);
        if (rows.Count > LogisticsDispatchPeriodQuantityRulesV1.MaximumLines)
        {
            return new LogisticsDispatchPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines, companyId, []);
        }

        var lines = new List<LogisticsDispatchPeriodQuantityLineV1>(rows.Count);
        foreach (var row in rows)
        {
            if (row.SeriesCode is not { } series || row.SequenceNo is not { } sequence || row.ApprovedAtUtc is not { } approvedAt
                || row.Quantity <= 0m || row.QuantityKg is <= 0m || row.UnitId == Guid.Empty || row.ProductId == Guid.Empty)
            {
                // The owner's own record breaks its shape: fail-closed, never a partial period.
                return new LogisticsDispatchPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.Unavailable, companyId, []);
            }

            lines.Add(new LogisticsDispatchPeriodQuantityLineV1(row.DispatchNoteId, DispatchNoteNumber.Of(series, sequence).Text, approvedAt,
                row.LineNo, row.ProductId, row.UnitId, row.Quantity, row.QuantityKg));
        }

        return new LogisticsDispatchPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.Found, companyId, lines);
    }

    /// <summary>
    /// YOL-D143 (#1189 7874171352): the APPROVED customer returns of the window over Logistics' own company-filtered return table (the
    /// statement names the company again; the join to its loading instruction keeps the company), by their approval (decision) time.
    /// A pending or rejected request is not read; a return of a contract-processing (fason) delivery is not a sales return and is not
    /// read. An approved return without its decision time, a unit or a positive quantity breaks the owner's own shape and fails the
    /// whole answer closed; more than <see cref="LogisticsDispatchPeriodQuantityRulesV1.MaximumLines"/> returns is refused, never cut.
    /// </summary>
    public async Task<LogisticsCustomerReturnPeriodQuantityAnswerV1> ReadApprovedCustomerReturnsAsync(Guid companyId,
        DateTimeOffset fromInclusiveUtc, DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return new LogisticsCustomerReturnPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.Denied, companyId, []);
        }

        if (toExclusiveUtc <= fromInclusiveUtc || toExclusiveUtc - fromInclusiveUtc > LogisticsDispatchPeriodQuantityRulesV1.MaximumWindow)
        {
            throw new ArgumentOutOfRangeException(nameof(toExclusiveUtc));
        }

        const int approved = (int)CustomerReturnStatus.Approved;
        // Only a return of a SALE delivery: the return request does not refuse a contract-processing (fason) delivery, and a fason
        // delivery is not a sale, so its return never reduces net sales (the dispatch side counts sales notes only as well).
        const int sale = (int)LoadingInstructionShipmentKind.Sale;
        var rows = await (from row in dbContext.CustomerReturns.AsNoTracking()
                          join instruction in dbContext.Instructions.AsNoTracking()
                              on new { row.CompanyId, Id = row.LoadingInstructionId } equals new { instruction.CompanyId, instruction.Id }
                          where row.CompanyId == companyId && row.Status == approved && instruction.ShipmentKind == sale
                              && row.DecidedAtUtc >= fromInclusiveUtc && row.DecidedAtUtc < toExclusiveUtc
                          orderby row.DecidedAtUtc, row.CustomerReturnId
                          select new { row.CustomerReturnId, row.DecidedAtUtc, row.SourceOrderId, row.SourceOrderLineId, row.UnitId, row.Quantity })
            .Take(LogisticsDispatchPeriodQuantityRulesV1.MaximumLines + 1)
            .ToListAsync(cancellationToken);
        if (rows.Count > LogisticsDispatchPeriodQuantityRulesV1.MaximumLines)
        {
            return new LogisticsCustomerReturnPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines, companyId, []);
        }

        var lines = new List<LogisticsCustomerReturnPeriodQuantityLineV1>(rows.Count);
        foreach (var row in rows)
        {
            if (row.DecidedAtUtc is not { } approvedAt || row.Quantity <= 0m || row.UnitId == Guid.Empty || row.CustomerReturnId == Guid.Empty
                || row.SourceOrderId == Guid.Empty || row.SourceOrderLineId == Guid.Empty)
            {
                // The owner's own record breaks its shape: fail-closed, never a partial period.
                return new LogisticsCustomerReturnPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.Unavailable, companyId, []);
            }

            lines.Add(new LogisticsCustomerReturnPeriodQuantityLineV1(row.CustomerReturnId, approvedAt, row.SourceOrderId, row.SourceOrderLineId,
                row.UnitId, row.Quantity));
        }

        return new LogisticsCustomerReturnPeriodQuantityAnswerV1(LogisticsDispatchPeriodQuantityOutcomeV1.Found, companyId, lines);
    }
}
