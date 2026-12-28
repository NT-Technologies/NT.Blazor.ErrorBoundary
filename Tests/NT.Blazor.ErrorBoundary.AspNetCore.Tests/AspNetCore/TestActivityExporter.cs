using OpenTelemetry;
using System.Diagnostics;

namespace NT.Blazor.ErrorBoundary.AspNetCore.Tests.AspNetCore;

// Completes with one trace's span, because parallel tests share the activity source and export into every provider that listens to it.
internal sealed class TestActivityExporter(ActivityTraceId _traceId, ActivityKind _kind = ActivityKind.Server) : BaseExporter<Activity> {
    private readonly TaskCompletionSource<Activity> _exportedActivity = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<Activity> ExportedActivity => _exportedActivity.Task;

    public override ExportResult Export(in Batch<Activity> batch) {
        foreach (var activity in batch) {
            if (activity.TraceId == _traceId && activity.Kind == _kind) {
                _exportedActivity.TrySetResult(activity);
            }
        }

        return ExportResult.Success;
    }
}
