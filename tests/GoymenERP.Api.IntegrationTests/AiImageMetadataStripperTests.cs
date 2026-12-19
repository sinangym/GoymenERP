using System.Text;
using GoymenERP.Api.Ai.External;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AI-D78: image metadata never leaves; only what draws the picture is kept, and a malformed file is withheld.</summary>
public sealed class AiImageMetadataStripperTests
{
    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    public void Metadata_is_removed_and_the_image_equals_the_same_file_written_without_it(string mediaType)
    {
        var (clean, withMetadata) = mediaType == "image/png"
            ? (AiSyntheticImagesV1.Png(), AiSyntheticImagesV1.PngWithMetadata())
            : (AiSyntheticImagesV1.Jpeg(), AiSyntheticImagesV1.JpegWithMetadata());

        var stripped = AiImageMetadataStripperV1.Strip(withMetadata, mediaType);

        Assert.NotNull(stripped);
        Assert.DoesNotContain(AiSyntheticImagesV1.MetadataMarker, Encoding.Latin1.GetString(stripped));
        if (mediaType == "image/png")
        {
            Assert.Equal(clean, stripped);
        }
        else
        {
            // The Adobe colour-transform segment is kept (no personal data, a CMYK decoder needs it); the rest equals the clean file.
            Assert.Contains("Adobe", Encoding.Latin1.GetString(stripped), StringComparison.Ordinal);
            Assert.Equal(clean.Length + 16, stripped.Length);
            Assert.Equal(clean[2..], stripped[18..]);
        }
    }

    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    public void A_file_without_metadata_goes_unchanged(string mediaType)
    {
        var clean = mediaType == "image/png" ? AiSyntheticImagesV1.Png() : AiSyntheticImagesV1.Jpeg();

        Assert.Equal(clean, AiImageMetadataStripperV1.Strip(clean, mediaType));
    }

    [Theory]
    [InlineData("image/png", "empty")]
    [InlineData("image/png", "signature-only")]
    [InlineData("image/png", "truncated")]
    [InlineData("image/png", "no-end")]
    [InlineData("image/jpeg", "empty")]
    [InlineData("image/jpeg", "truncated")]
    [InlineData("image/jpeg", "no-end")]
    [InlineData("image/jpeg", "png-bytes")]
    [InlineData("image/gif", "valid")]
    public void A_file_that_cannot_be_walked_to_its_end_is_withheld(string mediaType, string shape)
    {
        var source = mediaType == "image/jpeg" ? AiSyntheticImagesV1.JpegWithMetadata() : AiSyntheticImagesV1.PngWithMetadata();
        byte[] content = shape switch
        {
            "empty" => [],
            "signature-only" => source[..8],
            "truncated" => source[..(source.Length / 2)],
            "no-end" => source[..^(mediaType == "image/png" ? 12 : 2)],
            "png-bytes" => AiSyntheticImagesV1.Png(),
            "valid" => source,
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };

        Assert.Null(AiImageMetadataStripperV1.Strip(content, mediaType));
    }
}
