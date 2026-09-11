using MyGit.Commands;

namespace MyGit.Tests;

/// <summary>
/// The whole pipeline in one assertion. With the identity fixed, init - add - commit is
/// deterministic end to end, so a single commit hash covers blob hashing, tree building,
/// commit serialisation and the ref write together.
/// </summary>
/// <remarks>
/// The expected hashes come from real Git: the same files, staged and committed with
/// GIT_AUTHOR_* and GIT_COMMITTER_* set to these values, produced exactly these ids.
/// If this fails, the finer-grained tests say which layer moved.
/// </remarks>
public class GoldenPathTests
{
    private const string RootCommit = "1e88eb35a3d325992123c3501866e9f4e17e2e5a";
    private const string SecondCommit = "01880c2a07d0079986a361f2fabf64e34ed7e1af";

    [Fact]
    public void Init_add_commit_produces_the_commit_hash_real_git_produces()
    {
        using var repository = new TempRepository();
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();

        repository.WriteFile("hw.txt", "hello world");
        Assert.Equal(0, AddCommand.Execute(["hw.txt"]));
        Assert.Equal(0, CommitCommand.Execute(["-m", "first"]));

        Assert.Equal(RootCommit, Repository.ResolveHead());

        repository.WriteFile("bye.txt", "goodbye");
        Assert.Equal(0, AddCommand.Execute(["bye.txt"]));
        Assert.Equal(0, CommitCommand.Execute(["-m", "second"]));

        Assert.Equal(SecondCommit, Repository.ResolveHead());
    }

    [Fact]
    public void Log_walks_the_chain_newest_first()
    {
        using var repository = new TempRepository();
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();

        repository.WriteFile("hw.txt", "hello world");
        AddCommand.Execute(["hw.txt"]);
        CommitCommand.Execute(["-m", "first"]);

        repository.WriteFile("bye.txt", "goodbye");
        AddCommand.Execute(["bye.txt"]);
        CommitCommand.Execute(["-m", "second"]);

        var before = console.Output.Length;
        Assert.Equal(0, LogCommand.Execute([]));

        var log = console.Output[before..];
        var hashes = log.Split('\n')
            .Where(line => line.StartsWith("commit ", StringComparison.Ordinal))
            .Select(line => line["commit ".Length..])
            .ToArray();

        Assert.Equal([SecondCommit, RootCommit], hashes);
        Assert.Contains("    second", log);
        Assert.Contains("    first", log);
    }

    /// <summary>
    /// Author and committer differing in every field, then only in date. Both hashes come from
    /// real Git with the matching GIT_COMMITTER_* values; the second also proves the fallback is
    /// per field - the committer keeps the author's name and email and takes only the new date.
    /// </summary>
    [Fact]
    public void A_distinct_committer_produces_the_commit_hash_real_git_produces()
    {
        using var repository = new TempRepository();
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();

        repository.WriteFile("hw.txt", "hello world");
        AddCommand.Execute(["hw.txt"]);
        using (new EnvironmentScope(
            ("MYGIT_COMMITTER_NAME", "Rebase Bot"),
            ("MYGIT_COMMITTER_EMAIL", "bot@example.com"),
            ("MYGIT_COMMITTER_DATE", "1788700000 -0500")))
        {
            CommitCommand.Execute(["-m", "first"]);
        }

        Assert.Equal("656d7f012526bbbb6e8347aad78fd306dfad905d", Repository.ResolveHead());

        // Appended to a file with no trailing newline, exactly as the Git run did.
        repository.WriteFile("hw.txt", "hello worldmore\n");
        AddCommand.Execute(["hw.txt"]);
        using (new EnvironmentScope(("MYGIT_COMMITTER_DATE", "1788700000 -0500")))
        {
            CommitCommand.Execute(["-m", "second"]);
        }

        Assert.Equal("08d41da3343e75f3bd4a63f7feaf71a1bb46f19b", Repository.ResolveHead());
    }

    [Fact]
    public void A_malformed_committer_date_is_fatal_and_names_the_variable()
    {
        using var repository = new TempRepository();
        using var identity = EnvironmentScope.FixedIdentity();
        using var committerDate = new EnvironmentScope(("MYGIT_COMMITTER_DATE", "yesterday"));

        repository.WriteFile("hw.txt", "hello world");
        AddCommand.Execute(["hw.txt"]);

        var error = Assert.Throws<MyGitException>(() => CommitCommand.Execute(["-m", "first"]));

        Assert.Equal("invalid MYGIT_COMMITTER_DATE 'yesterday': expected '<unix seconds> <+hhmm>'", error.Message);
        Assert.Null(Repository.ResolveHead());
    }

    [Fact]
    public void Commit_refuses_an_empty_index_without_writing_an_empty_tree()
    {
        using var repository = new TempRepository();
        using var identity = EnvironmentScope.FixedIdentity();

        var error = Assert.Throws<MyGitException>(() => CommitCommand.Execute(["-m", "nothing here"]));

        Assert.Equal("nothing to commit", error.Message);

        // The empty tree would be the first object written if the check ran too late.
        Assert.False(repository.RepositoryFileExists(Path.Combine("objects", "4b", "825dc642cb6eb9a060e54bf8d69288fbee4904")));
        Assert.Null(Repository.ResolveHead());
    }
}
