using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// P2-c planning: the file's lines become tax number groups (KIM-D61), and each group is planned against the cards as they
/// stand. The same planner re-checks stored lines before an approval and before each group is applied.
/// </summary>
internal sealed partial class CounterpartyOpeningBatchService
{
    private const int FileNameMaximumLength = 260;
    private const int SourceSystemMaximumLength = 32;
    private const int SourceIdMaximumLength = 128;
    private const int IntegrationCodeMaximumLength = 128;
    private const int PhoneMaximumLength = 32;
    private const int EmailMaximumLength = 254;
    private const int AddressLineMaximumLength = 250;
    private const int AddressPlaceMaximumLength = 100;
    private const int PostalCodeMaximumLength = 20;
    private const int LookupChunkSize = 1000;
    private const string DeliveryPurpose = "delivery";
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly IReadOnlyDictionary<string, PartyRole> RoleNamesByText = new Dictionary<string, PartyRole>(
        StringComparer.Ordinal)
    {
        ["Customer"] = PartyRole.Customer, ["Supplier"] = PartyRole.Supplier, ["Tolling"] = PartyRole.Tolling,
        ["Service"] = PartyRole.Service,
    };

    private async Task<Analysis> AnalyzeAsync(Scope scope, string fileName, byte[] content, string? submissionKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var name = TrimmedName(fileName);
        if (name.Length is 0 or > FileNameMaximumLength || name.Any(char.IsControl))
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.FileInvalid);
        if (content.Length is 0) throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.Empty);
        if (content.Length > CounterpartyOpeningBatchFormatV1.MaximumFileBytes)
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.TooLarge);
        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var batchId = Derive(scope.CompanyId, "batch", submissionKey is null ? sha : $"{sha}\n{submissionKey}");
        var rows = ParseCsv(content);
        if (rows.Count == 0 || !rows[0].SequenceEqual(CounterpartyOpeningBatchFormatV1.Columns, StringComparer.Ordinal))
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.HeaderInvalid);
        if (rows.Count == 1) throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.Empty);
        if (rows.Count - 1 > CounterpartyOpeningBatchFormatV1.MaximumLines)
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.TooLarge);

        var issues = new List<Finding>();
        var parsed = new List<FileLine>();
        for (var index = 1; index < rows.Count; index++)
        {
            var lineNumber = index + 1;
            var cells = rows[index];
            if (cells.Count != CounterpartyOpeningBatchFormatV1.Columns.Count)
            {
                issues.Add(new(lineNumber, "*", CounterpartyOpeningBatchCodesV1.FileInvalid));
                continue;
            }

            if (ParseLine(lineNumber, cells, issues) is { } line) parsed.Add(line);
        }

        // DEC-MIG-001: one source record per file; the later lines are refused.
        var refused = issues.Select(issue => issue.LineNumber).ToHashSet();
        foreach (var duplicate in parsed.GroupBy(line => (line.SourceSystem, line.SourceId))
                     .Where(group => group.Count() > 1).SelectMany(group => group.Skip(1)))
        {
            issues.Add(new(duplicate.LineNumber, "sourceId", CounterpartyOpeningBatchCodesV1.Duplicate));
            refused.Add(duplicate.LineNumber);
        }

        // KIM-D61: lines sharing a tax number are one group (its first line names it); a line without one is its own group.
        var grouped = parsed.Where(line => !refused.Contains(line.LineNumber))
            .GroupBy(line => line.TaxIdentityNumber ?? $"#{line.LineNumber}", StringComparer.Ordinal)
            .SelectMany(group =>
            {
                var number = group.Min(line => line.LineNumber);
                return group.Select(line => line with { GroupNumber = number });
            })
            .OrderBy(line => line.LineNumber).ToArray();
        var plan = await PlanAsync(scope, batchId, grouped, withWarnings: true, cancellationToken);
        issues.AddRange(plan.Issues);
        // A group with any issue is not planned, so every planned line is free of issues.
        var planned = grouped.Where(line => plan.Lines.ContainsKey(line.LineNumber)).ToArray();
        var lines = planned.Select(line =>
        {
            var linePlan = plan.Lines[line.LineNumber];
            return new CounterpartyOpeningBatchLineRow
            {
                CompanyId = scope.CompanyId, BatchId = batchId, LineNumber = line.LineNumber, SourceSystem = line.SourceSystem,
                SourceId = line.SourceId, IntegrationCode = line.IntegrationCode, PartyKind = (int)line.Kind,
                LegalName = line.LegalName, TradeName = line.TradeName, TaxIdentityNumber = line.TaxIdentityNumber,
                TaxOffice = line.TaxOffice, ForeignTaxCountryCode = line.ForeignTaxCountryCode,
                ForeignTaxNumber = line.ForeignTaxNumber, Roles = line.Roles, AddressPurpose = line.AddressPurpose,
                AddressLine1 = line.AddressLine1, AddressLine2 = line.AddressLine2, District = line.District, City = line.City,
                PostalCode = line.PostalCode, CountryCode = line.CountryCode, Phone = line.Phone, Email = line.Email,
                GroupNumber = line.GroupNumber, Action = linePlan.Action, PartyId = linePlan.PartyId,
                AccountId = linePlan.AccountId,
                Warnings = linePlan.Warnings.Count == 0 ? null : string.Join(',', linePlan.Warnings.Distinct()),
            };
        }).ToArray();
        var groups = lines.GroupBy(line => line.GroupNumber).Select(group => group.First().Action).ToArray();
        var ordered = issues.Distinct().OrderBy(issue => issue.LineNumber).ThenBy(issue => issue.Field, StringComparer.Ordinal)
            .ThenBy(issue => issue.Code, StringComparer.Ordinal)
            .Select(issue => new CounterpartyOpeningBatchIssueV1(issue.LineNumber, issue.Field, issue.Code)).ToArray();
        var warnings = plan.Warnings.Distinct().OrderBy(warning => warning.LineNumber)
            .ThenBy(warning => warning.Field, StringComparer.Ordinal).ThenBy(warning => warning.Code, StringComparer.Ordinal)
            .Select(warning => new CounterpartyOpeningBatchWarningV1(warning.LineNumber, warning.Field, warning.Code,
                warning.PartyCode)).ToArray();
        var preview = new CounterpartyOpeningBatchPreviewV1(name, sha, rows.Count - 1, groups.Length,
            groups.Count(action => action == ActionCreate), groups.Count(action => action == ActionLink),
            groups.Count(action => action == ActionMap), ordered, warnings);
        return new Analysis(batchId, preview, lines);
    }

    private static FileLine? ParseLine(int lineNumber, IReadOnlyList<string> cells, List<Finding> issues)
    {
        var before = issues.Count;
        string Cell(int column) => cells[column].Trim();
        string? Optional(int column, string field, int maximum)
        {
            var value = Cell(column);
            if (value.Length == 0) return null;
            if (value.Length > maximum || value.Any(char.IsControl))
            {
                issues.Add(new(lineNumber, field, CounterpartyOpeningBatchCodesV1.TooLong));
                return null;
            }

            return value;
        }

        string Required(int column, string field, int maximum)
        {
            var value = Cell(column);
            if (value.Length == 0) issues.Add(new(lineNumber, field, CounterpartyOpeningBatchCodesV1.Required));
            else if (value.Length > maximum || value.Any(char.IsControl))
                issues.Add(new(lineNumber, field, CounterpartyOpeningBatchCodesV1.TooLong));
            return value;
        }

        var sourceSystem = Required(0, "sourceSystem", SourceSystemMaximumLength);
        var sourceId = Required(1, "sourceId", SourceIdMaximumLength);
        var integrationCode = Optional(2, "integrationCode", IntegrationCodeMaximumLength);
        var kindText = Cell(3);
        var kind = kindText switch
        {
            CounterpartyOpeningBatchFormatV1.PartyKindCompany => PartyKind.LegalEntity,
            CounterpartyOpeningBatchFormatV1.PartyKindPerson => PartyKind.NaturalPerson,
            _ => (PartyKind?)null,
        };
        if (kind is null)
            issues.Add(new(lineNumber, "partyKind", kindText.Length == 0
                ? CounterpartyOpeningBatchCodesV1.Required : CounterpartyOpeningBatchCodesV1.ValueInvalid));
        var legalName = Required(4, "legalName", Party.LegalNameMaximumLength);
        var tradeName = Optional(5, "tradeName", Party.TradeNameMaximumLength);

        string? taxNumber = null;
        var taxText = Cell(6);
        if (taxText.Length > 0)
        {
            // KIM-D65: a placeholder never becomes a Cari's tax number, whatever its check digit says.
            if (IsTaxIdentityPlaceholder(taxText))
                issues.Add(new(lineNumber, "taxId", CounterpartyOpeningBatchCodesV1.TaxIdentityPlaceholder));
            else if (TaxIdentityNumber.TryParse(taxText, out var number, out _)) taxNumber = number.Value;
            else issues.Add(new(lineNumber, "taxId", CounterpartyOpeningBatchCodesV1.TaxIdentityInvalid));
        }

        var taxOffice = Optional(7, "taxOffice", Party.TaxOfficeMaximumLength);
        if (taxOffice is not null && taxText.Length == 0)
            issues.Add(new(lineNumber, "taxOffice", CounterpartyOpeningBatchCodesV1.TaxOfficeRequiresTaxIdentity));

        // KIM-D77: the country is required for a foreign identity and its number optional (an unknown number stays empty);
        // a number without a country is incomplete. KIM-D81: a placeholder number counts as blank (a warning) and the line
        // keeps its country alone.
        string? foreignCountry = null, foreignNumber = null;
        var foreignPlaceholderIgnored = false;
        var countryText = Cell(8).ToUpperInvariant();
        var foreignText = Cell(9);
        if (countryText.Length > 0 || foreignText.Length > 0)
        {
            if (countryText.Length == 0)
                issues.Add(new(lineNumber, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.ForeignIdentityIncomplete));
            else if (countryText.Length != 2 || countryText.Any(character => character is < 'A' or > 'Z') || countryText == "TR")
                issues.Add(new(lineNumber, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.ForeignCountryInvalid));
            else if (foreignText.Length > Party.ForeignTaxNumberMaximumLength || foreignText.Any(char.IsControl))
                issues.Add(new(lineNumber, "foreignTaxNumber", CounterpartyOpeningBatchCodesV1.TooLong));
            else if (IsTaxIdentityPlaceholder(foreignText))
                (foreignCountry, foreignPlaceholderIgnored) = (countryText, true);
            else (foreignCountry, foreignNumber) = (countryText, foreignText.Length == 0 ? null : foreignText);

            // KIM-D79: one kind of tax identity per Cari. A placeholder VKN is already its own issue; blanking it leaves
            // the foreign identity.
            if (taxText.Length > 0 && !IsTaxIdentityPlaceholder(taxText))
                issues.Add(new(lineNumber, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.TaxIdentityKindConflict));
        }

        var roles = PartyRole.None;
        var roleText = Cell(10);
        if (roleText.Length == 0) issues.Add(new(lineNumber, "roles", CounterpartyOpeningBatchCodesV1.Required));
        else
        {
            foreach (var part in roleText.Split('|'))
            {
                if (!RoleNamesByText.TryGetValue(part.Trim(), out var role))
                {
                    issues.Add(new(lineNumber, "roles", CounterpartyOpeningBatchCodesV1.RolesInvalid));
                    roles = PartyRole.None;
                    break;
                }

                roles |= role;
            }

            // KIM-D103: Tolling and Service say what the trade is, not who invoices whom; the line also carries Customer
            // and/or Supplier (Mikro 120 / 320).
            if ((roles & (PartyRole.Tolling | PartyRole.Service)) != PartyRole.None
                && (roles & (PartyRole.Customer | PartyRole.Supplier)) == PartyRole.None)
                issues.Add(new(lineNumber, "roles", CounterpartyOpeningBatchCodesV1.DirectionRoleRequired));
        }

        // KIM-D62: an address is optional; once any address cell is filled, purpose, first line and country are required.
        var purpose = Optional(11, "addressPurpose", 32);
        var line1 = Optional(12, "addressLine1", AddressLineMaximumLength);
        var line2 = Optional(13, "addressLine2", AddressLineMaximumLength);
        var district = Optional(14, "district", AddressPlaceMaximumLength);
        var city = Optional(15, "city", AddressPlaceMaximumLength);
        var postalCode = Optional(16, "postalCode", PostalCodeMaximumLength);
        var countryCode = Optional(17, "countryCode", 2)?.ToUpperInvariant();
        if (Enumerable.Range(11, 7).Any(column => Cell(column).Length > 0))
        {
            if (Cell(11).Length == 0) issues.Add(new(lineNumber, "addressPurpose", CounterpartyOpeningBatchCodesV1.AddressIncomplete));
            else if (purpose is not null && purpose is not ("billing" or "delivery" or "operational"))
                issues.Add(new(lineNumber, "addressPurpose", CounterpartyOpeningBatchCodesV1.ValueInvalid));
            if (Cell(12).Length == 0) issues.Add(new(lineNumber, "addressLine1", CounterpartyOpeningBatchCodesV1.AddressIncomplete));
            if (Cell(17).Length == 0) issues.Add(new(lineNumber, "countryCode", CounterpartyOpeningBatchCodesV1.AddressIncomplete));
            else if (countryCode is not null && countryCode.Any(character => character is < 'A' or > 'Z'))
                issues.Add(new(lineNumber, "countryCode", CounterpartyOpeningBatchCodesV1.ValueInvalid));
        }

        var phone = Optional(18, "phone", PhoneMaximumLength);
        var email = Optional(19, "email", EmailMaximumLength);
        if (issues.Count > before || kind is null) return null;
        var line = new FileLine(lineNumber, sourceSystem, sourceId, integrationCode, kind.Value,
            Party.NormalizeLegalName(legalName), tradeName, taxNumber, taxOffice, foreignCountry, foreignNumber, roles,
            purpose, line1, line2, district, city, postalCode, countryCode, phone, email, GroupNumber: lineNumber)
        {
            ForeignPlaceholderIgnored = foreignPlaceholderIgnored,
        };
        // The editor that later stores the account's contact information checks the same values now (preview = command).
        try
        {
            CounterpartyContactInformationEditor.Apply(CounterpartyContactInformationEditor.Empty(),
                ContactChanges(Guid.NewGuid(), [line], purposeOverride: null));
        }
        catch (ArgumentException exception)
        {
            issues.Add(new(lineNumber, ContactField(exception.ParamName), CounterpartyOpeningBatchCodesV1.ContactInvalid));
            return null;
        }

        return line;
    }

    /// <summary>
    /// Plans every group of <paramref name="lines"/> (each carrying its group number) against the cards and accounts as they
    /// stand, as the reader of <paramref name="scope"/> sees them. <paramref name="batchId"/>'s own lines never count as
    /// holding a source record or an integration code. Without <paramref name="withWarnings"/> (a re-check) the similar
    /// name and foreign identity reads, which only warn, are skipped.
    /// </summary>
    private async Task<Plan> PlanAsync(Scope scope, Guid batchId, IReadOnlyList<FileLine> lines, bool withWarnings,
        CancellationToken cancellationToken)
    {
        var issues = new List<Finding>();
        var warnings = new List<Finding>();
        var plans = new Dictionary<int, LinePlan>();
        var steps = new List<(int LineNumber, int GroupNumber, int Action, Guid PartyId, Guid AccountId)>();
        if (lines.Count == 0) return new(plans, issues, warnings);

        var readable = await ReadableCompanyIdsAsync(scope, cancellationToken);
        var taxNumbers = lines.Select(line => line.TaxIdentityNumber).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        var matches = new List<PartyFacts>();
        foreach (var chunk in taxNumbers.Chunk(LookupChunkSize))
            matches.AddRange(await dbContext.Parties.AsNoTracking().Where(party => chunk.Contains(party.TaxIdentityNumber!))
                .Select(party => new PartyFacts(party.Id, party.Code.Value, party.Kind, party.LegalName, party.TaxIdentityNumber,
                    party.TaxOffice, party.IsActive && party.MergedIntoPartyId == null))
                .ToListAsync(cancellationToken));
        var activeIds = matches.Where(party => party.IsActive).Select(party => party.Id).Distinct().ToArray();
        var accounts = new List<AccountFacts>();
        foreach (var chunk in activeIds.Chunk(LookupChunkSize))
            accounts.AddRange(await dbContext.CompanyPartyAccounts.AsNoTracking().Where(account => chunk.Contains(account.PartyId))
                .Select(account => new AccountFacts(account.Id, account.CompanyId, account.PartyId, account.Roles, account.IsActive,
                    account.ExternalIntegrationCode, account.ExternalPurchaseIntegrationCode))
                .ToListAsync(cancellationToken));
        await RequireStillAsync(scope, cancellationToken);

        // KIM-D60/KIM-D92: an integration code is unique in the company, among accounts (in either the sales or the purchase
        // field; one account may hold it in both, KIM-D101) and the lines other batches still hold.
        var codes = lines.Select(line => line.IntegrationCode).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var codeHolders = new Dictionary<string, List<(Guid AccountId, Guid PartyId)>>(StringComparer.OrdinalIgnoreCase);
        var pendingCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in codes.Chunk(LookupChunkSize))
        {
            foreach (var holder in await dbContext.CompanyPartyAccounts.AsNoTracking()
                         .Where(account => account.CompanyId == scope.CompanyId
                             && ((account.ExternalIntegrationCode != null && chunk.Contains(account.ExternalIntegrationCode))
                                 || (account.ExternalPurchaseIntegrationCode != null
                                     && chunk.Contains(account.ExternalPurchaseIntegrationCode))))
                         .Select(account => new
                         {
                             account.Id, account.PartyId, account.ExternalIntegrationCode,
                             account.ExternalPurchaseIntegrationCode,
                         })
                         .ToListAsync(cancellationToken))
            {
                foreach (var held in new[] { holder.ExternalIntegrationCode, holder.ExternalPurchaseIntegrationCode }
                             .OfType<string>().Where(held => chunk.Contains(held, StringComparer.OrdinalIgnoreCase))
                             .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!codeHolders.TryGetValue(held, out var holders))
                        codeHolders[held] = holders = [];
                    holders.Add((holder.Id, holder.PartyId));
                }
            }

            pendingCodes.UnionWith(await dbContext.OpeningBatchLines.AsNoTracking()
                .Where(line => line.BatchId != batchId && !line.Released && line.IntegrationCode != null
                    && chunk.Contains(line.IntegrationCode)
                    && !dbContext.PartySourceIdentities.Any(source => source.BatchId == line.BatchId
                        && source.LineNumber == line.LineNumber))
                .Select(line => line.IntegrationCode!).ToListAsync(cancellationToken));
        }

        // DEC-MIG-001: a source record recorded in this company (on that card), or held by another batch's line (no card yet),
        // is loaded.
        var loaded = new Dictionary<(string, string), Guid?>();
        foreach (var system in lines.GroupBy(line => line.SourceSystem, StringComparer.Ordinal))
        {
            foreach (var chunk in system.Select(line => line.SourceId).Distinct(StringComparer.Ordinal).Chunk(LookupChunkSize))
            {
                foreach (var recorded in await dbContext.PartySourceIdentities.AsNoTracking()
                             .Where(source => source.SourceSystem == system.Key && chunk.Contains(source.SourceId))
                             .Select(source => new { source.SourceId, source.PartyId }).ToListAsync(cancellationToken))
                    loaded[(system.Key, recorded.SourceId)] = recorded.PartyId;
                foreach (var sourceId in await dbContext.OpeningBatchLines.AsNoTracking()
                             .Where(line => line.BatchId != batchId && !line.Released && line.SourceSystem == system.Key
                                 && chunk.Contains(line.SourceId))
                             .Select(line => line.SourceId).ToListAsync(cancellationToken))
                    loaded.TryAdd((system.Key, sourceId), null);
            }
        }

        var similar = withWarnings ? await CompanyLegalNameKeysAsync(scope, cancellationToken)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        var foreignNumbers = !withWarnings ? []
            : lines.Select(line => line.ForeignTaxNumber).OfType<string>().Where(number => !IsTaxIdentityPlaceholder(number))
                .Distinct(StringComparer.Ordinal).ToArray();
        var foreignCards = new List<(Guid Id, string Code, string Country, string Number)>();
        foreach (var chunk in foreignNumbers.Chunk(LookupChunkSize))
            foreach (var card in await dbContext.Parties.AsNoTracking()
                         .Where(party => party.ForeignTaxNumber != null && chunk.Contains(party.ForeignTaxNumber))
                         .Select(party => new { party.Id, Code = party.Code.Value, party.ForeignTaxCountryCode, party.ForeignTaxNumber })
                         .ToListAsync(cancellationToken))
                foreignCards.Add((card.Id, card.Code, card.ForeignTaxCountryCode!, card.ForeignTaxNumber!));
        var visibleForeign = await VisiblePartyIdsAsync(scope, [.. foreignCards.Select(card => card.Id)], cancellationToken);
        await RequireStillAsync(scope, cancellationToken);

        var keptCodes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var fileNames = new Dictionary<string, int>(StringComparer.Ordinal);
        var fileForeign = new HashSet<(string, string)>();
        foreach (var group in lines.GroupBy(line => line.GroupNumber).OrderBy(group => group.Key))
        {
            var members = group.OrderBy(line => line.LineNumber).ToArray();
            var first = members[0];
            var groupIssues = new List<Finding>();
            foreach (var line in members)
                if (loaded.TryGetValue((line.SourceSystem, line.SourceId), out var loadedOn))
                    groupIssues.Add(new(line.LineNumber, "sourceId", CounterpartyOpeningBatchCodesV1.SourceAlreadyLoaded,
                        PartyId: loadedOn));
            // KIM-D79: a line stored before the rule may give both kinds; it is not applied (the parser refuses it now).
            foreach (var line in members)
                if (line.TaxIdentityNumber is not null && line.ForeignTaxCountryCode is not null)
                    groupIssues.Add(new(line.LineNumber, "foreignCountryCode",
                        CounterpartyOpeningBatchCodesV1.TaxIdentityKindConflict));
            // KIM-D103: a line stored before the rule may carry Tolling or Service without Customer or Supplier; it is not
            // applied (the parser refuses it now).
            foreach (var line in members)
                if ((line.Roles & (PartyRole.Tolling | PartyRole.Service)) != PartyRole.None
                    && (line.Roles & (PartyRole.Customer | PartyRole.Supplier)) == PartyRole.None)
                    groupIssues.Add(new(line.LineNumber, "roles", CounterpartyOpeningBatchCodesV1.DirectionRoleRequired));
            var roles = members.Aggregate(PartyRole.None, (all, line) => all | line.Roles);
            // KIM-D92/KIM-D101: the file's sales and purchase codes for the account, chosen by the lines' roles.
            var (salesCode, purchaseCode) = RoleIntegrationCodes(members.Select(line => (line.Roles, line.IntegrationCode)));
            string? storedSalesCode = null, storedPurchaseCode = null, cardCode = null;
            var taxOffice = members.Select(line => line.TaxOffice).OfType<string>().FirstOrDefault();
            foreach (var line in members.Skip(1))
            {
                // KIM-D61: one card per group; a later line's different values are shown, the first line's are kept.
                if (!SameText(line.LegalName, first.LegalName))
                    warnings.Add(new(line.LineNumber, "legalName", CounterpartyOpeningBatchCodesV1.LegalNameDiffers));
                if (line.Kind != first.Kind)
                    warnings.Add(new(line.LineNumber, "partyKind", CounterpartyOpeningBatchCodesV1.PartyKindDiffers));
                if (line.TaxOffice is not null && taxOffice is not null && !SameText(line.TaxOffice, taxOffice))
                    warnings.Add(new(line.LineNumber, "taxOffice", CounterpartyOpeningBatchCodesV1.TaxOfficeDiffers));
                // The account keeps the first line's phone and e-mail; a later line's are not stored.
                if (line.Phone is not null)
                    warnings.Add(new(line.LineNumber, "phone", CounterpartyOpeningBatchCodesV1.ContactNotApplied));
                if (line.Email is not null)
                    warnings.Add(new(line.LineNumber, "email", CounterpartyOpeningBatchCodesV1.ContactNotApplied));
            }

            int action;
            Guid partyId, accountId;
            var linePlanWarnings = new List<Finding>();
            // KIM-D81: the placeholder foreign number was left out; the reviewer sees that the card gets its country alone.
            foreach (var line in members.Where(line => line.ForeignPlaceholderIgnored))
                linePlanWarnings.Add(new(line.LineNumber, "foreignTaxNumber",
                    CounterpartyOpeningBatchCodesV1.ForeignTaxNumberPlaceholderIgnored));
            var candidates = first.TaxIdentityNumber is null ? []
                : matches.Where(party => party.TaxIdentityNumber == first.TaxIdentityNumber).ToArray();
            var active = candidates.Where(party => party.IsActive).ToArray();
            if (active.Length > 1 || (active.Length == 0 && candidates.Length > 0))
            {
                // KIM-D61: several active cards, or only a passive or merged one, are solved by hand.
                var refusal = active.Length > 1
                    ? CounterpartyOpeningBatchCodesV1.TaxIdentityAmbiguous : CounterpartyOpeningBatchCodesV1.PartyInactive;
                groupIssues.AddRange(members.Select(line => new Finding(line.LineNumber, "taxId", refusal)));
                issues.AddRange(groupIssues);
                continue;
            }

            if (active.Length == 0)
            {
                action = ActionCreate;
                partyId = Derive(batchId, "party", group.Key);
                accountId = Derive(batchId, "account", group.Key);
                var key = LegalNameKey(first.LegalName);
                if (key.Length > 0 && similar.TryGetValue(key, out var existingCode))
                    linePlanWarnings.Add(new(first.LineNumber, "legalName", CounterpartyOpeningBatchCodesV1.SimilarLegalName,
                        existingCode));
                else if (key.Length > 0 && fileNames.ContainsKey(key))
                    linePlanWarnings.Add(new(first.LineNumber, "legalName", CounterpartyOpeningBatchCodesV1.SimilarLegalName));
                if (key.Length > 0) fileNames.TryAdd(key, first.LineNumber);
                if (first.ForeignTaxCountryCode is { } country && first.ForeignTaxNumber is { } foreign
                    && !IsTaxIdentityPlaceholder(foreign))
                {
                    // KIM-D65: the same country and foreign number on another card or line is shown, never refused;
                    // the duplicate check leaves placeholder numbers out.
                    var card = foreignCards.FirstOrDefault(item => item.Country == country
                        && string.Equals(item.Number, foreign, StringComparison.OrdinalIgnoreCase));
                    if (card.Id != Guid.Empty || !fileForeign.Add((country, foreign.ToUpperInvariant())))
                        linePlanWarnings.Add(new(first.LineNumber, "foreignTaxNumber",
                            CounterpartyOpeningBatchCodesV1.ForeignIdentityDuplicate,
                            card.Id != Guid.Empty && visibleForeign.Contains(card.Id) ? card.Code : null));
                }
            }
            else
            {
                var party = active[0];
                var own = accounts.FirstOrDefault(account => account.PartyId == party.Id && account.CompanyId == scope.CompanyId);
                if (own is not null && !own.IsActive)
                {
                    groupIssues.AddRange(members.Select(line => new Finding(line.LineNumber, "taxId",
                        CounterpartyOpeningBatchCodesV1.AccountInactive)));
                    issues.AddRange(groupIssues);
                    continue;
                }

                if (own is null && !accounts.Any(account => account.PartyId == party.Id && readable.Contains(account.CompanyId)))
                {
                    // The card exists only where the reader may not read cards: nothing about it is shown.
                    groupIssues.AddRange(members.Select(line => new Finding(line.LineNumber, "taxId",
                        CounterpartyOpeningBatchCodesV1.PartyNotVisible)));
                    issues.AddRange(groupIssues);
                    continue;
                }

                partyId = party.Id;
                action = own is null ? ActionLink : ActionMap;
                accountId = own?.Id ?? Derive(batchId, "account", group.Key);
                foreach (var line in members)
                {
                    // KIM-D61/KIM-D62: the ERP's name, kind and tax office stay; differences are warnings.
                    if (!SameText(line.LegalName, party.LegalName))
                        linePlanWarnings.Add(new(line.LineNumber, "legalName", CounterpartyOpeningBatchCodesV1.LegalNameDiffers,
                            party.Code));
                    if (line.Kind != party.Kind)
                        linePlanWarnings.Add(new(line.LineNumber, "partyKind", CounterpartyOpeningBatchCodesV1.PartyKindDiffers,
                            party.Code));
                    if (line.TaxOffice is not null && party.TaxOffice is not null && !SameText(line.TaxOffice, party.TaxOffice))
                        linePlanWarnings.Add(new(line.LineNumber, "taxOffice", CounterpartyOpeningBatchCodesV1.TaxOfficeDiffers,
                            party.Code));
                }

                if (own is not null)
                {
                    if ((roles & ~own.Roles) != PartyRole.None)
                        linePlanWarnings.Add(new(first.LineNumber, "roles", CounterpartyOpeningBatchCodesV1.RolesAdded,
                            party.Code));
                    foreach (var line in members.Where(HasContact))
                        linePlanWarnings.Add(new(line.LineNumber, "*", CounterpartyOpeningBatchCodesV1.ContactNotApplied,
                            party.Code));
                    // KIM-D61/KIM-D92: each of the account's stored codes stays; a different file code is only recorded on the
                    // source.
                    storedSalesCode = own.ExternalIntegrationCode;
                    storedPurchaseCode = own.ExternalPurchaseIntegrationCode;
                    cardCode = party.Code;
                    if (storedSalesCode is not null) salesCode = null;
                    if (storedPurchaseCode is not null) purchaseCode = null;
                }
            }

            // KIM-D92: a line's code is kept only in the field of its role, as the field's first code; a code that differs
            // from its field's code is recorded on the source alone. A line without Customer or Supplier never reaches a
            // plan (KIM-D103: the parser refuses it and the check above stops a stored one); the role check stays as a guard.
            foreach (var line in members.Where(line => line.IntegrationCode is not null))
            {
                var customer = line.Roles.HasFlag(PartyRole.Customer);
                var supplier = line.Roles.HasFlag(PartyRole.Supplier);
                var salesKept = !customer || SameCode(line.IntegrationCode, storedSalesCode ?? salesCode);
                var purchaseKept = !supplier || SameCode(line.IntegrationCode, storedPurchaseCode ?? purchaseCode);
                if ((customer || supplier) && salesKept && purchaseKept) continue;
                var againstStored = (customer && !salesKept && storedSalesCode is not null)
                    || (supplier && !purchaseKept && storedPurchaseCode is not null);
                linePlanWarnings.Add(new(line.LineNumber, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeNotKept,
                    againstStored ? cardCode : null));
            }

            foreach (var code in new[] { salesCode, purchaseCode }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var carrier = members.First(line => SameCode(line.IntegrationCode, code));
                var holder = codeHolders.TryGetValue(code, out var holders)
                    ? holders.FirstOrDefault(candidate => candidate.AccountId != accountId) : default;
                if (holder.AccountId != Guid.Empty || pendingCodes.Contains(code))
                    groupIssues.Add(new(carrier.LineNumber, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeTaken,
                        PartyId: holder.AccountId != Guid.Empty ? holder.PartyId : null));
                else if (!keptCodes.TryAdd(code, group.Key))
                    groupIssues.Add(new(carrier.LineNumber, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeConflict));
            }

            if (groupIssues.Count > 0)
            {
                issues.AddRange(groupIssues);
                continue;
            }

            warnings.AddRange(linePlanWarnings);
            steps.AddRange(members.Select(line => (line.LineNumber, group.Key, action, partyId, accountId)));
        }

        var codesByLine = warnings.ToLookup(warning => warning.LineNumber, warning => warning.Code);
        foreach (var step in steps)
            plans[step.LineNumber] = new LinePlan(step.LineNumber, step.GroupNumber, step.Action, step.PartyId, step.AccountId,
                [.. codesByLine[step.LineNumber]]);
        return new(plans, issues, warnings);
    }

    /// <summary>
    /// Re-plans stored pending lines now (their stored groups kept) and names what blocks each: a refusal of the planner, or
    /// a plan that no longer matches the stored one (a new card with this tax number, a new account, another card).
    /// </summary>
    private async Task<IReadOnlyList<Finding>> InspectAsync(Scope scope, IReadOnlyList<CounterpartyOpeningBatchLineRow> stored,
        CancellationToken cancellationToken)
    {
        if (stored.Count == 0) return [];
        var plan = await PlanAsync(scope, stored[0].BatchId, [.. stored.Select(ToFileLine)], withWarnings: false,
            cancellationToken);
        var blocks = plan.Issues.ToList();
        var blocked = blocks.Select(block => block.LineNumber).ToHashSet();
        foreach (var line in stored)
        {
            if (blocked.Contains(line.LineNumber) || !plan.Lines.TryGetValue(line.LineNumber, out var now)) continue;
            if (now.Action == line.Action && now.PartyId == line.PartyId && now.AccountId == line.AccountId) continue;
            var code = line.Action switch
            {
                ActionCreate => CounterpartyOpeningBatchCodesV1.TaxIdentityRegistered,
                ActionLink when now.Action == ActionMap && now.PartyId == line.PartyId => CounterpartyOpeningBatchCodesV1.AccountExists,
                _ => CounterpartyOpeningBatchCodesV1.PartyInactive,
            };
            // YOL-D55: the card the plan now meets (a new card with this tax number, or this company's new account on it).
            blocks.Add(new(line.LineNumber, "taxId", code,
                PartyId: code == CounterpartyOpeningBatchCodesV1.PartyInactive ? null : now.PartyId));
        }

        // The conflicting card is named only where the reader may see it (its code read with it); otherwise neither is.
        var conflicts = blocks.Select(block => block.PartyId).OfType<Guid>().Distinct().ToArray();
        var visible = await VisiblePartyIdsAsync(scope, conflicts, cancellationToken);
        var partyCodes = new Dictionary<Guid, string>();
        foreach (var chunk in visible.Chunk(LookupChunkSize))
            foreach (var party in await dbContext.Parties.AsNoTracking().Where(party => chunk.Contains(party.Id))
                         .Select(party => new { party.Id, Code = party.Code.Value }).ToListAsync(cancellationToken))
                partyCodes[party.Id] = party.Code;
        return [.. blocks
            .Select(block => block.PartyId is { } id && partyCodes.TryGetValue(id, out var partyCode)
                ? block with { PartyCode = partyCode } : block with { PartyId = null, PartyCode = null })
            .Distinct().OrderBy(block => block.LineNumber).ThenBy(block => block.Field, StringComparer.Ordinal)];
    }

    /// <summary>The companies whose cards the reader sees: this one and every other one with company-wide parties.read.</summary>
    private async Task<IReadOnlySet<Guid>> ReadableCompanyIdsAsync(Scope scope, CancellationToken cancellationToken)
    {
        var readable = new HashSet<Guid> { scope.CompanyId };
        foreach (var companyId in currentUser.AllowedCompanyIds.Where(id => id != Guid.Empty && id != scope.CompanyId)
                     .Distinct().Order())
        {
            var snapshot = await authorizationService.GetAuthorizationSnapshotAsync(companyId,
                [ErpPermissions.CounterpartyPartiesRead], cancellationToken);
            if (snapshot.AllowedCompanyIds.Contains(companyId)
                && snapshot.PermissionScopes.TryGetValue(ErpPermissions.CounterpartyPartiesRead, out var read)
                && read.IsGranted && read.IsCompanyWide)
                readable.Add(companyId);
        }

        return readable;
    }

    /// <summary>The cards among <paramref name="partyIds"/> holding an account in a company the reader may read cards in.</summary>
    private async Task<IReadOnlySet<Guid>> VisiblePartyIdsAsync(Scope scope, IReadOnlyCollection<Guid> partyIds,
        CancellationToken cancellationToken)
    {
        var visible = new HashSet<Guid>();
        if (partyIds.Count == 0) return visible;
        var readable = (await ReadableCompanyIdsAsync(scope, cancellationToken)).ToArray();
        foreach (var chunk in partyIds.Distinct().Chunk(LookupChunkSize))
            visible.UnionWith(await dbContext.CompanyPartyAccounts.AsNoTracking()
                .Where(account => chunk.Contains(account.PartyId) && readable.Contains(account.CompanyId))
                .Select(account => account.PartyId).Distinct().ToListAsync(cancellationToken));
        return visible;
    }

    /// <summary>The legal name keys of the cards this company holds, with a card code each (the similar-name warning).</summary>
    private async Task<IReadOnlyDictionary<string, string>> CompanyLegalNameKeysAsync(Scope scope,
        CancellationToken cancellationToken)
    {
        var names = await (from account in dbContext.CompanyPartyAccounts.AsNoTracking()
                           join party in dbContext.Parties.AsNoTracking() on account.PartyId equals party.Id
                           where account.CompanyId == scope.CompanyId && party.IsActive
                           orderby party.Id
                           select new { Code = party.Code.Value, party.LegalName }).ToListAsync(cancellationToken);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var key = LegalNameKey(name.LegalName);
            if (key.Length > 0) keys.TryAdd(key, name.Code);
        }

        return keys;
    }

    /// <summary>
    /// The account's contact information changes of a group: the first line's phone and e-mail, and one address per line
    /// with an address (KIM-D61: a later line's address is a delivery address).
    /// </summary>
    private static CounterpartyContactInformationChanges ContactChanges(Guid batchId, IReadOnlyList<FileLine> lines,
        string? purposeOverride)
    {
        var first = lines[0];
        var addresses = lines.Where(line => line.AddressLine1 is not null).Select(line => new CounterpartyAddressChange
        {
            Id = Derive(batchId, "address", line.LineNumber),
            Operation = "upsert",
            Purpose = Element(line.LineNumber == first.LineNumber || purposeOverride is null
                ? line.AddressPurpose : purposeOverride),
            CountryCode = Element(line.CountryCode),
            Line1 = Element(line.AddressLine1),
            Line2 = Element(line.AddressLine2),
            City = Element(line.City),
            District = Element(line.District),
            PostalCode = Element(line.PostalCode),
        }).ToArray();
        return new CounterpartyContactInformationChanges
        {
            Phone = Element(first.Phone),
            Email = Element(first.Email),
            Addresses = addresses,
        };
    }

    private static System.Text.Json.JsonElement Element(string? value) =>
        value is null ? default : System.Text.Json.JsonSerializer.SerializeToElement(value);

    private static string ContactField(string? editorField) => editorField switch
    {
        "changes.phone" => "phone",
        "changes.email" => "email",
        "changes.addresses.purpose" => "addressPurpose",
        "changes.addresses.countryCode" => "countryCode",
        "changes.addresses.line1" => "addressLine1",
        "changes.addresses.line2" => "addressLine2",
        "changes.addresses.city" => "city",
        "changes.addresses.district" => "district",
        "changes.addresses.postalCode" => "postalCode",
        _ => "*",
    };

    private static bool IsTaxIdentityPlaceholder(string number) =>
        Party.TaxIdentityPlaceholders.Contains(number, StringComparer.Ordinal);

    private static bool HasContact(FileLine line) => line.AddressLine1 is not null || line.Phone is not null || line.Email is not null;

    private static bool SameText(string left, string right) =>
        string.Compare(left.Trim(), right.Trim(), Turkish, CompareOptions.IgnoreCase) == 0;

    /// <summary>Letters and digits of a legal name in Turkish upper case: "Ak Çelik A.Ş." and "AK ÇELİK AŞ" match.</summary>
    private static string LegalNameKey(string legalName) =>
        new([.. legalName.ToUpper(Turkish).Where(char.IsLetterOrDigit)]);

    /// <summary>
    /// KIM-D81: a stored foreign number as a Cari may carry it. A line stored before KIM-D81 may hold a placeholder; it
    /// counts as blank there too, so the card gets its country alone.
    /// </summary>
    private static string? StoredForeignNumber(string? number) =>
        number is not null && IsTaxIdentityPlaceholder(number) ? null : number;

    private static FileLine ToFileLine(CounterpartyOpeningBatchLineRow row) =>
        new(row.LineNumber, row.SourceSystem, row.SourceId, row.IntegrationCode, (PartyKind)row.PartyKind, row.LegalName,
            row.TradeName, row.TaxIdentityNumber, row.TaxOffice, row.ForeignTaxCountryCode,
            StoredForeignNumber(row.ForeignTaxNumber), row.Roles,
            row.AddressPurpose, row.AddressLine1, row.AddressLine2, row.District, row.City, row.PostalCode, row.CountryCode,
            row.Phone, row.Email, row.GroupNumber);

    private static string KindName(int kind) => (PartyKind)kind == PartyKind.NaturalPerson
        ? CounterpartyOpeningBatchFormatV1.PartyKindPerson : CounterpartyOpeningBatchFormatV1.PartyKindCompany;

    private static IReadOnlyList<string> RoleNames(PartyRole roles) =>
        [.. RoleNamesByText.Where(pair => roles.HasFlag(pair.Value)).Select(pair => pair.Key)];

    private static string ActionName(int action) => action switch
    {
        ActionCreate => CounterpartyOpeningBatchActionsV1.Create,
        ActionLink => CounterpartyOpeningBatchActionsV1.Link,
        ActionMap => CounterpartyOpeningBatchActionsV1.Map,
        _ => throw new InvalidOperationException("Bilinmeyen Cari açılış satırı eylemi."),
    };

    private static IReadOnlyList<string> SplitWarnings(string? warnings) =>
        warnings is null ? [] : warnings.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>RFC 4180 CSV in UTF-8 (BOM allowed): quoted fields may hold commas, quotes ("") and line breaks.</summary>
    internal static IReadOnlyList<IReadOnlyList<string>> ParseCsv(byte[] content)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException exception)
        {
            throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.FileInvalid, innerException: exception);
        }

        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var rows = new List<IReadOnlyList<string>>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"') { cell.Append('"'); index++; }
                else if (character == '"') quoted = false;
                else cell.Append(character);
                continue;
            }

            switch (character)
            {
                case '"' when cell.Length == 0:
                    quoted = true;
                    break;
                case ',':
                    cells.Add(cell.ToString()); cell.Clear();
                    break;
                case '\r' when index + 1 < text.Length && text[index + 1] == '\n':
                    break;
                case '\r' or '\n':
                    cells.Add(cell.ToString()); cell.Clear();
                    if (!(cells.Count == 1 && cells[0].Length == 0)) rows.Add(cells);
                    cells = [];
                    break;
                default:
                    cell.Append(character);
                    break;
            }
        }

        if (quoted) throw new CounterpartyOpeningBatchException(400, CounterpartyOpeningBatchCodesV1.FileInvalid);
        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            if (!(cells.Count == 1 && cells[0].Length == 0)) rows.Add(cells);
        }

        return rows;
    }

    /// <summary>A name-based identity (RFC 4122 version 5 layout over SHA-256) for a batch part.</summary>
    internal static Guid Derive(Guid owner, string purpose, object part)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"goymenerp.counterparty-opening-batch.v1|{owner:N}|{purpose}|{part}")));
        var guid = bytes[..16];
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid, bigEndian: true);
    }

    private sealed record FileLine(int LineNumber, string SourceSystem, string SourceId, string? IntegrationCode,
        PartyKind Kind, string LegalName, string? TradeName, string? TaxIdentityNumber, string? TaxOffice,
        string? ForeignTaxCountryCode, string? ForeignTaxNumber, PartyRole Roles, string? AddressPurpose,
        string? AddressLine1, string? AddressLine2, string? District, string? City, string? PostalCode, string? CountryCode,
        string? Phone, string? Email, int GroupNumber)
    {
        /// <summary>KIM-D81: the file's placeholder foreign number was left out (preview only; never stored).</summary>
        public bool ForeignPlaceholderIgnored { get; init; }
    }

    private sealed record LinePlan(int LineNumber, int GroupNumber, int Action, Guid PartyId, Guid AccountId,
        IReadOnlyList<string> Warnings);

    private sealed record Plan(IReadOnlyDictionary<int, LinePlan> Lines, IReadOnlyList<Finding> Issues,
        IReadOnlyList<Finding> Warnings);

    /// <summary>
    /// A line's finding; <see cref="PartyCode"/> names a card for a warning, and for a block (YOL-D55) also
    /// <see cref="PartyId"/>, the conflicting card, once <see cref="InspectAsync"/> found it visible.
    /// </summary>
    private sealed record Finding(int LineNumber, string Field, string Code, string? PartyCode = null, Guid? PartyId = null);

    private sealed record PartyFacts(Guid Id, string Code, PartyKind Kind, string LegalName, string? TaxIdentityNumber,
        string? TaxOffice, bool IsActive);

    private sealed record AccountFacts(Guid Id, Guid CompanyId, Guid PartyId, PartyRole Roles, bool IsActive,
        string? ExternalIntegrationCode, string? ExternalPurchaseIntegrationCode);

    /// <summary>
    /// KIM-D92/KIM-D101 (Sinan, 2026-12-04): the codes a group's lines give the account's two Mikro fields. A line with the
    /// Customer role gives the sales code, one with the Supplier role the purchase code, and a line with both roles gives
    /// both fields its one code. The first such line of the group (in line order) gives each field (KIM-D61).
    /// </summary>
    private static (string? Sales, string? Purchase) RoleIntegrationCodes(
        IEnumerable<(PartyRole Roles, string? IntegrationCode)> lines)
    {
        string? sales = null, purchase = null;
        foreach (var (roles, code) in lines)
        {
            if (code is null) continue;
            if (sales is null && roles.HasFlag(PartyRole.Customer)) sales = code;
            if (purchase is null && roles.HasFlag(PartyRole.Supplier)) purchase = code;
        }

        return (sales, purchase);
    }

    private static bool SameCode(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private sealed record Analysis(Guid BatchId, CounterpartyOpeningBatchPreviewV1 Preview,
        IReadOnlyList<CounterpartyOpeningBatchLineRow> Lines);
}
