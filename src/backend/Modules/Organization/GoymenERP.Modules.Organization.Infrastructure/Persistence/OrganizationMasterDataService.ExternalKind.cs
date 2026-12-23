using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Domain.Locations;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Organization.Infrastructure.Persistence;

/// <summary>
/// K04-2: what an external warehouse is for (subcontractor or plain storage). Chosen by whoever may edit locations; a card nobody
/// chose for stays undecided. Each change is one version step, one audit event and one kept history row.
/// </summary>
internal sealed partial class OrganizationMasterDataService
{
    internal const string SetLocationExternalKindCommandName = "organization.location.external-kind.choose.v1";

    public async Task<CommandExecutionResult> SetLocationExternalKindAsync(
        Guid id,
        SetLocationExternalKind command,
        CommandMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateCommandMetadata(metadata);
        if (id == Guid.Empty || !OrganizationMasterDataRules.IsExternalWarehouseKind(command.Kind))
        {
            throw new ArgumentException("Dış depo ve tanımlı bir tür zorunludur.", nameof(command));
        }

        RequireExpectedVersion(command.ExpectedVersion);
        var reason = RequireReason(command.Reason);
        var kind = Enum.Parse<ExternalWarehouseKind>(command.Kind, ignoreCase: false);
        const string permission = OrganizationPermissionManifestV1.LocationsWrite;
        var scope = await authorityRevalidationService.RevalidatePermissionScopeAsync(permission, metadata.CompanyId, cancellationToken);
        var request = CreateRequest(SetLocationExternalKindCommandName, metadata,
            new SetLocationExternalKindFingerprint(id, command.Kind, command.ExpectedVersion, reason));

        var location = await OrganizationScopes.ApplyLocationScope(dbContext, dbContext.Locations, scope)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (await FindCommandExecutionAsync(request, cancellationToken) is { } existing)
        {
            return !scope.IsCompanyWide && location is null
                ? NotRecordedNotFound(metadata)
                : ResolveExistingExecution(existing, request, metadata);
        }

        if (location is null)
        {
            return await CompleteAsync(request, metadata, CommandResponses.For(CommandResult.NotFound), cancellationToken);
        }

        if (!location.IsExternal)
        {
            return await CompleteAsync(request, metadata, CommandResponses.For(CommandResult.ExternalKindNotApplicable), cancellationToken);
        }

        if (location.Version != command.ExpectedVersion)
        {
            return await CompleteAsync(request, metadata,
                CommandResponses.VersionConflict(command.ExpectedVersion, location.Version), cancellationToken);
        }

        var versionBefore = location.Version;
        var beforeJson = SerializeLocation(location, versionBefore);
        var previousKind = location.ExternalKind;
        var changed = location.ChooseExternalKind(kind);
        var versionAfter = changed ? versionBefore + 1 : versionBefore;
        if (changed)
        {
            dbContext.LocationExternalKindChanges.Add(new LocationExternalKindChange(metadata.CompanyId, location.Id, versionAfter,
                previousKind, kind, metadata.ActorId, DateTimeOffset.UtcNow, reason));
        }

        EnqueueAudit(metadata, scope, permission, "organization.location.external-kind.changed.v1", LocationEntityType, location.Id,
            changed ? "Update" : "NoChange", versionBefore, versionAfter, beforeJson, SerializeLocation(location, versionAfter), reason);

        return await CompleteMutationAsync(request, metadata, CommandResponses.For(CommandResult.Succeeded),
            async (exception, token) =>
            {
                var currentVersion = await OrganizationScopes.ApplyLocationScope(dbContext, dbContext.Locations.AsNoTracking(), scope)
                    .Where(x => x.Id == id)
                    .Select(x => (long?)x.Version)
                    .SingleOrDefaultAsync(token);
                if (currentVersion is null)
                {
                    return CommandResponses.For(CommandResult.NotFound);
                }

                return exception is DbUpdateConcurrencyException || currentVersion.Value != command.ExpectedVersion
                    ? CommandResponses.VersionConflict(command.ExpectedVersion, currentVersion.Value)
                    : null;
            },
            location.Id,
            cancellationToken);
    }

    public async Task<IReadOnlyList<LocationExternalKindChangeView>?> ReadLocationExternalKindChangesAsync(
        Guid id, CancellationToken cancellationToken)
    {
        var scope = await ReadScopeAsync(ErpPermissions.OrganizationLocationsRead, cancellationToken);
        if (!await OrganizationScopes.ApplyLocationScope(dbContext, dbContext.Locations.AsNoTracking(), scope)
                .AnyAsync(x => x.Id == id, cancellationToken))
        {
            return null;
        }

        var changes = await dbContext.LocationExternalKindChanges.AsNoTracking()
            .Where(x => x.LocationId == id)
            .OrderByDescending(x => x.LocationVersion)
            .Take(OrganizationMasterDataRules.ExternalKindChangesLimit)
            .ToListAsync(cancellationToken);
        return [.. changes.Select(x => new LocationExternalKindChangeView(x.LocationVersion, x.PreviousKind?.ToString(), x.Kind.ToString(),
            x.ChangedBy, x.ChangedAtUtc, x.Reason))];
    }

    private sealed record SetLocationExternalKindFingerprint(Guid LocationId, string Kind, long ExpectedVersion, string Reason);
}
