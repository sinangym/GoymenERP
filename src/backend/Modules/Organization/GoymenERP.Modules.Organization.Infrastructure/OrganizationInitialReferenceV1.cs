using System.Data;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Domain.Companies;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Organization.Infrastructure;

/// <summary>One company of the approved initial reference file (CANLI_ORTAM_KURULUM_REHBERI S5, Sinan 2026-12-02).</summary>
public sealed record OrganizationInitialCompanyV1(Guid Id, string Code, string LegalName, string? Vkn, bool IsPlaceholder,
    bool InvoiceCapable);

/// <summary>What the load found for one company.</summary>
public enum OrganizationInitialCompanyOutcomeV1
{
    Created,
    AlreadyPresent,
}

/// <summary>A refusal of the initial company load; nothing was written.</summary>
public sealed class OrganizationInitialReferenceException(string message) : InvalidOperationException(message);

/// <summary>
/// S5 (Sinan 2026-12-02, Issue #1189 7349142492): loads the approved first companies into a fresh database through the
/// Organization owner, in one Serializable transaction, so the existing founder bootstrap can run. Re-running the same
/// file changes nothing; any difference from a stored company, a code or VKN held by another company, or a company the
/// file does not name refuses the whole load. The companies are active like the development seed; later companies use
/// the audited company opening (KIM-D56). No site, location, role, user or grant is written.
/// </summary>
public static class OrganizationInitialReferenceV1
{
    public static async Task<IReadOnlyList<(Guid CompanyId, OrganizationInitialCompanyOutcomeV1 Outcome)>> LoadInitialCompaniesAsync(
        this IServiceProvider services, IReadOnlyList<OrganizationInitialCompanyV1> companies, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var proposed = ValidateCompanies(companies);

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        var bootstrapWrite = scope.ServiceProvider.GetRequiredService<OrganizationBootstrapWriteScope>();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var stored = await database.Companies.AsNoTracking().ToListAsync(cancellationToken);
        var named = proposed.Select(company => company.Id).ToHashSet();
        if (stored.Any(company => !named.Contains(company.Id)))
            throw new OrganizationInitialReferenceException("Veritabanında dosyanın adlandırmadığı bir şirket var; ilk kurulum yüklemesi yalnız boş kuruluma yapılır.");

        var outcomes = new List<(Guid, OrganizationInitialCompanyOutcomeV1)>(proposed.Count);
        foreach (var company in proposed)
        {
            var existing = stored.SingleOrDefault(row => row.Id == company.Id);
            if (existing is not null)
            {
                if (!Same(existing, company))
                    throw new OrganizationInitialReferenceException($"{company.Code}: kayıtlı şirket dosyadan farklı; hiçbir şey yazılmadı.");
                outcomes.Add((company.Id, OrganizationInitialCompanyOutcomeV1.AlreadyPresent));
                continue;
            }

            if (stored.Any(row => string.Equals(row.Code, company.Code, StringComparison.OrdinalIgnoreCase)
                    || company.Vkn is not null && string.Equals(row.Vkn, company.Vkn, StringComparison.Ordinal)))
                throw new OrganizationInitialReferenceException($"{company.Code}: kod veya VKN başka bir şirkette kayıtlı; hiçbir şey yazılmadı.");
            database.Companies.Add(company);
            outcomes.Add((company.Id, OrganizationInitialCompanyOutcomeV1.Created));
        }

        if (outcomes.Any(outcome => outcome.Item2 == OrganizationInitialCompanyOutcomeV1.Created))
        {
            using var write = bootstrapWrite.BeginBootstrapWrite();
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return outcomes;
    }

    /// <summary>The domain and file checks alone, without a database (the command's dry run uses them too).</summary>
    public static IReadOnlyList<Company> ValidateCompanies(IReadOnlyList<OrganizationInitialCompanyV1> companies)
    {
        ArgumentNullException.ThrowIfNull(companies);
        var proposed = companies.Select(Validate).ToArray();
        if (proposed.Length == 0) throw new OrganizationInitialReferenceException("En az bir şirket gerekir.");
        if (proposed.Select(company => company.Id).Distinct().Count() != proposed.Length
            || proposed.Select(company => company.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != proposed.Length
            || proposed.Where(company => company.Vkn is not null).Select(company => company.Vkn).Distinct(StringComparer.Ordinal).Count()
                != proposed.Count(company => company.Vkn is not null))
            throw new OrganizationInitialReferenceException("Dosyada şirket kimliği, kodu veya VKN'si tekrar ediyor.");
        return proposed;
    }

    private static Company Validate(OrganizationInitialCompanyV1 company)
    {
        ArgumentNullException.ThrowIfNull(company);
        Company result;
        try
        {
            result = new Company(company.Id, company.Code, company.LegalName, company.Vkn, company.IsPlaceholder, company.InvoiceCapable);
        }
        catch (ArgumentException failure)
        {
            throw new OrganizationInitialReferenceException($"{company.Code}: {failure.Message}");
        }

        if (result.Vkn is not null && !OrganizationCompanyTaxIdRules.HasValidCheckDigit(result.Vkn))
            throw new OrganizationInitialReferenceException($"{result.Code}: VKN kontrol hanesi geçersiz.");
        return result;
    }

    private static bool Same(Company stored, Company proposed) =>
        string.Equals(stored.Code, proposed.Code, StringComparison.Ordinal)
        && string.Equals(stored.LegalName, proposed.LegalName, StringComparison.Ordinal)
        && string.Equals(stored.Vkn, proposed.Vkn, StringComparison.Ordinal)
        && stored.IsPlaceholder == proposed.IsPlaceholder && stored.InvoiceCapable == proposed.InvoiceCapable
        && stored.IsActive && stored.LifecycleState == proposed.LifecycleState;
}
