namespace MyGit.Tests;

/// <summary>
/// Commit objects captured from real Git and stored verbatim under <c>testdata/commits</c>.
/// </summary>
/// <remarks>
/// Each file is named for the object id Git gave it, so the filename is an independent
/// assertion: hashing the bytes must reproduce the name. Nothing here was produced by
/// <see cref="Objects.Commit.Serialize"/> - that is the entire point of these fixtures.
/// </remarks>
internal static class TestData
{
    private static string CommitsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "testdata", "commits");

    /// <summary>Every fixture, as (expected hash from the filename, raw object content).</summary>
    public static TheoryData<string> CommitHashes
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var file in Directory.GetFiles(CommitsDirectory, "*.commit").Order(StringComparer.Ordinal))
            {
                data.Add(Path.GetFileNameWithoutExtension(file));
            }

            return data;
        }
    }

    public static byte[] ReadCommit(string hash) =>
        File.ReadAllBytes(Path.Combine(CommitsDirectory, $"{hash}.commit"));
}
