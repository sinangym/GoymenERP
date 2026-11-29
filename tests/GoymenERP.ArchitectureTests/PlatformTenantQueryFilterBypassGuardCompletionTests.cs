using System.Xml.Linq;

namespace GoymenERP.ArchitectureTests;

public sealed partial class PlatformTenantQueryFilterBypassGuardTests
{
    // WP-A4: immutable versioned JSON data packaged with the API, never imported as compiled input.
    private static readonly HashSet<string> ReviewedAiKnowledgeContentPaths = new(StringComparer.Ordinal)
    {
        "..\\..\\..\\contracts\\ai\\decision-index-v1.json",
        "..\\..\\..\\contracts\\ai\\release-knowledge-v1.json"
    };

    private static bool IsReviewedAiKnowledgeContent(string projectPath, XElement item) =>
        string.Equals(projectPath, ApiProjectPath, StringComparison.Ordinal)
        && item.Name == "Content"
        && ReviewedAiKnowledgeContentPaths.Contains(item.Attribute("Include")?.Value ?? string.Empty)
        && item.Attribute("CopyToOutputDirectory")?.Value == "PreserveNewest"
        && item.Attribute("CopyToPublishDirectory")?.Value == "PreserveNewest"
        && item.Attributes().Count() == 3
        && !item.Elements().Any();

    [Theory]
    [InlineData("..\\..\\..\\contracts\\ai\\other.json", "PreserveNewest", false)]
    [InlineData("..\\..\\..\\contracts\\ai\\decision-index-v1.json", "Always", false)]
    [InlineData("..\\..\\..\\contracts\\ai\\decision-index-v1.json", "PreserveNewest", true)]
    public void Knowledge_content_review_is_limited_to_exact_data_paths_and_copy_semantics(
        string path, string publishMode, bool expected)
    {
        var item = new XElement("Content", new XAttribute("Include", path),
            new XAttribute("CopyToOutputDirectory", "PreserveNewest"),
            new XAttribute("CopyToPublishDirectory", publishMode));
        Assert.Equal(expected, IsReviewedAiKnowledgeContent(ApiProjectPath, item));
        item.Add(new XAttribute("Condition", "true"));
        Assert.False(IsReviewedAiKnowledgeContent(ApiProjectPath, item));
    }

    [Theory]
    [InlineData("services.AddScoped<ITool>(provider => new Tool(provider.GetRequiredService<ICompanyContext>()))")]
    [InlineData("services.AddScoped<ITool>(provider => new Tool(provider.GetService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>()))")]
    [InlineData("class Owner(ICompanyContext company) { Task<bool> TryAddAsync() { ArgumentNullException.ThrowIfNull(company)")]
    public void Company_context_consumption_is_not_a_context_registration(string statement)
    {
        Assert.False(IsCompanyContextServiceMutationStatement(statement));
    }
}
