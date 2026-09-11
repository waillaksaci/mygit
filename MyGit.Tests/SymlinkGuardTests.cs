using System.Text;
using MyGit.Commands;

namespace MyGit.Tests;

/// <summary>
/// Checkout must not write or delete through a symbolic link already in the working tree.
/// </summary>
/// <remarks>
/// The containment check on the resolved path is lexical: <c>Path.GetFullPath</c> never
/// consults the disk, so <c>sub/file.txt</c> passes it even when <c>sub</c> is a link to a
/// directory outside the repository. These tests put a real link on disk and assert on the
/// directory it points at before the message: a refusal worded right is no use if the write
/// already happened.
/// </remarks>
public class SymlinkGuardTests
{
    /// <summary>A directory outside any repository, deleted on dispose.</summary>
    private sealed class OutsideDirectory : IDisposable
    {
        public OutsideDirectory()
        {
            Location = Path.Combine(Path.GetTempPath(), "mygit-tests", $"outside-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Location);
        }

        public string Location { get; }

        public string[] Contents() =>
            [.. new DirectoryInfo(Location).EnumerateFileSystemInfos().Select(entry => entry.Name).Order(StringComparer.Ordinal)];

        public void Dispose()
        {
            try
            {
                Directory.Delete(Location, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leaked temp directory must never turn a passing test red.
            }
        }
    }

    [SymlinkFact]
    public void A_write_under_a_symlinked_directory_lands_nowhere()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);

        var error = Assert.Throws<MyGitException>(() => Repository.WriteWorkingFile("sub/escaped.txt", "x"u8));

        Assert.Empty(outside.Contents());
        Assert.Equal("refusing to write 'sub/escaped.txt': 'sub' is a symbolic link", error.Message);
    }

    [SymlinkFact]
    public void A_delete_under_a_symlinked_directory_removes_nothing()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        File.WriteAllText(Path.Combine(outside.Location, "victim.txt"), "keep me");
        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);

        var error = Assert.Throws<MyGitException>(() => Repository.DeleteWorkingFile("sub/victim.txt"));

        Assert.Equal(["victim.txt"], outside.Contents());
        Assert.Equal("refusing to delete 'sub/victim.txt': 'sub' is a symbolic link", error.Message);
    }

    /// <summary>
    /// The first of the two read-side guards, and the Phase 9 decision: the scan neither follows
    /// a directory link nor reports a file link. Until this test, nothing pinned it - deleting
    /// the skip turned no test red, because the read guard below caught everything downstream.
    /// </summary>
    [SymlinkFact]
    public void The_working_tree_scan_reports_nothing_through_a_link()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        File.WriteAllText(Path.Combine(outside.Location, "a.txt"), "outside content");
        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);
        File.CreateSymbolicLink(Path.Combine(repository.Root, "link.txt"), Path.Combine(outside.Location, "a.txt"));
        repository.WriteFile("real.txt", "inside");

        Assert.Equal(["real.txt"], Repository.ScanWorkingDirectory());
    }

    /// <summary>The read-side twin: a path through a link is reported absent rather than read.</summary>
    [SymlinkFact]
    public void A_read_under_a_symlinked_directory_reports_the_file_absent()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        File.WriteAllText(Path.Combine(outside.Location, "a.txt"), "outside content");
        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);

        Assert.False(Repository.TryReadWorkingFileFromRoot("sub/a.txt", out var contents));
        Assert.Null(contents);
    }

    /// <summary>
    /// Status and diff are guarded twice: the scan never reports a path through a link, and the
    /// read refuses one. Either alone keeps outside content out, so this fails only if both go.
    /// </summary>
    [SymlinkFact]
    public void Diff_never_shows_content_from_behind_a_symlinked_directory()
    {
        using var console = new ConsoleCapture();
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        repository.WriteFile("sub/a.txt", "tracked content\n");
        AddCommand.Execute(["sub/a.txt"]);

        Directory.Delete(Path.Combine(repository.Root, "sub"), recursive: true);
        File.WriteAllText(Path.Combine(outside.Location, "a.txt"), "outside content\n");
        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);

        DiffCommand.Execute([]);

        Assert.DoesNotContain("outside content", console.Output);
        Assert.Contains("-tracked content", console.Output);
    }

    /// <summary>
    /// add is the read path that was open: it read through the link and stored what it found
    /// outside the repository as a blob, where diff --staged would then print it.
    /// </summary>
    [SymlinkFact]
    public void Adding_a_path_beyond_a_symlinked_directory_stages_nothing()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        File.WriteAllText(Path.Combine(outside.Location, "a.txt"), "outside content");
        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute(["sub/a.txt"]));

        var hash = GitObject.ComputeHash(GitObject.Blob, "outside content"u8);
        Assert.False(repository.RepositoryFileExists(Path.Combine("objects", hash[..2], hash[2..])));
        Assert.False(repository.RepositoryFileExists("index"));
        Assert.Equal("'sub/a.txt' is beyond a symbolic link 'sub'", error.Message);
    }

    /// <summary>
    /// A link staged as a file would be stored as its target's content under 100644, where Git
    /// stores a link as 120000 holding the link path - a tree Git disagrees with.
    /// </summary>
    [SymlinkFact]
    public void Adding_a_symlink_itself_stages_nothing()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        File.WriteAllText(Path.Combine(outside.Location, "target.txt"), "outside content");
        File.CreateSymbolicLink(Path.Combine(repository.Root, "link.txt"), Path.Combine(outside.Location, "target.txt"));

        var error = Assert.Throws<MyGitException>(() => AddCommand.Execute(["link.txt"]));

        var hash = GitObject.ComputeHash(GitObject.Blob, "outside content"u8);
        Assert.False(repository.RepositoryFileExists(Path.Combine("objects", hash[..2], hash[2..])));
        Assert.False(repository.RepositoryFileExists("index"));
        Assert.Equal("'link.txt' is a symbolic link (not supported)", error.Message);
    }

    /// <summary>
    /// The link can be the file itself, not only a parent: writing to it writes to its target.
    /// The target does not exist yet, so a dangling link has to be caught too.
    /// </summary>
    [SymlinkFact]
    public void A_write_to_a_path_that_is_itself_a_symlink_lands_nowhere()
    {
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();
        File.CreateSymbolicLink(Path.Combine(repository.Root, "c.txt"), Path.Combine(outside.Location, "c.txt"));

        var error = Assert.Throws<MyGitException>(() => Repository.WriteWorkingFile("c.txt", "x"u8));

        Assert.Empty(outside.Contents());
        Assert.Equal("refusing to write 'c.txt': 'c.txt' is a symbolic link", error.Message);
    }

    /// <summary>
    /// Checkout decides before it writes. The link is on the second path it would write, so if
    /// only the per-file guard caught it, <c>a.txt</c> would already be switched while HEAD and
    /// the index still named main.
    /// </summary>
    [SymlinkFact]
    public void Checkout_refuses_a_symlinked_target_before_changing_anything()
    {
        using var identity = new EnvironmentScope(
            ("MYGIT_AUTHOR_NAME", "Wail"),
            ("MYGIT_AUTHOR_EMAIL", "wail@example.com"),
            ("MYGIT_AUTHOR_DATE", "1788692601 +0300"));
        using var console = new ConsoleCapture();
        using var outside = new OutsideDirectory();
        using var repository = new TempRepository();

        repository.WriteFile("a.txt", "main content");
        AddCommand.Execute(["a.txt"]);
        CommitCommand.Execute(["-m", "on main"]);
        BranchCommand.Execute(["feature"]);
        CheckoutCommand.Execute(["feature"]);
        repository.WriteFile("a.txt", "feature content");
        repository.WriteFile("sub/b.txt", "only on feature");
        AddCommand.Execute(["a.txt", "sub/b.txt"]);
        CommitCommand.Execute(["-m", "on feature"]);
        CheckoutCommand.Execute(["main"]);

        Directory.CreateSymbolicLink(Path.Combine(repository.Root, "sub"), outside.Location);
        var indexBefore = repository.ReadRepositoryFile("index");

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["feature"]));

        Assert.Empty(outside.Contents());
        Assert.Equal("main content", File.ReadAllText(Path.Combine(repository.Root, "a.txt")));
        Assert.Equal(indexBefore, repository.ReadRepositoryFile("index"));
        Assert.Equal("ref: refs/heads/main\n", Encoding.UTF8.GetString(repository.ReadRepositoryFile("HEAD")));
        Assert.Equal("refusing to check out 'feature': 'sub' is a symbolic link", error.Message);
    }
}

/// <summary>
/// A fact that is reported as skipped, rather than failed or vacuously passed, where the
/// process cannot create a symbolic link - Windows without Developer Mode, for one.
/// </summary>
internal sealed class SymlinkFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> CanCreateLinks = new(Probe);

    public SymlinkFactAttribute()
    {
        if (!CanCreateLinks.Value)
        {
            Skip = "this platform cannot create symbolic links";
        }
    }

    private static bool Probe()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygit-tests", $"link-probe-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(directory);
            File.CreateSymbolicLink(Path.Combine(directory, "link"), Path.Combine(directory, "target"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Litter in the temp directory, nothing more.
            }
        }
    }
}
