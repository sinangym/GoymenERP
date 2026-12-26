using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// YOL-D143 / S-22 (H-8 / E-31): the report centre's "Sevkiyat raporu" read — <see cref="ISalesShipmentReportReadPortV1"/>. It runs
/// the API-41 page computation (<see cref="OpenOrderPageAsync"/>, the same code path as <see cref="GetOpenOrderReportAsync"/>) page
/// after page over the whole company (no date, no customer filter) until the key scan ends, and answers API-41's own line views.
/// <list type="bullet">
/// <item>A company-scoped system read (the plan S2 shape, <see cref="EvaluateShipmentRiskGateAsync"/>): no Sales permission is
/// measured here and no actor or role is used — the report centre measures its own names before and after asking. Every store and
/// owner read is still fenced on the server-resolved company staying the same (a change is Denied).</item>
/// <item>Read-only: nothing is created, recorded or audited.</item>
/// <item>No partial answer: a group API-41 answers too large to measure (TooManyOrders) or more open lines than
/// <see cref="SalesShipmentReportRulesV1.MaximumLines"/> refuses the whole read; any owner failure or malformed answer is
/// Unavailable. Unmeasured lines stay in the answer with their reason (never zero, never complete).</item>
/// </list>
/// </summary>
public sealed partial class SalesDraftService : ISalesShipmentReportReadPortV1
{
    Task<SalesShipmentReportAnswerV1> ISalesShipmentReportReadPortV1.ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
        ReadShipmentReportAsync(companyId, cancellationToken);

    internal async Task<SalesShipmentReportAnswerV1> ReadShipmentReportAsync(Guid companyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Denied, companyId, []);
        }

        if (reports is not { } store)
        {
            return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Unavailable, companyId, []);
        }

        var scope = new Scope(companyId, string.Empty, [], IsSalesSupport: false, IsSystemRead: true);
        // AG-006: the report centre shows people data, so the asking user's record visibility applies to
        // the lines and totals (an own-records reader sees only their orders). The read itself stays the system read above.
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
        {
            return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Denied, companyId, []);
        }

        var viewer = new Scope(companyId, currentUser.UserId, [], IsSalesSupport: false);
        RecordVisibilityV1 visibility;
        try
        {
            visibility = await RecordVisibilityAsync(viewer, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // An unreadable visibility is never widened to all records: the report is unavailable (503).
            return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Unavailable, companyId, []);
        }

        var filter = new SalesOpenOrderReportFilter(null, null, null, visibility);
        var groups = new List<SalesShipmentReportGroupV1>();
        var lines = 0;
        SalesOpenOrderGroupKey? position = null;
        try
        {
            while (true)
            {
                // A fresh run per page: each page has API-41's own per-request budgets, exactly as the HTTP report's next page.
                var page = await OpenOrderPageAsync(new OpenOrderRun(scope, null, store, filter), position, SalesReportApiV1.MaximumPageSize,
                    cancellationToken);
                foreach (var result in page.Results)
                {
                    if (result.State == SalesOpenOrderGroupStateView.TooManyOrders)
                    {
                        return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.TooManyOrders, companyId, []);
                    }

                    var group = result.ReportGroup();
                    lines += group.Lines.Count + group.Unmeasured.Count;
                    if (lines > SalesShipmentReportRulesV1.MaximumLines)
                    {
                        return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.TooManyLines, companyId, []);
                    }

                    groups.Add(group);
                }

                if (page.Exhausted || page.Position is null)
                {
                    break;
                }

                // Every page moves the key scan forward (API-41: a request always takes its first group); anything else is malformed.
                if (position is not null && page.Position == position)
                {
                    return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Unavailable, companyId, []);
                }

                position = page.Position;
            }

            // The pages were read under one visibility; a changed one releases nothing.
            await RequireSameVisibilityAsync(viewer, visibility, cancellationToken);
        }
        catch (SalesDraftServiceException exception) when (exception.Status is 401 or 403)
        {
            return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Denied, companyId, []);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Unavailable, companyId, []);
        }

        // The company is checked again after the last read: an answer is only ever the asked company's.
        return companyContext.IsResolved && companyContext.CompanyId == companyId
            ? new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Found, companyId, groups)
            : new SalesShipmentReportAnswerV1(SalesShipmentReportOutcomeV1.Denied, companyId, []);
    }
}
