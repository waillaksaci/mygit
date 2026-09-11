using System.Text;
using MyGit.Commands;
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
    private static byte[] Body(string name, string mode = Tree.FileMode, string hash = BlobHash) =>
    [
        .. Encoding.ASCII.GetBytes(mode),
        (byte)' ',
        .. Encoding.UTF8.GetBytes(name),
        0,
        .. Convert.FromHexString(hash),
    ];

    /// <summary>Stores an object byte for byte, bypassing every serialiser's validation.</summary>
    private static string Store(TempRepository repository, string type, byte[] body)
    {
        var hash = GitObject.ComputeHash(type, body);

        repository.WriteRepositoryFile(
            Path.Combine("objects", hash[..2], hash[2..]),
            GitObject.Compress(GitObject.Serialize(type, body)));

        return hash;
    }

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

    [Theory]
    [InlineData(Tree.FileMode)]
    [InlineData(Tree.DirectoryMode)]
    public void A_usable_entry_still_parses(string mode)
    {
        var entry = Assert.Single(Tree.Deserialize(Body("ok.txt", mode)));

        Assert.Equal("ok.txt", entry.Name);
        Assert.Equal(BlobHash, entry.Hash);
        Assert.Equal(mode, entry.Mode);
    }

    /// <summary>
    /// A symlink, a submodule and an executable are all valid Git, and each would otherwise be
    /// materialised as a regular file that misrepresents it. Git builds the first three itself;
    /// the garbage mode it will not.
    /// </summary>
    [Theory]
    [InlineData("120000")]
    [InlineData("160000")]
    [InlineData("100755")]
    [InlineData("10x644")]
    public void Only_regular_file_and_directory_modes_are_accepted(string mode)
    {
        var error = Assert.Throws<InvalidDataException>(() => Tree.Deserialize(Body("entry", mode)));

        Assert.Equal($"tree entry 'entry' has an unsupported mode '{mode}'", error.Message);
    }

    /// <summary>
    /// Any case, because macOS and Windows filesystems ignore it: '.MYGIT' there is '.mygit'.
    /// </summary>
    [Theory]
    [InlineData(".mygit")]
    [InlineData(".MYGIT")]
    [InlineData(".git")]
    [InlineData(".Git")]
    public void An_entry_naming_repository_metadata_is_refused(string name)
    {
        var error = Assert.Throws<InvalidDataException>(() => Tree.Deserialize(Body(name, Tree.DirectoryMode)));

        Assert.Equal($"tree entry has an unusable name '{name}'", error.Message);
    }

    /// <summary>
    /// The worst case of the metadata-name hole, end to end: a commit whose tree holds
    /// <c>.mygit/refs/heads/main</c>. Checking it out used to overwrite that ref, silently
    /// repointing the branch. Now the tree is refused before the working tree is touched.
    /// </summary>
    [Fact]
    public void A_tree_containing_mygit_cannot_repoint_a_branch_through_checkout()
    {
        using var identity = new EnvironmentScope(
            ("MYGIT_AUTHOR_NAME", "Wail"),
            ("MYGIT_AUTHOR_EMAIL", "wail@example.com"),
            ("MYGIT_AUTHOR_DATE", "1788692601 +0300"));
        using var console = new ConsoleCapture();
        using var repository = new TempRepository();

        repository.WriteFile("a.txt", "keep");
        AddCommand.Execute(["a.txt"]);
        CommitCommand.Execute(["-m", "main"]);
        var mainBefore = repository.ReadRepositoryFile("refs/heads/main");

        // .mygit/refs/heads/main holding a hash of the tree author's choosing.
        var hostileRef = Store(repository, GitObject.Blob, Encoding.ASCII.GetBytes($"{BlobHash}\n"));
        var heads = Store(repository, GitObject.Tree, Body("main", Tree.FileMode, hostileRef));
        var refs = Store(repository, GitObject.Tree, Body("heads", Tree.DirectoryMode, heads));
        var metadata = Store(repository, GitObject.Tree, Body("refs", Tree.DirectoryMode, refs));
        var root = Store(repository, GitObject.Tree, Body(".mygit", Tree.DirectoryMode, metadata));

        var author = Signature.FromEnvironment();
        var commit = Store(repository, GitObject.Commit, Commit.Serialize(new Commit(root, [], author, author, [], "evil\n")));
        repository.WriteRepositoryFile("refs/heads/evil", Encoding.ASCII.GetBytes($"{commit}\n"));

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["evil"]));

        Assert.Equal(mainBefore, repository.ReadRepositoryFile("refs/heads/main"));
        Assert.True(File.Exists(Path.Combine(repository.Root, "a.txt")), "checkout changed the working tree before refusing");
        Assert.Equal($"corrupt tree {root}: tree entry has an unusable name '.mygit'", error.Message);
    }

    /// <summary>
    /// The same guard reached the way checkout reaches it: through a real object in a real
    /// store, so the integrity check in ReadObject passes and only the name check can fire.
    /// </summary>
    [Fact]
    public void A_stored_tree_naming_dotdot_is_refused_by_ReadTree()
    {
        using var repository = new TempRepository();

        var hash = Store(repository, GitObject.Tree, Body(".."));

        var error = Assert.Throws<MyGitException>(() => Repository.ReadTree(hash));

        Assert.Equal($"corrupt tree {hash}: tree entry has an unusable name '..'", error.Message);
    }

    /// <summary>Written entries are held to the same rule as read ones.</summary>
    [Fact]
    public void An_unusable_entry_name_is_refused_when_writing() =>
        Assert.Throws<InvalidDataException>(
            () => Tree.Serialize([new TreeEntry(Tree.FileMode, "..", BlobHash)]));
}
