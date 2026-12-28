using NT.Blazor.ErrorBoundary.AzureMonitor.Envelopes;
using NT.Blazor.ErrorBoundary.Models;
using System.Text.Json;

namespace NT.Blazor.ErrorBoundary.AzureMonitor.PropertyTests.Envelopes;

public sealed class NTBlazorEnvelopePropertyTests {
    // Repeats characters that need JSON escaping or take two UTF-16 units, so a limit can fall inside a surrogate pair.
    private static Gen<string> Text(int minLength, int maxLength) => Gen.Select(Gen.OneOf("a", "\"\\", "\n", "é", "日", "😀", "a😀"), Gen.Int[minLength, maxLength], (unit, length) => string.Concat(Enumerable.Repeat(unit, length / unit.Length)));

    [Fact]
    public void TextWithinTheIngestionLimits_ReachesTheEnvelopeUnchanged() {
        Gen.Select(Text(2, 1024), Text(2, 32768), Text(2, 8192)).Sample((type, message, value) => {
            var data = BaseData(NTBlazorEnvelope.CreateException(new NTBlazorErrorReport { ExceptionType = type, ExceptionMessage = message }, new Dictionary<string, object?> { ["field"] = value }, null, "ikey", "role", "instance"));

            Assert.Equal(type, data.GetProperty("exceptions")[0].GetProperty("typeName").GetString());
            Assert.Equal(message, data.GetProperty("exceptions")[0].GetProperty("message").GetString());
            Assert.Equal(value, data.GetProperty("properties").GetProperty("field").GetString());
        });
    }

    [Fact]
    public void TextOverTheIngestionLimits_IsCutToThem() {
        Gen.Select(Text(1030, 3000), Text(32780, 40000), Text(8200, 12000)).Sample((type, message, value) => {
            var data = BaseData(NTBlazorEnvelope.CreateException(new NTBlazorErrorReport { ExceptionType = type, ExceptionMessage = message }, new Dictionary<string, object?> { ["field"] = value }, null, "ikey", "role", "instance"));

            Assert.Equal(1024, data.GetProperty("exceptions")[0].GetProperty("typeName").GetString()!.Length);
            Assert.Equal(32768, data.GetProperty("exceptions")[0].GetProperty("message").GetString()!.Length);
            Assert.Equal(1024, data.GetProperty("problemId").GetString()!.Length);
            Assert.Equal(8192, data.GetProperty("properties").GetProperty("field").GetString()!.Length);
        });
    }

    private static JsonElement BaseData(string envelope) => JsonSerializer.Deserialize<JsonElement>(envelope).GetProperty("data").GetProperty("baseData");
}
