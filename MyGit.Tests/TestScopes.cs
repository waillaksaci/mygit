namespace MyGit.Tests;

/// <summary>
/// Sets environment variables for the duration of a test and restores them afterwards.
/// </summary>
/// <remarks>
/// A test that reads ambient MYGIT_AUTHOR_* would pass only on a machine that happens to have
/// them set. Setting them explicitly here makes the commit hashes deterministic everywhere.
/// Environment variables are per-process state, which is safe only because parallelism is
/// disabled assembly-wide - see AssemblyInfo.cs.
/// </remarks>
internal sealed class EnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> previous = new(StringComparer.Ordinal);

    public EnvironmentScope(params (string Name, string? Value)[] variables)
    {
        foreach (var (name, value) in variables)
        {
            previous[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    public void Dispose()
    {
        foreach (var (name, value) in previous)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}

/// <summary>Captures everything a command writes to stdout.</summary>
internal sealed class ConsoleCapture : IDisposable
{
    private readonly TextWriter previous = Console.Out;
    private readonly StringWriter captured = new();

    public ConsoleCapture() => Console.SetOut(captured);

    public string Output => captured.ToString();

    public void Dispose() => Console.SetOut(previous);
}
