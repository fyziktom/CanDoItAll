const listeners = new Map();

export function watch(owner, receiver) {
    if (document.hidden) {
        throw new Error("Voice requires a visible conversation.");
    }
    unwatch(owner);
    const hidden = event => {
        if (document.hidden || event.type === "pagehide") {
            unwatch(owner);
            window.CanDoItAll.agentFramework.voice.disposeOwner(owner);
            receiver.invokeMethodAsync("HiddenAsync", owner).catch(error => console.debug("Voice owner disconnected.", error.name));
        }
    };
    listeners.set(owner, hidden);
    document.addEventListener("visibilitychange", hidden);
    window.addEventListener("pagehide", hidden);
}

export function unwatch(owner) {
    const hidden = listeners.get(owner);
    if (hidden) {
        document.removeEventListener("visibilitychange", hidden);
        window.removeEventListener("pagehide", hidden);
        listeners.delete(owner);
    }
}
