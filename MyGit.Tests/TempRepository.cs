using MyGit;

namespace MyGit.Tests;

/// <summary>
/// A throwaway repository in the system temp directory, made current for the duration of a
/// test and deleted on dispose.
/// </summary>
/// <remarks>
/// <see cref="Repository"/> resolves everything from the process's current directory, which is
/// global state - so tests that use this must not run concurrently. Parallelism is disabled
/// assembly-wide in <c>AssemblyInfo.cs</c> for exactly that reason.
/// </remarks>
internal sealed class TempRepository : IDisposable
{
    private readonly string previousDirectory;

    public TempRepository()
    {
        var path = Path.Combine(Path.GetTempPath(), "mygit-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);

        previousDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(path);

        // Read the resolved path back: on macOS the temp directory is reached through a
        // symlink, and Repository compares against the physical path the OS reports.
        Root = Directory.GetCurrentDirectory();

        Repository.Init(Root);
    }

    /// <summary>The repository root, as an absolute physical path.</summary>
    public string Root { get; }

    /// <summary>Writes a working-tree file, creating parent directories.</summary>
    public void WriteFile(string relativePath, string contents) =>
        WriteFile(relativePath, System.Text.Encoding.UTF8.GetBytes(contents));

    public void WriteFile(string relativePath, byte[] contents)
    {
        var full = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, contents);
    }

    /// <summary>Reads a file from inside <c>.mygit</c>, for assertions about on-disk format.</summary>
    public byte[] ReadRepositoryFile(string relativePath) =>
        File.ReadAllBytes(Path.Combine(Root, Repository.GitDirName, relativePath));

    /// <summary>Writes raw bytes inside <c>.mygit</c>, for building deliberately corrupt state.</summary>
    public void WriteRepositoryFile(string relativePath, byte[] contents)
    {
        var full = Path.Combine(Root, Repository.GitDirName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, contents);
    }

    /// <summary>Stores an object byte for byte, bypassing every serialiser's validation.</summary>
    public string StoreObject(string type, byte[] body)
    {
        var hash = GitObject.ComputeHash(type, body);

        WriteRepositoryFile(
            Path.Combine("objects", hash[..2], hash[2..]),
            GitObject.Compress(GitObject.Serialize(type, body)));

        return hash;
    }

    public bool RepositoryFileExists(string relativePath) =>
        File.Exists(Path.Combine(Root, Repository.GitDirName, relativePath));

    public void Dispose()
    {
        Directory.SetCurrentDirectory(previousDirectory);

        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leaked temp directory must never turn a passing test red.
        }
    }
}
