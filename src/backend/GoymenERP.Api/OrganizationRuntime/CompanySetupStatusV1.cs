using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.OrganizationRuntime;

public sealed record CompanySetupStatusItemV1(Guid CompanyId, string Code, string LegalName, string LifecycleState,
    string Version, int CalendarYear, string HolidayCalendar);
public sealed record CompanySetupHostStatusV1(bool? ProductRuntimeEnabled, bool? OutboxDispatcherEnabled, bool? AccountingAdmissionEnabled);
public sealed record CompanySetupStatusV1(int PageIndex, bool HasMore, CompanySetupHostStatusV1 Host,
    IReadOnlyList<CompanySetupStatusItemV1> Items);

/// <summary>Read-only setup observations. Host switches are not company readiness, successful delivery or posting proof.</summary>
public sealed class CompanySetupStatusReaderV1(IOrganizationCompanyOpeningV1 companies,
    ICompanySetupGroupAuthorityV1 authority, ICurrentUser user, ICompanyContext company,
    IServiceProvider services, TimeProvider clock)
{
    public async Task<CompanySetupStatusV1> ReadAsync(int pageIndex, CancellationToken token = default)
    {
        var scope = await Scope(token);
        var companyId = company.IsResolved ? company.CompanyId : (Guid?)null;
        var original = await companies.ReadStatusCompaniesAsync(pageIndex, token);
        var year = clock.GetUtcNow().Year; // Observation year only; no operational business date is inferred.
        var rows = new List<CompanySetupStatusItemV1>();
        foreach (var row in original.Items)
        {
            var calendar = "ContextUnavailable";
            if (companyId == row.CompanyId)
            {
                calendar = "Unavailable";
                if (services.GetService<ISettingsWorkHolidayCalendarProviderV1>() is { } provider)
                {
                    try
                    {
                        var read = await provider.GetWorkHolidayCalendarsAsync(row.CompanyId, year, year, token);
                        if (read.CompanyId == row.CompanyId && read.DefinedYears.Count <= 1
                            && read.DefinedYears.All(value => value.Year == year && value.Version > 0))
                            calendar = read.DefinedYears.Count == 1 ? "Defined" : "Undefined";
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception) { /* No cross-company context impersonation or fallback to raw Settings tables. */ }
                }
            }
            rows.Add(new(row.CompanyId, row.Code, row.LegalName, row.LifecycleState,
                row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), year, calendar));
        }
        var host = new CompanySetupHostStatusV1(services.GetService<ProductRuntimeOptions>()?.IsEnabled,
            services.GetService<IOptionsMonitor<WorkOutboxDispatcherOptions>>()?.CurrentValue.Enabled,
            services.GetService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>()?.CurrentValue.InboxAdmissionEnabled);
        var current = await companies.ReadStatusCompaniesAsync(pageIndex, token);
        var after = await Scope(token);
        if (scope != after || companyId != (company.IsResolved ? company.CompanyId : (Guid?)null))
            throw new UnauthorizedAccessException();
        if (current.PageIndex != original.PageIndex || current.HasMore != original.HasMore
            || !current.Items.SequenceEqual(original.Items)) throw new InvalidOperationException("Setup source changed during observation.");
        return new(original.PageIndex, original.HasMore, host, rows);
    }

    private async Task<CompanySetupGroupAuthoritySnapshotV1> Scope(CancellationToken token)
    {
        var actor = user.UserId;
        if (!user.IsAuthenticated || !Guid.TryParse(actor, out var id)) throw new UnauthorizedAccessException();
        var scope = await authority.ReadAsync(CompanySetupGroupOperationV1.AssignFirstAdmin, token);
        if (!scope.IsGranted || scope.Operation != CompanySetupGroupOperationV1.AssignFirstAdmin
            || scope.ActorUserId != id || string.IsNullOrWhiteSpace(scope.Revision) || user.UserId != actor || !user.IsAuthenticated)
            throw new UnauthorizedAccessException();
        return scope;
    }
}
