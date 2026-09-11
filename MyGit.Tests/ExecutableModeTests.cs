using System.Runtime.Versioning;
using System.Text;
using MyGit.Commands;
using MyGit.Objects;

namespace MyGit.Tests;

/// <summary>
/// Mode 100755, end to end: detected when staging, carried by the index, written into trees,
/// compared by status and diff, restored by checkout.
/// </summary>
/// <remarks>
/// The expected hashes come from real Git: the same files, with the same permissions, staged
/// and committed with GIT_AUTHOR_* and GIT_COMMITTER_* set to the fixed identity.
/// </remarks>
public class ExecutableModeTests
{
    private const string RunScript = "#!/bin/sh\necho hi\n";
    private const string RunScriptBlob = "4163036efa65bd4a469e752267498f01ea36a55c";

    // ---- platform-independent: the formats and the comparison ------------------------------

    [Fact]
    public void A_tree_holding_one_executable_hashes_as_git_hashes_it()
    {
        var body = Tree.Serialize([new TreeEntry(Tree.ExecutableMode, "run.sh", RunScriptBlob)]);

        Assert.Equal("31e608648b097abeeae5708b175b2638af0a598f", GitObject.ComputeHash(GitObject.Tree, body));
    }

    [Fact]
    public void The_index_records_the_mode_as_a_third_field_and_reads_it_back()
    {
        using var repository = new TempRepository();

        Repository.WriteIndex([new IndexEntry("run.sh", RunScriptBlob, Tree.ExecutableMode)]);

        Assert.Equal($"run.sh,{RunScriptBlob},100755\n", Encoding.UTF8.GetString(repository.ReadRepositoryFile("index")));
        Assert.Equal(Tree.ExecutableMode, Assert.Single(Repository.ReadIndex()).Mode);
    }

    /// <summary>Every index written before modes were recorded has two fields per line.</summary>
    [Fact]
    public void An_index_line_without_a_mode_is_a_regular_file()
    {
        using var repository = new TempRepository();
        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"a,b.txt,{RunScriptBlob}\n"));

        var entry = Assert.Single(Repository.ReadIndex());

        Assert.Equal(new IndexEntry("a,b.txt", RunScriptBlob, Tree.FileMode), entry);
    }

    [Theory]
    [InlineData("100664")]
    [InlineData("40000")]
    [InlineData("120000")]
    public void An_index_line_with_a_mode_that_is_not_a_file_mode_is_corrupt(string mode)
    {
        using var repository = new TempRepository();
        repository.WriteRepositoryFile("index", Encoding.UTF8.GetBytes($"a.txt,{RunScriptBlob},{mode}\n"));

        var error = Assert.Throws<MyGitException>(() => Repository.ReadIndex());

        Assert.Equal("corrupt index: invalid mode on line 1", error.Message);
    }

    /// <summary><c>chmod +x</c> on a tracked file, with its content untouched, is a change.</summary>
    [Fact]
    public void A_change_of_mode_alone_is_a_modification()
    {
        var staged = new Dictionary<string, TrackedFile>(StringComparer.Ordinal) { ["run.sh"] = new(RunScriptBlob, Tree.FileMode) };
        var onDisk = new Dictionary<string, TrackedFile>(StringComparer.Ordinal) { ["run.sh"] = new(RunScriptBlob, Tree.ExecutableMode) };

        var status = Status.Compare(staged, staged, onDisk);

        Assert.Equal([new StatusEntry("run.sh", StatusChange.Modified)], status.NotStaged);
    }

    [Theory]
    [InlineData(null, "100755", "diff --git a/f b/f\nnew file mode 100755\n")]
    [InlineData("100644", null, "diff --git a/f b/f\ndeleted file mode 100644\n")]
    [InlineData("100644", "100755", "diff --git a/f b/f\nold mode 100644\nnew mode 100755\n")]
    [InlineData("100755", "100755", "diff --git a/f b/f\n")]
    public void The_diff_header_carries_the_mode_lines_git_writes(string? oldMode, string? newMode, string expected) =>
        Assert.Equal(expected, UnifiedDiff.Header("f", oldMode, newMode));

    // ---- on disk: detection and restoration need a real executable bit ---------------------

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Staging_and_committing_executables_produces_the_commit_hash_real_git_produces()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = new TempRepository();

        WriteWithMode(repository, "run.sh", RunScript, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        repository.WriteFile("plain.txt", "plain\n");
        // 0700: only the owner's execute bit counts, exactly as in Git.
        WriteWithMode(repository, "tools/build.sh", "#!/bin/sh\n", UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        AddCommand.Execute(["run.sh", "plain.txt", "tools/build.sh"]);

        Assert.Equal("9f1db81e9068c4c449cd48f3f3a0dca22a753971", Repository.WriteTreeFromIndex());

        CommitCommand.Execute(["-m", "first"]);

        Assert.Equal("a84c07d1785f189fac08a346f9914bd8d95d6ed0", Repository.ResolveHead());
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Status_and_diff_report_a_chmod_on_a_tracked_file()
    {
        using var console = new ConsoleCapture();
        using var repository = new TempRepository();
        repository.WriteFile("run.sh", RunScript);
        AddCommand.Execute(["run.sh"]);

        AddExecute(Path.Combine(repository.Root, "run.sh"));

        Assert.Equal([new StatusEntry("run.sh", StatusChange.Modified)], Snapshot.Current().NotStaged);

        var before = console.Output.Length;
        DiffCommand.Execute([]);

        Assert.Equal("diff --git a/run.sh b/run.sh\nold mode 100644\nnew mode 100755\n", console.Output[before..]);
    }

    /// <summary>
    /// Both directions, through a real branch switch. Writing over an existing file keeps its
    /// permissions, so checkout has to clear the bit as deliberately as it sets it.
    /// </summary>
    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Checkout_sets_and_clears_the_executable_bit()
    {
        using var identity = EnvironmentScope.FixedIdentity();
        using var console = new ConsoleCapture();
        using var repository = new TempRepository();
        var script = Path.Combine(repository.Root, "run.sh");

        repository.WriteFile("run.sh", RunScript);
        AddCommand.Execute(["run.sh"]);
        CommitCommand.Execute(["-m", "regular"]);
        BranchCommand.Execute(["regular"]);

        AddExecute(script);
        AddCommand.Execute(["run.sh"]);
        CommitCommand.Execute(["-m", "executable"]);

        CheckoutCommand.Execute(["regular"]);
        Assert.False(File.GetUnixFileMode(script).HasFlag(UnixFileMode.UserExecute), "checkout left the bit set");
        Assert.True(Snapshot.Current().IsClean);

        CheckoutCommand.Execute(["main"]);
        Assert.True(File.GetUnixFileMode(script).HasFlag(UnixFileMode.UserExecute), "checkout did not set the bit");
        Assert.True(Snapshot.Current().IsClean);
    }

    [UnsupportedOSPlatform("windows")]
    private static void WriteWithMode(TempRepository repository, string path, string contents, UnixFileMode mode)
    {
        repository.WriteFile(path, contents);
        File.SetUnixFileMode(Path.Combine(repository.Root, path), mode);
    }

    [UnsupportedOSPlatform("windows")]
    private static void AddExecute(string path) =>
        File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
}

/// <summary>A fact reported as skipped on Windows, which has no executable bit to test.</summary>
internal sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Windows has no executable bit";
        }
    }
}
