using System.Security.Cryptography;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using Microsoft.Extensions.Configuration;
using Inventory = CanDoItAll.Modules.AgentFramework.ProviderManagement;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class LifecycleCatalogTests {
    [Fact]
    public void CatalogDistinguishesMissingNullAndScheduledShutdownAndRejectsBrokenPagination() {
        var rows = new Dictionary<string, Inventory.ProviderInventoryModel>(StringComparer.Ordinal);
        using var first = JsonDocument.Parse("""
            {"data":[{"id":"a"},{"id":"b","shutdown_date":null},{"id":"c","shutdown_date":"2027-01-06"}],
             "has_more":true,"last_id":"c"}
            """);
        Assert.Equal("c", Inventory.ProviderModelInspector.ParsePage(first.RootElement, true, rows));
        Assert.False(rows["a"].HasShutdownDate);
        Assert.True(rows["b"].HasShutdownDate);
        Assert.Null(rows["b"].Shutdown);
        Assert.Equal(new DateOnly(2027, 1, 6), rows["c"].Shutdown);
        Assert.Throws<JsonException>(() => Inventory.ProviderModelInspector.ParsePage(first.RootElement, true, rows));
        using var invalid = JsonDocument.Parse("""{"data":[{"id":"d"}],"has_more":true,"last_id":"c"}""");
        Assert.Throws<JsonException>(() => Inventory.ProviderModelInspector.ParsePage(invalid.RootElement, true, rows));
        using var tags = JsonDocument.Parse("""{"models":[{"name":"local:latest","digest":"sha256:digest"}]}""");
        Assert.Null(Inventory.ProviderModelInspector.ParsePage(tags.RootElement, false, rows));
        Assert.Equal("sha256:digest", rows["local:latest"].Digest);
    }

    [Fact]
    public void SignedCatalogRejectsWrongSignatureConflictsRollbackAndExpiryAcrossRestart() {
        var directory = Directory.CreateTempSubdirectory("lifecycle-rules-");
        try {
            using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var wrong = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["ProviderLifecycle:Directory"] = directory.FullName,
                ["ProviderLifecycle:PublicKey"] = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo())
            }).Build();
            var clock = new CatalogTime();
            var catalog = new Inventory.ProviderLifecycleCatalog(config, clock);
            var initial = catalog.Capture();
            Assert.Null(initial.ConfigurationError);
            var revision = ProviderLifecyclePackage.Bundled.Revision + 2;
            Write(signer, revision);
            var accepted = catalog.Capture();
            Assert.Null(accepted.ConfigurationError);
            Assert.Equal("next", accepted.FindPublic(AgentProviderOperationKind.CompleteChat, "old")!.Replacement);
            Assert.Null(initial.FindPublic(AgentProviderOperationKind.CompleteChat, "old"));
            Write(wrong, revision + 1);
            Assert.NotNull(catalog.Capture().ConfigurationError);
            Write(signer, revision + 1, "old");
            Assert.NotNull(catalog.Capture().ConfigurationError);
            Write(signer, revision - 1);
            var restarted = new Inventory.ProviderLifecycleCatalog(config, clock);
            Assert.NotNull(restarted.Capture().ConfigurationError);
            Assert.Equal(accepted.Revision, restarted.Capture().Revision);
            clock.Today = clock.Today.AddDays(15);
            Assert.Null(restarted.Capture().FindPublic(AgentProviderOperationKind.CompleteChat, "old")!.Replacement);

            void Write(ECDsa key, long version, string target = "next") {
                var payload = JsonSerializer.SerializeToUtf8Bytes(new {
                    schema = 1, authority = "OpenAI", revision = version, verifiedOn = clock.Today,
                    validThrough = clock.Today.AddDays(10), source = "https://developers.openai.com/api/docs/deprecations",
                    rules = new[] { new {
                        operations = new[] { "CompleteChat" }, models = new[] { "old" }, shutdown = clock.Today.AddDays(5),
                        replacement = target, description = "Review feature compatibility."
                    } }
                });
                var signature = key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                File.WriteAllBytes(Path.Combine(directory.FullName, "candidate.json"),
                    JsonSerializer.SerializeToUtf8Bytes(new { payload, signature }));
            }
        } finally {
            directory.Delete(true);
        }
    }

    private sealed class CatalogTime : TimeProvider {
        public DateOnly Today { get; set; } = ProviderLifecyclePackage.Bundled.VerifiedOn.AddDays(1);
        public override DateTimeOffset GetUtcNow() => new(Today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
    }

    [Fact]
    public void RealtimeSpeechAcceptsOnlyMatchingFinalAudioOfTheCompletedResponse() {
        using var result = JsonDocument.Parse("""
            {"id":"r","status":"completed","output":[
              {"id":"prefix","type":"message","role":"assistant","phase":"commentary"},
              {"id":"read","type":"message","role":"assistant","phase":"final_answer","status":"completed",
               "content":[{"type":"output_audio","transcript":"Schůzka není v úterý."}]}]}
            """);
        Assert.Equal("read", OpenAiRealtimeVoice.SelectReading(result.RootElement, "r", "Schůzka není v úterý."));
        Assert.Throws<InvalidOperationException>(() => OpenAiRealtimeVoice.SelectReading(result.RootElement, "r", "Schůzka je v úterý."));
        Assert.Throws<InvalidOperationException>(() => OpenAiRealtimeVoice.SelectReading(result.RootElement, "other", "Schůzka není v úterý."));
        using var cancelled = JsonDocument.Parse("""{"id":"r","status":"cancelled","output":[]}""");
        Assert.Throws<InvalidOperationException>(() => OpenAiRealtimeVoice.SelectReading(cancelled.RootElement, "r", "text"));
    }
}
