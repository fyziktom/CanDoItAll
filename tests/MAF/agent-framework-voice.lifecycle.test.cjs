const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const voiceScriptPath = path.resolve(
    __dirname,
    "../../src/MAF/Common/CanDoItAll.AgentFramework.Components/wwwroot/js/agent-framework-voice.js");
const voiceScript = fs.readFileSync(voiceScriptPath, "utf8");

const samplesPerFrame = 2400;
const maximumPendingFrames = 30;

function createPcmRecorder() {
    const filename = path.join(path.dirname(voiceScriptPath), "voice-pcm-worklet.js");
    let Worklet;
    const output = [];
    vm.runInNewContext(fs.readFileSync(filename, "utf8"), {
        AudioWorkletProcessor: class {
            port = {
                postMessage(message) {
                    output.push(message);
                }
            };
        },
        registerProcessor(name, type) {
            assert.equal(name, "candoitall-voice-pcm");
            Worklet = type;
        }
    }, { filename });
    return { recorder: new Worklet(), output };
}

test("live PCM preserves ordered audio across a 1.5 second acknowledgement delay and flushes the final partial frame", () => {
    const { recorder, output } = createPcmRecorder();
    const delayedFrames = 15;
    const expected = [];
    for (let index = 0; index < delayedFrames * 2; index++) {
        const level = -1 + index / 32;
        expected.push(level * 32768);
        assert.equal(recorder.process([[new Float32Array(samplesPerFrame).fill(level)]]), true);
        if (index + 1 === delayedFrames) {
            assert.equal(output.length, delayedFrames);
            for (let ack = 0; ack < delayedFrames; ack++) {
                recorder.port.onmessage({ data: "ack" });
            }
        }
    }
    assert.equal(recorder.process([[new Float32Array(200).fill(1)]]), true);
    recorder.port.onmessage({ data: "stop" });
    assert.equal(output.length, expected.length + 2);
    assert.equal(output.at(-1), "end");
    expected.push(32767);
    expected.forEach((sample, index) => {
        const frame = new DataView(output[index]);
        assert.equal(frame.byteLength, index === expected.length - 1 ? 400 : 4800);
        for (let offset = 0; offset < frame.byteLength; offset += 2) {
            assert.equal(frame.getInt16(offset, true), sample);
        }
    });
    assert.equal(recorder.process([[new Float32Array(samplesPerFrame)]]), false);
});

test("a prolonged PCM stall aborts without a successful end for either a full or a partial overflow frame", () => {
    for (const extraSamples of [samplesPerFrame, 200]) {
        const { recorder, output } = createPcmRecorder();
        const stalled = new Float32Array(maximumPendingFrames * samplesPerFrame);
        assert.equal(recorder.process([[stalled]]), true);
        assert.equal(output.length, maximumPendingFrames);
        const active = recorder.process([[new Float32Array(extraSamples)]]);
        assert.equal(active, extraSamples < samplesPerFrame);
        recorder.port.onmessage({ data: "stop" });
        recorder.port.onmessage({ data: "ack" });
        assert.equal(recorder.process([[new Float32Array(samplesPerFrame)]]), false);
        assert.deepEqual(output.slice(maximumPendingFrames), ["overflow"]);
    }
});

function createHarness({ constructorError = null } = {}) {
    const streams = [];
    const recorders = [];
    const timers = new Map();
    const reads = [];
    const audios = [];
    const released = [];
    let nextUrl = 0;
    let nextTimerId = 1;

    function createStream() {
        const track = {
            stopCount: 0,
            stop() {
                this.stopCount++;
            }
        };
        const stream = {
            track,
            getTracks() {
                return [track];
            }
        };
        streams.push(stream);
        return stream;
    }

    class MockMediaRecorder {
        constructor(stream) {
            if (constructorError) {
                throw constructorError;
            }

            this.stream = stream;
            this.state = "inactive";
            this.mimeType = "audio/webm";
            this.stopCount = 0;
            recorders.push(this);
        }

        start(chunkMilliseconds) {
            this.chunkMilliseconds = chunkMilliseconds;
            this.state = "recording";
        }

        stop() {
            this.stopCount++;
            this.state = "inactive";
        }
    }

    const window = {
        MediaRecorder: MockMediaRecorder,
        setTimeout(callback, milliseconds) {
            const timerId = nextTimerId++;
            timers.set(timerId, { callback, milliseconds });
            return timerId;
        },
        clearTimeout(timerId) {
            timers.delete(timerId);
        }
    };
    const context = {
        Audio: class {
            constructor(url) {
                if (url) {
                    this.url = url;
                    audios.push(this);
                }
            }
            canPlayType() {
                return "probably";
            }
            play() {
                return Promise.resolve();
            }
            pause() {
                this.paused = true;
            }
        },
        Blob,
        console,
        FileReader: class {
            readAsDataURL(value) {
                reads.push(value.size);
                this.result = "data:audio/webm;base64,AQ==";
                this.onloadend();
            }
        },
        Map,
        MediaRecorder: MockMediaRecorder,
        navigator: {
            mediaDevices: {
                async getUserMedia() {
                    return createStream();
                }
            }
        },
        Promise,
        Set,
        Uint8Array,
        URL: {
            createObjectURL() {
                return "blob:mock-" + nextUrl++;
            },
            revokeObjectURL(url) {
                released.push(url);
            }
        },
        atob,
        window
    };
    vm.runInNewContext(voiceScript, context, { filename: voiceScriptPath });

    return {
        api: window.CanDoItAll.agentFramework.voice,
        recorders,
        reads,
        audios,
        released,
        streams,
        timers,
        fireTimer(timerId) {
            const timer = timers.get(timerId);
            assert.ok(timer, `Timer ${timerId} does not exist.`);
            timers.delete(timerId);
            timer.callback();
        }
    };
}

test("releases the acquired stream when MediaRecorder construction fails", async () => {
    const harness = createHarness({ constructorError: new Error("MediaRecorder construction failed.") });

    await assert.rejects(
        harness.api.startRecordingForOwner("constructor-failure"),
        /MediaRecorder construction failed/);

    assert.equal(harness.streams.length, 1);
    assert.equal(harness.streams[0].track.stopCount, 1);
    assert.equal(harness.timers.size, 0);
});

test("watchdog stops tracks and reports the bounded recording limit", async () => {
    const harness = createHarness();

    await harness.api.startRecordingForOwner("watchdog-owner");

    assert.equal(harness.timers.size, 1);
    const [timerId, timer] = [...harness.timers.entries()][0];
    assert.equal(timer.milliseconds, 5 * 60 * 1000);

    harness.fireTimer(timerId);

    assert.equal(harness.recorders[0].stopCount, 1);
    assert.equal(harness.streams[0].track.stopCount, 1);
    assert.throws(
        () => harness.api.stopRecordingForOwner("watchdog-owner"),
        /five-minute limit/);
});

test("disposing one owner does not stop another owner's recording", async () => {
    const harness = createHarness();

    await harness.api.startRecordingForOwner("owner-a");
    await harness.api.startRecordingForOwner("owner-b");

    harness.api.disposeOwner("owner-a");

    assert.equal(harness.streams[0].track.stopCount, 1);
    assert.equal(harness.streams[1].track.stopCount, 0);
    assert.equal(harness.recorders[1].state, "recording");

    harness.api.disposeOwner("owner-b");

    assert.equal(harness.streams[1].track.stopCount, 1);
    assert.equal(harness.timers.size, 0);
});

test("12 fragments totaling 25 MiB are encoded as a single complete recording", async () => {
    const harness = createHarness();
    await harness.api.startRecordingForOwner("exact");
    const recorder = harness.recorders[0];
    const sizes = [...Array(11).fill(1), 25 * 1024 * 1024 - 11];
    for (const size of sizes) {
        recorder.ondataavailable({ data: new Blob([new Uint8Array(size)]) });
    }
    const stop = harness.api.stopRecordingForOwner("exact");
    await recorder.onstop();
    const result = await stop;
    assert.equal(result.chunks.length, 0);
    assert.equal(result.base64, "AQ==");
    assert.deepEqual(harness.reads, [25 * 1024 * 1024]);
    assert.equal(harness.streams[0].track.stopCount, 1);
    assert.equal(harness.timers.size, 0);
});

test("single audio is transferred once and disposed after conversion", async () => {
    const harness = createHarness();
    await harness.api.startRecordingForOwner("single");
    const recorder = harness.recorders[0];
    recorder.ondataavailable({ data: new Blob([new Uint8Array(1)]) });
    const stop = harness.api.stopRecordingForOwner("single");
    await recorder.onstop();
    const result = await stop;
    assert.equal(result.chunks.length, 0);
    assert.equal(result.base64, "AQ==");
    assert.deepEqual(harness.reads, [1]);
    assert.equal(harness.streams[0].track.stopCount, 1);
});

test("an oversized final chunk rejects a pending stop before base64 conversion", async () => {
    const harness = createHarness();
    await harness.api.startRecordingForOwner("size");
    const recorder = harness.recorders[0];
    recorder.ondataavailable({ data: { size: 25 * 1024 * 1024 } });
    const stop = harness.api.stopRecordingForOwner("size");
    recorder.ondataavailable({ data: new Blob([new Uint8Array(1)]) });
    await assert.rejects(stop, /size or chunk limit/);
    assert.equal(harness.streams[0].track.stopCount, 1);
    assert.equal(harness.reads.length, 0);
    assert.equal(harness.timers.size, 0);
});

test("a thirteenth part stops only the affected recording before conversion", async () => {
    const harness = createHarness();
    await harness.api.startRecordingForOwner("many");
    await harness.api.startRecordingForOwner("other");
    for (let index = 0; index < 13; index++) {
        harness.recorders[0].ondataavailable({ data: { size: 1 } });
    }
    assert.throws(() => harness.api.stopRecordingForOwner("many"), /size or chunk limit/);
    assert.equal(harness.streams[0].track.stopCount, 1);
    assert.equal(harness.streams[1].track.stopCount, 0);
    assert.equal(harness.reads.length, 0);
    harness.api.disposeOwner("other");
    assert.equal(harness.timers.size, 0);
});

test("playback waits for completion, rejects an unbounded queue and releases cancelled parts by owner", async () => {
    const harness = createHarness();
    const enqueue = owner => harness.api.enqueueAudioForOwner(owner, "AQ==", "audio/mpeg");
    let finished = false;
    const first = enqueue("a").then(() => { finished = true; });
    const second = enqueue("a");
    const independent = enqueue("b");
    await assert.rejects(enqueue("a"), /capacity exceeded/);
    assert.equal(finished, false);
    assert.equal(harness.audios.length, 2);
    harness.api.disposeOwner("a");
    await Promise.all([first, second]);
    assert.equal(finished, true);
    assert.equal(harness.audios[0].paused, true);
    assert.equal(harness.audios[1].paused, undefined);
    assert.equal(harness.released.length, 2);
    harness.audios[1].onended();
    await independent;
    assert.equal(new Set(harness.released).size, 3);
    assert.equal(harness.timers.size, 0);
});

test("playback failure is reported and releases the failed audio", async () => {
    const harness = createHarness();
    const first = harness.api.enqueueAudioForOwner("a", "AQ==", "audio/mpeg");
    await Promise.resolve();
    harness.audios[0].onerror();
    await assert.rejects(first, /playback failed/);
    assert.equal(harness.released.length, 1);
    assert.equal(harness.timers.size, 0);
});
