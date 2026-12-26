using System.Text.Json;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

[Trait("Category", "Playwright")]
[Trait("Category", "HostPlatform")]
public sealed class ProcessVoiceBrowserTests {
    [Fact]
    public async Task Live_microphone_streams_ordered_pcm_before_stop_and_releases_tracks_on_cancel() {
        await using var wire = await AgentResponseFixture.StartAsync("A microphone transport check must not execute a model.");
        await using var host = await ProcessNativeBrowserHost.StartAsync(wire.BaseUrl, allowVoice: true);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        await page.GotoAsync(host.BaseUrl + "/processes");
        await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
        await Assertions.Expect(page.GetByTestId("processes-page-scaffold")).ToHaveAttributeAsync("data-interactive", "true");
        var result = await page.EvaluateAsync<int[]>("""
            async () => {
                const audio = new AudioContext();
                const source = audio.createOscillator();
                const tracks = [];
                source.start();
                await audio.resume();
                Object.defineProperty(navigator, "mediaDevices", { value: { getUserMedia: async () => {
                    const destination = audio.createMediaStreamDestination();
                    source.connect(destination);
                    tracks.push(...destination.stream.getTracks());
                    return destination.stream;
                } } });
                const voice = window.CanDoItAll.agentFramework.voice;
                const frames = [];
                let aborted = 0;
                const sink = { invokeMethodAsync: async (method, sequence, frame) => {
                    if (method === "Abort") {
                        aborted++;
                        return;
                    }
                    if (method !== "Append" || sequence !== frames.length || !(frame instanceof Uint8Array) ||
                        frame.length === 0 || frame.length > 4800 || frame.length % 2) {
                        throw new Error("Invalid live frame.");
                    }
                    frames.push(frame);
                    return true;
                } };
                try {
                    await voice.startLiveForOwner("live", sink);
                    const deadline = performance.now() + 10000;
                    while (frames.length < 3 && performance.now() < deadline) {
                        await new Promise(resolve => setTimeout(resolve, 30));
                    }
                    const delivered = frames.length;
                    await voice.stopLiveForOwner("live");
                    await voice.startLiveForOwner("cancel", sink);
                    voice.disposeOwner("cancel");
                    return [delivered, frames.filter(frame => frame.length === 4800).length,
                        Number(frames.some(frame => frame.some(value => value !== 0))),
                        tracks.filter(track => track.readyState === "ended").length, aborted];
                } finally {
                    voice.disposeOwner("live");
                    voice.disposeOwner("cancel");
                    source.stop();
                    await audio.close();
                }
            }
            """);
        Assert.True(result[0] >= 3);
        Assert.True(result[1] >= 3);
        Assert.Equal(1, result[2]);
        Assert.Equal(2, result[3]);
        Assert.Equal(1, result[4]);
        Assert.Equal(0, wire.Requests);
    }

    [Fact]
    public async Task Live_microphone_releases_late_permission_and_does_not_interrupt_a_new_capture_by_the_same_owner() {
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await OpenLiveMicrophoneAsync(browser);
        var result = await page.EvaluateAsync<string[]>("""
            async () => {
                const voice = window.CanDoItAll.agentFramework.voice;
                const permission = Promise.withResolvers();
                const requested = Promise.withResolvers();
                const audio = new AudioContext();
                const late = audio.createMediaStreamDestination().stream;
                const next = audio.createMediaStreamDestination().stream;
                const events = [];
                const sink = name => ({ invokeMethodAsync: async method => {
                    if (method === "Abort") {
                        events.push(name);
                    }
                    return true;
                } });
                try {
                    navigator.mediaDevices.getUserMedia = async () => {
                        throw new DOMException("Denied", "NotAllowedError");
                    };
                    await voice.startLiveForOwner("mic", sink("denied")).then(
                        () => events.push("unexpected start"), () => events.push("permission rejected"));
                    navigator.mediaDevices.getUserMedia = () => {
                        requested.resolve();
                        return permission.promise;
                    };
                    const pending = voice.startLiveForOwner("mic", sink("closed")).then(
                        () => events.push("unexpected start"), () => events.push("late start rejected"));
                    await Promise.race([pending, requested.promise]);
                    voice.disposeOwner("mic");
                    navigator.mediaDevices.getUserMedia = async () => next;
                    await voice.startLiveForOwner("mic", sink("retry"));
                    permission.resolve(late);
                    await pending;
                    events.push(late.getAudioTracks()[0].readyState, next.getAudioTracks()[0].readyState);
                    voice.disposeOwner("mic");
                    events.push(next.getAudioTracks()[0].readyState);
                    return events;
                } finally {
                    voice.disposeOwner("mic");
                    await audio.close();
                }
            }
            """);
        Assert.Equal(["denied", "permission rejected", "closed", "late start rejected", "ended", "live", "retry", "ended"], result);
    }

    [Fact]
    public async Task Live_microphone_shows_input_stops_before_the_last_pcm_ack_and_recovers_after_a_rejected_frame() {
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await OpenLiveMicrophoneAsync(browser);
        var result = await page.EvaluateAsync<string[]>("""
            async () => {
                const voice = window.CanDoItAll.agentFramework.voice;
                const monitor = document.createElement("div");
                monitor.id = "live-mic-mic";
                monitor.innerHTML = "<meter></meter><time>0:00</time>";
                document.body.append(monitor);
                const audio = new AudioContext();
                const tone = audio.createOscillator();
                tone.start();
                await audio.resume();
                let track;
                navigator.mediaDevices.getUserMedia = async () => {
                    const destination = audio.createMediaStreamDestination();
                    tone.connect(destination);
                    track = destination.stream.getAudioTracks()[0];
                    return destination.stream;
                };
                const events = [];
                const ack = Promise.withResolvers();
                const audible = Promise.withResolvers();
                const sink = { invokeMethodAsync: async (method, argument) => {
                    if (method === "Abort") {
                        events.push("aborted " + argument);
                    } else if (method === "Append") {
                        if (!monitor.querySelector("meter").value || monitor.querySelector("time").textContent === "0:00") {
                            return true;
                        }
                        events.push("audible");
                        audible.resolve();
                        return ack.promise;
                    }
                } };
                try {
                    await voice.startLiveForOwner("mic", sink);
                    await Promise.race([audible.promise, new Promise((_, reject) =>
                        setTimeout(() => reject(new Error("No microphone activity or elapsed time.")), 10000))]);
                    const stopping = voice.stopLiveForOwner("mic");
                    events.push(track.readyState);
                    ack.resolve(false);
                    await stopping.then(() => events.push("unexpected success"), () => events.push("stop rejected"));
                    await voice.startLiveForOwner("mic", { invokeMethodAsync: async () => true });
                    events.push(track.readyState);
                    await voice.stopLiveForOwner("mic");
                    events.push(track.readyState);
                    return events;
                } finally {
                    voice.disposeOwner("mic");
                    tone.stop();
                    await audio.close();
                }
            }
            """);
        Assert.Equal(["audible", "ended", "aborted Connection", "stop rejected", "live", "ended"], result);
    }

    private static async Task<IPage> OpenLiveMicrophoneAsync(IBrowser browser) {
        const string origin = "https://live-microphone.test/";
        var page = await browser.NewPageAsync();
        var scripts = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "src", "MAF", "Common",
            "CanDoItAll.AgentFramework.Components", "wwwroot", "js");
        await page.RouteAsync(origin, route => route.FulfillAsync(new() { ContentType = "text/html", Body = "<!doctype html>" }));
        await page.GotoAsync(origin);
        // Chromium worklet fetches bypass Playwright request routing.
        await page.EvaluateAsync("""
            script => {
                const module = URL.createObjectURL(new Blob([script], { type: "text/javascript" }));
                const load = Worklet.prototype.addModule;
                Worklet.prototype.addModule = function (url, options) {
                    if (!url.pathname.endsWith("/voice-pcm-worklet.js")) {
                        throw new Error("Unexpected worklet.");
                    }
                    return load.call(this, module, options);
                };
            }
            """, await File.ReadAllTextAsync(Path.Combine(scripts, "voice-pcm-worklet.js")));
        await page.AddScriptTagAsync(new() { Path = Path.Combine(scripts, "agent-framework-voice.js") });
        return page;
    }

    [Fact]
    public async Task Recorder_fragments_are_delivered_as_one_decodable_audio_file() {
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        await page.AddScriptTagAsync(new() {
            Path = Path.Combine(PlaywrightTestHostPaths.RepositoryRoot, "src", "MAF", "Common",
                "CanDoItAll.AgentFramework.Components", "wwwroot", "js", "agent-framework-voice.js")
        });
        var duration = await page.EvaluateAsync<double>("""
            async () => {
                const audio = new AudioContext();
                const source = audio.createOscillator();
                const destination = audio.createMediaStreamDestination();
                source.connect(destination);
                source.start();
                await audio.resume();
                Object.defineProperty(navigator, "mediaDevices", {
                    value: { getUserMedia: async () => destination.stream }
                });
                let parts = 0;
                window.MediaRecorder = class extends MediaRecorder {
                    start(timeslice) {
                        this.addEventListener("dataavailable", e => parts += Number(e.data.size > 0));
                        super.start(Math.min(timeslice, 750));
                    }
                };
                const voice = window.CanDoItAll.agentFramework.voice;
                try {
                    await voice.startRecordingForOwner("tone");
                    const deadline = performance.now() + 15000;
                    while (parts < 3 && performance.now() < deadline) {
                        await new Promise(resolve => setTimeout(resolve, 50));
                    }
                    if (parts < 3) {
                        throw new Error(`Only ${parts} nonempty MediaRecorder events before stop.`);
                    }
                    const recording = await voice.stopRecordingForOwner("tone");
                    if (recording.chunks.length || !recording.base64) {
                        throw new Error("Expected several recorder fragments and one complete recording.");
                    }
                    const bytes = Uint8Array.from(atob(recording.base64), ch => ch.charCodeAt(0));
                    return (await audio.decodeAudioData(bytes.buffer)).duration;
                } finally {
                    voice.disposeOwner("tone");
                    source.stop();
                    await audio.close();
                }
            }
            """);
        Assert.True(duration > 0.7, $"Decoded only {duration} s from three recorder events.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_manager_voice_handles_denial_and_retires_late_media_for_same_agent_reopening(bool projectScoped) {
        await using var wire = await AgentResponseFixture.StartAsync("Voice lifecycle must not request a model.");
        await using var host = await ProcessNativeBrowserHost.StartAsync(wire.BaseUrl, allowVoice: true);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1920, Height = 1080 } });
        await context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true, Sources = true });
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("""
            window.pc1Media = { mode: 'deny', requests: 0, stopped: 0, started: 0, release: null };
            Object.defineProperty(navigator.mediaDevices, 'getUserMedia', { value: async () => {
                const fixture = window.pc1Media;
                fixture.requests++;
                if (fixture.mode === 'deny') {
                    throw new DOMException('PC1 controlled permission denial', 'NotAllowedError');
                }
                if (fixture.mode === 'hold') {
                    await new Promise(resolve => fixture.release = resolve);
                }
                let stopped = false;
                return { getTracks: () => [{ stop: () => {
                    if (!stopped) {
                        stopped = true;
                        fixture.stopped++;
                    }
                } }] };
            } });
            window.MediaRecorder = class {
                state = 'inactive';
                start() {
                    this.state = 'recording';
                    window.pc1Media.started++;
                }
                stop() {
                    this.state = 'inactive';
                    this.onstop?.();
                }
            };
            """);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        try {
            var route = projectScoped ? $"/projects/{host.ProjectId:D}/processes" : "/processes";
            await page.GotoAsync(host.BaseUrl + route);
            await PlaywrightAppFixture.CompleteDatabaseStartupAsync(page);
            await Assertions.Expect(page.GetByTestId("processes-page-scaffold")).ToHaveAttributeAsync("data-interactive", "true");
            await page.GetByTestId("processes-catalog-definitions").ClickAsync();
            await page.GetByTestId("processes-definition-" + ProcessNativeBrowserHost.CompleteDefinition).ClickAsync();
            await page.GetByTestId("processes-detail-tab-manager-chat").ClickAsync();
            var chat = page.GetByTestId("processes-manager-chat-tab");
            var agent = page.GetByTestId("processes-manager-chat-agent-select");
            var record = chat.GetByTestId("chat-voice-record-button");
            await SelectAgent();
            Assert.True(await page.EvaluateAsync<bool>(
                "() => typeof window.CanDoItAll?.agentFramework?.voice?.startRecordingForOwner === 'function'"),
                "The host did not load the manager voice recording script.");
            await record.ClickAsync();
            await Assertions.Expect(chat).ToContainTextAsync("The microphone could not be started. Check browser permissions and try again.");
            await Assertions.Expect(chat).Not.ToContainTextAsync("PC1 controlled permission denial");
            Assert.Equal(new MediaCounts { Requests = 1 }, await page.EvaluateAsync<MediaCounts>("() => window.pc1Media"));
            await Assertions.Expect(record).ToBeEnabledAsync();
            await page.EvaluateAsync("() => window.pc1Media.mode = 'permit'");
            await record.ClickAsync();
            await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Stop voice recording");
            await SelectAgent();
            await page.WaitForFunctionAsync("() => window.pc1Media.stopped === 1");
            await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Start voice recording");
            await page.EvaluateAsync("() => window.pc1Media.mode = 'hold'");
            await record.ClickAsync();
            await Assertions.Expect(chat).ToContainTextAsync("Requesting microphone");
            await page.WaitForFunctionAsync("() => window.pc1Media.release !== null");
            await SelectAgent();
            await page.EvaluateAsync("() => window.pc1Media.release()");
            await page.WaitForFunctionAsync("() => window.pc1Media.stopped === 2");
            await Assertions.Expect(chat).Not.ToContainTextAsync("Record failed");
            await Assertions.Expect(record).ToBeEnabledAsync();
            await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Start voice recording");
            await page.EvaluateAsync("() => window.pc1Media.mode = 'permit'");
            await record.ClickAsync();
            await Assertions.Expect(record).ToHaveAttributeAsync("aria-label", "Stop voice recording");
            await SelectAgent();
            await page.WaitForFunctionAsync("() => window.pc1Media.stopped === 3");
            var observed = await page.EvaluateAsync<MediaCounts>("() => window.pc1Media");
            Assert.Equal(new MediaCounts { Requests = 4, Stopped = 3, Started = 2 }, observed);
            Assert.Equal(0, wire.Requests);
            Assert.Empty(errors);
            await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, "voice-retired.png") });
            await File.WriteAllTextAsync(Path.Combine(host.Evidence, "voice-oracle.json"), JsonSerializer.Serialize(new {
                ProjectScoped = projectScoped, host.AgentId, observed, ModelRequests = wire.Requests,
                MediaBoundary = "Deterministic permitted/denied/held browser media; actual native voice owner and production JS; no microphone or speech service."
            }));
            async Task SelectAgent() {
                await agent.SelectOptionAsync(host.AgentId.ToString("D"));
                await Assertions.Expect(chat.Locator(".chat-panel-header").GetByAltText("PC1 process manager")).ToBeVisibleAsync();
                await Assertions.Expect(record).ToBeEnabledAsync();
            }
        } catch {
            await page.ScreenshotAsync(new() { Path = Path.Combine(host.Evidence, "voice-failure.png") });
            await File.WriteAllTextAsync(Path.Combine(host.Evidence, "voice-failure.txt"), await page.Locator("body").InnerTextAsync());
            throw;
        } finally {
            await context.Tracing.StopAsync(new() { Path = Path.Combine(host.Evidence, "voice-trace.zip") });
        }
    }
    private sealed record MediaCounts {
        public int Requests { get; init; }
        public int Stopped { get; init; }
        public int Started { get; init; }
    }
}
