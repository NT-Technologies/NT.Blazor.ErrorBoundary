using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NT.Blazor.ErrorBoundary.AspNetCore.Tests.AspNetCore;
using NT.Blazor.ErrorBoundary.Models;
using NT.Blazor.ErrorBoundary.Services;
using System.Text.Json;

namespace NT.Blazor.ErrorBoundary.AspNetCore.FuzzTests;

// Anyone who can reach the telemetry endpoint can post any JSON to it: the endpoint accepts (204) or rejects (400) it, and never throws.
internal static class HandleClientReportFuzzTests {
    // The reports in Corpus/ are dated within the accepted window of this clock.
    private static readonly ServiceProvider Services = new ServiceCollection()
        .AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero)))
        .BuildServiceProvider();
    private static readonly NTBlazorErrorBoundaryHttpClientOptions Options = new() { ReportUri = "/api/errors" };

    public static void ReportJson(ReadOnlySpan<byte> data) {
        NTBlazorErrorReport? report;
        try {
            report = JsonSerializer.Deserialize<NTBlazorErrorReport>(data, JsonSerializerOptions.Web);
        }
        catch (JsonException) {
            return;
        }

        // ASP.NET Core answers 400 for a null body, as for malformed JSON, before the handler runs.
        if (report is null) {
            return;
        }

        using var logs = new TestLoggerProvider();
        var result = NTBlazorErrorBoundaryAspNetCoreExtensions.HandleClientReport(logs.CreateLogger("fuzz"), report, new DefaultHttpContext { RequestServices = Services }, Options);

        if (result is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status204NoContent or StatusCodes.Status400BadRequest }) {
            throw new InvalidOperationException($"The endpoint answered {result}.");
        }
    }
}
