using System.Text;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// Entry order feeds the tree hash, so these are correctness tests, not tidiness tests.
/// </summary>
public class OrderingTests
{
    private const string BlobHash = "95d09f2b10159347eece71399a7e2e907ea3df4f";
    private const string TreeHash = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    /// <summary>
    /// U+FF21 encodes as ef bc a1 and U+1F600 as f0 9f 98 80, so UTF-8 puts the fullwidth A
    /// first. As UTF-16 code units the emoji is a surrogate pair beginning d83d, which sorts
    /// before ff21 - the opposite answer, and a different tree hash.
    /// </summary>
    [Fact]
    public void Names_sort_by_utf8_bytes_not_utf16_code_units()
    {
        const string Fullwidth = "Ａ.txt";
        const string Emoji = "😀.txt";

        Assert.True(Utf8NameComparer.CompareNames(Fullwidth, Emoji) < 0);
        Assert.True(string.CompareOrdinal(Fullwidth, Emoji) > 0);
    }

    /// <summary>
    /// A directory compares as though its name ended in '/'. '.' is 0x2e and '/' is 0x2f, so
    /// the file sorts first; comparing the bare names reverses it.
    /// </summary>
    [Fact]
    public void File_sub_txt_sorts_before_directory_sub()
    {
        var body = Tree.Serialize(
        [
            new TreeEntry(Tree.DirectoryMode, "sub", TreeHash),
            new TreeEntry(Tree.FileMode, "sub.txt", BlobHash),
        ]);

        Assert.Equal("100644 sub.txt", Encoding.ASCII.GetString(body[..14]));

        // The bare-name comparison, shown to be the opposite of what the rule produces.
        Assert.True(Utf8NameComparer.CompareNames("sub", "sub.txt") < 0);
        Assert.True(Utf8NameComparer.CompareNames("sub/", "sub.txt") > 0);
    }

    /// <summary>
    /// The single most common bug in this format: writing the 40 hex characters instead of the
    /// 20 bytes they encode.
    /// </summary>
    [Fact]
    public void Tree_entry_hash_is_twenty_raw_bytes_not_hex_text()
    {
        var body = Tree.Serialize([new TreeEntry(Tree.FileMode, "hw.txt", BlobHash)]);

        // "100644 hw.txt\0" is 14 bytes, then exactly 20 more.
        Assert.Equal(34, body.Length);
        Assert.Equal(Convert.FromHexString(BlobHash), body[14..]);

        // 0x95, not '9' (0x39): if this byte were ASCII the whole object would be wrong.
        Assert.Equal(0x95, body[14]);
        Assert.False(char.IsAsciiHexDigit((char)body[14]));
    }

    [Fact]
    public void Index_entries_are_written_in_utf8_byte_order()
    {
        using var repository = new TempRepository();

        Repository.WriteIndex(
        [
            new IndexEntry("😀.txt", BlobHash, Tree.FileMode),
            new IndexEntry("Ａ.txt", BlobHash, Tree.FileMode),
            new IndexEntry("a.txt", BlobHash, Tree.FileMode),
        ]);

        var lines = Encoding.UTF8.GetString(repository.ReadRepositoryFile("index")).TrimEnd('\n').Split('\n');

        Assert.Equal(
            [$"a.txt,{BlobHash},100644", $"Ａ.txt,{BlobHash},100644", $"😀.txt,{BlobHash},100644"],
            lines);
    }
}
