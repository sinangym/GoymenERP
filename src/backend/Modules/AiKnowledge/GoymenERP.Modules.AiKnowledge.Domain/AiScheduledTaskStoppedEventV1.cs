namespace GoymenERP.Modules.AiKnowledge.Domain;

/// <summary>Content-free notification of an immutable scheduled-task stop; no ERP record or AI response is copied.</summary>
public static class AiScheduledTaskStoppedEventV1
{
    public const string SourceName = "ai.scheduled-tasks";
    public const string EventType = "ai.scheduled-task.authority-stopped.v1";
    public const string ReasonCode = "ai_scheduled_task_authority_revoked";
    public const string ReasonText = "Zamanlı görev, geçerli kullanıcı yetkisi bulunmadığı için durduruldu.";
}
public sealed record AiScheduledTaskStoppedPayloadV1(Guid CompanyId, Guid TaskId, long TaskVersion,
    Guid OwnerUserId, string ReasonCode, string ReasonText, DateTimeOffset StoppedAtUtc);
