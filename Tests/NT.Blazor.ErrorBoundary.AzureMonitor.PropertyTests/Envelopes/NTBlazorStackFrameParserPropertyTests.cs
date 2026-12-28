using NT.Blazor.ErrorBoundary.AzureMonitor.Envelopes;

namespace NT.Blazor.ErrorBoundary.AzureMonitor.PropertyTests.Envelopes;

public sealed class NTBlazorStackFrameParserPropertyTests {
    private static readonly Gen<string> Name = Gen.String[Gen.Char.AlphaNumeric, 1, 20];

    private static readonly Gen<string> Url = Gen.Select(Gen.OneOf("https://app.test/", "http://localhost:5001/_framework/"), Name, Gen.OneOf("", "?v=3"), (origin, file, query) => $"{origin}{file}.js{query}");

    private static readonly Gen<int> Number = Gen.Int[0, int.MaxValue];

    [Fact]
    public void ChromeFrame_ParsesToItsMethodFileAndLine() {
        Gen.Select(Gen.Select(Gen.OneOf("", "async ", "Object.", "new "), Name, (prefix, name) => prefix + name), Url, Number, Number).Sample((method, url, line, column) => {
            var frame = Assert.Single(NTBlazorStackFrameParser.Parse($"    at {method} ({url}:{line}:{column})"));

            Assert.Equal((method, url, line), (frame.Method, frame.File, frame.Line));
        });
    }

    [Fact]
    public void FirefoxFrame_ParsesToItsMethodFileAndLine() {
        Gen.Select(Name, Url, Number, Number).Sample((method, url, line, column) => {
            var frame = Assert.Single(NTBlazorStackFrameParser.Parse($"{method}@{url}:{line}:{column}"));

            Assert.Equal((method, url, line), (frame.Method, frame.File, frame.Line));
        });
    }

    [Fact]
    public void DotNetFrame_ParsesToItsMethodFileAndLine() {
        var method = Gen.Select(Name, Gen.OneOf(".", "`1.", ".<>c."), Name, (type, separator, name) => $"App.{type}{separator}{name}");
        var path = Gen.Select(Gen.OneOf("/src/", "C:\\My Code\\"), Name, (folder, file) => $"{folder}{file}.cs");

        Gen.Select(method, Gen.OneOf("", "Int32 id", "String a, List`1 b"), path, Number).Sample((name, parameters, file, line) => {
            var frame = Assert.Single(NTBlazorStackFrameParser.Parse($"   at {name}({parameters}) in {file}:line {line}"));

            Assert.Equal((name, file, line), (frame.Method, frame.File, frame.Line));
        });
    }
}
