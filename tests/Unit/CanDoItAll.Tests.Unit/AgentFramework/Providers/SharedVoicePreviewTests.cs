using System.Net;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class SharedVoicePreviewTests {
    private const string Model = "shared-public-model";
    private static readonly VoiceRealtimeEvent Preview = new(VoiceRealtimeEvent.Partial, "Před");
    private static readonly VoiceRealtimeEvent Final = new(VoiceRealtimeEvent.Final, "Před domem.", Model);
    private readonly List<string> previews = [];
    private int checks;

    [Fact]
    public async Task Each_preview_replaces_the_last_and_only_a_verified_final_is_committed() {
        var transcript = await ReadAsync([Preview, Preview with { Text = "Před dome" }, Final]);
        Assert.Equal(["Před", "Před dome"], previews);
        Assert.Equal(3, checks);
        Assert.Equal(Final.Text, transcript.Text);
        Assert.Equal(Model, transcript.Model);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Revoking_access_before_a_preview_or_the_final_prevents_its_release(int check) {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ReadAsync([Preview, Final], revokeAt: check));
        Assert.Equal(check - 1, previews.Count);
    }

    [Fact]
    public async Task Invalid_early_or_missing_terminal_events_are_never_accepted() {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync([Preview]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync([Final], uploaded: false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync([Final with { Model = "foreign" }]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync([Final, Final]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync([Final, Preview]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync([Preview with { Text = new string('x', 1025) }, Final]));
    }

    [Fact]
    public async Task Interrupted_stream_does_not_expose_remote_diagnostics_or_accept_a_late_final() {
        const string sensitive = "private upstream diagnostic";
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            ReadAsync([Preview, new(VoiceRealtimeEvent.Error, sensitive, Status: 403), Final]));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.DoesNotContain(sensitive, error.Message, StringComparison.Ordinal);
        Assert.Equal(Preview.Text, Assert.Single(previews));
    }

    private async Task<ProviderSpeechToTextResult> ReadAsync(VoiceRealtimeEvent[] events, bool uploaded = true, int revokeAt = 0) {
        var json = string.Concat(events.Select(update => JsonSerializer.Serialize(update, JsonSerializerOptions.Web) + "\n"));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return await OpenAiProviderDriver.ReadSharedTranscriptAsync(stream, Model, previews.Add, _ => {
            if (++checks == revokeAt) {
                throw new UnauthorizedAccessException();
            }
            return ValueTask.CompletedTask;
        }, () => uploaded, CancellationToken.None);
    }
}
