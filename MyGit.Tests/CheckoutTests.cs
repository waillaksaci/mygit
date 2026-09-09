using MyGit.Commands;

namespace MyGit.Tests;

/// <summary>
/// Branching and switching, end to end in a temporary repository.
/// </summary>
public class CheckoutTests
{
    private static EnvironmentScope FixedIdentity() =>
        new(("MYGIT_AUTHOR_NAME", "Wail"),
            ("MYGIT_AUTHOR_EMAIL", "wail@example.com"),
            ("MYGIT_AUTHOR_DATE", "1788692601 +0300"));

    private static string Read(TempRepository repository, string path) =>
        File.ReadAllText(Path.Combine(repository.Root, path));

    private static bool Exists(TempRepository repository, string path) =>
        File.Exists(Path.Combine(repository.Root, path));

    /// <summary>
    /// Two branches that disagree about one file and about whether another exists at all.
    /// </summary>
    private static TempRepository TwoBranches()
    {
        var repository = new TempRepository();

        repository.WriteFile("a.txt", "main content");
        AddCommand.Execute(["a.txt"]);
        CommitCommand.Execute(["-m", "on main"]);

        BranchCommand.Execute(["feature"]);
        CheckoutCommand.Execute(["feature"]);

        repository.WriteFile("a.txt", "feature content");
        repository.WriteFile("sub/b.txt", "only on feature");
        AddCommand.Execute(["a.txt", "sub/b.txt"]);
        CommitCommand.Execute(["-m", "on feature"]);

        return repository;
    }

    [Fact]
    public void Switching_branches_restores_contents_and_leaves_a_clean_tree()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        Assert.Equal("feature content", Read(repository, "a.txt"));
        Assert.Equal("only on feature", Read(repository, "sub/b.txt"));
        Assert.True(Snapshot.Current().IsClean);

        Assert.Equal(0, CheckoutCommand.Execute(["main"]));

        Assert.Equal("main content", Read(repository, "a.txt"));
        Assert.False(Exists(repository, "sub/b.txt"));

        // The directory the deletion emptied goes too, as Git does.
        Assert.False(Directory.Exists(Path.Combine(repository.Root, "sub")));

        // The index must describe what was just materialised. Without step 6 of checkout this
        // is where it shows: status would call every file deleted.
        Assert.True(Snapshot.Current().IsClean);
        Assert.Equal("ref: refs/heads/main\n", System.Text.Encoding.UTF8.GetString(repository.ReadRepositoryFile("HEAD")));

        Assert.Equal(0, CheckoutCommand.Execute(["feature"]));

        Assert.Equal("feature content", Read(repository, "a.txt"));
        Assert.Equal("only on feature", Read(repository, "sub/b.txt"));
        Assert.True(Snapshot.Current().IsClean);
    }

    [Fact]
    public void A_modified_tracked_file_refuses_the_checkout_and_nothing_is_written()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        repository.WriteFile("a.txt", "local edit, uncommitted");
        var before = File.ReadAllBytes(Path.Combine(repository.Root, "a.txt"));

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["main"]));

        Assert.StartsWith("your local changes would be overwritten by checkout:", error.Message);
        Assert.Contains("a.txt", error.Message);

        Assert.Equal(before, File.ReadAllBytes(Path.Combine(repository.Root, "a.txt")));
        Assert.Equal("only on feature", Read(repository, "sub/b.txt"));
        Assert.Equal("ref: refs/heads/feature\n", System.Text.Encoding.UTF8.GetString(repository.ReadRepositoryFile("HEAD")));
    }

    [Fact]
    public void An_untracked_file_the_target_does_not_contain_survives_the_switch()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        repository.WriteFile("scratch.txt", "mine");

        Assert.Equal(0, CheckoutCommand.Execute(["main"]));

        Assert.Equal("mine", Read(repository, "scratch.txt"));
    }

    [Fact]
    public void Creating_a_branch_does_not_switch_to_it()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        Assert.Equal(0, BranchCommand.Execute(["another"]));

        Assert.Equal("ref: refs/heads/feature\n", System.Text.Encoding.UTF8.GetString(repository.ReadRepositoryFile("HEAD")));
        Assert.Equal(["another", "feature", "main"], Repository.ListBranches());
    }

    [Fact]
    public void Checking_out_a_branch_that_does_not_exist_is_fatal()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["nope"]));

        Assert.Equal("pathspec 'nope' did not match any branch known to mygit", error.Message);
    }

    [Fact]
    public void A_branch_cannot_be_created_twice_or_deleted_while_checked_out()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        Assert.Equal(
            "a branch named 'main' already exists",
            Assert.Throws<MyGitException>(() => BranchCommand.Execute(["main"])).Message);

        Assert.Equal(
            "cannot delete branch 'feature': it is currently checked out",
            Assert.Throws<MyGitException>(() => BranchCommand.Execute(["-d", "feature"])).Message);
    }

    [Fact]
    public void A_branch_name_colliding_with_an_existing_ones_path_is_refused()
    {
        using var identity = FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches();

        // 'feature' is a ref file, so 'feature/deep' would need it to be a directory.
        Assert.Equal(
            "cannot create branch 'feature/deep': branch 'feature' already exists",
            Assert.Throws<MyGitException>(() => BranchCommand.Execute(["feature/deep"])).Message);

        BranchCommand.Execute(["topic/deep"]);

        // ...and the reverse: 'topic' is now a directory.
        Assert.Equal(
            "cannot create branch 'topic': branch 'topic/deep' already exists beneath it",
            Assert.Throws<MyGitException>(() => BranchCommand.Execute(["topic"])).Message);
    }
}
