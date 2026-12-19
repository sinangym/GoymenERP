using System.Buffers.Binary;

namespace GoymenERP.Api.Ai.External;

/// <summary>
/// Removes the metadata of a PNG or JPEG image before it may leave for an external model (AI-D78: an image is checked and
/// released the same way as text). EXIF (camera, GPS position, capture time, device serial), XMP, IPTC, ICC profiles,
/// comments and text chunks never travel; only what draws the picture is kept. The parser is strict and fail-closed: a
/// file it cannot walk to its end returns <c>null</c>, and the caller withholds the image.
/// </summary>
public static class AiImageMetadataStripperV1
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>PNG chunks that draw the image; every other chunk (text, eXIf, iCCP, tIME, private ones) is dropped.</summary>
    private static readonly HashSet<string> PngKeptChunks = new(StringComparer.Ordinal)
    {
        "IHDR", "PLTE", "IDAT", "IEND", "tRNS", "gAMA", "cHRM", "sRGB", "sBIT", "bKGD",
    };

    private const byte JpegMarkerPrefix = 0xFF;
    private const byte StartOfImage = 0xD8;
    private const byte EndOfImage = 0xD9;
    private const byte StartOfScan = 0xDA;
    private const byte FirstApplicationSegment = 0xE0;
    private const byte AdobeApplicationSegment = 0xEE;
    private const byte LastApplicationSegment = 0xEF;
    private const byte Comment = 0xFE;
    private const byte FirstRestartMarker = 0xD0;
    private const byte LastRestartMarker = 0xD7;
    private const byte TemporaryMarker = 0x01;

    /// <summary>The Adobe segment carries only the colour transform flag a CMYK/YCCK decoder needs ("Adobe" + version + flags).</summary>
    private static ReadOnlySpan<byte> AdobeIdentifier => "Adobe"u8;

    /// <summary>The image without its metadata, or <c>null</c> when the media type is not PNG/JPEG or the file is malformed.</summary>
    public static byte[]? Strip(ReadOnlyMemory<byte> content, string? mediaType) => mediaType switch
    {
        "image/png" => StripPng(content.Span),
        "image/jpeg" => StripJpeg(content.Span),
        _ => null,
    };

    private static byte[]? StripPng(ReadOnlySpan<byte> data)
    {
        if (data.Length < PngSignature.Length || !data[..PngSignature.Length].SequenceEqual(PngSignature)) return null;
        using var output = new MemoryStream(data.Length);
        output.Write(PngSignature);
        var position = PngSignature.Length;
        var first = true;
        while (true)
        {
            // length (4) + type (4) + data + crc (4)
            if (data.Length - position < 12) return null;
            var length = BinaryPrimitives.ReadUInt32BigEndian(data[position..]);
            if (length > int.MaxValue || data.Length - position - 12 < (long)length) return null;
            var type = data.Slice(position + 4, 4);
            if (!IsAsciiLetters(type)) return null;
            var name = System.Text.Encoding.ASCII.GetString(type);
            var total = 12 + (int)length;
            if (first && name != "IHDR") return null;
            first = false;
            if (PngKeptChunks.Contains(name)) output.Write(data.Slice(position, total));
            position += total;
            if (name == "IEND") return output.ToArray();
        }
    }

    private static byte[]? StripJpeg(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || data[0] != JpegMarkerPrefix || data[1] != StartOfImage) return null;
        using var output = new MemoryStream(data.Length);
        output.WriteByte(JpegMarkerPrefix);
        output.WriteByte(StartOfImage);
        var position = 2;
        while (true)
        {
            if (data.Length - position < 2 || data[position] != JpegMarkerPrefix) return null;
            // Fill bytes (0xFF repeated) may precede a marker.
            while (position + 1 < data.Length && data[position + 1] == JpegMarkerPrefix) position++;
            if (data.Length - position < 2) return null;
            var marker = data[position + 1];
            if (marker == EndOfImage)
            {
                output.Write(data.Slice(position, 2));
                return output.ToArray();
            }

            if (marker == TemporaryMarker || marker is >= FirstRestartMarker and <= LastRestartMarker || marker == StartOfImage)
                return null;

            if (data.Length - position < 4) return null;
            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 2)..]);
            if (segmentLength < 2 || data.Length - position - 2 < segmentLength) return null;
            var segment = data.Slice(position, 2 + segmentLength);
            var payload = segment[4..];
            var keep = marker switch
            {
                AdobeApplicationSegment => payload.StartsWith(AdobeIdentifier),
                >= FirstApplicationSegment and <= LastApplicationSegment => false,
                Comment => false,
                _ => true,
            };
            if (keep) output.Write(segment);
            position += segment.Length;
            if (marker != StartOfScan) continue;

            // Entropy-coded data runs to the next marker that is neither a stuffed zero nor a restart marker.
            var scanStart = position;
            while (true)
            {
                if (position + 1 >= data.Length) return null;
                if (data[position] == JpegMarkerPrefix)
                {
                    var next = data[position + 1];
                    if (next == 0x00 || next is >= FirstRestartMarker and <= LastRestartMarker)
                    {
                        position += 2;
                        continue;
                    }

                    if (next == JpegMarkerPrefix)
                    {
                        position++;
                        continue;
                    }

                    break;
                }

                position++;
            }

            output.Write(data[scanStart..position]);
        }
    }

    private static bool IsAsciiLetters(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
            if (value is not ((>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z'))) return false;
        return true;
    }
}
