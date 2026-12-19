using System.Buffers.Binary;
using System.Text;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Synthetic PNG and JPEG files built byte by byte for the image egress tests. The metadata values are fake markers
/// (SENTETIK), never a real device, place or person.
/// </summary>
internal static class AiSyntheticImagesV1
{
    public const string MetadataMarker = "SENTETIK-GPS-41.0082N";

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>A 1×1 PNG: IHDR, IDAT and IEND only.</summary>
    public static byte[] Png() => BuildPng(withMetadata: false);

    /// <summary>The same PNG with a text chunk, an eXIf chunk, an ICC profile and a time chunk carrying the marker.</summary>
    public static byte[] PngWithMetadata() => BuildPng(withMetadata: true);

    /// <summary>A minimal JPEG (SOI, DQT, SOF0, DHT, SOS, scan data, EOI).</summary>
    public static byte[] Jpeg() => BuildJpeg(withMetadata: false);

    /// <summary>The same JPEG with APP1 Exif, APP1 XMP, APP2 ICC, APP13 IPTC and a comment carrying the marker, plus an Adobe APP14.</summary>
    public static byte[] JpegWithMetadata() => BuildJpeg(withMetadata: true);

    private static byte[] BuildPng(bool withMetadata)
    {
        using var output = new MemoryStream();
        output.Write(PngSignature);
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, 1);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 8; // bit depth
        header[9] = 2; // colour type RGB
        Chunk(output, "IHDR", header);
        if (withMetadata)
        {
            Chunk(output, "tEXt", Encoding.ASCII.GetBytes("Comment\0" + MetadataMarker));
            Chunk(output, "eXIf", Encoding.ASCII.GetBytes("MM\0*" + MetadataMarker));
            Chunk(output, "iCCP", Encoding.ASCII.GetBytes("profil\0\0" + MetadataMarker));
            Chunk(output, "tIME", [0x07, 0xEB, 1, 15, 8, 30, 0]);
        }

        Chunk(output, "gAMA", [0, 0, 0xB1, 0x8F]);
        Chunk(output, "IDAT", [0x78, 0x9C, 0x63, 0xF8, 0xCF, 0xC0, 0x00, 0x00, 0x03, 0x01, 0x01, 0x00]);
        if (withMetadata) Chunk(output, "zTXt", Encoding.ASCII.GetBytes("Author\0\0" + MetadataMarker));
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        Span<byte> crc = stackalloc byte[4];
        // The stripper copies kept chunks byte for byte and does not judge the CRC; a fixed value keeps the file deterministic.
        BinaryPrimitives.WriteUInt32BigEndian(crc, 0x5E7E7E7Eu);
        output.Write(crc);
    }

    private static byte[] BuildJpeg(bool withMetadata)
    {
        using var output = new MemoryStream();
        output.Write([0xFF, 0xD8]);
        if (withMetadata)
        {
            Segment(output, 0xE1, Encoding.ASCII.GetBytes("Exif\0\0MM\0*" + MetadataMarker));
            Segment(output, 0xE1, Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0" + MetadataMarker));
            Segment(output, 0xE2, Encoding.ASCII.GetBytes("ICC_PROFILE\0" + MetadataMarker));
            Segment(output, 0xED, Encoding.ASCII.GetBytes("Photoshop 3.0\0" + MetadataMarker));
            Segment(output, 0xFE, Encoding.ASCII.GetBytes(MetadataMarker));
            Segment(output, 0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, 1]);
        }

        Segment(output, 0xDB, [0x00, .. Enumerable.Repeat((byte)1, 64)]);
        Segment(output, 0xC0, [8, 0, 1, 0, 1, 1, 1, 0x11, 0]);
        Segment(output, 0xC4, [0x00, 1, .. new byte[15], 0]);
        Segment(output, 0xDA, [1, 1, 0, 0, 63, 0]);
        // Scan data with a stuffed 0xFF and a restart marker inside: both belong to the image, not to a segment.
        output.Write([0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56]);
        output.Write([0xFF, 0xD9]);
        return output.ToArray();
    }

    private static void Segment(Stream output, byte marker, byte[] payload)
    {
        output.WriteByte(0xFF);
        output.WriteByte(marker);
        Span<byte> length = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(payload.Length + 2));
        output.Write(length);
        output.Write(payload);
    }
}
