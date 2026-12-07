using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Identity.Infrastructure;
using GoymenERP.Modules.Organization.Infrastructure;

namespace GoymenERP.Api.Startup;

/// <summary>
/// The approved initial reference file (S5, Sinan 2026-12-02): the first companies, the System Administrator role and,
/// optionally (Sinan 2026-12-06, Issue #1189 7464560189), the approved catalogue roles. <see cref="Roles"/> is an optional
/// member of the same <c>goymenerp.initial-reference.v1</c> format: a file without it (or with <c>null</c>) behaves exactly
/// as before, so no new format version is needed and every existing v1 file stays valid.
/// </summary>
internal sealed record InitialReferenceFileV1(string Format, InitialReferenceApprovalV1 Approval,
    IReadOnlyList<InitialReferenceCompanyV1> Companies, InitialReferenceRoleV1 SystemAdministratorRole,
    IReadOnlyList<InitialReferenceRoleV1>? Roles = null);

/// <summary>Who approved the file and where the approval is recorded; printed for the operator's record, not verified.</summary>
internal sealed record InitialReferenceApprovalV1(string ApprovedBy, string ApprovedOn, string Reference);

internal sealed record InitialReferenceCompanyV1(Guid Id, string Code, string LegalName, string? Vkn, bool IsPlaceholder,
    bool InvoiceCapable);

internal sealed record InitialReferenceRoleV1(Guid Id, string Code, string Name, IReadOnlyList<string> Permissions);

/// <summary>
/// <c>setup initial-reference --file &lt;path&gt; [--apply]</c> (W1-ORG/BOOTSTRAP, CANLI_ORTAM_KURULUM_REHBERI S5; Sinan
/// 2026-12-02, Issue #1189 7349142492): loads the approved first companies and the System Administrator role definition
/// into a freshly migrated database so <c>identity bootstrap-founder</c> can run; the optional <c>roles</c> list loads the
/// approved role catalogue in the same setup (Sinan 2026-12-06, Issue #1189 7464560189). Without <c>--apply</c> it only
/// checks the file (shape, approval block, company domain rules and VKN check digit, role code against
/// <c>Identity:AdminRoleCode</c>, catalogued permissions with at least one Critical in the System Administrator, unique role
/// ids and codes, never the first-administrator selection permission and never company opening in a catalogue role) and
/// prints the plan. With <c>--apply</c> it also requires RCSI, compares the roles with the database before any write, then
/// writes through the Organization and Identity owners. The same file again changes nothing; a stored difference or any
/// other company or role refuses. It assigns no role, grants nothing and never starts the web host. Exit codes: 0
/// completed, 1 refused or failed, 2 usage.
/// </summary>
internal static class SetupCommandLine
{
    internal const string CommandGroup = "setup";
    internal const string InitialReferenceCommand = "initial-reference";
    internal const string FileFlag = "--file";
    internal const string ApplyFlag = "--apply";
    internal const string Format = "goymenerp.initial-reference.v1";
    internal const int MaximumFileBytes = 1024 * 1024;

    internal const int ExitCompleted = 0;
    internal const int ExitRefused = 1;
    internal const int ExitUsage = 2;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    internal static bool IsSetupCommand(IReadOnlyList<string> args) =>
        args.Count > 0 && string.Equals(args[0], CommandGroup, StringComparison.Ordinal);

    internal static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> args, TextWriter output,
        TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        var apply = args.Count == 5 && string.Equals(args[4], ApplyFlag, StringComparison.Ordinal);
        if (args.Count is not (4 or 5) || (args.Count == 5 && !apply)
            || !string.Equals(args[0], CommandGroup, StringComparison.Ordinal)
            || !string.Equals(args[1], InitialReferenceCommand, StringComparison.Ordinal)
            || !string.Equals(args[2], FileFlag, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[3]))
        {
            await error.WriteLineAsync(SetupCommandTexts.Usage);
            return ExitUsage;
        }

        InitialReferenceFileV1 file;
        string sha256;
        try
        {
            var info = new FileInfo(args[3]);
            if (!info.Exists || info.Length is 0 or > MaximumFileBytes)
            {
                await error.WriteLineAsync(SetupCommandTexts.FileUnreadable);
                return ExitRefused;
            }

            var bytes = await File.ReadAllBytesAsync(info.FullName, cancellationToken);
            sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            file = Parse(bytes);
        }
        catch (Exception failure) when (failure is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync(SetupCommandTexts.FileInvalid(failure is InvalidDataException ? failure.Message : ""));
            return ExitRefused;
        }

        var companies = file.Companies.Select(company => new OrganizationInitialCompanyV1(company.Id, company.Code, company.LegalName,
            company.Vkn, company.IsPlaceholder, company.InvoiceCapable)).ToArray();
        var role = ToIdentity(file.SystemAdministratorRole);
        var roles = (file.Roles ?? []).Select(ToIdentity).ToArray();
        try
        {
            OrganizationInitialReferenceV1.ValidateCompanies(companies);
            IdentityInitialReferenceV1.ValidateInitialRoles(services, role, roles);
        }
        catch (Exception failure) when (failure is OrganizationInitialReferenceException or IdentityInitialReferenceException)
        {
            await error.WriteLineAsync(SetupCommandTexts.Refused(failure.Message));
            return ExitRefused;
        }

        await output.WriteLineAsync(SetupCommandTexts.Plan(sha256, file.Approval, companies.Length, role.Code, role.Permissions.Count));
        if (roles.Length > 0) await output.WriteLineAsync(SetupCommandTexts.CatalogueRoles(roles.Length));
        if (!apply)
        {
            await output.WriteLineAsync(SetupCommandTexts.DryRun);
            return ExitCompleted;
        }

        try
        {
            await services.GetRequiredService<IIdentityAuthorizationDatabaseReadiness>()
                .EnsureReadyAsync(cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            await error.WriteLineAsync(DatabaseCommandTexts.RcsiOff);
            return ExitRefused;
        }

        try
        {
            // A role refusal must leave the database untouched: compare the roles before the companies are written. The
            // load repeats the comparison under its own Serializable transaction.
            await services.CheckInitialRolesAsync(role, roles, cancellationToken);
            foreach (var (companyId, outcome) in await services.LoadInitialCompaniesAsync(companies, cancellationToken))
                await output.WriteLineAsync(SetupCommandTexts.Company(companies.Single(company => company.Id == companyId).Code,
                    outcome == OrganizationInitialCompanyOutcomeV1.Created));
            foreach (var result in await services.LoadInitialRolesAsync(role, roles, cancellationToken))
                await output.WriteLineAsync(SetupCommandTexts.Role(result.Code, result.Outcome == IdentityInitialRoleOutcomeV1.Created));
        }
        catch (Exception failure) when (failure is OrganizationInitialReferenceException or IdentityInitialReferenceException)
        {
            await error.WriteLineAsync(SetupCommandTexts.Refused(failure.Message));
            return ExitRefused;
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            await error.WriteLineAsync(SetupCommandTexts.Failed);
            return ExitRefused;
        }

        await output.WriteLineAsync(SetupCommandTexts.Completed);
        return ExitCompleted;
    }

    internal static InitialReferenceFileV1 Parse(byte[] bytes)
    {
        var file = JsonSerializer.Deserialize<InitialReferenceFileV1>(bytes, Json)
            ?? throw new InvalidDataException("Dosya boş.");
        if (!string.Equals(file.Format, Format, StringComparison.Ordinal))
            throw new InvalidDataException($"format alanı \"{Format}\" olmalıdır.");
        if (string.IsNullOrWhiteSpace(file.Approval.ApprovedBy) || string.IsNullOrWhiteSpace(file.Approval.ApprovedOn)
            || string.IsNullOrWhiteSpace(file.Approval.Reference))
            throw new InvalidDataException("approval alanında onaylayan, tarih ve kayıt yeri gerekir.");
        if (file.Companies.Count == 0 || file.SystemAdministratorRole.Permissions.Count == 0)
            throw new InvalidDataException("En az bir şirket ve izinli bir rol gerekir.");
        if (file.Roles is { Count: 0 })
            throw new InvalidDataException("roles alanı verildiyse en az bir rol içermelidir; rol yüklenmeyecekse alanı çıkarın.");
        if (file.Roles is not null && file.Roles.Any(role => role is null || role.Permissions is null || role.Permissions.Count == 0))
            throw new InvalidDataException("roles listesindeki her rolün izin listesi dolu olmalıdır.");
        return file;
    }

    private static IdentityInitialRoleV1 ToIdentity(InitialReferenceRoleV1 role) =>
        new(role.Id, role.Code, role.Name, role.Permissions);
}

/// <summary>Operator-facing Turkish texts of <see cref="SetupCommandLine"/>.</summary>
internal static class SetupCommandTexts
{
    internal const string Usage =
        "Kullanım: dotnet GoymenERP.Api.dll setup initial-reference --file <onaylı-dosya.json> [--apply] (önce --apply olmadan denetleyin).";
    internal const string FileUnreadable = "Dosya okunamadı ya da boyutu geçersiz; hiçbir şey yazılmadı.";
    internal const string DryRun = "Denetim tamam; --apply verilmediği için hiçbir şey yazılmadı.";
    internal const string Failed = "Yükleme başarısız; açık işlem geri alındı. Ayrıntı uygulama logundadır. Aynı dosyayla yeniden çalıştırılabilir.";
    internal const string Completed =
        "Tamamlandı. Hiçbir rol atanmadı; sıradaki adım: dotnet GoymenERP.Api.dll identity bootstrap-founder.";

    internal static string FileInvalid(string detail) => $"Dosya biçimi geçersiz{(detail.Length == 0 ? "" : ": " + detail)}; hiçbir şey yazılmadı.";
    internal static string Refused(string reason) => $"Reddedildi: {reason}";
    internal static string Plan(string sha256, InitialReferenceApprovalV1 approval, int companies, string role, int permissions) =>
        $"Dosya SHA-256: {sha256}\nOnay: {approval.ApprovedBy} · {approval.ApprovedOn} · {approval.Reference}\n"
        + $"Plan: {companies} şirket, {role} rolü ({permissions} izin).";
    internal static string Company(string code, bool created) => $"Şirket {code}: {(created ? "yüklendi" : "zaten aynı; değişmedi")}.";
    internal static string CatalogueRoles(int roles) => $"Ek olarak {roles} katalog rolü (roles listesi).";
    internal static string Role(string code, bool created) => $"Rol {code}: {(created ? "yüklendi" : "zaten aynı; değişmedi")}.";
}
