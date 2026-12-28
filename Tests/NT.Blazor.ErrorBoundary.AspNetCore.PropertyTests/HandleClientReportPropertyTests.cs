using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NT.Blazor.ErrorBoundary.AspNetCore.Tests.AspNetCore;
using NT.Blazor.ErrorBoundary.Models;
using NT.Blazor.ErrorBoundary.Services;
using System.Text.Json;

namespace NT.Blazor.ErrorBoundary.AspNetCore.PropertyTests;

public sealed class HandleClientReportPropertyTests {
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly long Oldest = -TimeSpan.FromDays(7).Ticks;
    private static readonly long Newest = TimeSpan.FromMinutes(5).Ticks;

    private static readonly Gen<string> Kind = Gen.OneOf(NTBlazorReportKinds.Exception, NTBlazorReportKinds.JavaScriptError, NTBlazorReportKinds.JavaScriptUnhandledRejection, NTBlazorReportKinds.NavigationStalled, NTBlazorReportKinds.ResourceLoadFailed, NTBlazorReportKinds.ReconnectFailed);

    [Fact]
    public void KnownKindWithinTheAcceptedWindow_Returns204AndLogsOnce() {
        Gen.Select(Kind, Gen.OneOf(Gen.Long[Oldest, Newest], Gen.OneOf(Oldest, Newest))).Sample((kind, offset) => {
            var (statusCode, entries) = Handle(new NTBlazorErrorReport { ReportKind = kind, OccurredAtUtc = Now.AddTicks(offset) });

            Assert.Equal(StatusCodes.Status204NoContent, statusCode);
            Assert.Single(entries);
        });
    }

    [Fact]
    public void KnownKindOutsideTheAcceptedWindow_Returns400WithoutLogging() {
        var tooOld = Gen.OneOf(Gen.Long[DateTimeOffset.MinValue.Ticks, Now.Ticks + Oldest - 1], Gen.Const(Now.Ticks + Oldest - 1));
        var tooNew = Gen.OneOf(Gen.Long[Now.Ticks + Newest + 1, DateTimeOffset.MaxValue.Ticks], Gen.Const(Now.Ticks + Newest + 1));

        Gen.Select(Kind, Gen.OneOf(tooOld, tooNew)).Sample((kind, ticks) => {
            var (statusCode, entries) = Handle(new NTBlazorErrorReport { ReportKind = kind, OccurredAtUtc = new DateTimeOffset(ticks, TimeSpan.Zero) });

            Assert.Equal(StatusCodes.Status400BadRequest, statusCode);
            Assert.Empty(entries);
        });
    }

    [Fact]
    public void UrlWithQueryOrFragment_IsLoggedInEveryFieldWithoutIt() {
        var url = Gen.String[Gen.Char.AlphaNumeric, 0, 30].Select(path => $"https://app.test/{path}");
        var secret = Gen.Select(Gen.Char["?#"], Gen.String, (separator, text) => separator + text);

        Gen.Select(Kind, url, secret).Sample((kind, page, query) => {
            var full = page + query;

            var (_, entries) = Handle(new NTBlazorErrorReport { ReportKind = kind, OccurredAtUtc = Now, JavaScriptSource = full, OriginUri = full, TargetUri = full, Uri = full, Breadcrumbs = [new NTBlazorBreadcrumb { TargetUri = full, Uri = full }] });

            var values = Assert.Single(entries).Values;
            Assert.All(["code.file.path", "blazor.navigation.origin_url", "blazor.navigation.target_url", "url.full"], field => Assert.Equal(page, values[field]));
            var breadcrumb = Assert.Single(JsonSerializer.Deserialize<NTBlazorBreadcrumb[]>((string)values["blazor.navigation.breadcrumbs"]!)!);
            Assert.Equal(page, breadcrumb.TargetUri);
            Assert.Equal(page, breadcrumb.Uri);
        });
    }

    private static (int? StatusCode, List<TestLogEntry> Entries) Handle(NTBlazorErrorReport report) {
        using var services = new ServiceCollection().AddSingleton<TimeProvider>(new FixedTimeProvider(Now)).BuildServiceProvider();
        using var logs = new TestLoggerProvider();

        var result = NTBlazorErrorBoundaryAspNetCoreExtensions.HandleClientReport(logs.CreateLogger("test"), report, new DefaultHttpContext { RequestServices = services }, new NTBlazorErrorBoundaryHttpClientOptions { ReportUri = "/api/errors" });

        return ((result as IStatusCodeHttpResult)?.StatusCode, logs.Entries);
    }
}
