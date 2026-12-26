namespace GoymenERP.Modules.Finance.Contracts;

// Finance owns this contract; the train keeps one file (Q-19 küçük paket (a)). The opening cutoff date ("açılış kesim
// tarihi") of the company is defined and approved by two people in Accounting; Finance reads it through this port. A host
// adapter answers it from Accounting's approved definition; until one is registered the Finance default answers
// Unavailable + not_registered, so nothing assumes a date.

public enum FinanceOpeningCutoffDateStatusV1
{
    /// <summary>The company has an approved cutoff date (whether or not an opening journal exists).</summary>
    Found = 1,

    /// <summary>No cutoff date is defined, or the defined one is not approved yet.</summary>
    NotConfigured = 2,

    /// <summary>The definition could not be read; <see cref="FinanceOpeningCutoffDateAnswerV1.UnavailableCode"/> says why.</summary>
    Unavailable = 3,
}

public sealed record FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1 Status, DateOnly? CutoffDate, string? UnavailableCode);

public static class FinanceOpeningCutoffDateUnavailableCodesV1
{
    public const string SourceUnavailable = "source_unavailable";
    public const string NotRegistered = "not_registered";
}

public interface IFinanceOpeningCutoffDateReadPortV1
{
    Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// YOL-D259: the one SQL application lock that serializes Finance's dated writes with the approval
/// that puts an opening cutoff date in force. Finance writes take it Shared in their own transaction; the cutoff approval
/// takes it Exclusive and holds it until commit (transaction owner).
/// </summary>
public static class FinanceOpeningCutoffLockV1
{
    public const string ResourcePrefix = "finance.opening-cutoff:";
    public static string Resource(Guid companyId) => ResourcePrefix + companyId.ToString("D");
}

/// <summary>
/// kural + YOL-D152: geç devir açılış partisi satırının kabul edildiği son gün; Ayarlar'da değer
/// (varsayılan 15 Ocak), koda yazılmaz; NotConfigured/Unavailable → istisna kapalı. Unavailable kodları
/// FinanceOpeningCutoffDateUnavailableCodesV1 ile aynı.
/// </summary>
public enum FinanceOpeningLateTransferDeadlineStatusV1 { Found = 1, NotConfigured = 2, Unavailable = 3 }

/// <param name="SettingsVersion">The version of the setting the day was read from (0: the agreed default, never changed); a day without it cannot be pinned.</param>
public sealed record FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1 Status, DateOnly? LastDay,
    string? UnavailableCode, long? SettingsVersion = null);

public interface IFinanceOpeningLateTransferDeadlineReadPortV1
{
    Task<FinanceOpeningLateTransferDeadlineAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}
