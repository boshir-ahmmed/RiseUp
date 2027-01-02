using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace RiseUp.DataAccess.Services;

/// <summary>Turns the raw 8-bit RGB page written by pdftoppm (binary PPM, "P6") into a lossless PNG.</summary>
internal static class PngEncoder
{
    private const int BytesPerPixel = 3;
    private static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    })];

    public static byte[] FromPpm(ReadOnlySpan<byte> ppm)
    {
        var offset = 0;
        if (Token(ppm, ref offset) != "P6" || !int.TryParse(Token(ppm, ref offset), out var width) ||
            !int.TryParse(Token(ppm, ref offset), out var height) || Token(ppm, ref offset) != "255" ||
            width < 1 || height < 1 || ppm.Length - offset != (long)width * height * BytesPerPixel)
            throw new InvalidDataException("The rendered page is not readable.");

        var stride = width * BytesPerPixel;
        using var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true))
        {
            var line = new byte[stride + 1];
            line[0] = 2;   // "Up" filter: store the difference from the row above
            for (var y = 0; y < height; y++)
            {
                var row = ppm.Slice(offset + y * stride, stride);
                for (var x = 0; x < stride; x++) line[x + 1] = (byte)(row[x] - (y == 0 ? 0 : ppm[offset + (y - 1) * stride + x]));
                zlib.Write(line);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;   // bits per channel
        header[9] = 2;   // RGB
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", data.GetBuffer().AsSpan(0, (int)data.Length));
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>Reads one header value and the single whitespace byte that ends it.</summary>
    private static string Token(ReadOnlySpan<byte> bytes, ref int offset)
    {
        var start = offset;
        while (offset < bytes.Length && offset - start < 10 && bytes[offset] > ' ') offset++;
        return Encoding.ASCII.GetString(bytes[start..Math.Min(offset++, bytes.Length)]);
    }

    private static void Chunk(Stream png, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var name = Encoding.ASCII.GetBytes(type);
        png.Write(name);
        png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(uint.MaxValue, name), data));
        png.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
