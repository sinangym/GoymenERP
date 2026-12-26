using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// The reads the cost center administration and reader share. Every query runs under the company query filter, so only the
/// server-resolved company's rows are ever seen. A snapshot whose entry has no version is malformed data; the caller decides
/// how that is answered.
/// </summary>
internal static class CostCenterReads
{
    /// <summary>Every cost center with its latest version, ordered by code (ordinal).</summary>
    public static async Task<CostCenterSnapshot[]> LoadAsync(SettingsDbContext database, CancellationToken cancellationToken)
    {
        var entries = await database.CostCenters.AsNoTracking().ToArrayAsync(cancellationToken);
        if (entries.Length == 0)
        {
            return [];
        }

        var versions = await database.CostCenterVersions.AsNoTracking().ToArrayAsync(cancellationToken);
        var byEntry = versions
            .GroupBy(version => version.EntryId)
            .ToDictionary(group => group.Key, group => group.MaxBy(version => version.Version)!);
        return entries
            .OrderBy(entry => entry.Code, StringComparer.Ordinal)
            .Select(entry => new CostCenterSnapshot(entry, byEntry.GetValueOrDefault(entry.EntryId)))
            .ToArray();
    }

    /// <summary>One cost center with its latest version, or null when the company has no such cost center.</summary>
    public static async Task<CostCenterSnapshot?> LoadOneAsync(SettingsDbContext database, Guid entryId,
        CancellationToken cancellationToken)
    {
        var entry = await database.CostCenters.AsNoTracking()
            .SingleOrDefaultAsync(row => row.EntryId == entryId, cancellationToken);
        if (entry is null)
        {
            return null;
        }

        var latest = await database.CostCenterVersions.AsNoTracking()
            .Where(version => version.EntryId == entryId)
            .OrderByDescending(version => version.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return new CostCenterSnapshot(entry, latest);
    }

    /// <summary>The lines of one department with their latest versions.</summary>
    public static async Task<CostCenterSnapshot[]> LinesOfAsync(SettingsDbContext database, Guid departmentId,
        CancellationToken cancellationToken)
    {
        var lines = await database.CostCenters.AsNoTracking()
            .Where(row => row.ParentEntryId == departmentId)
            .ToArrayAsync(cancellationToken);
        if (lines.Length == 0)
        {
            return [];
        }

        var ids = lines.Select(line => line.EntryId).ToArray();
        var versions = await database.CostCenterVersions.AsNoTracking()
            .Where(version => ids.Contains(version.EntryId))
            .ToArrayAsync(cancellationToken);
        var byEntry = versions
            .GroupBy(version => version.EntryId)
            .ToDictionary(group => group.Key, group => group.MaxBy(version => version.Version)!);
        return lines.Select(line => new CostCenterSnapshot(line, byEntry.GetValueOrDefault(line.EntryId))).ToArray();
    }

    /// <summary>Whether the company already holds the code (exact, binary comparison in the store).</summary>
    public static Task<bool> CodeExistsAsync(SettingsDbContext database, string code, CancellationToken cancellationToken) =>
        database.CostCenters.AsNoTracking().AnyAsync(row => row.Code == code, cancellationToken);
}
