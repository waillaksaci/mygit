using System.Text;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// A tree object is untrusted input, and checkout turns entry names into filesystem paths.
/// </summary>
/// <remarks>
/// This guard was missing from shipped code: <see cref="Tree.Deserialize"/> parsed names without
/// validating them, so a tree containing an entry named ".." would have been materialised outside
/// the repository. Git will not create such an object - it fails its own fsck with
/// <c>hasDotdot</c> - so these fixtures are assembled byte by byte. If anyone ever lifts the
/// validation back out of the read path, these fail.
/// </remarks>
public class TreeGuardTests
{
    private const string BlobHash = "95d09f2b10159347eece71399a7e2e907ea3df4f";

    /// <summary>Builds a tree body directly: mode, space, name, NUL, 20 raw hash bytes.</summary>
    private static byte[] Body(string name) =>
    [
        .. Encoding.ASCII.GetBytes("100644"),
        (byte)' ',
        .. Encoding.UTF8.GetBytes(name),
        0,
        .. Convert.FromHexString(BlobHash),
    ];

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a/b")]
    [InlineData("")]
    public void An_unusable_entry_name_is_refused_when_reading(string name)
    {
        var error = Assert.Throws<InvalidDataException>(() => Tree.Deserialize(Body(name)));

        Assert.Equal($"tree entry has an unusable name '{name}'", error.Message);
    }

    [Fact]
    public void A_usable_entry_name_still_parses()
    {
        var entry = Assert.Single(Tree.Deserialize(Body("ok.txt")));

        Assert.Equal("ok.txt", entry.Name);
        Assert.Equal(BlobHash, entry.Hash);
        Assert.Equal(Tree.FileMode, entry.Mode);
    }

    /// <summary>
    /// The same guard reached the way checkout reaches it: through a real object in a real
    /// store, so the integrity check in ReadObject passes and only the name check can fire.
    /// </summary>
    [Fact]
    public void A_stored_tree_naming_dotdot_is_refused_by_ReadTree()
    {
        using var repository = new TempRepository();

        var body = Body("..");
        var hash = GitObject.ComputeHash(GitObject.Tree, body);

        repository.WriteRepositoryFile(
            Path.Combine("objects", hash[..2], hash[2..]),
            GitObject.Compress(GitObject.Serialize(GitObject.Tree, body)));

        var error = Assert.Throws<MyGitException>(() => Repository.ReadTree(hash));

        Assert.Equal($"corrupt tree {hash}: tree entry has an unusable name '..'", error.Message);
    }

    /// <summary>Written entries are held to the same rule as read ones.</summary>
    [Fact]
    public void An_unusable_entry_name_is_refused_when_writing() =>
        Assert.Throws<InvalidDataException>(
            () => Tree.Serialize([new TreeEntry(Tree.FileMode, "..", BlobHash)]));
}
