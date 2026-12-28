using NT.Blazor.ErrorBoundary.AzureMonitor.FuzzTests.Envelopes;
using NT.Blazor.ErrorBoundary.FuzzTests;
using SharpFuzz;

return FuzzRunner.Run(args, new Dictionary<string, ReadOnlySpanAction> {
    ["exception_envelope"] = NTBlazorEnvelopeFuzzTests.ReportJson,
    ["stack_frames"] = NTBlazorStackFrameParserFuzzTests.StackText
});
