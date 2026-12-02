using System.Text;
using GoymenERP.Modules.Documents.Domain;

namespace GoymenERP.Documents.UnitTests;

public sealed class DocumentRecordEmailContentRulesTests
{
    internal static DocumentRecordEmailEnvelopeV1 Content(Guid company, Guid owner) => new(DocumentRecordEmailContentV1.Format,
        company, "counterparty.party", owner, Guid.NewGuid(), "outgoing", "SENTETIK konu", "SENTETIK metin <script>pasif metindir</script>",
        ["sentetik@example.invalid"], [], new(company, "counterparty.party", owner, "SENTETIK-policy", "1", "SENTETIK-approved-decision"));

    [Fact]
    public void Fixed_passive_kind_is_not_enabled_for_any_existing_generic_upload_owner()
    {
        var bytes = DocumentRecordEmailContentV1.Serialize(Content(Harness.CompanyA, Guid.NewGuid()));
        var name = DocumentFileName.TryCreate("E-posta.goymen-email")!;
        Assert.False(DocumentContentPolicy.Classify(name, DocumentRecordEmailContentV1.ContentType, bytes, 4096).IsAccepted);
        Assert.True(DocumentContentPolicy.Classify(name, DocumentRecordEmailContentV1.ContentType, bytes, 4096, [DocumentFileKind.RecordEmail]).IsAccepted);
        Assert.DoesNotContain(DocumentFileKind.RecordEmail, DocumentContentPolicy.StandardKinds);
        Assert.DoesNotContain(DocumentFileKind.RecordEmail, DocumentContentPolicy.BankStatementImportKinds);
        Assert.False(DocumentContentPolicy.Classify(DocumentFileName.TryCreate("mail.json")!, DocumentRecordEmailContentV1.ContentType,
            bytes, 4096, [DocumentFileKind.RecordEmail]).IsAccepted);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("html")]
    [InlineData("foreign-retention")]
    [InlineData("invalid-address")]
    public void Typed_archive_rejects_arbitrary_json_active_envelopes_and_unbound_retention(string fault)
    {
        var content = Content(Harness.CompanyA, Guid.NewGuid());
        if (fault == "foreign-retention") content = content with { Retention = content.Retention with { CompanyId = Harness.CompanyB } };
        if (fault == "invalid-address") content = content with { Addresses = ["name <sentetik@example.invalid>"] };
        if (fault is "foreign-retention" or "invalid-address")
        { Assert.Throws<ArgumentException>(() => DocumentRecordEmailContentV1.Serialize(content)); return; }
        var json = Encoding.UTF8.GetString(DocumentRecordEmailContentV1.Serialize(content));
        json = fault switch { "unknown" => json.Insert(1, "\"execute\":true,"), "duplicate" => json.Insert(1, "\"format\":\"other\","), _ => "<html><script>execute()</script></html>" };
        Assert.False(DocumentRecordEmailContentV1.IsValidBytes(Encoding.UTF8.GetBytes(json)));
    }
}
