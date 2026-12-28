using SharpFuzz;

namespace NT.Blazor.ErrorBoundary.FuzzTests;

// The command line every .FuzzTests project shares and Tests/fuzz.cs drives: "<target>" runs one target under libFuzzer, "--list" prints the target names.
// With FUZZ_PROGRESS set, a run also prints "fuzz-progress <inputs run>" to stderr four times a second, which fuzz.cs turns into its progress display.
internal static class FuzzRunner {
    public static int Run(string[] args, IReadOnlyDictionary<string, ReadOnlySpanAction> targets) {
        if (args is [var name] && targets.TryGetValue(name, out var target)) {
            long runs = 0;
            using var progress = Environment.GetEnvironmentVariable("FUZZ_PROGRESS") is null ? null : new Timer(_ => Console.Error.WriteLine($"fuzz-progress {Interlocked.Read(ref runs)}"), null, 0, 250);
            Fuzzer.LibFuzzer.Run(data => {
                Interlocked.Increment(ref runs);
                target(data);
            });
            return 0;
        }

        Console.WriteLine(string.Join(Environment.NewLine, targets.Keys));
        return args is ["--list"] ? 0 : 2;
    }
}
