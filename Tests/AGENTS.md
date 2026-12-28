# Test Guidelines

These rules apply to everything under `Tests/`. Build and test commands for the whole repository are in the root `AGENTS.md`.

## Test Projects

Each production project `{project}` (`NT.Blazor.ErrorBoundary`, `.AspNetCore`, `.AzureMonitor`) has one test project per kind of test. A test's kind decides its project. Create only the kinds that project has tests for.

| Project | Holds |
| --- | --- |
| `{project}.Tests` | Example-based tests: units with small fakes, bUnit component tests, and endpoint tests on the ASP.NET Core test server or Kestrel on a dynamic local port. Needs nothing outside the process |
| `{project}.PropertyTests` | CsCheck property tests |
| `{project}.FuzzTests` | SharpFuzz targets for the project's code that reads untrusted input. A console app, not an xUnit project, run on a schedule |
| `NT.Blazor.ErrorBoundary.EndToEnd.Tests` | The packages together, through the sample app in a real browser |

- `ClientAssets/` holds the `node:test` tests of the browser script.
- `Support/` holds source files that several test projects link with `<Compile Include="..." Link="..." />`. A project can also link a fake from a sibling test project. Link a file rather than copy it; do not create a shared library for a few files.
- `NT.Blazor.ErrorBoundary` has no fuzz project, because the framework deserializes everything the package receives. Add one when the package parses untrusted text or bytes itself.
- Test and property projects target every framework the libraries target. Fuzz and end-to-end projects target only the newest.
- A property or fuzz project that tests internal code needs an `InternalsVisibleTo` entry in the production project, beside the existing one.

## Frameworks and Libraries

- **Runner:** xUnit v3 on Microsoft.Testing.Platform (`xunit.v3.mtp-v2`), never VSTest.
- **Assertions:** xUnit's `Assert`.
- **Doubles:** small hand-written fakes for reporter, HTTP, logger, and clock behavior, not a mocking framework.
- **Components:** bUnit. Verify that fallback UI stays generic by default and exposes exception details only when explicitly enabled or in development-only mode.
- **Properties:** `CsCheck`, called inside ordinary xUnit tests. See "Property Testing".
- **Coverage-guided fuzzing:** `SharpFuzz` on the libFuzzer engine. See "Fuzz Testing".
- **Browser script:** `node:test` against the built `wwwroot/nt-blazor-error-boundary.js`, with small browser fakes and manually fired timers instead of a DOM library or real delays.
- **End-to-end:** Playwright. Rely on its auto-waiting and on bounded polling of captured logs, never fixed delays.
- No production package references a test package.

## Choosing Property and Fuzz Tests

Whenever you write tests, look for a property or fuzz check to add, and add it where it makes sense:

- **A property test** wherever a rule holds over a range of inputs, not only for the examples: an invariant (every field fits the limit), a round trip (a rendered stack frame parses back to its parts), an equivalence (the same frames from two builds have the same fingerprint), or "valid input is accepted, invalid input is rejected as documented".
- **A fuzz target** wherever our code reads text or bytes from outside the process.
- Skip both when no rule can be stated beyond the examples. A property that repeats the example tests with random values, or recomputes the result the way the implementation does, proves nothing more.

## Property Testing

- Build generators from `Gen` that produce only inputs satisfying the rule's preconditions. Do not filter heavily after generating.
- Construct the input so that the expected result is known, for example a clean URL plus a generated query string, rather than computing it with the code under test or a copy of it.
- Draw boundary values on purpose (`Gen.OneOf`, `Gen.Frequency`): the edges of the accepted time window, lengths around a limit, line breaks, and characters that take two UTF-16 units. Random values rarely reach them.
- Assert inside the `Sample` callback, so a failure shrinks to a minimal input.
- Callbacks run in parallel. Create fakes, loggers, and service providers inside the callback, never in shared fields.
- Keep CsCheck's default iteration count, so the suite stays fast. Set the `CsCheck_Iter` environment variable to run more while checking a new property.
- When CsCheck reports a failing seed, fix the bug and add the shrunk input as an example test in `{project}.Tests`, with a comment naming the bug.
- Break the production code once (a mutation) and confirm that a new property fails.

## Fuzz Testing

- Every code path that reads untrusted input itself has a target in the owning project's `.FuzzTests`. Today that is the telemetry endpoint's handler (`client_report`), the error fingerprint (`error_fingerprint`), the stack frame parser (`stack_frames`), and the Application Insights envelope (`exception_envelope`).
- A target asserts the documented outcome: the endpoint answers 204 or 400, and the parsers return a value within their limits. Malformed JSON may throw `JsonException`, which ASP.NET Core answers with 400. Any other exception, hang, or crash is a finding.
- Fuzz our code, not the libraries it calls. `fuzz.cs` instruments only the `NT.Blazor.ErrorBoundary*` assemblies.
- `Program.cs` maps each target name to its method and passes the map to `FuzzRunner.Run` (`Support/FuzzRunner.cs`). `--list` prints the names.
- `Corpus/` holds the seed inputs: reports and stacks of every supported form, including a minimal report, because short inputs survive mutation better. `fuzz.dict` is a libFuzzer dictionary of the structure, names, and values the targets read. The Azure Monitor project links both from the ASP.NET Core project.
- System.Text.Json is not instrumented, so coverage does not guide mutations through JSON syntax, and random bytes rarely form valid JSON. The dictionary makes up for that with whole members such as `,"breadcrumbs":null`. When `NTBlazorErrorReport` gains a property, add its null member to `fuzz.dict`, and add a seed when the property has a new shape.
- After adding a target, confirm that it can fail: feed it an input that breaks the claim, or break the code once.

### Running the targets

`Tests/fuzz.cs` is a C# file-based app for Windows and Linux. It publishes every `.FuzzTests` project, instruments our assemblies, and fuzzes every target at once, each in its own libFuzzer process:

```shell
dotnet run Tests/fuzz.cs -- [--runs N] [--seconds S] [--seed N] [--loop]
```

- The default is 100000 inputs per target with a new random seed. `--seconds` takes precedence over `--runs`, `--seed` repeats a run, and `--loop` repeats until stopped.
- It needs `sharpfuzz` and `libfuzzer-dotnet` on the `PATH`, and prints how to install whichever is missing. `.github/workflows/fuzz.yml` pins the versions.
- An input that runs longer than 10 seconds is a hang, reported like a crash. The first target to fail stops the others.
- Only failures are kept: the failing input and the log go in `artifacts/fuzz/<project>/<target>/<time>-seed<seed>/` (`FUZZ_DIR` changes the root).
- The `Fuzz` workflow runs nightly and on demand, not on pull requests, and uploads its findings as the `fuzz-findings` artifact.
- Every finding becomes a regression test in the owning project's `{project}.Tests`, seen failing, before the fix lands.

## Test Style

- Name tests `[State]_[ExpectedBehavior]`, for example `UnknownReportKind_Returns400WithoutLogging`.
- Separate Arrange, Act, and Assert with blank lines.
- Each test proves one stated claim about one isolated piece of code and fails when the code breaks it. Fix or remove a test that would pass whatever the code does.
- Keep each test readable on its own. Extract a helper only for machinery whose details the test does not depend on, such as host setup; keep the act and the assertions in the test.
- Every test passes alone, in any order, and in parallel with the others. Restore process-wide state, such as the culture, in `finally` or teardown, and do not hide a dependency behind test ordering or a serialized collection.
- Avoid sleeps and timing-based waits. Use bUnit assertions, direct fakes, or a fake `TimeProvider` instead of the wall clock.
- Never commit secrets or real telemetry. Reports in tests and in `Corpus/` use made-up values and `.test` hosts.

## File Organization

- Keep one file per class under test, in the folders that mirror the production file's folders: `{Class}Tests.cs`, `{Class}PropertyTests.cs`, or `{Class}FuzzTests.cs`. When a class has several unrelated surfaces, name the file after the method or behavior instead, for example `HandleClientReportPropertyTests.cs`.
- Match each namespace to the project name plus the folder path. Linked files keep the namespace of the project they come from.

## Validation

- Run focused filters while iterating. Before finishing, run the affected project's `.Tests` and `.PropertyTests`, the end-to-end tests when rendering or the browser script changed, and `fuzz.cs` when code that reads untrusted input changed.
- Update tests in the same change as the behavior, DTO, or log field they cover.
- When a test uncovers a bug, describe it and its fix in the change. If a validation command cannot be run, say so.
