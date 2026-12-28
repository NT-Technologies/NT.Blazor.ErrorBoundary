using Azure.Monitor.OpenTelemetry.AspNetCore;
using NT.Blazor.ErrorBoundary.AspNetCore;
using NT.Blazor.ErrorBoundary.Sample.Components;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.AddNTBlazorErrorBoundaryServerLogging("/api/blazor-errors");

// Sends logs, traces, and metrics to Application Insights when a connection string is configured.
// AddNTBlazorErrorBoundaryServerLogging adds its own meter and activity source; Blazor's built-in telemetry is opted into here.
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"])) {
    // The Azure Monitor exporter records an exception only for a log entry that has an exception object.
    builder.Services.Configure<NTBlazorErrorLoggingOptions>(options => options.BrowserExceptions = BrowserExceptionFormat.DotNetException);
    builder.Services.AddOpenTelemetry()
        // The trace-based log sampler drops errors logged inside sampled-out traces, and in exporter 1.10.0 and earlier every log inside a trace on .NET 11.
        .UseAzureMonitor(options => options.EnableTraceBasedLogsSampler = false)
        .WithMetrics(metrics => metrics.AddMeter("Microsoft.AspNetCore.Components", "Microsoft.AspNetCore.Components.Server.Circuits"))
        .WithTracing(tracing => tracing.AddSource("Microsoft.AspNetCore.Components"));
}

var app = builder.Build();

app.UseAntiforgery();
app.MapStaticAssets();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(NT.Blazor.ErrorBoundary.Sample.Client.Components.BombButton).Assembly);

app.MapNTBlazorErrorBoundaryTelemetry();

app.Run();

/// <summary>Exposes the entry point to the end-to-end tests.</summary>
public partial class Program;
