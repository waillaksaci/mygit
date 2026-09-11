using System.Text;
using MyGit.Commands;

namespace MyGit.Tests;

/// <summary>
/// The index is read from disk and can be hand-edited, so every malformed line is fatal and
/// named - including one that is individually well-formed but repeats a path.
/// </summary>
public class IndexFormatTests
{
    private const string EmptyBlob = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";
    private const string OtherBlob = "c1b0730e0133447badcfd47fd144e254807b06e1";

    /// <summary>
    /// Two lines for one path, not adjacent, so a check that only compares neighbours after
    /// sorting would miss it. Before this guard, write-tree silently kept one of the two hashes
    /// and status crashed on a duplicate dictionary key.
    /// </summary>
    [Fact]
    public void A_path_listed_twice_is_fatal_and_names_the_repeating_line()
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes(
            $"a.txt,{EmptyBlob}\nb.txt,{EmptyBlob}\na.txt,{OtherBlob}\n"));

        var read = Assert.Throws<MyGitException>(() => Repository.ReadIndex());
        var tree = Assert.Throws<MyGitException>(() => Repository.WriteTreeFromIndex());

        Assert.Equal("corrupt index: duplicate path on line 3", read.Message);
        Assert.Equal(read.Message, tree.Message);
    }

    /// <summary>
    /// The legitimate route to a repeated path - staging a file that is already staged - goes
    /// through add's upsert and must still leave exactly one line on disk.
    /// </summary>
    [Fact]
    public void Re_adding_a_staged_path_leaves_one_line_on_disk()
    {
        using var repository = new TempRepository();

        repository.WriteFile("a.txt", "one");
        AddCommand.Execute(["a.txt"]);
        AddCommand.Execute(["a.txt"]);
        repository.WriteFile("a.txt", "two");
        AddCommand.Execute(["a.txt"]);

        var hash = GitObject.ComputeHash(GitObject.Blob, "two"u8);
        Assert.Equal($"a.txt,{hash}\n", Encoding.UTF8.GetString(repository.ReadRepositoryFile("index")));
    }

    /// <summary>
    /// Staging a file inside <c>.mygit</c> would write an index line that every later read
    /// rejects, and a tree that the tree writer refuses - so add refuses it up front.
    /// </summary>
    [Fact]
    public void Staging_a_path_inside_repository_metadata_is_refused()
    {
        using var repository = new TempRepository();

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute([".mygit/HEAD"]));

        Assert.Equal("'.mygit/HEAD' is inside repository metadata", error.Message);
        Assert.False(repository.RepositoryFileExists("index"));
    }

    /// <summary>A hand-edited index naming a metadata path is corrupt, like any other bad path.</summary>
    [Theory]
    [InlineData(".mygit/refs/heads/main")]
    [InlineData("sub/.GIT/config")]
    public void An_index_path_inside_repository_metadata_is_corrupt(string path)
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"{path},{EmptyBlob}\n"));

        var error = Assert.Throws<MyGitException>(() => Repository.ReadIndex());

        Assert.Equal("corrupt index: invalid path on line 1", error.Message);
    }

    /// <summary>
    /// A '.' segment used to pass the index reader and reach write-tree as a directory named
    /// '.', where the tree writer's refusal escaped as an unhandled exception - exit 134.
    /// </summary>
    [Theory]
    [InlineData("a/./b.txt")]
    [InlineData("./a.txt")]
    [InlineData("a/.")]
    public void A_dot_segment_in_an_index_path_is_corrupt(string path)
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"{path},{EmptyBlob}\n"));

        var error = Assert.Throws<MyGitException>(() => Repository.WriteTreeFromIndex());

        Assert.Equal("corrupt index: invalid path on line 1", error.Message);
    }

    /// <summary>
    /// A name the index reader lets through but the tree writer refuses - a NUL byte is one -
    /// is still reported as a fatal error, never as a raw trace. Assert.Throws matches the
    /// exact type, so an escaping InvalidDataException fails this.
    /// </summary>
    [Fact]
    public void An_index_name_the_tree_writer_refuses_is_fatal_rather_than_a_crash()
    {
        using var repository = new TempRepository();

        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"a\0b.txt,{EmptyBlob}\n"));

        var error = Assert.Throws<MyGitException>(() => Repository.WriteTreeFromIndex());

        Assert.Equal("cannot build tree: tree entry has an unusable name 'a\0b.txt'", error.Message);
    }
}
