using GoymenERP.Api.Ai.Evaluation;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiEvalHumanReviewReferenceBindingTests
{
    [Theory]
    [InlineData("question")] [InlineData("expected")] [InlineData("gateway")]
    public void Human_marks_cannot_be_attributed_to_changed_question_answer_reference_or_gateway_status(string changed)
    {
        var item = new AiEvalReviewSheetItemV1("SENTETIK-1", AiEvalSetV1.CategoryInformation,
            "SENTETIK question", "SENTETIK reference", AiEvalVerdictV1.Passed, [], "Answered", "SENTETIK answer", null, null);
        var issued = new AiEvalReviewSheetV1(AiEvalHumanReviewV1.Format, "SENTETIK-contract", "SENTETIK-candidate",
            "SENTETIK-seed", 10, 10, [item]);
        var markedItem = item with { HumanVerdict = AiEvalHumanReviewV1.CorrectMark, Note = "SENTETIK note" };
        var marked = issued with { Items = [markedItem] };
        Assert.Equal(1, AiEvalHumanReviewV1.Compare(issued, marked).Sampled);
        markedItem = changed switch
        {
            "question" => markedItem with { Question = "SENTETIK changed" },
            "expected" => markedItem with { ExpectedAnswerSummary = "SENTETIK changed" },
            _ => markedItem with { GatewayStatus = "Unavailable" }
        };
        var failure = Assert.Throws<InvalidDataException>(() => AiEvalHumanReviewV1.Compare(issued, marked with { Items = [markedItem] }));
        Assert.Contains("madde_degisti", failure.Message, StringComparison.Ordinal);
    }
}
