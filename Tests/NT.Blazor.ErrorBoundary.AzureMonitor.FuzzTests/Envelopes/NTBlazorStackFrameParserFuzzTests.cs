using NT.Blazor.ErrorBoundary.AzureMonitor.Envelopes;
using System.Text;

namespace NT.Blazor.ErrorBoundary.AzureMonitor.FuzzTests.Envelopes;

// A browser report's stack is untrusted text: any of it parses to at most MaxFrames frames, each with a method, a line that is not negative, and at most MaxFrameLength characters.
internal static class NTBlazorStackFrameParserFuzzTests {
    public static void StackText(ReadOnlySpan<byte> data) {
        var frames = NTBlazorStackFrameParser.Parse(Encoding.UTF8.GetString(data));

        if (frames.Count > NTBlazorStackFrameParser.MaxFrames || frames.Any(frame => frame.Method.Length == 0 || frame.Line < 0 || frame.Raw.Length > NTBlazorStackFrameParser.MaxFrameLength)) {
            throw new InvalidOperationException($"Parsed {frames.Count} frames: {string.Join('\n', frames)}");
        }
    }
}
