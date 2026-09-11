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
