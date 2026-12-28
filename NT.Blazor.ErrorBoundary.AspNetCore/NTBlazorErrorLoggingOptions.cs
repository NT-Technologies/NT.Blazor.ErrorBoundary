namespace NT.Blazor.ErrorBoundary.AspNetCore;

/// <summary>
/// Configures how the server logs errors.
/// </summary>
public sealed class NTBlazorErrorLoggingOptions {
    /// <summary>
    /// Gets or sets how exceptions reported by the browser are logged. Defaults to <see cref="BrowserExceptionFormat.Attributes"/>;
    /// hosts that use the Azure Monitor exporter need <see cref="BrowserExceptionFormat.DotNetException"/>. Server-rendered exceptions and events are not affected.
    /// </summary>
    public BrowserExceptionFormat BrowserExceptions { get; set; } = BrowserExceptionFormat.Attributes;
}
