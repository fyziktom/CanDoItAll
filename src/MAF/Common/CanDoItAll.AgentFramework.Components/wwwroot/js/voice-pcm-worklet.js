class VoicePcmProcessor extends AudioWorkletProcessor {
    constructor() {
        super();
        this.samples = new Int16Array(2400);
        this.position = 0;
        // Allow up to three seconds of pending 100 ms frames while the main thread catches up.
        this.credits = 30;
        this.active = true;
        this.port.onmessage = event => {
            if (event.data === "ack") {
                this.credits++;
            } else if (event.data === "stop" && this.active) {
                if (this.position > 0) {
                    this.flush();
                    if (!this.active) {
                        return;
                    }
                }
                this.active = false;
                this.port.postMessage("end");
            }
        };
    }

    flush() {
        if (this.credits <= 0) {
            this.active = false;
            this.port.postMessage("overflow");
            return;
        }
        this.credits--;
        const frame = this.samples.buffer.slice(0, this.position * 2);
        this.port.postMessage(frame, [frame]);
        this.position = 0;
    }

    process(inputs) {
        const input = inputs[0]?.[0];
        if (!this.active || !input) {
            return this.active;
        }
        for (const value of input) {
            const clamped = Math.max(-1, Math.min(1, value));
            this.samples[this.position++] = Math.round(clamped * (clamped < 0 ? 32768 : 32767));
            if (this.position === this.samples.length) {
                this.flush();
                if (!this.active) {
                    return false;
                }
            }
        }
        return true;
    }
}

registerProcessor("candoitall-voice-pcm", VoicePcmProcessor);
