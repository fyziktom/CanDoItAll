window.CanDoItAll = window.CanDoItAll || {};
window.CanDoItAll.agentFramework = window.CanDoItAll.agentFramework || {};

window.CanDoItAll.agentFramework.voice = (function () {
    const legacyOwnerId = "__legacy__";
    const ownerStates = new Map();
    const recordingChunkMilliseconds = 25000;
    const maximumRecordingMilliseconds = 5 * 60 * 1000;
    const maximumAudioBytes = 25 * 1024 * 1024;
    const maximumRecordingChunks = 12;
    const maximumPlaybackBytes = maximumAudioBytes + 44;
    const maximumQueuedParts = 2;

    function normalizeOwnerId(ownerId) {
        if (typeof ownerId !== "string" || !ownerId.trim()) {
            throw new Error("Audio owner id is required.");
        }

        return ownerId.trim();
    }

    function createOwnerState(ownerId) {
        return {
            ownerId,
            disposed: false,
            recordingGeneration: 0,
            mediaRecorder: null,
            live: null,
            stream: null,
            chunks: [],
            pendingRecordingStop: null,
            recordingWatchdogId: null,
            recordingFailure: null,
            playbackQueue: Promise.resolve(),
            playbackGeneration: 0,
            currentAudio: null,
            currentAudioUrl: null,
            stopCurrentPlayback: null,
            queuedAudioPayloads: new Set()
        };
    }

    function getOrCreateOwnerState(ownerId) {
        const normalizedOwnerId = normalizeOwnerId(ownerId);
        let state = ownerStates.get(normalizedOwnerId);
        if (!state) {
            state = createOwnerState(normalizedOwnerId);
            ownerStates.set(normalizedOwnerId, state);
        }

        return state;
    }

    function getOwnerState(ownerId) {
        return ownerStates.get(normalizeOwnerId(ownerId)) || null;
    }

    function ensureSupported() {
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || !window.MediaRecorder) {
            throw new Error("Browser audio recording is not available.");
        }
    }

    async function startRecordingForOwner(ownerId) {
        ensureSupported();
        const state = getOrCreateOwnerState(ownerId);
        if (state.pendingRecordingStop || state.live) {
            throw new Error("Audio recording is still being processed for this owner.");
        }

        if (state.mediaRecorder && state.mediaRecorder.state !== "inactive") {
            throw new Error("Audio recording is already active for this owner.");
        }

        if (state.mediaRecorder) {
            releaseRecording(state, state.mediaRecorder);
        }

        state.recordingFailure = null;
        const generation = ++state.recordingGeneration;
        const acquiredStream = await navigator.mediaDevices.getUserMedia({ audio: true });
        if (state.disposed ||
            state.recordingGeneration !== generation ||
            ownerStates.get(state.ownerId) !== state) {
            stopMediaStream(acquiredStream);
            throw new Error("Audio recording owner was disposed.");
        }

        let recorder;
        try {
            recorder = new MediaRecorder(acquiredStream);
        } catch (error) {
            stopMediaStream(acquiredStream);
            throw error;
        }

        state.stream = acquiredStream;
        state.chunks = [];
        state.mediaRecorder = recorder;
        recorder.ondataavailable = event => {
            if (state.mediaRecorder === recorder && event.data && event.data.size > 0) {
                const total = state.chunks.reduce((sum, chunk) => sum + chunk.size, event.data.size);
                if (state.chunks.length >= maximumRecordingChunks || total > maximumAudioBytes) {
                    const error = new Error("The recording exceeds the audio size or chunk limit.");
                    if (state.pendingRecordingStop?.recorder === recorder) {
                        state.pendingRecordingStop.cancel(error);
                    } else {
                        state.recordingFailure = error;
                        releaseRecording(state, recorder);
                    }
                    return;
                }
                state.chunks.push(event.data);
            }
        };

        try {
            recorder.start(recordingChunkMilliseconds);
            armRecordingWatchdog(state, recorder);
        } catch (error) {
            releaseRecording(state, recorder);
            throw error;
        }
    }

    function stopRecordingForOwner(ownerId) {
        const state = getOwnerState(ownerId);
        if (state?.recordingFailure) {
            const recordingFailure = state.recordingFailure;
            state.recordingFailure = null;
            throw recordingFailure;
        }

        const recorder = state?.mediaRecorder;
        if (!state || !recorder || recorder.state !== "recording") {
            throw new Error("Audio recording is not active for this owner.");
        }

        return new Promise((resolve, reject) => {
            let settled = false;
            const complete = action => {
                if (settled) {
                    return;
                }

                settled = true;
                if (state.pendingRecordingStop?.recorder === recorder) {
                    state.pendingRecordingStop = null;
                }

                releaseRecording(state, recorder);
                action();
            };

            state.pendingRecordingStop = {
                recorder,
                cancel: error => complete(() => reject(error))
            };
            recorder.onerror = event => complete(
                () => reject(event.error || new Error("Audio recording failed.")));
            recorder.onstop = async () => {
                const contentType = recorder.mimeType || "audio/webm";
                const recordedChunks = state.chunks.slice();
                releaseRecording(state, recorder);
                try {
                    const recording = new Blob(recordedChunks, { type: contentType });
                    if (recording.size > maximumAudioBytes) {
                        throw new Error("The recording exceeds the audio size limit.");
                    }
                    const base64 = recording.size ? await blobToBase64(recording) : "";
                    complete(() => resolve({
                        base64,
                        contentType,
                        fileName: resolveFileName(contentType),
                        chunks: []
                    }));
                } catch (error) {
                    complete(() => reject(error));
                }
            };

            try {
                recorder.stop();
            } catch (error) {
                complete(() => reject(error));
            }
        });
    }

    function releaseRecording(state, recorder) {
        if (recorder) {
            recorder.ondataavailable = null;
            recorder.onerror = null;
            recorder.onstop = null;
            if (recorder.state !== "inactive") {
                try {
                    recorder.stop();
                } catch {
                }
            }
        }

        if (state.mediaRecorder !== recorder) {
            return;
        }

        clearRecordingWatchdog(state);
        stopMediaStream(state.stream);
        state.stream = null;
        state.mediaRecorder = null;
        state.chunks = [];
    }

    function armRecordingWatchdog(state, recorder) {
        clearRecordingWatchdog(state);
        state.recordingWatchdogId = window.setTimeout(() => {
            state.recordingWatchdogId = null;
            if (state.disposed ||
                state.mediaRecorder !== recorder ||
                recorder.state === "inactive") {
                return;
            }

            const error = new Error("Audio recording reached the five-minute limit and was stopped.");
            if (state.pendingRecordingStop?.recorder === recorder) {
                state.pendingRecordingStop.cancel(error);
                return;
            }

            state.recordingFailure = error;
            releaseRecording(state, recorder);
        }, maximumRecordingMilliseconds);
    }

    function clearRecordingWatchdog(state) {
        if (state.recordingWatchdogId === null) {
            return;
        }

        window.clearTimeout(state.recordingWatchdogId);
        state.recordingWatchdogId = null;
    }

    function stopMediaStream(mediaStream) {
        if (!mediaStream) {
            return;
        }

        for (const track of mediaStream.getTracks()) {
            track.stop();
        }
    }

    function blobToBase64(blob) {
        return new Promise((resolve, reject) => {
            const reader = new FileReader();
            reader.onloadend = () => {
                const value = reader.result || "";
                const text = value.toString();
                const commaIndex = text.indexOf(",");
                resolve(commaIndex >= 0 ? text.substring(commaIndex + 1) : text);
            };
            reader.onerror = () => reject(reader.error || new Error("Audio recording could not be read."));
            reader.readAsDataURL(blob);
        });
    }

    function resolveFileName(contentType) {
        if (contentType.includes("wav")) {
            return "voice-input.wav";
        }

        if (contentType.includes("mp4")) {
            return "voice-input.mp4";
        }

        return "voice-input.webm";
    }

    function normalizePlaybackContentType(contentType) {
        const normalized = (contentType || "audio/mpeg").trim().toLowerCase();
        if (normalized === "audio/opus") {
            return "audio/ogg; codecs=opus";
        }

        if (normalized === "audio/pcm") {
            return "audio/wav";
        }

        return normalized;
    }

    function base64ToBytes(base64) {
        const binary = atob(base64.replace(/\s/g, ""));
        const bytes = new Uint8Array(binary.length);
        for (let index = 0; index < binary.length; index++) {
            bytes[index] = binary.charCodeAt(index);
        }

        return bytes;
    }

    function createAudioPayload(state, base64, contentType) {
        if (!base64) {
            throw new Error("Audio payload is empty.");
        }
        if (base64.length > 4 * Math.ceil(maximumPlaybackBytes / 3) ||
            state.queuedAudioPayloads.size >= maximumQueuedParts) {
            throw new Error("Audio playback capacity exceeded.");
        }

        const playbackContentType = normalizePlaybackContentType(contentType);
        const support = new Audio().canPlayType(playbackContentType);
        if (!support) {
            throw new Error(`Browser audio playback does not support ${playbackContentType}.`);
        }

        const bytes = base64ToBytes(base64);
        if (bytes.length === 0 || bytes.length > maximumPlaybackBytes) {
            throw new Error("Invalid playback size.");
        }
        const blob = new Blob([bytes], { type: playbackContentType });
        const payload = {
            contentType: playbackContentType,
            url: URL.createObjectURL(blob),
            released: false
        };
        state.queuedAudioPayloads.add(payload);
        return payload;
    }

    function releaseAudioPayload(state, payload) {
        if (payload.released) {
            return;
        }

        payload.released = true;
        state.queuedAudioPayloads.delete(payload);
        URL.revokeObjectURL(payload.url);
    }

    async function playAudioPayload(state, payload, generation) {
        if (state.disposed || generation !== state.playbackGeneration) {
            releaseAudioPayload(state, payload);
            return;
        }

        let audio;
        try {
            audio = new Audio(payload.url);
        } catch (error) {
            releaseAudioPayload(state, payload);
            throw error;
        }

        state.currentAudio = audio;
        state.currentAudioUrl = payload.url;

        return new Promise((resolve, reject) => {
            let completed = false;
            let startup;
            const cleanup = () => {
                if (completed) {
                    return;
                }

                completed = true;
                window.clearTimeout(startup);
                audio.onended = null;
                audio.onerror = null;
                if (state.currentAudio === audio) {
                    state.currentAudio = null;
                }

                if (state.currentAudioUrl === payload.url) {
                    state.currentAudioUrl = null;
                }

                if (state.stopCurrentPlayback === stop) {
                    state.stopCurrentPlayback = null;
                }

                releaseAudioPayload(state, payload);
            };
            const stop = () => {
                audio.pause();
                cleanup();
                resolve();
            };
            state.stopCurrentPlayback = stop;
            audio.onended = () => {
                cleanup();
                resolve();
            };
            audio.onerror = () => {
                cleanup();
                reject(new Error(`Audio playback failed for ${payload.contentType}.`));
            };

            const rejectPlayback = error => {
                if (completed) {
                    return;
                }
                audio.pause();
                cleanup();
                reject(new Error(`Audio playback failed for ${payload.contentType}: ${error?.message || error}`));
            };
            try {
                startup = window.setTimeout(() => rejectPlayback(new Error("Audio playback did not start in time.")), 5000);
                Promise.resolve(audio.play()).then(() => window.clearTimeout(startup), rejectPlayback);
            } catch (error) {
                rejectPlayback(error);
            }
        });
    }

    function clearAudioQueueForState(state) {
        state.playbackGeneration++;
        state.playbackQueue = Promise.resolve();
        if (state.stopCurrentPlayback) {
            state.stopCurrentPlayback();
        }

        if (state.currentAudio) {
            state.currentAudio.pause();
            state.currentAudio = null;
        }

        if (state.currentAudioUrl) {
            URL.revokeObjectURL(state.currentAudioUrl);
            state.currentAudioUrl = null;
        }

        for (const payload of [...state.queuedAudioPayloads]) {
            releaseAudioPayload(state, payload);
        }
    }

    function clearAudioQueueForOwner(ownerId) {
        clearAudioQueueForState(getOrCreateOwnerState(ownerId));
    }

    async function enqueueAudioForOwner(ownerId, base64, contentType) {
        const state = getOrCreateOwnerState(ownerId);
        const payload = createAudioPayload(state, base64, contentType);
        const generation = state.playbackGeneration;
        const play = () => playAudioPayload(state, payload, generation);
        state.playbackQueue = state.playbackQueue.then(play, play);
        await state.playbackQueue;
    }

    async function playAudioForOwner(ownerId, base64, contentType) {
        const state = getOrCreateOwnerState(ownerId);
        clearAudioQueueForState(state);
        const payload = createAudioPayload(state, base64, contentType);
        const generation = state.playbackGeneration;
        try {
            await playAudioPayload(state, payload, generation);
        } catch (error) {
            throw new Error(error?.message || error);
        }
    }

    function showMicrophoneInput(live, frame) {
        const samples = new Int16Array(frame);
        live.samples += samples.length;
        const monitor = document.getElementById(live.monitorId);
        if (!monitor || live.stopping) {
            return;
        }
        let peak = 0;
        for (const sample of samples) {
            peak = Math.max(peak, Math.abs(sample));
        }
        const level = monitor.querySelector("meter");
        const clock = monitor.querySelector("time");
        if (level && clock) {
            level.value = Math.sqrt(peak / 32768);
            const seconds = Math.floor(live.samples / 24000);
            const elapsed = Math.floor(seconds / 60) + ":" + String(seconds % 60).padStart(2, "0");
            if (clock.textContent !== elapsed) {
                clock.textContent = elapsed;
            }
        }
    }

    async function startLiveForOwner(ownerId, sink) {
        const state = getOrCreateOwnerState(ownerId);
        if (state.live || state.mediaRecorder || state.pendingRecordingStop) {
            throw new Error("Another recording is active.");
        }
        const live = { sink, next: 0, pending: Promise.resolve(), stopping: false, samples: 0, monitorId: "live-mic-" + ownerId };
        state.live = live;
        state.recordingFailure = null;
        const current = () => !state.disposed && state.live === live;
        const abort = (reason) => {
            if (!current()) {
                return;
            }
            state.recordingFailure = new Error("Live recording stopped. Check microphone access and connectivity.");
            releaseLive(state, true, reason);
        };
        try {
            live.context = new AudioContext({ sampleRate: 24000 });
            if (live.context.sampleRate !== 24000 || !live.context.audioWorklet) {
                throw new Error("24 kHz live audio is unavailable.");
            }
            await live.context.audioWorklet.addModule(new URL("_content/CanDoItAll.AgentFramework.Components/js/voice-pcm-worklet.js", document.baseURI));
            if (!current()) {
                throw new Error("Live owner was closed.");
            }
            const stream = await navigator.mediaDevices.getUserMedia({ audio: { channelCount: 1 } });
            if (!current()) {
                stopMediaStream(stream);
                throw new Error("Live owner was closed.");
            }
            live.stream = stream;
            live.source = live.context.createMediaStreamSource(stream);
            live.node = new AudioWorkletNode(live.context, "candoitall-voice-pcm", {
                channelCount: 1, channelCountMode: "explicit", numberOfOutputs: 0
            });
            live.node.onprocessorerror = () => abort("Device");
            live.node.port.onmessage = ({ data }) => {
                if (!current()) {
                    return;
                }
                if (data === "end") {
                    live.pending.then(() => live.finish?.(), () => abort("Connection"));
                    return;
                }
                if (data === "overflow") {
                    abort("Backlog");
                    return;
                }
                if (!(data instanceof ArrayBuffer) || !data.byteLength || data.byteLength > 4800 || data.byteLength % 2) {
                    abort("Device");
                    return;
                }
                showMicrophoneInput(live, data);
                const sequence = live.next++;
                live.pending = live.pending.then(async () => {
                    if (!current()) {
                        return;
                    }
                    if (!await sink.invokeMethodAsync("Append", sequence, new Uint8Array(data))) {
                        abort("Connection");
                        return;
                    }
                    if (current()) {
                        live.node.port.postMessage("ack");
                    }
                }).catch(() => abort("Connection"));
            };
            for (const track of stream.getTracks()) {
                track.onended = () => abort("Device");
            }
            live.timer = window.setTimeout(() => abort("Duration"), maximumRecordingMilliseconds);
            await live.context.resume();
            if (!current()) {
                throw new Error("Live owner was closed.");
            }
            live.source.connect(live.node);
        } catch (error) {
            abort("Device");
            throw error;
        }
    }

    function releaseLive(state, interrupted, reason = "Connection") {
        const live = state.live;
        if (!live) {
            return;
        }
        state.live = null;
        window.clearTimeout(live.timer);
        live.source?.disconnect();
        live.node?.port.close();
        stopMediaStream(live.stream);
        live.context?.close().catch(() => {});
        if (interrupted) {
            live.reject?.(state.recordingFailure || new Error("Recording cancelled."));
            live.sink.invokeMethodAsync("Abort", reason).catch(() => {});
        }
    }

    async function stopLiveForOwner(ownerId) {
        const state = getOwnerState(ownerId);
        const live = state?.live;
        if (!live?.node || live.stopping) {
            throw state?.recordingFailure || new Error("No live recording is active.");
        }
        live.stopping = true;
        let deadline;
        try {
            await new Promise((resolve, reject) => {
                live.finish = resolve;
                live.reject = reject;
                deadline = window.setTimeout(() => reject(new Error("Timed out finishing audio.")), 5000);
                live.node.port.postMessage("stop");
                stopMediaStream(live.stream);
            });
            releaseLive(state, false);
        } catch (error) {
            releaseLive(state, true);
            throw error;
        } finally {
            window.clearTimeout(deadline);
        }
    }

    function disposeOwner(ownerId) {
        const normalizedOwnerId = normalizeOwnerId(ownerId);
        const state = ownerStates.get(normalizedOwnerId);
        if (!state) {
            return;
        }

        state.disposed = true;
        releaseLive(state, true);
        state.recordingGeneration++;
        if (state.pendingRecordingStop) {
            state.pendingRecordingStop.cancel(new Error("Audio recording owner was disposed."));
        } else {
            releaseRecording(state, state.mediaRecorder);
        }

        state.pendingRecordingStop = null;
        state.recordingFailure = null;
        clearRecordingWatchdog(state);
        clearAudioQueueForState(state);
        ownerStates.delete(normalizedOwnerId);
    }

    function startRecording() {
        return startRecordingForOwner(legacyOwnerId);
    }

    function stopRecording() {
        return stopRecordingForOwner(legacyOwnerId);
    }

    function clearAudioQueue() {
        clearAudioQueueForOwner(legacyOwnerId);
    }

    function enqueueAudio(base64, contentType) {
        return enqueueAudioForOwner(legacyOwnerId, base64, contentType);
    }

    function playAudio(base64, contentType) {
        return playAudioForOwner(legacyOwnerId, base64, contentType);
    }

    return {
        clearAudioQueue,
        clearAudioQueueForOwner,
        disposeOwner,
        enqueueAudio,
        enqueueAudioForOwner,
        playAudio,
        playAudioForOwner,
        startLiveForOwner,
        stopLiveForOwner,
        startRecording,
        startRecordingForOwner,
        stopRecording,
        stopRecordingForOwner
    };
})();
