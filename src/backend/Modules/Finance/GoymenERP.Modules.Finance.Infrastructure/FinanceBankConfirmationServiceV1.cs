using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// S02: the bank confirmation owner. See <see cref="IFinanceBankConfirmationServiceV1"/>. Rules:
/// <list type="bullet">
/// <item>The number belongs to the bank account: company + account + normalised number. Any earlier record of it (other date,
/// amount, direction, kind or module) refuses a new one; with a line number only other lines of a bulk slip pass, and a number
/// used both with and without a line is refused. The only exception is the bank reusing a number: the recorder asks for it and
/// ANOTHER person opens it with a reason; it is marked as a reuse.</item>
/// <item>The confirmer is never the recorder. "Seen on the bank account" is a separate decision from any payment approval.</item>
/// <item>The facts are the source's, frozen when the number is entered; when the source changes the confirmation proves nothing.</item>
/// <item>Two records of one number never both stand: the number's range is read under SERIALIZABLE, and a confirmation whose
/// number another record confirmed first is rejected openly (never left pending).</item>
/// <item>BankTransactionClaims stays the single duplicate lock of the financial effect (the source's final step).</item>
/// </list>
/// </summary>
public sealed partial class FinanceBankConfirmationServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IFinancePermissionPort permissions,
    IAuditEventCollector audit,
    ICorrelationContext correlation,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null) : IFinanceBankConfirmationServiceV1
{
    internal const string RecordCommand = "finance.bank-confirmation.record.v1";
    internal const string DecideCommand = "finance.bank-confirmation.decide.v1";
    internal const string ReopenCommand = "finance.bank-confirmation.reopen-reuse.v1";
    internal const string RevokeCommand = "finance.bank-confirmation.revoke.v1";
    private const string EntityType = "Finance.BankConfirmation";
    private const int ReferenceMaximumLength = 64;
    private const int ReasonMaximumLength = 1000;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinanceBankConfirmationResultV1> RecordAsync(FinanceContext context, CommandMetadata metadata,
        RecordFinanceBankConfirmationV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!Same(context)) return Refused(CommandOutcome.Denied);
        if (request is null || request.ConfirmationId == Guid.Empty || request.SourceId == Guid.Empty || request.BankAccountId == Guid.Empty
            || !Enum.IsDefined(request.SourceKind) || request.TransactionOn == default || request.LineNo is <= 0
            || NormalizeReference(request.ReferenceNo) is not { } reference
            || (request.SimilarReason is { } given && !Text(given.Trim(), ReasonMaximumLength)))
            return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new
        {
            Command = RecordCommand, request.ConfirmationId, Kind = request.SourceKind.ToString(), request.SourceId, request.BankAccountId,
            Reference = reference, request.LineNo, request.TransactionOn, request.RequestReuse, request.Amount,
            Direction = request.Direction?.ToString(), SimilarReason = request.SimilarReason?.Trim(),
        });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, RecordCommand, keyHash, payload, cancellationToken) is { } replay) return replay;
            var legs = await FinanceBankSourceFactsV1.LegsAsync(database, context.CompanyId, request.SourceKind, request.SourceId,
                (request.BankAccountId, request.TransactionOn, request.Amount, request.Direction), cancellationToken);
            if (legs is null) return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.SourceNotFound);
            if (legs.SingleOrDefault(x => x.Facts.BankAccountId == request.BankAccountId) is not { } leg)
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.SourceNotBank);
            if (await RefusalAsync(context, leg.RecordAction, cancellationToken) is { } refusal) return Refused(refusal);
            if (await database.BankConfirmations.AsNoTracking().AnyAsync(x => x.Id == request.ConfirmationId, cancellationToken))
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.RequestInvalid);
            if (await ClaimedAsync(leg.Facts, cancellationToken))
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.SourceFinal);
            if (leg.Facts.TransactionOn != request.TransactionOn)
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.DateMismatch);
            var open = await database.BankConfirmations.AsNoTracking()
                .Where(x => x.SourceKind == (int)request.SourceKind && x.SourceId == request.SourceId && x.BankAccountId == request.BankAccountId
                    && x.Status != FinanceBankConfirmationStatuses.Rejected)
                .ToListAsync(cancellationToken);
            if (open.Any(x => x.Status == FinanceBankConfirmationStatuses.Recorded || SameFacts(x, leg.Facts)))
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.LegOpen);
            // Item 3: the bank's reuse is never asked while another record of the number still has a live source; inceleme:
            // nor for a number with no earlier confirmed use (a fresh number is entered plainly, so it meets the plain rules).
            var useSequence = 0;
            if (request.RequestReuse)
            {
                if (await LiveUseAsync(request.BankAccountId, reference, request.LineNo, null, cancellationToken))
                    return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberLive);
                if (!await EarlierUseAsync(request.BankAccountId, reference, request.LineNo, cancellationToken))
                    return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.ReuseNotNeeded);
                useSequence = 1 + (await database.BankConfirmations.AsNoTracking()
                    .Where(x => x.BankAccountId == request.BankAccountId && x.ReferenceNo == reference && x.LineNo == request.LineNo)
                    .MaxAsync(x => (int?)x.UseSequence, cancellationToken) ?? 0);
            }
            if (!request.RequestReuse && await NumberRefusalAsync(request.BankAccountId, reference, request.LineNo, null, cancellationToken) is { } used)
                return Refused(CommandOutcome.ValidationFailed, used);
            // FNS-D291: another line of the same number, or a look-alike number, with the same amount and direction needs a reason.
            var similarReason = request.SimilarReason?.Trim();
            if (similarReason is null && await LookAlikeSameMoneyAsync(request.BankAccountId, reference, request.LineNo, leg.Facts, cancellationToken))
                // Review P3-5: a missing reason is a validation refusal (422), not a concurrency conflict; the client already
                // reads a ValidationFailed answer on 422 with its code.
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.SimilarReasonRequired);

            var now = clock.GetUtcNow();
            var row = new FinanceBankConfirmationRow
            {
                Id = request.ConfirmationId, CompanyId = context.CompanyId, Version = 1, SourceKind = (int)request.SourceKind,
                SourceId = request.SourceId, BankAccountId = leg.Facts.BankAccountId, CurrencyId = leg.Facts.CurrencyId,
                AmountText = leg.Facts.Amount, TransactionOn = leg.Facts.TransactionOn, Direction = (int)leg.Facts.Direction,
                ReferenceNo = reference, LineNo = request.LineNo, Status = FinanceBankConfirmationStatuses.Recorded,
                ReuseRequested = request.RequestReuse, RecordedBy = context.ActorId, RecordedAtUtc = now,
                UseSequence = useSequence, LooseKey = LooseKeyOf(reference), SimilarReason = similarReason,
            };
            database.BankConfirmations.Add(row);
            return await CompleteAsync(context, metadata, RecordCommand, keyHash, payload, row, leg.RecordAction, "{}",
                "finance.bank-confirmation.recorded.v1", "Record", "Banka işlem numarası girildi.", now, cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceBankConfirmationCodesV1.Unavailable)),
            auditOwner, cancellationToken, successful: result => result.Outcome == CommandOutcome.Succeeded && !result.Replayed);
    }

    public async Task<FinanceBankConfirmationResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceBankConfirmationV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!Same(context)) return Refused(CommandOutcome.Denied);
        if (request is null || request.ConfirmationId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected))
            return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.RequestInvalid);
        var reason = request.Reason?.Trim();
        if (!request.Confirm && !Text(reason, ReasonMaximumLength))
            return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.ReasonRequired);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = DecideCommand, request.ConfirmationId, Expected = expected, request.Confirm, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, DecideCommand, keyHash, payload, cancellationToken) is { } replay) return replay;
            var row = await database.BankConfirmations.SingleOrDefaultAsync(x => x.Id == request.ConfirmationId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NotFound);
            var decide = KindActions((FinanceBankSourceV1)row.SourceKind).Decide;
            if (await RefusalAsync(context, decide, cancellationToken) is { } refusal) return Refused(refusal);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            if (row.Status != FinanceBankConfirmationStatuses.Recorded)
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.StateInvalid);
            if (await PeopleRefusalAsync(row, context.ActorId, cancellationToken) is { } people) return people;
            var before = JsonSerializer.Serialize(Present(row, false, []), Json);
            var now = clock.GetUtcNow();
            string? conflict = null;
            if (request.Confirm)
            {
                if (row.ReuseRequested && !row.ReuseOpened)
                    return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.StateInvalid);
                var legs = await FinanceBankSourceFactsV1.LegsAsync(database, row.CompanyId, (FinanceBankSourceV1)row.SourceKind, row.SourceId,
                    (row.BankAccountId, row.TransactionOn, row.AmountText, (FinanceBankDirectionV1)row.Direction), cancellationToken);
                if (legs?.SingleOrDefault(x => x.Facts.BankAccountId == row.BankAccountId) is not { } leg || !SameFacts(row, leg.Facts))
                    return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.Stale);
                // S02 extra item 4: a number another record confirmed first rejects this one openly (never left pending).
                // inceleme-c: a reuse is confirmed only while its earlier confirmed use still exists (a revoked one is gone).
                conflict = row.ReuseOpened
                    ? await LiveUseAsync(row.BankAccountId, row.ReferenceNo, row.LineNo, row.Id, cancellationToken)
                        ? FinanceBankConfirmationCodesV1.NumberLive
                        : !await EarlierUseAsync(row.BankAccountId, row.ReferenceNo, row.LineNo, cancellationToken)
                            ? FinanceBankConfirmationCodesV1.ReuseNotNeeded : null
                    : await NumberRefusalAsync(row.BankAccountId, row.ReferenceNo, row.LineNo, row.Id, cancellationToken);
            }

            row.Version++;
            row.DecidedBy = context.ActorId;
            row.DecidedAtUtc = now;
            if (request.Confirm && conflict is null)
            {
                row.Status = FinanceBankConfirmationStatuses.Confirmed;
            }
            else
            {
                row.Status = FinanceBankConfirmationStatuses.Rejected;
                row.RejectionReason = conflict is null ? reason : "Bu banka numarası başka bir kayıtta kullanıldı.";
            }

            if (row.Status == FinanceBankConfirmationStatuses.Rejected && row.SourceKind == (int)FinanceBankSourceV1.TreasuryTransfer)
                await ReleaseVirmanLegsAsync(context, metadata, row, now, cancellationToken);
            var result = await CompleteAsync(context, metadata, DecideCommand, keyHash, payload, row, decide, before,
                row.Status == FinanceBankConfirmationStatuses.Confirmed ? "finance.bank-confirmation.confirmed.v1" : "finance.bank-confirmation.rejected.v1",
                row.Status == FinanceBankConfirmationStatuses.Confirmed ? "Confirm" : "Reject",
                row.Status == FinanceBankConfirmationStatuses.Confirmed ? "Banka hesabında görüldü." : row.RejectionReason!, now, cancellationToken);
            return conflict is null || result.Outcome != CommandOutcome.Succeeded
                ? result
                : result with { Outcome = CommandOutcome.ValidationFailed, Code = conflict };
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceBankConfirmationCodesV1.Unavailable)),
            auditOwner, cancellationToken, successful: result => result.Resource is not null && !result.Replayed);
    }

    public async Task<FinanceBankConfirmationResultV1> ReopenForReuseAsync(FinanceContext context, CommandMetadata metadata,
        ReopenFinanceBankConfirmationForReuseV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!Same(context)) return Refused(CommandOutcome.Denied);
        if (request is null || request.ConfirmationId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected))
            return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.RequestInvalid);
        var reason = request.Reason?.Trim();
        if (!Text(reason, ReasonMaximumLength)) return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.ReasonRequired);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = ReopenCommand, request.ConfirmationId, Expected = expected, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, ReopenCommand, keyHash, payload, cancellationToken) is { } replay) return replay;
            var row = await database.BankConfirmations.SingleOrDefaultAsync(x => x.Id == request.ConfirmationId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NotFound);
            var decide = KindActions((FinanceBankSourceV1)row.SourceKind).Decide;
            if (await RefusalAsync(context, decide, cancellationToken) is { } refusal) return Refused(refusal);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            if (row.Status != FinanceBankConfirmationStatuses.Recorded || !row.ReuseRequested || row.ReuseOpened)
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.StateInvalid);
            if (await PeopleRefusalAsync(row, context.ActorId, cancellationToken) is { } people) return people;
            if (await LiveUseAsync(row.BankAccountId, row.ReferenceNo, row.LineNo, row.Id, cancellationToken))
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberLive);
            if (!await EarlierUseAsync(row.BankAccountId, row.ReferenceNo, row.LineNo, cancellationToken))
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.ReuseNotNeeded);
            var before = JsonSerializer.Serialize(Present(row, false, []), Json);
            var now = clock.GetUtcNow();
            row.Version++;
            row.ReuseOpened = true;
            row.ReuseReason = reason;
            row.ReuseOpenedBy = context.ActorId;
            return await CompleteAsync(context, metadata, ReopenCommand, keyHash, payload, row, decide, before,
                "finance.bank-confirmation.reuse-opened.v1", "ReopenReuse", reason!, now, cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceBankConfirmationCodesV1.Unavailable)),
            auditOwner, cancellationToken, successful: result => result.Outcome == CommandOutcome.Succeeded && !result.Replayed);
    }

    public async Task<FinanceBankConfirmationResultV1> RevokeAsync(FinanceContext context, CommandMetadata metadata,
        RevokeFinanceBankConfirmationV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (!Same(context)) return Refused(CommandOutcome.Denied);
        if (request is null || request.ConfirmationId == Guid.Empty || !TryVersion(request.ExpectedVersion, out var expected))
            return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.RequestInvalid);
        var reason = request.Reason?.Trim();
        if (!Text(reason, ReasonMaximumLength)) return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.ReasonRequired);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = RevokeCommand, request.ConfirmationId, Expected = expected, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database, async () =>
        {
            if (await ReplayAsync(context, RevokeCommand, keyHash, payload, cancellationToken) is { } replay) return replay;
            var row = await database.BankConfirmations.SingleOrDefaultAsync(x => x.Id == request.ConfirmationId, cancellationToken);
            if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NotFound);
            var decide = KindActions((FinanceBankSourceV1)row.SourceKind).Decide;
            if (await RefusalAsync(context, decide, cancellationToken) is { } refusal) return Refused(refusal);
            if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
            if (row.Status != FinanceBankConfirmationStatuses.Confirmed)
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.StateInvalid);
            if (await PeopleRefusalAsync(row, context.ActorId, cancellationToken) is { } people) return people;
            // The source took its bank effect with this number: the claim stands, so the confirmation stands too.
            if (await database.BankTransactionClaims.AsNoTracking().AnyAsync(x => x.EvidenceId == row.Id, cancellationToken)
                || await ClaimedAsync(new FinanceBankTransactionRequestV1(row.CompanyId, row.BankAccountId, row.CurrencyId, row.AmountText,
                    row.TransactionOn, (FinanceBankDirectionV1)row.Direction, (FinanceBankSourceV1)row.SourceKind, row.SourceId), cancellationToken))
                return Refused(CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.RevokeFinal);
            var before = JsonSerializer.Serialize(Present(row, false, []), Json);
            var now = clock.GetUtcNow();
            row.Version++;
            row.Status = FinanceBankConfirmationStatuses.Rejected;
            row.RejectionReason = reason;
            row.RevokedBy = context.ActorId;
            row.RevokedAtUtc = now;
            return await CompleteAsync(context, metadata, RevokeCommand, keyHash, payload, row, decide, before,
                "finance.bank-confirmation.revoked.v1", "Revoke", reason!, now, cancellationToken);
        }, () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceBankConfirmationCodesV1.Unavailable)),
            auditOwner, cancellationToken, successful: result => result.Outcome == CommandOutcome.Succeeded && !result.Replayed);
    }

    public async Task<FinanceBankConfirmationReadResultV1<IReadOnlyList<FinanceBankConfirmationViewV1>>> ListAsync(FinanceContext context,
        FinanceBankSourceV1? sourceKind, Guid? sourceId, CancellationToken cancellationToken)
    {
        if (!Same(context)) return new(ReadOutcome.Denied, null);
        var allowed = new HashSet<int>();
        foreach (var kind in Enum.GetValues<FinanceBankSourceV1>().Where(x => sourceKind is null || x == sourceKind))
        {
            var (record, decide) = KindActions(kind);
            var a = await CheckAsync(context, record, cancellationToken);
            var b = await CheckAsync(context, decide, cancellationToken);
            if (a == PermissionDecision.Unavailable || b == PermissionDecision.Unavailable) return new(ReadOutcome.Unavailable, null);
            if (a == PermissionDecision.Allowed || b == PermissionDecision.Allowed) allowed.Add((int)kind);
        }

        if (allowed.Count == 0) return new(ReadOutcome.Denied, null);
        var rows = await database.BankConfirmations.AsNoTracking()
            .Where(x => allowed.Contains(x.SourceKind) && (sourceId == null || x.SourceId == sourceId))
            .OrderByDescending(x => x.RecordedAtUtc).ThenBy(x => x.Id).Take(500).ToListAsync(cancellationToken);
        var views = new List<FinanceBankConfirmationViewV1>(rows.Count);
        foreach (var row in rows) views.Add(await ViewAsync(row, cancellationToken));
        return new(ReadOutcome.Found, views);
    }

    // ---- rules ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The bank number as stored: every white space removed (NBSP included), then ASCII letters, digits and - / . _ only, upper
    /// case; null when unusable. inceleme: any other character (Cyrillic look-alikes, full-width digits, Turkish ı/İ) makes the
    /// number unusable BEFORE case folding, so no culture maps two typed numbers onto one.
    /// </summary>
    internal static string? NormalizeReference(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var compact = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (compact.Length is 0 or > ReferenceMaximumLength || !compact.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/' or '.' or '_'))
            return null;
        return compact.ToUpperInvariant();
    }

    /// <summary>
    /// inceleme: the stored number without separators and leading zeros (look-alike detection only).
    /// kural FNS-D291: numbers that differ only in separators or leading zeros (DEK-500, DEK500,
    /// 0DEK-500) are not refused on the look-alike alone; the confirmer is warned, and with the same amount and direction the recorder
    /// first gives a reason (<see cref="LookAlikeSameMoneyAsync"/>).
    /// </summary>
    internal static string LooseKeyOf(string reference)
    {
        var bare = new string(reference.Where(c => c is not ('-' or '/' or '.' or '_')).ToArray()).TrimStart('0');
        return bare.Length == 0 ? "0" : bare;
    }

    /// <summary>
    /// The bank transaction identity the evidence gives the claim: the number with its bulk line (one identity per number), and
    /// inceleme: the use sequence kept apart (0 adds nothing; the bank's n-th reuse adds "#USE:n"), so the ordinary use of a
    /// number always claims the same identity whoever enters it and however it was typed.
    /// </summary>
    internal static string Identity(FinanceBankConfirmationRow row) =>
        NumberIdentity(row.ReferenceNo, row.LineNo)
        + (row.UseSequence > 0 ? "#USE:" + row.UseSequence.ToString(CultureInfo.InvariantCulture) : string.Empty);

    private static string NumberIdentity(string reference, int? lineNo) =>
        "BANKNO:" + reference + (lineNo is { } line ? "#L" + line.ToString(CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>
    /// S02 items 2 and extra 1: another standing record (recorded or confirmed) of the number on the account refuses it; with a
    /// line only other lines of a bulk slip pass; with and without a line is refused. A claim made by any other evidence with the
    /// same identity also refuses it (read only: the claim stays the lock of the financial effect).
    /// </summary>
    private async Task<string?> NumberRefusalAsync(Guid bankAccountId, string reference, int? lineNo, Guid? self, CancellationToken token)
    {
        var standing = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.BankAccountId == bankAccountId && x.ReferenceNo == reference && x.Status != FinanceBankConfirmationStatuses.Rejected
                && (self == null || x.Id != self))
            .Select(x => new { x.LineNo, x.Status }).ToListAsync(token);
        return NumberDecision([.. standing.Select(x => (x.LineNo, x.Status))], lineNo, self is not null)
            ?? (await ClaimedNumberAsync(bankAccountId, reference, lineNo, token) ? FinanceBankConfirmationCodesV1.NumberUsed : null);
    }

    /// <summary>
    /// inceleme: the number's decision table over the other standing records (recorded or confirmed) of the account's number.
    /// At confirmation time (<paramref name="atConfirmation"/>) only the confirmed ones count (the first confirmed wins). A record
    /// with and the other without a line: line mismatch; the same line (or both without): used; another line of a bulk slip: free.
    /// </summary>
    internal static string? NumberDecision(IReadOnlyList<(int? LineNo, int Status)> standing, int? lineNo, bool atConfirmation)
    {
        var counted = atConfirmation ? standing.Where(x => x.Status == FinanceBankConfirmationStatuses.Confirmed).ToList() : [.. standing];
        if (counted.Any(x => x.LineNo is null != lineNo is null)) return FinanceBankConfirmationCodesV1.LineMismatch;
        if (counted.Any(x => x.LineNo == lineNo)) return FinanceBankConfirmationCodesV1.NumberUsed;
        return null;
    }

    /// <summary>
    /// FNS-D291: another standing (recorded or confirmed) record on the account with the same number on another line,
    /// or a look-alike number, whose amount and direction equal these facts.
    /// </summary>
    private async Task<bool> LookAlikeSameMoneyAsync(Guid bankAccountId, string reference, int? lineNo, FinanceBankTransactionRequestV1 facts,
        CancellationToken token)
    {
        var loose = LooseKeyOf(reference);
        var others = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.BankAccountId == bankAccountId && x.Status != FinanceBankConfirmationStatuses.Rejected
                && ((x.ReferenceNo == reference && x.LineNo != lineNo) || (x.LooseKey == loose && x.ReferenceNo != reference)))
            .Select(x => new { x.AmountText, x.Direction }).ToListAsync(token);
        return others.Any(x => x.Direction == (int)facts.Direction && SameAmount(x.AmountText, facts.Amount));
    }

    /// <summary>A claim (by any evidence) of the number's ordinary use on the account.</summary>
    private Task<bool> ClaimedNumberAsync(Guid bankAccountId, string reference, int? lineNo, CancellationToken token)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(NumberIdentity(reference, lineNo))));
        return database.BankTransactionClaims.AsNoTracking().AnyAsync(x => x.BankAccountId == bankAccountId && x.IdentityHash == hash, token);
    }

    /// <summary>inceleme: the number (and line) has an earlier confirmed use on the account, or a claim of its ordinary use.</summary>
    private async Task<bool> EarlierUseAsync(Guid bankAccountId, string reference, int? lineNo, CancellationToken token) =>
        await database.BankConfirmations.AsNoTracking().AnyAsync(x => x.BankAccountId == bankAccountId && x.ReferenceNo == reference
            && x.LineNo == lineNo && x.Status == FinanceBankConfirmationStatuses.Confirmed, token)
        || await ClaimedNumberAsync(bankAccountId, reference, lineNo, token);

    /// <summary>
    /// inceleme / P2-N1: the actor recorded the number, or prepared, revised or recorded the source the number proves (never its
    /// confirmer) — refused as the two-person rule's (Denied, actor excluded). S02 delta (b): a source whose people cannot be read
    /// is not "the actor's own": the decision is unavailable (503, nothing written), fail closed without a wrong reason.
    /// </summary>
    private async Task<FinanceBankConfirmationResultV1?> PeopleRefusalAsync(FinanceBankConfirmationRow row, string actor, CancellationToken token)
    {
        if (WorkInboxRulesV1.SameUser(row.RecordedBy, actor)) return Refused(CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded);
        var people = await FinanceBankSourceFactsV1.PeopleAsync(database, row.CompanyId, (FinanceBankSourceV1)row.SourceKind, row.SourceId, token);
        if (people is null) return Refused(CommandOutcome.Unavailable);
        return people.Any(person => WorkInboxRulesV1.SameUser(person, actor))
            ? Refused(CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded)
            : null;
    }

    /// <summary>
    /// S02 (A): a virman's rejection releases both legs at once. The other leg's record of the same (not yet committed) virman is
    /// rejected in the same save, pending or confirmed, unless its number was already claimed by a commit; each change is audited.
    /// </summary>
    private async Task ReleaseVirmanLegsAsync(FinanceContext context, CommandMetadata metadata, FinanceBankConfirmationRow rejected, DateTimeOffset now,
        CancellationToken token)
    {
        var siblings = await database.BankConfirmations.Where(x => x.SourceKind == rejected.SourceKind && x.SourceId == rejected.SourceId
            && x.Id != rejected.Id && (x.Status == FinanceBankConfirmationStatuses.Recorded || x.Status == FinanceBankConfirmationStatuses.Confirmed))
            .ToListAsync(token);
        foreach (var sibling in siblings)
        {
            if (await database.BankTransactionClaims.AsNoTracking().AnyAsync(x => x.EvidenceId == sibling.Id, token)) continue;
            var before = JsonSerializer.Serialize(Present(sibling, false, []), Json);
            sibling.Version++;
            sibling.Status = FinanceBankConfirmationStatuses.Rejected;
            sibling.DecidedBy = context.ActorId;
            sibling.DecidedAtUtc = now;
            sibling.RejectionReason = "Virmanın diğer bacağı reddedildi.";
            audit.Enqueue(new AuditEventDraft(context.CompanyId, "finance.bank-confirmation.rejected.v1", EntityType, sibling.Id.ToString("D"),
                "Reject", sibling.Version - 1, sibling.Version, AuditActorTypes.User, context.ActorId,
                FinancePermissionPort.NameOf(FinanceAction.CommitCashTransfer) ?? string.Empty,
                (permissions as FinancePermissionPort)?.RoleCodesOf(FinanceAction.CommitCashTransfer) ?? [], before,
                JsonSerializer.Serialize(Present(sibling, false, []), Json), sibling.RejectionReason, null, AuditAiInvolvement.None, null,
                correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent, context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        }
    }

    /// <summary>Item 3: another non-rejected record of this account, number and line whose source still stands.</summary>
    private async Task<bool> LiveUseAsync(Guid bankAccountId, string reference, int? lineNo, Guid? self, CancellationToken token)
    {
        var others = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.BankAccountId == bankAccountId && x.ReferenceNo == reference && x.LineNo == lineNo
                && x.Status != FinanceBankConfirmationStatuses.Rejected && (self == null || x.Id != self))
            .Select(x => new { x.SourceKind, x.SourceId }).ToListAsync(token);
        foreach (var other in others)
            if (await FinanceBankSourceFactsV1.IsLiveAsync(database, (FinanceBankSourceV1)other.SourceKind, other.SourceId, token)) return true;
        return false;
    }

    private Task<bool> ClaimedAsync(FinanceBankTransactionRequestV1 facts, CancellationToken token) =>
        database.BankTransactionClaims.AsNoTracking().AnyAsync(x => x.SourceKind == (int)facts.SourceKind && x.SourceId == facts.SourceId
            && x.BankAccountId == facts.BankAccountId, token);

    internal static bool SameFacts(FinanceBankConfirmationRow row, FinanceBankTransactionRequestV1 facts) =>
        row.CompanyId == facts.CompanyId && row.SourceKind == (int)facts.SourceKind && row.SourceId == facts.SourceId
        && row.BankAccountId == facts.BankAccountId && row.CurrencyId == facts.CurrencyId && SameAmount(row.AmountText, facts.Amount)
        && row.TransactionOn == facts.TransactionOn && row.Direction == (int)facts.Direction;

    /// <summary>The same exact amount whatever its trailing fraction zeros (a virman leg is typed before the virman exists).</summary>
    private static bool SameAmount(string left, string right) =>
        left == right || (decimal.TryParse(left, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var a)
            && decimal.TryParse(right, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var b) && a == b);

    /// <summary>The source kind's own names: (record side, approve side). Must equal the legs' actions.</summary>
    internal static (FinanceAction Record, FinanceAction Decide) KindActions(FinanceBankSourceV1 kind) => kind switch
    {
        FinanceBankSourceV1.Receipt => (FinanceAction.Record, FinanceAction.ApproveRecordedReceipt),
        FinanceBankSourceV1.ManualPayment => (FinanceAction.RecordManualBankPayment, FinanceAction.ApproveManualBankPayment),
        FinanceBankSourceV1.ExpensePayment => (FinanceAction.RecordExpensePayment, FinanceAction.ApproveExpensePayment),
        FinanceBankSourceV1.TreasuryTransfer => (FinanceAction.CommitCashTransfer, FinanceAction.CommitCashTransfer),
        FinanceBankSourceV1.CreditMovement => (FinanceAction.ProposeCredit, FinanceAction.ApproveCredit),
        FinanceBankSourceV1.InstrumentCollection => (FinanceAction.CollectCustomerInstrument, FinanceAction.CollectCustomerInstrument),
        FinanceBankSourceV1.GivenInstrumentPayment => (FinanceAction.PayGivenInstrument, FinanceAction.PayGivenInstrument),
        FinanceBankSourceV1.EmployeeAdvanceMovement => (FinanceAction.RecordExpensePayment, FinanceAction.ApproveExpensePayment),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // ---- plumbing ---------------------------------------------------------------------------------------------------------

    private async Task<FinanceBankConfirmationResultV1> CompleteAsync(FinanceContext context, CommandMetadata metadata, string command,
        string keyHash, string payload, FinanceBankConfirmationRow row, FinanceAction action, string before, string eventName,
        string auditAction, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var view = await ViewAsync(row, cancellationToken);
        var result = new FinanceBankConfirmationResultV1(CommandOutcome.Succeeded, view, null, false, context.CorrelationId);
        database.BankConfirmationCommands.Add(new FinanceBankConfirmationCommandRow
        {
            Id = Guid.NewGuid(), CompanyId = context.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = context.ActorId,
            PayloadHash = payload, ResultJson = JsonSerializer.Serialize(result, Json), CorrelationId = context.CorrelationId, RecordedAtUtc = now,
        });
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventName, EntityType, row.Id.ToString("D"), auditAction,
            row.Version == 1 ? null : row.Version - 1, row.Version, AuditActorTypes.User, context.ActorId,
            FinancePermissionPort.NameOf(action) ?? string.Empty, (permissions as FinancePermissionPort)?.RoleCodesOf(action) ?? [], before, JsonSerializer.Serialize(view, Json),
            reason, null, AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent,
            context.CorrelationId, context.CausationId, metadata.IdempotencyKey));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (!FinanceTreasuryTransaction.RequiresFullRollback(database))
        {
            database.ChangeTracker.Clear();
            return Refused(CommandOutcome.VersionConflict);
        }

        return result;
    }

    private async Task<FinanceBankConfirmationViewV1> ViewAsync(FinanceBankConfirmationRow row, CancellationToken token)
    {
        var legs = await FinanceBankSourceFactsV1.LegsAsync(database, row.CompanyId, (FinanceBankSourceV1)row.SourceKind, row.SourceId,
            (row.BankAccountId, row.TransactionOn, row.AmountText, (FinanceBankDirectionV1)row.Direction), token);
        var stale = legs?.SingleOrDefault(x => x.Facts.BankAccountId == row.BankAccountId) is not { } leg || !SameFacts(row, leg.Facts);
        var earlier = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.BankAccountId == row.BankAccountId && x.ReferenceNo == row.ReferenceNo && x.Id != row.Id)
            .OrderBy(x => x.RecordedAtUtc).ThenBy(x => x.Id).ToListAsync(token);
        var similar = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.BankAccountId == row.BankAccountId && x.LooseKey == row.LooseKey && x.ReferenceNo != row.ReferenceNo && x.Id != row.Id)
            .OrderBy(x => x.RecordedAtUtc).ThenBy(x => x.Id).Take(50).ToListAsync(token);
        return Present(row, stale, [.. earlier.Select(x => new FinanceBankConfirmationEarlierUseV1(x.Id, (FinanceBankSourceV1)x.SourceKind,
            x.SourceId, x.LineNo, x.TransactionOn, x.AmountText, (FinanceBankDirectionV1)x.Direction, (FinanceBankConfirmationStatusV1)x.Status,
            x.ReuseOpened))], [.. similar.Select(x => new FinanceBankConfirmationSimilarUseV1(x.Id, x.ReferenceNo, (FinanceBankSourceV1)x.SourceKind,
            x.SourceId, x.LineNo, x.TransactionOn, x.AmountText, (FinanceBankDirectionV1)x.Direction, (FinanceBankConfirmationStatusV1)x.Status))],
            await SourcePendingAsync(database, row, token));
    }

    private static FinanceBankConfirmationViewV1 Present(FinanceBankConfirmationRow row, bool stale,
        IReadOnlyList<FinanceBankConfirmationEarlierUseV1> earlier, IReadOnlyList<FinanceBankConfirmationSimilarUseV1>? similar = null,
        bool sourcePending = false) =>
        new(row.Id, row.Version.ToString(CultureInfo.InvariantCulture), (FinanceBankSourceV1)row.SourceKind, row.SourceId, row.BankAccountId,
            row.CurrencyId, row.AmountText, row.TransactionOn, (FinanceBankDirectionV1)row.Direction, row.ReferenceNo, row.LineNo,
            (FinanceBankConfirmationStatusV1)row.Status, row.ReuseOpened, row.ReuseReason, row.ReuseOpenedBy, row.RecordedBy, row.RecordedAtUtc,
            row.DecidedBy, row.DecidedAtUtc, row.RejectionReason, stale, earlier, row.UseSequence, similar ?? [], row.RevokedBy, row.RevokedAtUtc,
            row.SimilarReason, sourcePending);

    /// <summary>
    /// proje kuralı virman decision (b): a virman number entered before the virman exists says so ("virman kaydı henüz yok");
    /// it may still be confirmed (S02 (A): both legs are confirmed before the commit), and another person rejects or revokes it.
    /// </summary>
    internal static async Task<bool> SourcePendingAsync(FinanceDbContext db, FinanceBankConfirmationRow row, CancellationToken token) =>
        row.SourceKind switch
        {
            (int)FinanceBankSourceV1.TreasuryTransfer => !await db.CashTransfers.AsNoTracking().AnyAsync(x => x.Id == row.SourceId, token),
            // FNS-D258: a bank advance movement's number is entered before the movement is recorded, as a virman leg's.
            (int)FinanceBankSourceV1.EmployeeAdvanceMovement => !await db.EmployeeAdvanceMovements.AsNoTracking()
                .AnyAsync(x => x.Id == row.SourceId, token),
            _ => false,
        };

    private async Task<FinanceBankConfirmationResultV1?> ReplayAsync(FinanceContext context, string command, string keyHash, string payload,
        CancellationToken cancellationToken)
    {
        var prior = await database.BankConfirmationCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null) return null;
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return Refused(CommandOutcome.IdempotencyConflict);
        try
        {
            return (JsonSerializer.Deserialize<FinanceBankConfirmationResultV1>(prior.ResultJson, Json) ?? throw new JsonException()) with { Replayed = true };
        }
        catch (JsonException)
        {
            return Refused(CommandOutcome.Unavailable, FinanceBankConfirmationCodesV1.Unavailable);
        }
    }

    private async Task<CommandOutcome?> RefusalAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken) =>
        await CheckAsync(context, action, cancellationToken) switch
        {
            PermissionDecision.Allowed => null,
            PermissionDecision.Unavailable => CommandOutcome.Unavailable,
            _ => CommandOutcome.Denied,
        };

    private async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return PermissionDecision.Denied;
        var decision = await permissions.CheckAsync(context, action, null, cancellationToken);
        return Same(context) ? decision : PermissionDecision.Denied;
    }

    private bool Same(FinanceContext context) => context is not null && company.IsResolved && company.CompanyId == context.CompanyId
        && context.CompanyId != Guid.Empty && user.IsAuthenticated && user.UserId == context.ActorId
        && user.CanAccessCompany(context.CompanyId) && Text(context.ActorId, 128) && Text(context.CorrelationId, 128)
        && (context.CausationId is null || Text(context.CausationId, 128));

    private static bool TryVersion(string? text, out long version) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1
        && string.Equals(version.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);

    private static string Hash(object payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim() && !value.Any(char.IsControl);

    private static FinanceBankConfirmationResultV1 Refused(CommandOutcome outcome, string? code = null) => new(outcome, null, code);
}

/// <summary>
/// S02: the production <see cref="IFinanceBankTransactionEvidenceV1"/>. A bank leg is proven only by a CONFIRMED confirmation
/// of that leg whose frozen facts equal the facts the source asks for now (a changed source is not proven). The identity is the
/// confirmed bank number (with its bulk line and reuse mark), so BankTransactionClaims refuses the number's second use.
/// </summary>
public sealed class FinanceBankTransactionEvidenceIssuerV1(FinanceDbContext database) : IFinanceBankTransactionEvidenceV1
{
    public async Task<FinanceVerifiedBankTransactionV1?> ReadVerifiedAsync(FinanceContext context, FinanceBankTransactionRequestV1 request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null || request is null || context.CompanyId != request.CompanyId) return null;
        var rows = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.SourceKind == (int)request.SourceKind && x.SourceId == request.SourceId && x.BankAccountId == request.BankAccountId
                && x.Status == FinanceBankConfirmationStatuses.Confirmed)
            .ToListAsync(cancellationToken);
        var row = rows.Where(x => FinanceBankConfirmationServiceV1.SameFacts(x, request)).OrderByDescending(x => x.DecidedAtUtc).ThenBy(x => x.Id)
            .FirstOrDefault();
        return row is null
            ? null
            : new FinanceVerifiedBankTransactionV1(request, FinanceBankConfirmationServiceV1.Identity(row), row.Id,
                row.Version.ToString(CultureInfo.InvariantCulture), row.DecidedBy);
    }
}
