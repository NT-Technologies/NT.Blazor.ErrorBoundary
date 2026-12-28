using NT.Blazor.ErrorBoundary.Models;
using System.Text;

namespace NT.Blazor.ErrorBoundary.AspNetCore.FuzzTests;

// A browser report's stack is untrusted text that runs through backtracking regexes: any of it gives a fingerprint of 16 lowercase hex digits, without a hang.
internal static class NTBlazorErrorFingerprintFuzzTests {
    public static void StackText(ReadOnlySpan<byte> data) {
        var fingerprint = NTBlazorErrorFingerprint.Compute(new NTBlazorErrorReport { ExceptionStackTrace = Encoding.UTF8.GetString(data) });

        if (fingerprint.Length != 16 || !fingerprint.All(char.IsAsciiHexDigitLower)) {
            throw new InvalidOperationException($"The fingerprint was '{fingerprint}'.");
        }
    }
}
