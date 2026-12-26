using System.Data;
using System.Data.Common;
using System.Text.Json;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// P2-c apply: each tax number group of an approved batch is recorded in its own serializable transaction with its source
/// records (DEC-MIG-001), after the group is re-checked inside that transaction. A group another approver recorded meanwhile
/// is skipped; a group the re-check or the store refuses stops the run.
/// </summary>
internal sealed partial class CounterpartyOpeningBatchService
{
    private const string PartyEntityType = "Counterparty.Party";
    private const string AccountEntityType = "Counterparty.CompanyPartyAccount";
    private const int ApplyAttempts = 3;

    private async Task ApplyAsync(Guid batchId, CounterpartyCommandMetadata metadata, Scope scope,
        CancellationToken cancellationToken)
    {
        var batch = await dbContext.OpeningBatches.AsNoTracking().SingleOrDefaultAsync(row => row.Id == batchId,
            cancellationToken) ?? throw new CounterpartyOpeningBatchException(404, CounterpartyOpeningBatchCodesV1.NotFound);
        await RequireStillAsync(scope, cancellationToken);
        if (batch.Status != StatusApproved) return;
        var groups = (await LinesAsync(batchId, pendingOnly: true, cancellationToken))
            .Select(line => line.GroupNumber).Distinct().Order()
            .Take(CounterpartyOpeningBatchFormatV1.MaximumGroupsPerApply).ToArray();
        foreach (var group in groups)
        {
            var blocks = await ApplyGroupAsync(batch, group, metadata, scope, cancellationToken);
            if (blocks.Count == 0) continue;
            await RecordApplyOutcomeAsync(batchId, blocks[0].Code, metadata, scope, CancellationToken.None);
            throw new CounterpartyOpeningBatchException(409, CounterpartyOpeningBatchCodesV1.ApplyRefused,
                [.. blocks.Select(block => new CounterpartyOpeningBatchIssueV1(block.LineNumber, block.Field, block.Code))]);
        }

        // Unconditional: another approver's stopped run may have left a code after this run read the batch.
        await RecordApplyOutcomeAsync(batchId, null, metadata, scope, cancellationToken);
    }

    /// <summary>
    /// Records one group; an empty answer means recorded now or by another run. A database refusal (a race on a unique
    /// key, a deadlock) is retried: the next attempt either finds the group recorded, names what blocks it now, or records
    /// it. After the last attempt the group is refused with <see cref="CounterpartyOpeningBatchCodesV1.ApplyRefused"/>.
    /// </summary>
    private async Task<IReadOnlyList<Finding>> ApplyGroupAsync(CounterpartyOpeningBatchRow batch, int groupNumber,
        CounterpartyCommandMetadata metadata, Scope scope, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await TryApplyGroupAsync(batch, groupNumber, metadata, scope, cancellationToken);
            }
            catch (Exception exception) when (exception is DbUpdateException or DbException
                && !cancellationToken.IsCancellationRequested)
            {
                if (attempt < ApplyAttempts) continue;
                return [new(groupNumber, "*", CounterpartyOpeningBatchCodesV1.ApplyRefused)];
            }
        }
    }

    private async Task<IReadOnlyList<Finding>> TryApplyGroupAsync(CounterpartyOpeningBatchRow batch, int groupNumber,
        CounterpartyCommandMetadata metadata, Scope scope, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable,
            cancellationToken);
        try
        {
            // Read again inside the transaction: another approver may have recorded the group or excluded its lines.
            var current = await dbContext.OpeningBatches.AsNoTracking().SingleAsync(row => row.Id == batch.Id, cancellationToken);
            var lines = await dbContext.OpeningBatchLines.AsNoTracking()
                .Where(line => line.BatchId == batch.Id && line.GroupNumber == groupNumber && !line.Released
                    && !dbContext.PartySourceIdentities.Any(source => source.BatchId == batch.Id
                        && source.LineNumber == line.LineNumber))
                .OrderBy(line => line.LineNumber).ToListAsync(cancellationToken);
            if (current.Status != StatusApproved || lines.Count == 0)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return [];
            }

            var blocks = await InspectAsync(scope, lines, cancellationToken);
            if (blocks.Count > 0)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return blocks;
            }

            var now = timeProvider.GetUtcNow();
            var first = lines[0];
            var roles = lines.Aggregate(PartyRole.None, (all, line) => all | line.Roles);
            var (salesCode, purchaseCode) = RoleIntegrationCodes(lines.Select(line => (line.Roles, line.IntegrationCode)));
            var taxOffice = lines.Select(line => line.TaxOffice).OfType<string>().FirstOrDefault();
            var numbers = string.Join(", ", lines.Select(line => line.LineNumber));
            var reason = Bounded($"Cari açılış dosyası {current.FileName}, satır {numbers}");
            Guid accountId;
            switch (first.Action)
            {
                case ActionCreate:
                {
                    var code = await CounterpartyOpeningPartyCodeSequence.NextAsync(dbContext, cancellationToken);
                    var party = new Party(first.PartyId, code, (PartyKind)first.PartyKind, first.LegalName, first.TradeName,
                        taxOffice, first.ForeignTaxCountryCode, StoredForeignNumber(first.ForeignTaxNumber));
                    // KIM-D127 / KIM-D63: a cari the file opens without what an official document needs (an address, the
                    // tax identity) stays a draft; a complete one opens active. The same rule as the card's completeness.
                    if (OpeningMissing(first, lines).Count > 0) party.MarkAsNewDraft();
                    if (first.TaxIdentityNumber is { } number)
                    {
                        party.EnterTaxIdentityNumber(TaxIdentityNumber.Parse(number), now);
                        // KLN-D38: the first VKN/TCKN entry is the party's undated initial revision.
                        dbContext.PartyIdentityRevisions.Add(new PartyIdentityRevision(Guid.NewGuid(), party.Id,
                            PartyIdentityAttribute.TaxIdentityNumber, party.Version, number, null,
                            PartyIdentityRevisionKind.InitialEntry, null, null, scope.ActorId, scope.CompanyId, now));
                    }

                    var account = new CompanyPartyAccount(first.AccountId, scope.CompanyId, party.Id, roles, salesCode,
                        purchaseCode);
                    StoreContact(account, batch.Id, lines);
                    dbContext.Parties.Add(party);
                    dbContext.CompanyPartyAccounts.Add(account);
                    accountId = account.Id;
                    Audit(scope, metadata, party.Id, "counterparty.opening-batch.party-created.v1", "Create", null,
                        party.Version, "{}", Snapshot(party, account), reason, PartyEntityType);
                    break;
                }
                case ActionLink:
                {
                    var party = await dbContext.Parties.SingleAsync(row => row.Id == first.PartyId, cancellationToken);
                    var partyBefore = Snapshot(party, null);
                    var partyVersion = party.Version;
                    var account = new CompanyPartyAccount(first.AccountId, scope.CompanyId, party.Id, roles, salesCode,
                        purchaseCode);
                    StoreContact(account, batch.Id, lines);
                    dbContext.CompanyPartyAccounts.Add(account);
                    accountId = account.Id;
                    Audit(scope, metadata, account.Id, "counterparty.opening-batch.account-linked.v1", "Create", null,
                        account.Version, "{}", Snapshot(party, account), reason, AccountEntityType);
                    // KIM-D62: a blank tax office is filled from the file; a stored one never changes.
                    if (party.FillBlankTaxOffice(taxOffice, now))
                        Audit(scope, metadata, party.Id, "counterparty.opening-batch.tax-office-filled.v1", "Update",
                            partyVersion, party.Version, partyBefore, Snapshot(party, null), reason, PartyEntityType);
                    break;
                }
                case ActionMap:
                {
                    var party = await dbContext.Parties.SingleAsync(row => row.Id == first.PartyId, cancellationToken);
                    var account = await dbContext.CompanyPartyAccounts.SingleAsync(
                        row => row.Id == first.AccountId && row.CompanyId == scope.CompanyId, cancellationToken);
                    var partyBefore = Snapshot(party, null);
                    var partyVersion = party.Version;
                    var accountBefore = Snapshot(party, account);
                    var accountVersion = account.Version;
                    // KIM-D61/KIM-D92: missing roles are added (none removed); each of the account's Mikro codes is set only
                    // when blank.
                    var changed = account.AddRoles(roles);
                    if (salesCode is not null && account.ExternalIntegrationCode is null)
                    {
                        account.SetExternalIntegrationCode(salesCode);
                        changed = true;
                    }

                    if (purchaseCode is not null && account.ExternalPurchaseIntegrationCode is null)
                    {
                        account.SetExternalPurchaseIntegrationCode(purchaseCode);
                        changed = true;
                    }

                    accountId = account.Id;
                    Audit(scope, metadata, account.Id, "counterparty.opening-batch.account-mapped.v1", changed ? "Update" : "Map",
                        accountVersion, account.Version, accountBefore, Snapshot(party, account), reason, AccountEntityType);
                    if (party.FillBlankTaxOffice(taxOffice, now))
                        Audit(scope, metadata, party.Id, "counterparty.opening-batch.tax-office-filled.v1", "Update",
                            partyVersion, party.Version, partyBefore, Snapshot(party, null), reason, PartyEntityType);
                    break;
                }
                default:
                    throw new InvalidOperationException("Bilinmeyen Cari açılış satırı eylemi.");
            }

            foreach (var line in lines)
                dbContext.PartySourceIdentities.Add(new CounterpartyPartySourceIdentityRow
                {
                    CompanyId = scope.CompanyId, SourceSystem = line.SourceSystem, SourceId = line.SourceId,
                    PartyId = first.PartyId, CompanyPartyAccountId = accountId, BatchId = batch.Id, LineNumber = line.LineNumber,
                    IntegrationCode = line.IntegrationCode, RecordedBy = scope.ActorId, RecordedAtUtc = now,
                    CorrelationId = metadata.CorrelationId.Trim(),
                });
            await dbContext.SaveChangesAsync(cancellationToken);
            await RequireStillAsync(scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return [];
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>What a new cari from this group lacks for an official document (the card's own completeness rule).</summary>
    internal static IReadOnlyList<string> OpeningMissing(CounterpartyOpeningBatchLineRow first, IReadOnlyList<CounterpartyOpeningBatchLineRow> lines)
    {
        var fileLines = lines.Select(ToFileLine).ToArray();
        return CounterpartyCompletenessRulesV1.Missing(CounterpartyCompletenessPurposeV1.OfficialDocument, new(true, first.LegalName,
            first.TaxIdentityNumber, first.ForeignTaxCountryCode, first.ForeignTaxNumber,
            fileLines.Any(line => !string.IsNullOrWhiteSpace(line.AddressLine1)), false));
    }

    /// <summary>
    /// A new account's contact information from its group: the first line's phone and e-mail, every line's address (a
    /// later line's as a delivery address, KIM-D61). Nothing is stored when the group carries none.
    /// </summary>
    private static void StoreContact(CompanyPartyAccount account, Guid batchId,
        IReadOnlyList<CounterpartyOpeningBatchLineRow> lines)
    {
        var fileLines = lines.Select(ToFileLine).ToArray();
        if (!(fileLines[0].Phone is not null || fileLines[0].Email is not null
                || fileLines.Any(line => line.AddressLine1 is not null)))
            return;
        var information = CounterpartyContactInformationEditor.Apply(CounterpartyContactInformationEditor.Empty(),
            ContactChanges(batchId, fileLines, DeliveryPurpose));
        account.UpdateContactInformation(CounterpartyContactInformationEditor.Serialize(information));
    }

    /// <summary>
    /// Records how applying an approved batch ended: the refusal code when it stopped, or none when the run passed. Only an
    /// approved batch carries one (the schema's state check enforces it). Each change writes one audit event; an unchanged
    /// outcome writes nothing. The record is advisory: a concurrent change of the batch leaves it for the next run.
    /// </summary>
    private async Task RecordApplyOutcomeAsync(Guid batchId, string? failureCode, CounterpartyCommandMetadata metadata,
        Scope scope, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        try
        {
            var row = await dbContext.OpeningBatches.SingleOrDefaultAsync(batch => batch.Id == batchId, cancellationToken);
            if (row is null || row.Status != StatusApproved
                || string.Equals(row.ApplyFailureCode, failureCode, StringComparison.Ordinal))
                return;
            var (applied, excluded) = await ProgressAsync(row, cancellationToken);
            var before = JsonSerializer.Serialize(View(row, applied, excluded), Json);
            row.ApplyFailureCode = failureCode;
            var complete = applied + excluded >= row.LineCount;
            Audit(scope, metadata, row.Id,
                failureCode is not null ? "counterparty.opening-batch.apply-stopped.v1"
                    : complete ? "counterparty.opening-batch.apply-completed.v1" : "counterparty.opening-batch.apply-resumed.v1",
                "Apply", row.Version, row.Version, before, JsonSerializer.Serialize(View(row, applied, excluded), Json),
                failureCode is null
                    ? $"Cari açılış dosyasının uygulaması sürüyor ({applied}/{row.LineCount - excluded} satır)"
                    : $"Cari açılış dosyasının uygulaması durdu: {failureCode} ({applied}/{row.LineCount - excluded} satır)");
            await RequireStillAsync(scope, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent decision or exclusion moved the batch; the next run records its own outcome.
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private static string Bounded(string text) => text.Length <= ReasonMaximumLength ? text : text[..ReasonMaximumLength];

    private static string Snapshot(Party party, CompanyPartyAccount? account) => JsonSerializer.Serialize(new
    {
        partyId = party.Id,
        code = party.Code.Value,
        kind = party.Kind.ToString(),
        legalName = party.LegalName,
        tradeName = party.TradeName,
        taxIdentityNumber = party.TaxIdentityNumber,
        taxOffice = party.TaxOffice,
        foreignTaxCountryCode = party.ForeignTaxCountryCode,
        foreignTaxNumber = party.ForeignTaxNumber,
        partyVersion = party.Version,
        account = account is null ? null : new
        {
            accountId = account.Id,
            companyId = account.CompanyId,
            roles = account.Roles.ToString(),
            integrationCode = account.ExternalIntegrationCode,
            purchaseIntegrationCode = account.ExternalPurchaseIntegrationCode,
            hasContactInformation = account.ContactInformationJson is not null,
            version = account.Version,
        },
    }, Json);
}
