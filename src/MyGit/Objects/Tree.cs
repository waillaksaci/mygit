using System.Text;

namespace MyGit.Objects;

/// <summary>
/// One line of a directory listing: a mode, the entry's own name, and what it points at.
/// </summary>
public sealed record TreeEntry(string Mode, string Name, string Hash);

/// <summary>
/// Serialises a tree object's body: entries concatenated as
/// <c>&lt;mode&gt; &lt;name&gt;\0&lt;20 raw hash bytes&gt;</c>, with no separator between them.
/// </summary>
public static class Tree
{
    public const string FileMode = "100644";

    /// <summary>Directory mode, with no leading zero: Git writes <c>40000</c>, not <c>040000</c>.</summary>
    public const string DirectoryMode = "40000";

    /// <summary>
    /// A directory sorts as though its name ended in '/'. Given a file <c>sub.txt</c> and a
    /// directory <c>sub</c>, the comparison is <c>sub.txt</c> against <c>sub/</c>: '.' is 0x2E
    /// and '/' is 0x2F, so the file comes first. Comparing bare names gives the opposite
    /// answer and therefore a different tree hash.
    /// </summary>
    private static readonly Comparison<TreeEntry> ByName =
        static (left, right) => Utf8NameComparer.CompareNames(SortName(left), SortName(right));

    /// <summary>
    /// Orders <paramref name="entries"/> and packs them into the tree body. The
    /// <c>tree &lt;length&gt;\0</c> wrapper is <see cref="GitObject.Serialize"/>'s job.
    /// </summary>
    /// <exception cref="InvalidDataException">An entry has an unusable name or hash.</exception>
    public static byte[] Serialize(IEnumerable<TreeEntry> entries)
    {
        var sorted = entries.ToList();
        sorted.Sort(ByName);

        using var body = new MemoryStream();

        foreach (var entry in sorted)
        {
            Validate(entry);

            body.Write(Encoding.ASCII.GetBytes(entry.Mode));
            body.WriteByte((byte)' ');
            body.Write(Encoding.UTF8.GetBytes(entry.Name));
            body.WriteByte(0);

            // 20 raw bytes, never the 40 hex characters.
            body.Write(Convert.FromHexString(entry.Hash));
        }

        return body.ToArray();
    }

    private static string SortName(TreeEntry entry) =>
        entry.Mode == DirectoryMode ? entry.Name + '/' : entry.Name;

    private static void Validate(TreeEntry entry)
    {
        if (entry.Name.Length == 0 || entry.Name.Contains('/') || entry.Name.Contains('\0'))
        {
            throw new InvalidDataException($"tree entry has an unusable name '{entry.Name}'");
        }

        if (!GitObject.IsValidHash(entry.Hash))
        {
            throw new InvalidDataException($"tree entry '{entry.Name}' has an invalid hash '{entry.Hash}'");
        }
    }
}
