using NT.Blazor.ErrorBoundary.AzureMonitor.Envelopes;
using NT.Blazor.ErrorBoundary.Models;
using System.Text.Json;

namespace NT.Blazor.ErrorBoundary.AzureMonitor.FuzzTests.Envelopes;

// Any report a client can post becomes an envelope that is valid JSON; one that is not would make Application Insights reject it.
internal static class NTBlazorEnvelopeFuzzTests {
    public static void ReportJson(ReadOnlySpan<byte> data) {
        NTBlazorErrorReport? report;
        try {
            report = JsonSerializer.Deserialize<NTBlazorErrorReport>(data, JsonSerializerOptions.Web);
        }
        catch (JsonException) {
            return;
        }

        // The endpoint rejects a report without a kind before it is exported.
        if (report?.ReportKind is null) {
            return;
        }

        var attributes = new Dictionary<string, object?> {
            ["blazor.exception.stacktrace"] = report.ExceptionStackTrace,
            ["blazor.error.occurred_at"] = report.OccurredAtUtc,
            ["session.id"] = report.ClientSessionId,
            ["url.full"] = report.Uri
        };

        using var envelope = JsonDocument.Parse(NTBlazorEnvelope.CreateException(report, attributes, null, "ikey", "role", "instance"));
    }
}
