// DECISION: test parallelism is disabled for the whole assembly.
//
// Three separate pieces of per-process global state depend on this, and each would produce
// cross-talk between concurrently running collections rather than a clean failure:
//
//   1. TempRepository changes the process's current working directory. Repository resolves the
//      repository root by walking up from it, so two tests running at once would each find the
//      other's repository - failures that read like corruption bugs rather than a race.
//   2. ConsoleCapture redirects Console.Out to a StringWriter to assert on command output.
//      A concurrent test's output would land in the captured buffer, or be swallowed entirely.
//   3. EnvironmentScope sets MYGIT_AUTHOR_* so commit hashes are deterministic. Environment
//      variables are process-wide, so an overlapping test would see another test's identity
//      and produce a different, correct-looking hash.
//
// The alternative - threading an explicit repository root, output writer and identity through
// every Repository and command entry point - is a wide refactor that buys nothing here: the
// whole suite runs in about a tenth of a second.
//
// If parallelism is ever re-enabled, all three of the above must be addressed together.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
