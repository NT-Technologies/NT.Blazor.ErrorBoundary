#!/usr/bin/env dotnet
// Fuzzes every target of every .FuzzTests project under libFuzzer (Tests/AGENTS.md, Fuzz Testing), on Windows or Linux.
//   dotnet run Tests/fuzz.cs -- [--runs N] [--seconds S] [--seed N] [--loop]; --help lists the options.
// Every target fuzzes at once, in its own libFuzzer process. A crash or hang in one stops them all, and its inputs and log are kept
// in FUZZ_DIR/<project>/<target>/<time>-seed<seed>, which no later run touches. FUZZ_DIR defaults to artifacts/fuzz. Everything else
// lives in a temporary folder that is deleted when the script ends, Ctrl+C included. A progress display shows each target. Needs sharpfuzz (dotnet tool SharpFuzz.CommandLine)
// and libfuzzer-dotnet on the PATH.
#:package CommandLineParser
#:package Spectre.Console
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CommandLine;
using Spectre.Console;

// CommandLineParser ignores an option given without its value, so a bare one is rejected first.
string[] valued = ["--runs", "-r", "--seconds", "-s", "--seed"];
if (args.Where((arg, i) => valued.Contains(arg) && (i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))).FirstOrDefault() is { } bare)
{
    Console.Error.WriteLine($"{bare} needs a value.");
    return 2;
}

// --help and --version come back as errors, but they are what was asked for.
return Parser.Default.ParseArguments<Options>(args).MapResult(Fuzz, errors => errors.IsHelp() || errors.IsVersion() ? 0 : 2);

static int Fuzz(Options options)
{
    if (new[] { options.Runs, options.Seconds, options.Seed }.Any(value => value < 1))
    {
        Console.Error.WriteLine("--runs, --seconds and --seed take a whole number of at least 1.");
        return 2;
    }

    var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(SourcePath())!, ".."));
    var kept = Path.GetFullPath(Environment.GetEnvironmentVariable("FUZZ_DIR") is { Length: > 0 } dir ? dir : Path.Combine(root, "artifacts", "fuzz"));
    var projects = Directory.GetFiles(Path.Combine(root, "Tests"), "*.FuzzTests.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
    if (projects.Count == 0)
    {
        Console.WriteLine("No fuzz targets yet.");
        return 0;
    }

    // The versions fuzz.yml pins.
    var sharpfuzz = OnPath("sharpfuzz");
    var libfuzzer = OnPath("libfuzzer-dotnet");
    if (sharpfuzz is null || libfuzzer is null)
    {
        if (sharpfuzz is null)
        {
            Console.Error.WriteLine("sharpfuzz is not on the PATH. Install it with: dotnet tool install --global SharpFuzz.CommandLine --version 2.3.0");
        }

        if (libfuzzer is null)
        {
            var download = OperatingSystem.IsWindows() ? "libfuzzer-dotnet-windows.exe into a folder on the PATH as libfuzzer-dotnet.exe" : "libfuzzer-dotnet-ubuntu into a folder on the PATH as libfuzzer-dotnet, and make it executable";
            Console.Error.WriteLine($"libfuzzer-dotnet is not on the PATH. From https://github.com/Metalnem/libfuzzer-dotnet/releases/tag/v2025.05.02.0904, download {download}. fuzz.yml pins the Ubuntu one's SHA-256.");
        }

        return 1;
    }

    // --seconds takes precedence over --runs.
    var limit = options.Seconds is { } seconds ? $"-max_total_time={seconds}" : $"-runs={options.Runs}";

    // What this run does, shown before the publish output and the progress display.
    var each = options.Seconds is { } budget ? $"{budget:N0} second{(budget == 1 ? "" : "s")} per target" : $"{options.Runs:N0} inputs per target";
    var summary = new Grid().AddColumn(new GridColumn().PadRight(3)).AddColumn();
    summary.AddRow("Projects", Markup.Escape(string.Join(", ", projects.Select(Path.GetFileNameWithoutExtension))));
    summary.AddRow("Limit", $"{each}{(options.Loop ? ", repeated until stopped" : "")}");
    summary.AddRow("Hangs", "an input that runs over 10 seconds");
    summary.AddRow("Seed", options.Seed is { } fixedSeed ? $"{fixedSeed} for every run" : "a new random one per run, shown beside each target");
    summary.AddRow("Failures", Markup.Escape(kept));
    AnsiConsole.Write(new Rule("Fuzzing every target at once") { Justification = Justify.Left });
    AnsiConsole.Write(summary);
    AnsiConsole.WriteLine();

    // Ctrl+C, a closed terminal, or a cancelled CI job stops every target, so the temporary folder is still deleted.
    using var stop = new CancellationTokenSource();
    var interrupted = false;
    void Interrupt(PosixSignalContext signal)
    {
        signal.Cancel = true;
        interrupted = true;
        stop.Cancel();
    }

    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Interrupt);
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Interrupt);
    using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Interrupt);

    var temp = Directory.CreateTempSubdirectory("nt-blazor-errorboundary-fuzz-").FullName;
    try
    {
        // Each project is published and instrumented in the temporary folder.
        foreach (var project in projects)
        {
            var app = Path.Combine(temp, "app", Path.GetFileNameWithoutExtension(project));
            if (Run("dotnet", "publish", project, "-c", "Release", "-o", app) is not 0 and var published)
            {
                return published;
            }

            foreach (var assembly in Directory.GetFiles(app, "NT.Blazor.ErrorBoundary*.dll").Where(file => !file.EndsWith(".FuzzTests.dll", StringComparison.Ordinal)))
            {
                if (Run(sharpfuzz, assembly) is not 0 and var instrumented)
                {
                    return instrumented;
                }
            }
        }

        // Every target of every project, with its project's libFuzzer dictionary when it has one.
        var targets = projects.SelectMany(project =>
        {
            var name = Path.GetFileNameWithoutExtension(project);
            var app = Path.Combine(temp, "app", name);
            var exe = Path.Combine(app, OperatingSystem.IsWindows() ? $"{name}.exe" : name);
            string[] dictionary = File.Exists(Path.Combine(app, "fuzz.dict")) ? [$"-dict={Path.Combine(app, "fuzz.dict")}"] : [];
            return Output(exe, "--list").Select(target => new Target(name, app, exe, target, dictionary));
        }).ToList();

        // One thread per target, each waiting on its own libFuzzer process and updating its own line of the progress display:
        // a bar of time left with --seconds, of inputs run with --runs, and only the inputs run with --loop. The first to fail stops the others.
        Failure? failure = null;
        ProgressColumn[] columns = options.Loop ? [new TaskDescriptionColumn { Alignment = Justify.Left }, new SpinnerColumn(), new ElapsedTimeColumn()] : [new TaskDescriptionColumn { Alignment = Justify.Left }, new ProgressBarColumn(), new PercentageColumn(), new RemainingTimeColumn()];
        AnsiConsole.Progress().Columns(columns).Start(context =>
        {
            List<ProgressTask> tasks = [];
            var threads = targets.Select(target =>
            {
                var task = context.AddTask(Markup.Escape(target.Name), maxValue: options.Loop ? 1 : options.Seconds ?? options.Runs);
                task.IsIndeterminate = options.Loop;
                tasks.Add(task);
                return new Thread(() =>
                {
                    if (FuzzTarget(target, task, libfuzzer, temp, limit, options, stop.Token) is { } failed && Interlocked.CompareExchange(ref failure, failed, null) is null)
                    {
                        stop.Cancel();
                    }
                });
            }).ToList();
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());

            // Redirected output, as in CI, gets Spectre's plain fallback, which never prints the end, so each target's last state is written out.
            if (!AnsiConsole.Profile.Capabilities.Interactive)
            {
                tasks.ForEach(task => AnsiConsole.MarkupLine(task.Description));
            }
        });

        // Ctrl+C kills the targets too, so what they report then is no finding.
        if (failure is null || interrupted)
        {
            return 0;
        }

        // A failure keeps its inputs and log in a folder of its own, named for when it ran.
        var saved = Directory.CreateDirectory(Path.Combine(kept, failure.Target.Project, failure.Target.Name, $"{DateTime.Now:yyyyMMdd-HHmmss}-seed{failure.Seed}")).FullName;
        foreach (var file in Directory.GetFiles(failure.Artifacts).Append(failure.Log))
        {
            File.Copy(file, Path.Combine(saved, Path.GetFileName(file)));
        }

        Console.WriteLine($"::group::{failure.Target.Name} failed (seed {failure.Seed}), exit code {failure.Code}");
        Console.WriteLine(File.ReadAllText(failure.Log));
        Console.WriteLine("::endgroup::");
        Console.WriteLine($"Kept its inputs and log in {saved}");
        return failure.Code;
    }
    finally
    {
        Directory.Delete(temp, recursive: true);
    }
}

// Fuzzes one target from its own corpus, seeded from the Corpus/ folder its project publishes, until it is done, fails, or is stopped,
// showing its progress on its task. Returns the failure, or null.
static Failure? FuzzTarget(Target target, ProgressTask task, string libfuzzer, string temp, string limit, Options options, CancellationToken stop)
{
    var folder = Path.Combine(temp, "fuzz", target.Project, target.Name);
    var corpus = Directory.CreateDirectory(Path.Combine(folder, "corpus")).FullName;
    var artifacts = Directory.CreateDirectory(Path.Combine(folder, "artifacts")).FullName;
    var log = Path.Combine(folder, "fuzz.log");
    foreach (var sample in Directory.GetFiles(Path.Combine(target.App, "Corpus")))
    {
        File.Copy(sample, Path.Combine(corpus, Path.GetFileName(sample)));
    }

    // Inputs run by earlier --loop passes.
    long earlier = 0;
    do
    {
        var seed = options.Seed ?? RandomNumberGenerator.GetInt32(1, int.MaxValue);
        var name = $"{Markup.Escape(target.Name)}  seed {seed}";
        var clock = Stopwatch.StartNew();
        void Show(long runs)
        {
            task.Description = $"{name}  {earlier + runs:N0} runs";
            task.Value = options.Loop ? 0 : options.Seconds is not null ? clock.Elapsed.TotalSeconds : runs;
        }

        // An input that runs longer than 10 seconds is a hang, and a finding like a crash.
        Show(0);
        var code = RunLogged(libfuzzer, [$"--target_path={target.Exe}", $"--target_arg={target.Name}", limit, $"-seed={seed}", .. target.Dictionary, "-timeout=10", $"-artifact_prefix={artifacts}{Path.DirectorySeparatorChar}", corpus], log, Show, stop);
        if (stop.IsCancellationRequested || code != 0)
        {
            task.Description = $"{task.Description}  {(code != 0 && !stop.IsCancellationRequested ? "[red]failed[/]" : "[grey]stopped[/]")}";
            task.StopTask();
            return stop.IsCancellationRequested ? null : new Failure(target, code, seed, log, artifacts);
        }

        // libFuzzer's own count of the pass, which the last report can trail.
        earlier += File.ReadLines(log).Where(line => line.StartsWith("Done ", StringComparison.Ordinal)).Select(line => long.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture)).LastOrDefault();
        task.Description = $"{name}  {earlier:N0} runs";
    } while (options.Loop);

    task.Value = task.MaxValue;
    task.StopTask();
    return null;
}

static string SourcePath([CallerFilePath] string path = "") => path;

static string? OnPath(string name) => Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator).Select(directory => Path.Combine(directory, OperatingSystem.IsWindows() ? $"{name}.exe" : name)).FirstOrDefault(File.Exists);

// Runs a program with this console and returns its exit code.
static int Run(string file, params IEnumerable<string> arguments)
{
    using var process = Process.Start(new ProcessStartInfo(file, arguments))!;
    process.WaitForExit();
    return process.ExitCode;
}

// Runs a fuzz target under libFuzzer with its output in a log file, which each run replaces. The target's progress reports
// (FUZZ_PROGRESS, a .FuzzTests Program's contract) go to report instead. Stopping kills it and everything it started.
static int RunLogged(string file, IEnumerable<string> arguments, string log, Action<long> report, CancellationToken stop)
{
    using var writer = new StreamWriter(log);
    var gate = new Lock();
    using var process = new Process { StartInfo = new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["FUZZ_PROGRESS"] = "1" } } };
    DataReceivedEventHandler write = (_, line) =>
    {
        if (line.Data is { } text && text.StartsWith("fuzz-progress ", StringComparison.Ordinal))
        {
            report(long.Parse(text["fuzz-progress ".Length..], CultureInfo.InvariantCulture));
        }
        else if (line.Data is not null)
        {
            lock (gate)
            {
                writer.WriteLine(line.Data);
            }
        }
    };
    process.OutputDataReceived += write;
    process.ErrorDataReceived += write;
    process.Start();
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();

    using (stop.Register(() => process.Kill(entireProcessTree: true)))
    {
        process.WaitForExit();
    }

    return process.ExitCode;
}

static string[] Output(string file, params IEnumerable<string> arguments)
{
    using var process = Process.Start(new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true })!;
    var lines = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    process.WaitForExit();
    return lines;
}

internal sealed partial class Program
{
    // A fuzz target: its project, the project's published app, and the libFuzzer dictionary arguments.
    internal sealed record Target(string Project, string App, string Exe, string Name, string[] Dictionary);

    // A target's failed run: libFuzzer's exit code, the seed, the run's log, and the folder libFuzzer wrote the failing inputs to.
    internal sealed record Failure(Target Target, int Code, int Seed, string Log, string Artifacts);

    // The options, read by CommandLineParser.
    [SuppressMessage("Performance", "CA1812", Justification = "CommandLineParser creates it.")]
    internal sealed class Options
    {
        [Option('r', "runs", Default = 100000, HelpText = "Inputs per target. --seconds takes precedence.")]
        public int Runs { get; set; }

        [Option('s', "seconds", HelpText = "Seconds per target, in place of --runs.")]
        public int? Seconds { get; set; }

        [Option("seed", HelpText = "The seed of every run, to repeat one. By default each run gets a new random seed, shown when it starts.")]
        public int? Seed { get; set; }

        [Option('l', "loop", HelpText = "Repeat every target until stopped, each pass with --runs or --seconds per target.")]
        public bool Loop { get; set; }
    }
}
