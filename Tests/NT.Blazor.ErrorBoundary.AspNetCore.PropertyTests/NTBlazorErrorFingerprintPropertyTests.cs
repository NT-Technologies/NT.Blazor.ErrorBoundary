using NT.Blazor.ErrorBoundary.Models;

namespace NT.Blazor.ErrorBoundary.AspNetCore.PropertyTests;

public sealed class NTBlazorErrorFingerprintPropertyTests {
    // Letters only: the fingerprint removes compiler-generated numbers and content hashes, which the unit tests cover by example.
    private static readonly Gen<string> Name = Gen.String[Gen.Char['A', 'Z'], 1, 12];

    // What identifies a frame: the engine that wrote it, its method, and its file.
    private static readonly Gen<(int Engine, string Method, string File)[]> Frames = Gen.Select(Gen.Int[0, 2], Name, Name).Array[1, 8];

    // What changes between builds, hosts, and page loads.
    private static readonly Gen<(string Host, string Folder, int Line, int Column, int Version)> Build = Gen.Select(Gen.OneOf("www.app.test", "staging.app.test", "localhost:5001"), Gen.OneOf("/src/", "C:\\build\\a\\"), Gen.Int[1, 99999], Gen.Int[1, 99999], Gen.Int[0, 999]);

    [Fact]
    public void SameFramesFromTwoBuilds_HaveTheSameFingerprint() {
        Gen.Select(Frames, Build, Build).Sample((frames, first, second) => Assert.Equal(Fingerprint(frames, first), Fingerprint(frames, second)));
    }

    [Fact]
    public void AnotherMethodInTheFirstFiveFrames_ChangesTheFingerprint() {
        Gen.Select(Frames, Build, Gen.Int[0, 4]).Sample((frames, build, position) => {
            var changed = frames.ToArray();
            changed[position % Math.Min(frames.Length, 5)].Method += "Other";

            Assert.NotEqual(Fingerprint(frames, build), Fingerprint(changed, build));
        });
    }

    private static string Fingerprint((int Engine, string Method, string File)[] frames, (string Host, string Folder, int Line, int Column, int Version) build) => NTBlazorErrorFingerprint.Compute(new NTBlazorErrorReport {
        ExceptionStackTrace = string.Join('\n', frames.Select(frame => frame.Engine switch {
            0 => $"   at App.{frame.Method}() in {build.Folder}{frame.File}.cs:line {build.Line}",
            1 => $"    at {frame.Method} (https://{build.Host}/{frame.File}.js?v={build.Version}:{build.Line}:{build.Column})",
            _ => $"{frame.Method}@https://{build.Host}/{frame.File}.js?v={build.Version}:{build.Line}:{build.Column}"
        }))
    });
}
