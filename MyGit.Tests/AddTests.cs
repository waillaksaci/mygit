using System.Text;
using MyGit.Commands;

namespace MyGit.Tests;

public class AddTests
{
    /// <summary>
    /// Every path is validated before any blob is written, so one bad argument anywhere in the
    /// list leaves the store and the index exactly as they were. Partial staging is the bug
    /// this rules out.
    /// </summary>
    /// <remarks>
    /// Asserts the structural invariant only. The wording of the error belongs to
    /// <see cref="Adding_a_missing_path_reports_an_unmatched_pathspec"/>, so that rephrasing a
    /// message cannot fail a test named for a guarantee about the object store.
    /// </remarks>
    [Fact]
    public void A_failed_multi_path_add_stages_nothing()
    {
        using var repository = new TempRepository();

        repository.WriteFile("fresh.txt", "brand new content");
        var freshHash = GitObject.ComputeHash(GitObject.Blob, Encoding.UTF8.GetBytes("brand new content"));

        // The valid path is listed first: order must not matter.
        Assert.Throws<MyGitException>(() => AddCommand.Execute(["fresh.txt", "nope.txt"]));

        Assert.False(repository.RepositoryFileExists(Path.Combine("objects", freshHash[..2], freshHash[2..])));
        Assert.False(repository.RepositoryFileExists("index"));
        Assert.Empty(Repository.ReadIndex());
    }

    [Fact]
    public void Adding_a_missing_path_reports_an_unmatched_pathspec()
    {
        using var repository = new TempRepository();

        repository.WriteFile("fresh.txt", "brand new content");

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute(["fresh.txt", "nope.txt"]));

        Assert.Equal("pathspec 'nope.txt' did not match any files", error.Message);
    }

    [Fact]
    public void A_failed_add_leaves_an_existing_index_untouched()
    {
        using var repository = new TempRepository();

        repository.WriteFile("kept.txt", "kept");
        Assert.Equal(0, AddCommand.Execute(["kept.txt"]));
        var before = repository.ReadRepositoryFile("index");

        Assert.Throws<MyGitException>(() => AddCommand.Execute(["kept.txt", "nope.txt"]));

        Assert.Equal(before, repository.ReadRepositoryFile("index"));
    }

    [Fact]
    public void Re_adding_a_changed_file_replaces_its_line_rather_than_appending()
    {
        using var repository = new TempRepository();

        repository.WriteFile("hw.txt", "hello world");
        AddCommand.Execute(["hw.txt"]);

        repository.WriteFile("hw.txt", "changed");
        AddCommand.Execute(["hw.txt"]);

        var entry = Assert.Single(Repository.ReadIndex());
        Assert.Equal("hw.txt", entry.Path);
        Assert.Equal(GitObject.ComputeHash(GitObject.Blob, "changed"u8), entry.Hash);
    }

    [Fact]
    public void Adding_a_directory_is_refused()
    {
        using var repository = new TempRepository();

        repository.WriteFile("sub/inner.txt", "inner");

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute(["sub"]));

        Assert.Equal("'sub' is a directory (not supported yet)", error.Message);
    }
}
