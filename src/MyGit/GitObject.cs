using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MyGit;

/// <summary>
/// Git's content-addressable object model: every object is stored as
/// <c>&lt;type&gt; &lt;length&gt;\0&lt;content&gt;</c> and named by the SHA-1 of that byte sequence.
/// </summary>
public static class GitObject
{
    public const string Blob = "blob";
    public const string Tree = "tree";
    public const string Commit = "commit";

    /// <summary>Length of a hex object id.</summary>
    public const int HashLength = 40;

    /// <summary>
    /// Builds the loose-object representation: the header followed by the raw payload.
    /// This exact byte sequence is what gets hashed and (later) zlib-compressed to disk.
    /// </summary>
    public static byte[] Serialize(string type, ReadOnlySpan<byte> content)
    {
        var header = Encoding.ASCII.GetBytes($"{type} {content.Length}\0");

        var store = new byte[header.Length + content.Length];
        header.CopyTo(store, 0);
        content.CopyTo(store.AsSpan(header.Length));

        return store;
    }

    /// <summary>
    /// Computes the 40-character lowercase hex object id for the given type and payload.
    /// </summary>
    public static string ComputeHash(string type, ReadOnlySpan<byte> content) =>
        Convert.ToHexStringLower(SHA1.HashData(Serialize(type, content)));

    /// <summary>
    /// Computes the object id of an already-serialized object (header included).
    /// </summary>
    public static string HashSerialized(ReadOnlySpan<byte> store) =>
        Convert.ToHexStringLower(SHA1.HashData(store));

    /// <summary>
    /// Splits a serialized object back into its type and payload, reading the header as bytes:
    /// content is arbitrary binary and must never be routed through a string decoder.
    /// </summary>
    /// <exception cref="InvalidDataException">The header is missing, unreadable, or lies about the length.</exception>
    public static (string Type, byte[] Content) Deserialize(ReadOnlySpan<byte> store)
    {
        var space = store.IndexOf((byte)' ');
        if (space < 0)
        {
            throw new InvalidDataException("object header has no type separator");
        }

        var terminator = store.IndexOf((byte)0);
        if (terminator < space)
        {
            throw new InvalidDataException("object header has no terminator");
        }

        // Only the header is decoded, and only as ASCII. The payload stays bytes.
        var type = Encoding.ASCII.GetString(store[..space]);
        var declaredLength = Encoding.ASCII.GetString(store[(space + 1)..terminator]);

        if (!int.TryParse(declaredLength, NumberStyles.None, CultureInfo.InvariantCulture, out var length))
        {
            throw new InvalidDataException($"object header has an unreadable length '{declaredLength}'");
        }

        var content = store[(terminator + 1)..];
        if (content.Length != length)
        {
            throw new InvalidDataException($"object header declares {length} bytes but holds {content.Length}");
        }

        return (type, content.ToArray());
    }

    /// <summary>
    /// Whether <paramref name="hash"/> is a well-formed object id: exactly 40 lowercase hex digits.
    /// </summary>
    public static bool IsValidHash(ReadOnlySpan<char> hash)
    {
        if (hash.Length != HashLength)
        {
            return false;
        }

        foreach (var c in hash)
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Rejects invalid UTF-8 rather than substituting U+FFFD: a silent substitution would make
    /// an object un-round-trippable, and a corrupt-object error is the honest outcome.
    /// </summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Decodes text from inside an object, failing loudly on invalid UTF-8.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not valid UTF-8.</exception>
    internal static string DecodeUtf8(ReadOnlySpan<byte> bytes, string what)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException($"{what} is not valid UTF-8");
        }
    }

    /// <summary>zlib's encoding of an empty payload: header, one empty block, Adler-32 of nothing.</summary>
    private static ReadOnlySpan<byte> EmptyZLibStream => [0x78, 0x9c, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];

    /// <summary>
    /// zlib-compresses a serialized object. Git's loose object files are zlib streams
    /// (RFC 1950, header <c>78 9c</c>), not raw deflate.
    /// </summary>
    public static byte[] Compress(ReadOnlySpan<byte> serialized)
    {
        // ZLibStream creates its deflater on the first write and emits nothing at all when
        // no bytes are written, which is not a valid stream. Empty input takes the canonical
        // RFC 1950 encoding instead; everything else goes through ZLibStream normally.
        if (serialized.IsEmpty)
        {
            return [.. EmptyZLibStream];
        }

        using var output = new MemoryStream();

        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(serialized);
        }

        // The stream must be disposed before ToArray: disposal flushes the final block.
        return output.ToArray();
    }

    /// <summary>
    /// Inflates a loose object file's bytes back to <c>&lt;type&gt; &lt;length&gt;\0&lt;content&gt;</c>.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a valid zlib stream.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();

        zlib.CopyTo(output);

        return output.ToArray();
    }
}

/// <summary>
/// Orders names bytewise over their UTF-8 encoding, the way Git does.
/// </summary>
/// <remarks>
/// This is not <see cref="string.CompareOrdinal"/>, which compares UTF-16 code units: a non-BMP
/// character is stored as a surrogate pair (0xD800-0xDFFF) and so sorts *before* U+E000-U+FFFF,
/// while its UTF-8 bytes sort *after*. Tree entry order is hashed, so the difference is not
/// cosmetic - it changes object ids. Phase 4 layers the trailing-slash rule for directories on
/// top of this ordering.
/// </remarks>
public sealed class Utf8NameComparer : IComparer<string>
{
    public static readonly Utf8NameComparer Instance = new();

    private Utf8NameComparer() { }

    public int Compare(string? left, string? right) => CompareNames(left ?? "", right ?? "");

    /// <summary>Compares two names by their UTF-8 bytes.</summary>
    public static int CompareNames(string left, string right) =>
        Encoding.UTF8.GetBytes(left).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(right));
}
