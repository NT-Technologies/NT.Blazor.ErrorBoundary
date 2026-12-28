using NT.Blazor.ErrorBoundary.AspNetCore.FuzzTests;
using NT.Blazor.ErrorBoundary.FuzzTests;
using SharpFuzz;

return FuzzRunner.Run(args, new Dictionary<string, ReadOnlySpanAction> {
    ["client_report"] = HandleClientReportFuzzTests.ReportJson,
    ["error_fingerprint"] = NTBlazorErrorFingerprintFuzzTests.StackText
});
