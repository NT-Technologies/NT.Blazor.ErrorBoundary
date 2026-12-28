using NT.Blazor.ErrorBoundary.Models;
using System.Reflection;
using System.Text.Json;

namespace NT.Blazor.ErrorBoundary.PropertyTests.Models;

public sealed class NTBlazorErrorReportPropertyTests {
    private const int MaxTextLength = 120;

    private static readonly PropertyInfo[] Properties = typeof(NTBlazorErrorReport).GetProperties();

    // Null, or text on both sides of the limits below, which are themselves on both sides of the truncation marker's length.
    private static readonly Gen<string?> Text = Gen.Null(Gen.String[0, MaxTextLength], 0.1);

    private static readonly Gen<NTBlazorBreadcrumb> Breadcrumb = Gen.Select(Text, Text, Text, Gen.Bool, (phase, target, uri, intercepted) => new NTBlazorBreadcrumb { IsNavigationIntercepted = intercepted, OccurredAtUtc = DateTimeOffset.UnixEpoch, Phase = phase, TargetUri = target, Uri = uri });

    // Sets every property by reflection, so a property added to the report is covered without a change here.
    private static readonly Gen<NTBlazorErrorReport> Report = Gen.Select(Text.Array[Properties.Length], Gen.UShort.Array[Properties.Length], Breadcrumb.Array[0, 20], (texts, numbers, breadcrumbs) => {
        var report = new NTBlazorErrorReport();
        for (var i = 0; i < Properties.Length; i++) {
            Properties[i].SetValue(report, Properties[i] switch {
                { Name: nameof(NTBlazorErrorReport.ReportKind) } => texts[i] ?? string.Empty,
                { PropertyType: var type } when type == typeof(string) => texts[i],
                { PropertyType: var type } when type == typeof(bool?) => numbers[i] % 2 == 0,
                { PropertyType: var type } when type == typeof(int?) => (int)numbers[i],
                { PropertyType: var type } when type == typeof(DateTimeOffset) => DateTimeOffset.UnixEpoch.AddSeconds(numbers[i]),
                _ => breadcrumbs
            });
        }

        return report;
    });

    [Fact]
    public void AnyLimit_BoundsEveryTextField() {
        Gen.Select(Report, Gen.Int[1, MaxTextLength]).Sample((report, limit) => {
            var truncated = report.WithTruncatedFields(limit);

            var texts = Properties.Select(property => property.GetValue(truncated)).OfType<string>()
                .Concat(truncated.Breadcrumbs.SelectMany(breadcrumb => new[] { breadcrumb.Phase, breadcrumb.TargetUri, breadcrumb.Uri }).OfType<string>());
            Assert.All(texts, text => Assert.InRange(text.Length, 0, limit));
        });
    }

    [Fact]
    public void LimitNoFieldExceeds_KeepsTheWholeReport() {
        Gen.Select(Report, Gen.Int[MaxTextLength, int.MaxValue]).Sample((report, limit) => {
            var truncated = report.WithTruncatedFields(limit);

            // Records compare lists by reference, so the reports are compared as the JSON they are sent as.
            Assert.Equal(JsonSerializer.Serialize(report), JsonSerializer.Serialize(truncated));
        });
    }

    [Fact]
    public void MoreThanTwentyBreadcrumbs_KeepsTheLastTwentyInOrder() {
        Breadcrumb.Array[21, 60].Sample(breadcrumbs => {
            var truncated = new NTBlazorErrorReport { Breadcrumbs = breadcrumbs }.WithTruncatedFields(MaxTextLength);

            Assert.Equal(breadcrumbs[^20..], truncated.Breadcrumbs);
        });
    }

    [Fact]
    public void ContextUriWithQueryOrFragment_KeepsOnlyWhatPrecedesIt() {
        var page = Gen.String[Gen.Char.AlphaNumeric, 0, 30].Select(path => $"https://app.test/{path}");
        var secret = Gen.Select(Gen.Char["?#"], Gen.String, (separator, text) => separator + text);

        Gen.Select(page, secret, page, secret).Sample((uri, uriSecret, origin, originSecret) => {
            var report = NTBlazorErrorReport.FromException(new InvalidOperationException(), new NTBlazorErrorBoundaryContext { BoundaryName = "Boundary", Uri = uri + uriSecret, OriginUri = origin + originSecret });

            Assert.Equal(uri, report.Uri);
            Assert.Equal(origin, report.OriginUri);
        });
    }
}
