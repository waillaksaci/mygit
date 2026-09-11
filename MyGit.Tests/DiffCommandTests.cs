using MyGit.Commands;

namespace MyGit.Tests;

/// <summary>
/// The diff command against a real repository.
/// </summary>
public class DiffCommandTests
{
    private static string Numbered(int count, string suffix = "") =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"line {i}{suffix}\n"));

    /// <summary>Runs a command and returns only what it wrote to stdout.</summary>
    private static string Output(Func<int> command)
    {
        using var console = new ConsoleCapture();

        Assert.Equal(0, command());

        return console.Output;
    }

    [Fact]
    public void A_modified_tracked_file_is_shown_against_the_index()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        repository.WriteFile("f.txt", Numbered(10));

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["f.txt"]);
            CommitCommand.Execute(["-m", "first"]);
        }

        repository.WriteFile("f.txt", Numbered(10).Replace("line 5\n", "line 5 CHANGED\n"));

        Assert.Equal(
            """
            diff --git a/f.txt b/f.txt
            --- a/f.txt
            +++ b/f.txt
            @@ -2,7 +2,7 @@ line 1
             line 2
             line 3
             line 4
            -line 5
            +line 5 CHANGED
             line 6
             line 7
             line 8

            """.ReplaceLineEndings("\n"),
            Output(() => DiffCommand.Execute([])));
    }

    /// <summary>
    /// REGRESSION: diff once reported untracked files as whole-file additions against
    /// /dev/null, which tripled its output on a real repository.
    /// </summary>
    /// <remarks>
    /// A conceptual error rather than an off-by-one: an untracked file is not a change to
    /// anything the index knows about, so it belongs to status. Git behaves the same way.
    /// </remarks>
    [Fact]
    public void An_untracked_file_does_not_appear_in_diff()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        repository.WriteFile("tracked.txt", "one\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["tracked.txt"]);
            CommitCommand.Execute(["-m", "first"]);
        }

        repository.WriteFile("untracked.txt", "brand new file\n");

        Assert.Equal(string.Empty, Output(() => DiffCommand.Execute([])));

        // ...while status does report it, which is where it belongs.
        Assert.Equal(["untracked.txt"], Snapshot.Current().Untracked);

        // And once tracked, a change to it does show up.
        using (new ConsoleCapture())
        {
            AddCommand.Execute(["untracked.txt"]);
        }

        repository.WriteFile("untracked.txt", "now modified\n");

        Assert.Contains("+++ b/untracked.txt", Output(() => DiffCommand.Execute([])));
    }

    [Fact]
    public void A_clean_tree_produces_no_output()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        repository.WriteFile("f.txt", "unchanged\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["f.txt"]);
            CommitCommand.Execute(["-m", "first"]);
        }

        Assert.Equal(string.Empty, Output(() => DiffCommand.Execute([])));
        Assert.Equal(string.Empty, Output(() => DiffCommand.Execute(["--staged"])));
    }

    [Fact]
    public void Staged_shows_the_index_against_head()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        repository.WriteFile("f.txt", "one\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["f.txt"]);
            CommitCommand.Execute(["-m", "first"]);
        }

        repository.WriteFile("f.txt", "two\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["f.txt"]);
        }

        // Staged against HEAD: the change is there.
        Assert.Contains("-one\n+two\n", Output(() => DiffCommand.Execute(["--staged"])));

        // Working tree against index: nothing, because the change is staged.
        Assert.Equal(string.Empty, Output(() => DiffCommand.Execute([])));
    }

    [Fact]
    public void A_deleted_file_diffs_against_dev_null()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        repository.WriteFile("gone.txt", "content\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["gone.txt"]);
            CommitCommand.Execute(["-m", "first"]);
        }

        File.Delete(Path.Combine(repository.Root, "gone.txt"));

        var diff = Output(() => DiffCommand.Execute([]));

        Assert.StartsWith("diff --git a/gone.txt b/gone.txt\ndeleted file mode 100644\n--- a/gone.txt\n+++ /dev/null\n", diff);
        Assert.Contains("-content\n", diff);
    }

    [Fact]
    public void Two_branches_can_be_diffed_by_name()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        repository.WriteFile("f.txt", "on main\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["f.txt"]);
            CommitCommand.Execute(["-m", "main"]);
            BranchCommand.Execute(["feature"]);
            CheckoutCommand.Execute(["feature"]);
        }

        repository.WriteFile("f.txt", "on feature\n");

        using (new ConsoleCapture())
        {
            AddCommand.Execute(["f.txt"]);
            CommitCommand.Execute(["-m", "feature"]);
        }

        var diff = Output(() => DiffCommand.Execute(["main", "feature"]));

        Assert.Contains("-on main\n+on feature\n", diff);

        // ...and the other way round.
        Assert.Contains("-on feature\n+on main\n", Output(() => DiffCommand.Execute(["feature", "main"])));
    }

    [Fact]
    public void An_unknown_revision_is_fatal()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var repository = new TempRepository();

        using var console = new ConsoleCapture();

        Assert.Equal(
            "ambiguous argument 'nope': unknown revision",
            Assert.Throws<MyGitException>(() => DiffCommand.Execute(["nope", "alsonope"])).Message);
    }
}
