using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NT.Blazor.ErrorBoundary.Models;
using NT.Blazor.ErrorBoundary.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace NT.Blazor.ErrorBoundary.AspNetCore.Tests.AspNetCore;

public sealed class TelemetryEndpointTests {
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ValidReport_Returns204AndLogsReferenceAndPageTraceParent() {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(host.ClientEntries);
        Assert.Equal("ref-1", entry.Values["blazor.error.reference_id"]);
        Assert.Equal("00-1234567890abcdef1234567890abcdef-1234567890abcdef-01", entry.Values["blazor.page.traceparent"]);
    }

    [Fact]
    public async Task QueryStringsAndFragmentsInEveryUrlField_AreRemovedBeforeLogging() {
        await using var host = await StartAsync();
        var report = Report() with {
            JavaScriptSource = "https://app.test/app.js?token=s1#f",
            OriginUri = "https://app.test/origin?token=s2",
            TargetUri = "https://app.test/target#token=s3",
            Uri = "https://app.test/page?token=s4#f",
            Breadcrumbs = [new NTBlazorBreadcrumb { TargetUri = "https://app.test/b-target?token=s5", Uri = "https://app.test/b-uri#token=s6" }]
        };

        using var response = await host.Client.PostAsJsonAsync("/api/errors", report, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var values = Assert.Single(host.ClientEntries).Values;
        Assert.Equal("https://app.test/app.js", values["code.file.path"]);
        Assert.Equal("https://app.test/origin", values["blazor.navigation.origin_url"]);
        Assert.Equal("https://app.test/target", values["blazor.navigation.target_url"]);
        Assert.Equal("https://app.test/page", values["url.full"]);
        var breadcrumbs = (string)values["blazor.navigation.breadcrumbs"]!;
        Assert.Contains("https://app.test/b-target\"", breadcrumbs, StringComparison.Ordinal);
        Assert.Contains("https://app.test/b-uri\"", breadcrumbs, StringComparison.Ordinal);
        Assert.DoesNotContain("token", breadcrumbs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownReportKind_Returns400WithoutLogging() {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(reportKind: "Made-Up"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.ClientEntries);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(-8 * 24 * 60)]
    public async Task ImplausibleTimestamp_Returns400WithoutLogging(int offsetMinutes) {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(occurredAt: Now.AddMinutes(offsetMinutes)), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.ClientEntries);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-6 * 24 * 60)]
    public async Task PlausibleTimestamp_Returns204(int offsetMinutes) {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(occurredAt: Now.AddMinutes(offsetMinutes)), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // Found by the client_report fuzz target: both bodies made the endpoint throw and answer 500.
    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    public async Task NullBreadcrumbs_Returns204AndLogsReportWithoutThem(string breadcrumbs) {
        await using var host = await StartAsync();
        using var content = new StringContent($$"""{"reportKind":"Exception","occurredAtUtc":"2026-11-06T12:00:00Z","breadcrumbs":{{breadcrumbs}}}""", Encoding.UTF8, "application/json");

        using var response = await host.Client.PostAsync("/api/errors", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("[]", Assert.Single(host.ClientEntries).Values["blazor.navigation.breadcrumbs"]);
    }

    [Fact]
    public async Task FilterReturnsNull_Returns204WithoutLogging() {
        await using var host = await StartAsync(options => options.FilterReport = _ => null);

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(host.ClientEntries);
    }

    [Fact]
    public async Task FilterThrows_Returns204AndLogsOnlyWarning() {
        await using var host = await StartAsync(options => options.FilterReport = _ => throw new InvalidOperationException("filter bug"));

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(host.ClientEntries);
        Assert.Equal(LogLevel.Warning, entry.LogLevel);
        Assert.Equal("filter bug", entry.Exception?.Message);
    }

    [Fact]
    public async Task FilterReturnsCopy_LogsFilteredReport() {
        await using var host = await StartAsync(options => options.FilterReport = report => new NTBlazorErrorReport { ExceptionMessage = "redacted", ReportKind = report.ReportKind, OccurredAtUtc = report.OccurredAtUtc });

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(host.ClientEntries);
        Assert.Equal("redacted", entry.Values["exception.message"]);
    }

    [Fact]
    public async Task DotNetExceptionFormat_CarriesOriginalMessageStackAndDetails() {
        await using var host = await StartAsync(browserExceptions: BrowserExceptionFormat.DotNetException);

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        var exception = Assert.Single(host.ClientEntries).Exception!;
        Assert.Equal("original message", exception.Message);
        Assert.Equal("at Original.Method()", exception.StackTrace);
        Assert.Equal("System.Exception: original message\n at Original.Method()", exception.ToString());
    }

    [Fact]
    public async Task DefaultFormat_LogsStandardExceptionAttributesWithoutExceptionObject() {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        var entry = Assert.Single(host.ClientEntries);
        Assert.Null(entry.Exception);
        Assert.Equal("System.Exception", entry.Values["exception.type"]);
        Assert.Equal("original message", entry.Values["exception.message"]);
        // The full text, with any inner exceptions, is the .NET representation of a stack trace.
        Assert.Equal("System.Exception: original message\n at Original.Method()", entry.Values["exception.stacktrace"]);
        Assert.DoesNotContain(entry.Values.Keys, key => key.StartsWith("blazor.exception.", StringComparison.Ordinal));
        Assert.Equal("Blazor client report Exception caught by Boundary: System.Exception: original message", entry.Message);
    }

    [Fact]
    public async Task DefaultFormat_ReportWithoutStack_OmitsStackTrace() {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report() with { ExceptionDetails = "original message", ExceptionStackTrace = null }, TestContext.Current.CancellationToken);

        Assert.DoesNotContain("exception.stacktrace", Assert.Single(host.ClientEntries).Values.Keys);
    }

    [Fact]
    public async Task DefaultFormat_ReportWithoutType_UsesReportKind() {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(NTBlazorReportKinds.JavaScriptError) with { ExceptionType = null }, TestContext.Current.CancellationToken);

        Assert.Equal(NTBlazorReportKinds.JavaScriptError, Assert.Single(host.ClientEntries).Values["exception.type"]);
    }

    [Fact]
    public async Task DotNetExceptionFormat_LogsNoStandardExceptionAttributes() {
        await using var host = await StartAsync(browserExceptions: BrowserExceptionFormat.DotNetException);

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        // Exporters add exception.* from the exception object, so logging them too would send each one twice.
        Assert.DoesNotContain(Assert.Single(host.ClientEntries).Values.Keys, key => key.StartsWith("exception.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DotNetExceptionFormat_LeavesEventsUnchanged() {
        await using var standard = await StartAsync();
        await using var dotNetException = await StartAsync(browserExceptions: BrowserExceptionFormat.DotNetException);

        using var first = await standard.Client.PostAsJsonAsync("/api/errors", Report(NTBlazorReportKinds.NavigationStalled), TestContext.Current.CancellationToken);
        using var second = await dotNetException.Client.PostAsJsonAsync("/api/errors", Report(NTBlazorReportKinds.NavigationStalled), TestContext.Current.CancellationToken);

        // State holds only the fields this package logs; Values adds the host's scopes, whose request and span IDs differ per request.
        Assert.Equal((IEnumerable<KeyValuePair<string, object?>>)Assert.Single(standard.ClientEntries).State!, (IEnumerable<KeyValuePair<string, object?>>)Assert.Single(dotNetException.ClientEntries).State!);
    }

    [Theory]
    [InlineData(NTBlazorReportKinds.NavigationStalled, "blazor.navigation.stalled")]
    [InlineData(NTBlazorReportKinds.ReconnectFailed, "blazor.reconnect.failed")]
    public async Task NonExceptionReport_LogsNamedEventWithoutException(string reportKind, string eventName) {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(reportKind), TestContext.Current.CancellationToken);

        var entry = Assert.Single(host.ClientEntries);
        Assert.Null(entry.Exception);
        Assert.Equal(eventName, entry.EventId.Name);
        Assert.Equal(eventName, entry.Values["microsoft.custom_event.name"]);
    }

    [Fact]
    public async Task DotNetExceptionFormat_LogsExceptionWithoutCustomEvent() {
        await using var host = await StartAsync(browserExceptions: BrowserExceptionFormat.DotNetException);

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        var entry = Assert.Single(host.ClientEntries);
        Assert.NotNull(entry.Exception);
        Assert.DoesNotContain("microsoft.custom_event.name", entry.Values.Keys);
        Assert.Null(entry.EventId.Name);
        Assert.Equal("Blazor client report Exception caught by Boundary: System.Exception", entry.Message);
    }

    [Fact]
    public async Task ReportBodyTraceParent_LogsUnderPageTrace() {
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync("/api/errors", Report(), TestContext.Current.CancellationToken);

        Assert.Equal("1234567890abcdef1234567890abcdef", Assert.Single(host.ClientEntries).TraceId);
    }

    [Fact]
    public async Task ReportBodyTraceParentAndUploadHeader_LogsUnderPageTrace() {
        await using var host = await StartAsync();

        using var response = await PostWithUploadTraceAsync(host, Report());

        Assert.Equal("1234567890abcdef1234567890abcdef", Assert.Single(host.ClientEntries).TraceId);
    }

    [Fact]
    public async Task ReportWithInvalidTraceParent_LogsUnderUploadTrace() {
        await using var host = await StartAsync();

        using var response = await PostWithUploadTraceAsync(host, Report(traceParent: "not-a-traceparent"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(UploadTraceId, Assert.Single(host.ClientEntries).TraceId);
    }

    [Fact]
    public void ClientException_WithoutDetails_FallsBackToTypeMessageAndStack() {
        var exception = new ClientBlazorErrorReportException(new NTBlazorErrorReport { ExceptionType = "T", ExceptionMessage = "m", ExceptionStackTrace = "s" });

        Assert.Equal($"T: m{Environment.NewLine}s", exception.ToString());
    }

    [Fact]
    public void ClientException_WithoutAnyFields_UsesReportKindMessage() {
        var exception = new ClientBlazorErrorReportException(new NTBlazorErrorReport());

        Assert.Contains("Exception", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.StackTrace);
    }

    private const string UploadTraceId = "fedcba0987654321fedcba0987654321";

    private static async Task<HttpResponseMessage> PostWithUploadTraceAsync(TestHost host, NTBlazorErrorReport report) {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/errors") { Content = JsonContent.Create(report) };
        request.Headers.Add("traceparent", $"00-{UploadTraceId}-1234567890abcdef-01");
        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static NTBlazorErrorReport Report(string reportKind = NTBlazorReportKinds.Exception, DateTimeOffset? occurredAt = null, string traceParent = "00-1234567890abcdef1234567890abcdef-1234567890abcdef-01") => new() {
        BoundaryName = "Boundary",
        ExceptionDetails = "System.Exception: original message\n at Original.Method()",
        ExceptionMessage = "original message",
        ExceptionStackTrace = "at Original.Method()",
        ExceptionType = "System.Exception",
        OccurredAtUtc = occurredAt ?? Now,
        ReferenceId = "ref-1",
        ReportKind = reportKind,
        TraceParent = traceParent
    };

    private static async Task<TestHost> StartAsync(Action<NTBlazorErrorBoundaryHttpClientOptions>? configure = null, BrowserExceptionFormat? browserExceptions = null) {
        var logs = new TestLoggerProvider();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Services.AddNTBlazorErrorBoundaryServerLogging("/api/errors");
        builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
        if (configure is not null) {
            builder.Services.Configure(configure);
        }

        if (browserExceptions is { } format) {
            builder.Services.Configure<NTBlazorErrorLoggingOptions>(options => options.BrowserExceptions = format);
        }

        var app = builder.Build();
        app.MapNTBlazorErrorBoundaryTelemetry();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new TestHost(app, app.GetTestClient(), logs);
    }

    private sealed class TestHost(WebApplication app, HttpClient client, TestLoggerProvider logs) : IAsyncDisposable {
        public HttpClient Client { get; } = client;

        public IReadOnlyList<TestLogEntry> ClientEntries => logs.Entries.Where(entry => entry.CategoryName == "NT.Blazor.ErrorBoundary.ClientReport").ToList();

        public async ValueTask DisposeAsync() {
            Client.Dispose();
            await app.DisposeAsync();
        }
    }
}
