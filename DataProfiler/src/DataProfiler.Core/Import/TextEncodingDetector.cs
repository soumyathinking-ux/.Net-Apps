using System.Text;

namespace DataProfiler.Core.Import;

/// <summary>
/// Works out how a text file is encoded: a byte-order mark if there is one, otherwise
/// UTF-8 when the bytes are valid UTF-8, otherwise Windows-1252 (what older Excel and
/// many Windows tools write).
/// </summary>
public static class TextEncodingDetector
{
    static TextEncodingDetector() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Windows1252 => Encoding.GetEncoding(1252);

    public static (Encoding Encoding, string Name) Detect(Stream stream)
    {
        var start = stream.Position;
        var buffer = new byte[256 * 1024];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = stream.Read(buffer, read, buffer.Length - read)) > 0) read += n;
        stream.Position = start;
        return Detect(buffer.AsSpan(0, read), read < buffer.Length);
    }

    public static (Encoding Encoding, string Name) Detect(ReadOnlySpan<byte> bytes, bool isWholeFile)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return (new UTF8Encoding(false), "UTF-8 (with BOM)");
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return (Encoding.Unicode, "UTF-16 LE");
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return (Encoding.BigEndianUnicode, "UTF-16 BE");
        if (IsValidUtf8(bytes, isWholeFile, out var hasNonAscii))
            return (new UTF8Encoding(false), hasNonAscii ? "UTF-8" : "UTF-8 (plain ASCII)");
        return (Windows1252, "Windows-1252");
    }

    /// <summary>Strict UTF-8 check. A sequence cut off at the end of a partial buffer is allowed.</summary>
    internal static bool IsValidUtf8(ReadOnlySpan<byte> bytes, bool isWholeFile, out bool hasNonAscii)
    {
        hasNonAscii = false;
        var i = 0;
        while (i < bytes.Length)
        {
            var b = bytes[i];
            if (b < 0x80) { i++; continue; }
            hasNonAscii = true;
            int extra;
            if (b >= 0xC2 && b <= 0xDF) extra = 1;
            else if (b >= 0xE0 && b <= 0xEF) extra = 2;
            else if (b >= 0xF0 && b <= 0xF4) extra = 3;
            else return false;

            if (i + extra >= bytes.Length) return !isWholeFile; // cut off at the buffer edge
            for (var k = 1; k <= extra; k++)
                if ((bytes[i + k] & 0xC0) != 0x80) return false;
            i += extra + 1;
        }
        return true;
    }
}
