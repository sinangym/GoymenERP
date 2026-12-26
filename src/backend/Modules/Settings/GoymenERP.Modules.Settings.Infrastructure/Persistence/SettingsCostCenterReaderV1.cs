using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// The host's <see cref="ISettingsCostCenterReaderV1"/> (İP-15 / FNS-D145). The only source is the company's stored cost
/// centers and their latest versions; nothing is seeded or defaulted. It applies no Settings permission. Order: cancelled →
/// <see cref="OperationCanceledException"/>; no access, or a company other than the server-resolved one →
/// <c>settings_access_denied</c>; an unreadable store or malformed stored data → <c>Unavailable</c> (fail closed). A line is
/// <c>Found</c> only while its department is active too.
/// </summary>
public sealed class SettingsCostCenterReaderV1 : ISettingsCostCenterReaderV1
{
    private readonly SettingsDbContext _database;
    private readonly ICompanyContext _companyContext;
    private readonly ICurrentUser _currentUser;

    public SettingsCostCenterReaderV1(SettingsDbContext database, ICompanyContext companyContext, ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(companyContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        _database = database;
        _companyContext = companyContext;
        _currentUser = currentUser;
    }

    public async Task<SettingsCostCenterLookupV1> GetAsync(Guid companyId, Guid costCenterId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId)
            || !_companyContext.IsResolved || _companyContext.CompanyId == Guid.Empty
            || companyId != _companyContext.CompanyId
            || !_currentUser.CanAccessCompany(_companyContext.CompanyId))
        {
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.AccessDenied);
        }

        if (costCenterId == Guid.Empty)
        {
            return new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.NotFound, null);
        }

        CostCenterSnapshot? snapshot;
        CostCenterSnapshot? parent = null;
        try
        {
            snapshot = await CostCenterReads.LoadOneAsync(_database, costCenterId, cancellationToken);
            if (snapshot?.Entry.ParentEntryId is { } parentId)
            {
                parent = await CostCenterReads.LoadOneAsync(_database, parentId, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        {
            return new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.Unavailable, null);
        }

        if (snapshot is null)
        {
            return new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.NotFound, null);
        }

        if (ToCostCenter(snapshot, companyId) is not { } costCenter || costCenter.Id != costCenterId)
        {
            return new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.Unavailable, null);
        }

        var parentActive = true;
        if (costCenter.ParentId is not null)
        {
            if (parent is null || ToCostCenter(parent, companyId) is not { Level: SettingsCostCenterLevelV1.Department } department)
            {
                return new SettingsCostCenterLookupV1(SettingsCostCenterLookupOutcomeV1.Unavailable, null);
            }

            parentActive = department.Active;
            costCenter = costCenter with { DepartmentKind = department.DepartmentKind };
        }

        return new SettingsCostCenterLookupV1(
            costCenter.Active && parentActive
                ? SettingsCostCenterLookupOutcomeV1.Found
                : SettingsCostCenterLookupOutcomeV1.Inactive,
            costCenter);
    }

    public async Task<IReadOnlyList<SettingsCostCenterV1>?> ListActiveLinesAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId)
            || !_companyContext.IsResolved || _companyContext.CompanyId == Guid.Empty
            || companyId != _companyContext.CompanyId
            || !_currentUser.CanAccessCompany(_companyContext.CompanyId))
        {
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.AccessDenied);
        }

        IReadOnlyList<CostCenterSnapshot> snapshots;
        try
        {
            snapshots = await CostCenterReads.LoadAsync(_database, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        {
            return null;
        }

        var all = new List<SettingsCostCenterV1>(snapshots.Count);
        foreach (var snapshot in snapshots)
        {
            if (ToCostCenter(snapshot, companyId) is not { } costCenter) return null;
            all.Add(costCenter);
        }

        var departments = all.Where(x => x.Level == SettingsCostCenterLevelV1.Department).ToDictionary(x => x.Id);
        var lines = new List<SettingsCostCenterV1>();
        foreach (var line in all.Where(x => x.Level == SettingsCostCenterLevelV1.Line))
        {
            if (line.ParentId is not { } parentId || !departments.TryGetValue(parentId, out var department)) return null;
            if (line.Active && department.Active) lines.Add(line with { DepartmentKind = department.DepartmentKind });
        }

        return lines
            .OrderBy(line => departments[line.ParentId!.Value].Code, StringComparer.Ordinal)
            .ThenBy(line => line.Code, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<IReadOnlyList<SettingsCostCenterV1>?> ListDepartmentsAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(_currentUser.UserId)
            || !_companyContext.IsResolved || _companyContext.CompanyId == Guid.Empty
            || companyId != _companyContext.CompanyId
            || !_currentUser.CanAccessCompany(_companyContext.CompanyId))
        {
            throw new SettingsPrerequisiteException(SettingsCostCenterProblemCodesV1.AccessDenied);
        }

        IReadOnlyList<CostCenterSnapshot> snapshots;
        try
        {
            snapshots = await CostCenterReads.LoadAsync(_database, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not SettingsPrerequisiteException)
        {
            return null;
        }

        var departments = new List<SettingsCostCenterV1>(snapshots.Count);
        foreach (var snapshot in snapshots)
        {
            if (ToCostCenter(snapshot, companyId) is not { } costCenter) return null;
            if (costCenter.Level == SettingsCostCenterLevelV1.Department) departments.Add(costCenter);
        }

        return departments.OrderBy(x => x.Code, StringComparer.Ordinal).ToArray();
    }

    /// <summary>The published shape of a stored cost center, or null when the stored data is malformed.</summary>
    private static SettingsCostCenterV1? ToCostCenter(CostCenterSnapshot snapshot, Guid companyId)
    {
        var entry = snapshot.Entry;
        if (snapshot.Latest is not { } latest
            || entry.CompanyId != companyId || latest.CompanyId != companyId
            || entry.EntryId == Guid.Empty || latest.EntryId != entry.EntryId
            || SettingsCostCenterLevelsV1.FromCode(entry.Level) is not { } level
            || (level == SettingsCostCenterLevelV1.Department) != (entry.ParentEntryId is null)
            || (level == SettingsCostCenterLevelV1.Department) != (entry.DepartmentKind is not null)
            || (entry.DepartmentKind is not null && SettingsCostCenterDepartmentKindsV1.FromCode(entry.DepartmentKind) is null)
            || !ReferenceListRulesV1.IsCode(entry.Code)
            || latest.Version <= 0
            || !ReferenceListRulesV1.IsStoredName(latest.Name))
        {
            return null;
        }

        // A line's kind is filled from its department by the caller; until then it carries a placeholder it never answers with.
        return new SettingsCostCenterV1(entry.EntryId, level, entry.ParentEntryId, entry.Code, latest.Name, latest.Active,
            latest.Version, SettingsCostCenterDepartmentKindsV1.FromCode(entry.DepartmentKind) ?? default);
    }
}
