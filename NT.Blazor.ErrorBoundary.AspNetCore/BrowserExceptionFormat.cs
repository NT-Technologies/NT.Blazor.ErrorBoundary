namespace NT.Blazor.ErrorBoundary.AspNetCore;

/// <summary>
/// Specifies how an exception reported by the browser is written to the log.
/// </summary>
public enum BrowserExceptionFormat {
    /// <summary>
    /// As a .NET exception object whose message and stack trace are the browser's, with the original values in <c>blazor.exception.*</c> attributes.
    /// The Azure Monitor exporter needs this to record an exception. OpenTelemetry exporters send the object's own .NET type as <c>exception.type</c>.
    /// </summary>
    DotNetException,

    /// <summary>
    /// As the OpenTelemetry <c>exception.type</c>, <c>exception.message</c>, and <c>exception.stacktrace</c> attributes with the browser's values, and no exception object.
    /// </summary>
    Attributes
}
