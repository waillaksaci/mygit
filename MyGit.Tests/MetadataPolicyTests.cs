using System.Text;
using MyGit.Commands;

namespace MyGit.Tests;

/// <summary>
/// The metadata policy, pinned in one place: a path is refused when any one of its components
/// is <c>.git</c> or <c>.mygit</c>, compared ignoring case - and only then.
/// </summary>
/// <remarks>
/// <para>
/// The same two tables are run through all three ways a path enters mygit: as a tree entry, as
/// an index line, and through add. A metadata directory and a file of the same name are
/// refused alike - <c>.git</c> and <c>.git/file</c> are both rows.
/// </para>
/// <para>
/// It is a component check, not a substring or prefix check, and the accepted table is as much
/// the policy as the refused one: <c>.gitignore</c> and <c>.github</c> are in nearly every real
/// repository, this one included, and a prefix check would refuse both.
/// </para>
/// </remarks>
public class MetadataPolicyTests
{
    private const string EmptyBlob = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";

    /// <summary>Path, and the component of it that makes it metadata.</summary>
    public static TheoryData<string, string> Refused => new()
    {
        { ".git", ".git" },               // a file named .git
        { ".git/file", ".git" },          // a directory named .git
        { ".mygit", ".mygit" },
        { ".mygit/file", ".mygit" },
        { ".Git", ".Git" },               // any case: macOS and Windows filesystems ignore it
        { ".Git/file", ".Git" },
        { ".MYGIT/file", ".MYGIT" },
        { "sub/.git", ".git" },           // at any depth, not only at the root
        { "sub/.git/file", ".git" },
    };

    /// <summary>Paths that resemble metadata without any component being metadata.</summary>
    public static TheoryData<string> Accepted => new()
    {
        ".gitignore",
        ".github/workflows/ci.yml",
        ".git2/file",
        ".mygitx",
        "x.git",
        "git/file",
        "sub/.gitkeep",
    };

    // ---- as a tree entry ------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Refused))]
    public void As_a_tree_entry_a_metadata_component_is_refused(string path, string component)
    {
        Assert.Contains(component, path.Split('/'));
        using var repository = new TempRepository();
        var root = RawTree.StoreWithFileAt(repository, path);

        var error = Assert.Throws<MyGitException>(() => Repository.ReadTreeRecursive(root));

        Assert.EndsWith($"tree entry has an unusable name '{component}'", error.Message);
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void As_a_tree_entry_a_lookalike_name_is_accepted(string path)
    {
        using var repository = new TempRepository();
        var root = RawTree.StoreWithFileAt(repository, path);

        var file = Assert.Single(Repository.ReadTreeRecursive(root));

        Assert.Equal(path, file.Key);
    }

    // ---- as an index path -----------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Refused))]
    public void As_an_index_path_a_metadata_component_is_corrupt(string path, string component)
    {
        Assert.Contains(component, path.Split('/'));
        using var repository = new TempRepository();
        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"{path},{EmptyBlob}\n"));

        var error = Assert.Throws<MyGitException>(() => Repository.ReadIndex());

        Assert.Equal("corrupt index: invalid path on line 1", error.Message);
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void As_an_index_path_a_lookalike_name_is_accepted(string path)
    {
        using var repository = new TempRepository();
        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"{path},{EmptyBlob}\n"));

        var entry = Assert.Single(Repository.ReadIndex());

        Assert.Equal(path, entry.Path);
    }

    // ---- through add ----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Refused))]
    public void Through_add_a_metadata_component_is_refused(string path, string component)
    {
        Assert.Contains(component, path.Split('/'));
        using var repository = new TempRepository();

        // '.mygit' is the repository's own directory and already exists.
        if (!Directory.Exists(Path.Combine(repository.Root, path)))
        {
            repository.WriteFile(path, "content");
        }

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute([path]));

        Assert.Equal($"'{path}' is inside repository metadata", error.Message);
        Assert.False(repository.RepositoryFileExists("index"));
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void Through_add_a_lookalike_name_is_accepted(string path)
    {
        using var repository = new TempRepository();
        repository.WriteFile(path, "content");

        Assert.Equal(0, AddCommand.Execute([path]));

        Assert.Equal(path, Assert.Single(Repository.ReadIndex()).Path);
    }

    /// <summary>
    /// add refuses a directory for being a directory, but '.git' is refused first for being
    /// metadata - the same message whichever it is on disk.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Through_add_git_is_refused_the_same_way_as_a_file_or_a_directory(bool isDirectory)
    {
        using var repository = new TempRepository();
        repository.WriteFile(isDirectory ? ".git/config" : ".git", "content");
        Assert.Equal(isDirectory, Directory.Exists(Path.Combine(repository.Root, ".git")));

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute([".git"]));

        Assert.Equal("'.git' is inside repository metadata", error.Message);
    }
}
