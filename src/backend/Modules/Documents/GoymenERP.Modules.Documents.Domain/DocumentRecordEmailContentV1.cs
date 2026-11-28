using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Documents.Domain;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DocumentRecordEmailRetentionV1(Guid CompanyId, string OwnerKind, Guid OwnerId,
    string PolicyId, string PolicyVersion, string DecisionReference);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DocumentRecordEmailAttachmentV1(Guid DocumentId, int VersionNo, string Sha256);

/// <summary>Passive correspondence content, not a delivery receipt or executable MIME message. Attachments remain
/// immutable versions in the existing vault; they are never copied into this JSON or loaded by a renderer.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DocumentRecordEmailEnvelopeV1(string Format, Guid CompanyId, string OwnerKind, Guid OwnerId,
    Guid OperationId, string Direction, string Subject, string Body, IReadOnlyList<string> Addresses,
    IReadOnlyList<DocumentRecordEmailAttachmentV1> Attachments, DocumentRecordEmailRetentionV1 Retention);

public static class DocumentRecordEmailContentV1
{
    public const string Format = "goymenerp.record-email.v1";
    public const string ContentType = "application/vnd.goymenerp.record-email+json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };

    public static byte[] Serialize(DocumentRecordEmailEnvelopeV1 value)
    {
        if (!Valid(value)) throw new ArgumentException("Invalid record-email content.", nameof(value));
        return JsonSerializer.SerializeToUtf8Bytes(value, Json);
    }

    public static bool IsValidBytes(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var value = JsonSerializer.Deserialize<DocumentRecordEmailEnvelopeV1>(bytes, Json);
            // The archive accepts only its exact native typed encoding. This also refuses duplicate members,
            // unknown fields, comments, executable/HTML envelopes and alternate nested representations.
            return Valid(value) && bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value, Json));
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException) { return false; }
    }

    public static bool Valid(DocumentRecordEmailEnvelopeV1? value) => value is not null && value.Format == Format
        && value.CompanyId != Guid.Empty && DocumentOwnerLink.TryCreate(value.OwnerKind, value.OwnerId) is not null
        && value.OperationId != Guid.Empty && value.Direction is "outgoing" or "incoming"
        && !string.IsNullOrWhiteSpace(value.Subject) && !value.Subject.Any(char.IsControl)
        && !string.IsNullOrWhiteSpace(value.Body)
        && value.Addresses is { Count: > 0 } && value.Addresses.All(Address)
        && value.Addresses.Distinct(StringComparer.Ordinal).Count() == value.Addresses.Count
        && value.Attachments is not null && value.Attachments.All(x => x is not null && x.DocumentId != Guid.Empty
            && x.VersionNo > 0 && DocumentContentHash.IsWellFormed(x.Sha256))
        && value.Attachments.Select(x => (x.DocumentId, x.VersionNo)).Distinct().Count() == value.Attachments.Count
        && value.Retention is { } policy && ValidRetention(policy, value.CompanyId, value.OwnerKind, value.OwnerId);

    public static bool ValidRetention(DocumentRecordEmailRetentionV1? value, Guid companyId, string ownerKind, Guid ownerId) =>
        value is not null && value.CompanyId == companyId && value.OwnerKind == ownerKind && value.OwnerId == ownerId
        && Token(value.PolicyId) && Token(value.PolicyVersion) && Token(value.DecisionReference);

    private static bool Address(string value) => value is not null && value == value.Trim() && !value.Any(char.IsControl)
        && MailAddress.TryCreate(value, out var address) && address.DisplayName.Length == 0 && address.Address == value;
    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(char.IsControl);
}
