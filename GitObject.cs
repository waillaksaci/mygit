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
}
