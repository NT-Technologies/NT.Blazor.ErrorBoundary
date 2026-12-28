using Microsoft.Extensions.Logging;
using NT.Blazor.ErrorBoundary.AspNetCore.Tests.AspNetCore;

namespace NT.Blazor.ErrorBoundary.AspNetCore.PropertyTests;

public sealed class NTBlazorLogPropertyTests {
    private const string LineBreaks = "\r\n\f\u0085\u2028\u2029";

    // Text with line breaks drawn far more often than chance would.
    private static readonly Gen<string> Text = Gen.String[Gen.Frequency((1, Gen.Char[LineBreaks]), (3, Gen.Char)), 0, 40];

    [Fact]
    public void AnyFieldValue_LeavesTheMessageOnOneLineAndTheStateUnchanged() {
        Text.Sample(value => {
            using var logs = new TestLoggerProvider();

            NTBlazorLog.Write(logs.CreateLogger("test"), LogLevel.Error, new InvalidOperationException(), new Dictionary<string, object?> { ["field"] = value }, "before {field} after");

            var entry = Assert.Single(logs.Entries);
            Assert.Equal(-1, entry.Message.IndexOfAny(LineBreaks.ToCharArray()));
            Assert.Equal(value, entry.Values["field"]);
        });
    }
}
