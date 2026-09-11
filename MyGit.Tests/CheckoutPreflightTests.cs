using System.Text;
using MyGit.Commands;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// Everything checkout can know before writing, it finds out before writing. Each refusal here
/// used to be discovered partway through - after earlier files had already been switched, with
/// the index and HEAD still naming the old branch.
/// </summary>
/// <remarks>
/// In every case <c>a.txt</c> differs between the branches and sorts before the path that causes
/// the refusal, so a checkout that found out late would already have rewritten it.
/// </remarks>
public class CheckoutPreflightTests
{
    /// <summary>main has a.txt; feature changes a.txt and adds whatever <paramref name="addOnFeature"/> stages. Ends on main.</summary>
    private static TempRepository TwoBranches(Action<TempRepository> addOnFeature)
    {
        var repository = new TempRepository();

        repository.WriteFile("a.txt", "a on main\n");
        AddCommand.Execute(["a.txt"]);
        CommitCommand.Execute(["-m", "main"]);
        BranchCommand.Execute(["feature"]);
        CheckoutCommand.Execute(["feature"]);

        repository.WriteFile("a.txt", "a on feature\n");
        AddCommand.Execute(["a.txt"]);
        addOnFeature(repository);
        CommitCommand.Execute(["-m", "feature"]);
        CheckoutCommand.Execute(["main"]);

        return repository;
    }

    /// <summary>The working tree, index and HEAD, as bytes, for an exact before/after comparison.</summary>
    private static (string A, byte[] Index, byte[] Head) State(TempRepository repository) =>
        (File.ReadAllText(Path.Combine(repository.Root, "a.txt")),
         repository.ReadRepositoryFile("index"),
         repository.ReadRepositoryFile("HEAD"));

    private static void AssertNothingChanged(TempRepository repository, (string A, byte[] Index, byte[] Head) before)
    {
        var after = State(repository);
        Assert.Equal(before.A, after.A);
        Assert.Equal(before.Index, after.Index);
        Assert.Equal(before.Head, after.Head);
    }

    [Fact]
    public void A_missing_blob_refuses_the_checkout_with_nothing_changed()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches(r => { r.WriteFile("b.txt", "b on feature\n"); AddCommand.Execute(["b.txt"]); });

        var lost = GitObject.ComputeHash(GitObject.Blob, "b on feature\n"u8);
        File.Delete(Path.Combine(repository.Root, Repository.GitDirName, "objects", lost[..2], lost[2..]));
        var before = State(repository);

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["feature"]));

        AssertNothingChanged(repository, before);
        Assert.False(File.Exists(Path.Combine(repository.Root, "b.txt")));
        Assert.Equal($"not a valid object name: {lost}", error.Message);
    }

    /// <summary>A file-mode tree entry that points at a tree would be written out as raw tree bytes.</summary>
    [Fact]
    public void A_file_entry_that_names_a_tree_refuses_the_checkout_with_nothing_changed()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches(_ => { });

        var aBlob = GitObject.ComputeHash(GitObject.Blob, "a on feature\n"u8);
        var inner = repository.StoreObject(GitObject.Tree, RawTree.Entry("x.txt"));
        var root = repository.StoreObject(GitObject.Tree, [.. RawTree.Entry("a.txt", Tree.FileMode, aBlob), .. RawTree.Entry("b.txt", Tree.FileMode, inner)]);
        var author = Signature.AuthorFromEnvironment();
        var commit = repository.StoreObject(GitObject.Commit, Commit.Serialize(new Commit(root, [], author, author, [], "odd\n")));
        repository.WriteRepositoryFile("refs/heads/odd", Encoding.ASCII.GetBytes($"{commit}\n"));
        var before = State(repository);

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["odd"]));

        AssertNothingChanged(repository, before);
        Assert.Equal("refusing to check out 'odd': 'b.txt' names a tree, not a blob", error.Message);
    }

    [Fact]
    public void An_untracked_directory_where_the_target_has_a_file_refuses_with_nothing_changed()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches(r => { r.WriteFile("x", "x on feature\n"); AddCommand.Execute(["x"]); });
        repository.WriteFile("x/notes.txt", "mine\n");
        var before = State(repository);

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["feature"]));

        AssertNothingChanged(repository, before);
        Assert.Equal("mine\n", File.ReadAllText(Path.Combine(repository.Root, "x", "notes.txt")));
        Assert.Equal("refusing to check out 'feature': untracked 'x/notes.txt' is in the way of 'x'", error.Message);
    }

    [Fact]
    public void An_untracked_file_where_the_target_has_a_directory_refuses_with_nothing_changed()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = TwoBranches(r => { r.WriteFile("x/y.txt", "y on feature\n"); AddCommand.Execute(["x/y.txt"]); });
        repository.WriteFile("x", "mine\n");
        var before = State(repository);

        var error = Assert.Throws<MyGitException>(() => CheckoutCommand.Execute(["feature"]));

        AssertNothingChanged(repository, before);
        Assert.Equal("mine\n", File.ReadAllText(Path.Combine(repository.Root, "x")));
        Assert.Equal("refusing to check out 'feature': untracked 'x' is in the way of 'x/y.txt'", error.Message);
    }

    /// <summary>
    /// The check must not refuse what removals clear: a tracked file becoming a directory, and a
    /// tracked directory becoming a file, both ways round.
    /// </summary>
    [Fact]
    public void A_tracked_file_and_a_tracked_directory_can_swap_places()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = new TempRepository();

        repository.WriteFile("x", "x is a file\n");
        repository.WriteFile("d/inner.txt", "d is a directory\n");
        AddCommand.Execute(["x", "d/inner.txt"]);
        CommitCommand.Execute(["-m", "file x, directory d"]);
        BranchCommand.Execute(["swapped"]);

        // On main: x becomes a directory and d a file.
        File.Delete(Path.Combine(repository.Root, "x"));
        Directory.Delete(Path.Combine(repository.Root, "d"), recursive: true);
        repository.WriteFile("x/inner.txt", "x is a directory\n");
        repository.WriteFile("d", "d is a file\n");
        Repository.WriteIndex([]);
        AddCommand.Execute(["x/inner.txt", "d"]);
        CommitCommand.Execute(["-m", "directory x, file d"]);

        Assert.Equal(0, CheckoutCommand.Execute(["swapped"]));
        Assert.Equal("x is a file\n", File.ReadAllText(Path.Combine(repository.Root, "x")));
        Assert.Equal("d is a directory\n", File.ReadAllText(Path.Combine(repository.Root, "d", "inner.txt")));
        Assert.True(Snapshot.Current().IsClean);

        Assert.Equal(0, CheckoutCommand.Execute(["main"]));
        Assert.Equal("x is a directory\n", File.ReadAllText(Path.Combine(repository.Root, "x", "inner.txt")));
        Assert.Equal("d is a file\n", File.ReadAllText(Path.Combine(repository.Root, "d")));
        Assert.True(Snapshot.Current().IsClean);
    }
}
