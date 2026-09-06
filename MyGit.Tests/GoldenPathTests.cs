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

    private static EnvironmentScope FixedIdentity() =>
        new(("MYGIT_AUTHOR_NAME", "Wail"),
            ("MYGIT_AUTHOR_EMAIL", "wail@example.com"),
            ("MYGIT_AUTHOR_DATE", "1788692601 +0300"));

    [Fact]
    public void Init_add_commit_produces_the_commit_hash_real_git_produces()
    {
        using var repository = new TempRepository();
        using var identity = FixedIdentity();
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
        using var identity = FixedIdentity();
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

    [Fact]
    public void Commit_refuses_an_empty_index_without_writing_an_empty_tree()
    {
        using var repository = new TempRepository();
        using var identity = FixedIdentity();

        var error = Assert.Throws<MyGitException>(() => CommitCommand.Execute(["-m", "nothing here"]));

        Assert.Equal("nothing to commit", error.Message);

        // The empty tree would be the first object written if the check ran too late.
        Assert.False(repository.RepositoryFileExists(Path.Combine("objects", "4b", "825dc642cb6eb9a060e54bf8d69288fbee4904")));
        Assert.Null(Repository.ResolveHead());
    }
}
